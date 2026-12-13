using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using xPrivacyGuard.Native;

namespace xPrivacyGuard.Services;

public sealed class WintunAdapter : IDisposable
{
    private const string AdapterName = "xPrivacyGuard";
    private const string TunnelType = "xPrivacyGuard MASQUE";
    private static readonly Guid AdapterGuid = new("8b3c17a4-5e41-4c9d-9f12-71c8a5e0d419");

    private nint _adapter;
    private nint _session;
    private nint _readWaitEvent;
    private int _disposed;
    private readonly List<string> _addedRouteCommands = [];
    private readonly List<IpHelperNative.MibIpForwardRow2> _nativeDynamicRoutes = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _dynamicBypassIps = new();
    private string? _managedSiteTunnelIp;
    private string? _managedSiteTunnelDeleteCmd;
    private readonly Dictionary<string, string> _customCidrRoutes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _systemProxyRoutes = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _routeLock = new();

    public ulong InterfaceLuid { get; private set; }
    public int InterfaceIndex { get; private set; }
    public string? PhysicalGateway { get; private set; }
    public int PhysicalInterfaceIndex { get; private set; }
    public bool HasPhysicalIpv6Gateway { get; private set; }

    public void Open(
        string ipv4Cidr,
        string? ipv6Cidr,
        int mtu,
        string peerEndpoint,
        bool lanBypass,
        IReadOnlyList<string> dnsServers,
        string? dnsSearchDomain = null,
        IReadOnlyList<string>? dnsServersV6 = null,
        string? privateDnsServer = null)
    {
        var guid = AdapterGuid;
        _adapter = WintunNative.WintunOpenAdapter(AdapterName);
        if (_adapter == 0)
        {
            _adapter = WintunNative.WintunCreateAdapter(AdapterName, TunnelType, ref guid);
            if (_adapter == 0)
            {
                var err = Marshal.GetLastWin32Error();
                throw new Win32Exception(err, $"Failed to create Wintun adapter (Win32 error {err}). Ensure xPrivacyGuard is running as Administrator and wintun.dll is present.");
            }
        }

        WintunNative.WintunGetAdapterLUID(_adapter, out var luid);
        InterfaceLuid = luid;

        _session = WintunNative.WintunStartSession(_adapter, 0x400000); // 4 MiB ring buffer
        if (_session == 0)
        {
            var err = Marshal.GetLastWin32Error();
            Dispose();
            throw new Win32Exception(err, $"Failed to start Wintun session (Win32 error {err}).");
        }

        _readWaitEvent = WintunNative.WintunGetReadWaitEvent(_session);

        DiscoverPhysicalGateway();
        if (string.IsNullOrEmpty(PhysicalGateway) || PhysicalInterfaceIndex <= 0)
        {
            Dispose();
            throw new InvalidOperationException("No active physical network interface with an IPv4 gateway is available yet.");
        }

        ConfigureInterface(ipv4Cidr, ipv6Cidr, mtu, peerEndpoint, lanBypass, dnsServers, dnsSearchDomain, dnsServersV6, privateDnsServer);
        IpHelperNative.FlushDnsCache();
    }

    public int ReceivePacket(byte[] buffer, uint timeoutMs = 200)
    {
        if (Volatile.Read(ref _disposed) != 0 || _session == 0) return -1;

        var pktPtr = WintunNative.WintunReceivePacket(_session, out var pktSize);
        if (pktPtr == 0)
        {
            var err = Marshal.GetLastWin32Error();
            if (err == WintunNative.ErrorNoMoreItems)
            {
                if (_readWaitEvent != 0)
                    WintunNative.WaitForSingleObject(_readWaitEvent, timeoutMs);
                return 0;
            }
            return -1;
        }

        try
        {
            var copyLen = (int)Math.Min(pktSize, (uint)buffer.Length);
            Marshal.Copy(pktPtr, buffer, 0, copyLen);
            return copyLen;
        }
        finally
        {
            WintunNative.WintunReleaseReceivePacket(_session, pktPtr);
        }
    }

    public bool SendPacket(byte[] packet, int length)
    {
        if (Volatile.Read(ref _disposed) != 0 || _session == 0 || length <= 0) return false;
        var ptr = WintunNative.WintunAllocateSendPacket(_session, (uint)length);
        if (ptr == 0) return false;
        Marshal.Copy(packet, 0, ptr, length);
        WintunNative.WintunSendPacket(_session, ptr);
        return true;
    }

    public static bool HasActivePhysicalNetwork()
        => TryGetActivePhysicalNetwork(out _, out _);

    public static bool TryGetActivePhysicalNetwork(out string? gateway, out int interfaceIndex)
    {
        gateway = null;
        interfaceIndex = 0;

        string? fallbackGateway = null;
        int fallbackIfIndex = 0;

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                var nicName = nic.Name ?? "";
                if (nicName.Equals(AdapterName, StringComparison.OrdinalIgnoreCase)) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var props = nic.GetIPProperties();
                var v4Props = props.GetIPv4Properties();
                if (v4Props is null || v4Props.Index <= 0) continue;

                var hasUnicastV4 = props.UnicastAddresses.Any(u =>
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(u.Address))
                        return false;
                    var b = u.Address.GetAddressBytes();
                    return !(b[0] == 169 && b[1] == 254);
                });
                if (!hasUnicastV4) continue;

                var gw = props.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(a));
                if (gw is null) continue;

                var desc = nic.Description ?? "";
                var isVirtual = desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("WSL", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("TAP-", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Wintun", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("OpenVPN", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("WireGuard", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Tailscale", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("ZeroTier", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("NordLynx", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Privado", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Proton", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Mullvad", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Surfshark", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("ExpressVPN", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("VPN", StringComparison.OrdinalIgnoreCase)
                                || desc.Contains("Tunnel", StringComparison.OrdinalIgnoreCase)
                                || nicName.Contains("OpenVPN", StringComparison.OrdinalIgnoreCase)
                                || nicName.Contains("WireGuard", StringComparison.OrdinalIgnoreCase)
                                || nicName.Contains("Tailscale", StringComparison.OrdinalIgnoreCase)
                                || nicName.Contains("ZeroTier", StringComparison.OrdinalIgnoreCase)
                                || nicName.Contains("Privado", StringComparison.OrdinalIgnoreCase)
                                || nicName.Contains("Proton", StringComparison.OrdinalIgnoreCase)
                                || nicName.Contains("Mullvad", StringComparison.OrdinalIgnoreCase)
                                || nicName.Contains("VPN", StringComparison.OrdinalIgnoreCase);

                if (!isVirtual && nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet
                        or NetworkInterfaceType.Wireless80211
                        or NetworkInterfaceType.GigabitEthernet
                        or NetworkInterfaceType.FastEthernetT
                        or NetworkInterfaceType.FastEthernetFx)
                {
                    gateway = gw.ToString();
                    interfaceIndex = v4Props.Index;
                    return true;
                }

                if (fallbackGateway is null)
                {
                    fallbackGateway = gw.ToString();
                    fallbackIfIndex = v4Props.Index;
                }
            }
        }
        catch { /* Best-effort NIC enumeration during sleep/resume transitions. */ }

        if (fallbackGateway is not null && fallbackIfIndex > 0)
        {
            gateway = fallbackGateway;
            interfaceIndex = fallbackIfIndex;
            return true;
        }

        return false;
    }

    private void DiscoverPhysicalGateway()
    {
        if (TryGetActivePhysicalNetwork(out var gw, out var ifIndex))
        {
            PhysicalGateway = gw;
            PhysicalInterfaceIndex = ifIndex;
            HasPhysicalIpv6Gateway = CheckPhysicalIpv6Gateway(ifIndex);
        }
        else
        {
            PhysicalGateway = null;
            PhysicalInterfaceIndex = 0;
            HasPhysicalIpv6Gateway = false;
        }
    }

    private static bool CheckPhysicalIpv6Gateway(int physIfIndex)
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                var props = nic.GetIPProperties();
                if (props.GetIPv4Properties()?.Index != physIfIndex) continue;
                return props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetworkV6
                    && !IPAddress.IPv6Any.Equals(g.Address));
            }
        }
        catch { }
        return false;
    }

    private void ConfigureInterface(
        string ipv4Cidr,
        string? ipv6Cidr,
        int mtu,
        string peerEndpoint,
        bool lanBypass,
        IReadOnlyList<string> dnsServers,
        string? dnsSearchDomain,
        IReadOnlyList<string>? dnsServersV6,
        string? privateDnsServer)
    {
        var (v4Ip, v4Prefix) = ParseCidr(ipv4Cidr, 32);
        var v4Mask = PrefixToMaskV4(v4Prefix);

        // Configure IPv4 address, MTU, metric & DNS on Wintun adapter in one batched netsh call
        var initCmds = new List<string>
        {
            $"interface ipv4 set address name=\"{AdapterName}\" static {v4Ip} {v4Mask} store=active",
            $"interface ipv4 set subinterface \"{AdapterName}\" mtu={mtu} store=active",
            $"interface ipv4 set interface \"{AdapterName}\" metric=5 store=active"
        };

        if (dnsServers.Count > 0)
        {
            initCmds.Add($"interface ipv4 set dns name=\"{AdapterName}\" static {dnsServers[0]} validate=no");
            for (var i = 1; i < dnsServers.Count; i++)
                initCmds.Add($"interface ipv4 add dns name=\"{AdapterName}\" {dnsServers[i]} index={i + 1} validate=no");
        }
        else
        {
            initCmds.Add($"interface ipv4 set dns name=\"{AdapterName}\" static 1.1.1.1 validate=no");
        }
        RunNetshBatch(initCmds);

        // Explicitly clear any stale ConnectionSpecificSuffix on the persistent Wintun adapter,
        // and install native Windows NRPT split-DNS rules for the user's private domain so Windows
        // Dnscache routes private lookups directly over the LAN NIC without touching Wintun.
        // Setting a private domain (e.g. internal.example.com) as the adapter search suffix causes
        // Windows to append it to "wpad" and to every NXDOMAIN lookup, which wildcard-resolves to
        // the LAN server and stalls Chromium/Spotify/WinHTTP requests in SynSent timeouts.
        ConfigurePrivateDomainNrpt(dnsSearchDomain, privateDnsServer);

        // Lookup Wintun interface index
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.Name.Equals(AdapterName, StringComparison.OrdinalIgnoreCase))
            {
                InterfaceIndex = nic.GetIPProperties().GetIPv4Properties()?.Index ?? 0;
                break;
            }
        }

        var routeCmds = new List<string>();

        // 1. Pin Cloudflare MASQUE peer IP via physical gateway BEFORE installing tunnel routes (prevents loop)
        var peerIp = ExtractIpFromEndpoint(peerEndpoint);
        if (!string.IsNullOrEmpty(peerIp) && !string.IsNullOrEmpty(PhysicalGateway) && PhysicalInterfaceIndex > 0)
        {
            QueueRouteV4(routeCmds, $"{peerIp}/32", PhysicalGateway, PhysicalInterfaceIndex, 5);
        }

        // 2. Preserve LAN, link-local (Bluetooth PAN / Wi-Fi Direct), multicast (mDNS/SSDP/CDP),
        //    and broadcast routes via the physical interface when LAN bypass is enabled
        if (lanBypass && !string.IsNullOrEmpty(PhysicalGateway) && PhysicalInterfaceIndex > 0)
        {
            QueueRouteV4(routeCmds, "192.168.0.0/16", PhysicalGateway, PhysicalInterfaceIndex, 5);
            QueueRouteV4(routeCmds, "10.0.0.0/8", PhysicalGateway, PhysicalInterfaceIndex, 5);
            QueueRouteV4(routeCmds, "172.16.0.0/12", PhysicalGateway, PhysicalInterfaceIndex, 5);
            QueueRouteV4(routeCmds, "169.254.0.0/16", "0.0.0.0", PhysicalInterfaceIndex, 5);
            QueueRouteV4(routeCmds, "224.0.0.0/4", "0.0.0.0", PhysicalInterfaceIndex, 5);
            QueueRouteV4(routeCmds, "255.255.255.255/32", "0.0.0.0", PhysicalInterfaceIndex, 5);
        }

        // 3. Install split-half default routes (0.0.0.0/1 + 128.0.0.0/1) through Wintun
        if (InterfaceIndex > 0)
        {
            QueueRouteV4(routeCmds, "0.0.0.0/1", "0.0.0.0", InterfaceIndex, 5);
            QueueRouteV4(routeCmds, "128.0.0.0/1", "0.0.0.0", InterfaceIndex, 5);
        }

        if (!string.IsNullOrWhiteSpace(ipv6Cidr))
        {
            var (v6Ip, v6Prefix) = ParseCidr(ipv6Cidr, 128);
            routeCmds.Add($"interface ipv6 set address interface=\"{AdapterName}\" address={v6Ip}/{v6Prefix} store=active");
            routeCmds.Add($"interface ipv6 set subinterface \"{AdapterName}\" mtu={mtu} store=active");
            routeCmds.Add($"interface ipv6 set interface \"{AdapterName}\" metric=5 store=active");

            // Always assign IPv6 DNS on the tunnel adapter so Windows Dnscache prefers Wintun (metric=5)
            // instead of leaking DNS queries to a physical NIC's IPv6 DNS (e.g., ULA fd88::/fc00::),
            // which would bypass InboundPump's split-tunnel route/AAAA handling.
            if (dnsServersV6 is { Count: > 0 })
            {
                routeCmds.Add($"interface ipv6 set dns name=\"{AdapterName}\" static {dnsServersV6[0]} validate=no");
                for (var i = 1; i < dnsServersV6.Count; i++)
                    routeCmds.Add($"interface ipv6 add dns name=\"{AdapterName}\" {dnsServersV6[i]} index={i + 1} validate=no");
            }
            else
            {
                routeCmds.Add($"interface ipv6 set dns name=\"{AdapterName}\" static 2606:4700:4700::1111 validate=no");
                routeCmds.Add($"interface ipv6 add dns name=\"{AdapterName}\" 2606:4700:4700::1001 index=2 validate=no");
            }

            if (lanBypass && PhysicalInterfaceIndex > 0)
            {
                QueueRouteV6(routeCmds, "fc00::/7", "::", PhysicalInterfaceIndex, 5);
                QueueRouteV6(routeCmds, "ff00::/8", "::", PhysicalInterfaceIndex, 5);
            }
            if (InterfaceIndex > 0)
            {
                QueueRouteV6(routeCmds, "::/1", "::", InterfaceIndex, 5);
                QueueRouteV6(routeCmds, "8000::/1", "::", InterfaceIndex, 5);
            }
        }

        RunNetshBatch(routeCmds);
    }

    public static void ApplySplitDnsNrptLive(string? privateDomain, string? privateDnsServer)
    {
        ConfigurePrivateDomainNrpt(privateDomain, privateDnsServer);
        IpHelperNative.FlushDnsCache();
    }

    public static void CleanupSplitDnsNrptRules()
    {
        RunPowerShell("Get-DnsClientNrptRule -ErrorAction SilentlyContinue | Where-Object { $_.Comment -eq 'xPrivacyGuard-SplitDNS' } | Remove-DnsClientNrptRule -Force -ErrorAction SilentlyContinue");
    }

    private static void ConfigurePrivateDomainNrpt(string? privateDomain, string? privateDnsServer)
    {
        var cleanDomain = (privateDomain ?? "").Trim().Trim('.').ToLowerInvariant();
        var domainValid = cleanDomain.Length > 0
                          && cleanDomain.All(c => char.IsLetterOrDigit(c) || c is '.' or '-')
                          && cleanDomain.Contains('.');

        var cleanServer = (privateDnsServer ?? "").Trim();
        var serverValid = IPAddress.TryParse(cleanServer, out var parsedServer);

        var sb = new System.Text.StringBuilder();
        sb.Append($"Set-DnsClient -InterfaceAlias '{AdapterName}' -ConnectionSpecificSuffix '' -ErrorAction SilentlyContinue; ");
        sb.Append("Get-DnsClientNrptRule -ErrorAction SilentlyContinue | Where-Object { $_.Comment -eq 'xPrivacyGuard-SplitDNS' } | Remove-DnsClientNrptRule -Force -ErrorAction SilentlyContinue");

        if (domainValid && serverValid && parsedServer is not null)
        {
            var serverLit = parsedServer.ToString();
            sb.Append($"; Add-DnsClientNrptRule -Namespace '.{cleanDomain}' -NameServers '{serverLit}' -Comment 'xPrivacyGuard-SplitDNS' -ErrorAction SilentlyContinue | Out-Null");
        }

        RunPowerShell(sb.ToString());
    }

    public bool AddDynamicBypassIp(string ipv4)
    {
        if (Volatile.Read(ref _disposed) != 0) return false;
        if (string.IsNullOrEmpty(PhysicalGateway) || PhysicalInterfaceIndex <= 0) return false;
        if (!IPAddress.TryParse(ipv4, out var addr) || !NetworkAddressHelper.IsPublicRoutableIpv4(addr)) return false;
        if (!_dynamicBypassIps.TryAdd(ipv4, 0)) return false;

        lock (_routeLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return false;
            if (IpHelperNative.TryCreateHostRouteV4(ipv4, PhysicalGateway, PhysicalInterfaceIndex, 5, out var row, out var err))
            {
                if (err == IpHelperNative.ErrorSuccess)
                    _nativeDynamicRoutes.Add(row);
            }
            else
            {
                // Fallback to netsh only if CreateIpForwardEntry2 failed unexpectedly.
                AddRouteV4($"{ipv4}/32", PhysicalGateway, PhysicalInterfaceIndex, 5);
            }
        }
        return true;
    }

    /// <summary>
    /// Atomically replaces the single managed SiteTunnel proxy bypass route (/32 via physical gateway),
    /// always deleting any previous SiteTunnel route so old proxy IPs never accumulate.
    /// </summary>
    public void SetManagedSiteTunnelBypassIp(string? ipv4)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        string? cleanIp = null;
        if (!string.IsNullOrWhiteSpace(ipv4) &&
            IPAddress.TryParse(ipv4.Trim(), out var ip) &&
            ip.AddressFamily == AddressFamily.InterNetwork)
        {
            cleanIp = ip.ToString();
        }

        lock (_routeLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (string.Equals(_managedSiteTunnelIp, cleanIp, StringComparison.Ordinal)) return;

            if (!string.IsNullOrEmpty(_managedSiteTunnelDeleteCmd))
            {
                RunNetsh(_managedSiteTunnelDeleteCmd);
                _managedSiteTunnelDeleteCmd = null;
                _managedSiteTunnelIp = null;
            }

            if (cleanIp is not null && !string.IsNullOrEmpty(PhysicalGateway) && PhysicalInterfaceIndex > 0)
            {
                var prefix = $"{cleanIp}/32";
                RunNetsh($"interface ipv4 add route {prefix} interface={PhysicalInterfaceIndex} nexthop={PhysicalGateway} metric=5 store=active");
                _managedSiteTunnelDeleteCmd = $"interface ipv4 delete route {prefix} interface={PhysicalInterfaceIndex} nexthop={PhysicalGateway} store=active";
                _managedSiteTunnelIp = cleanIp;
            }
        }
    }

    public void SyncCustomBypassCidrs(IEnumerable<string> normalizedCidrs)
        => SyncPhysicalRouteTable(_customCidrRoutes, normalizedCidrs, isCidrInput: true);

    public void SyncSystemProxyBypassIps(IEnumerable<string> ipv4s)
        => SyncPhysicalRouteTable(_systemProxyRoutes, ipv4s, isCidrInput: false);

    private void SyncPhysicalRouteTable(
        Dictionary<string, string> routeMap,
        IEnumerable<string> rawTargets,
        bool isCidrInput)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        var desired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawTargets)
        {
            if (isCidrInput)
            {
                if (NetworkAddressHelper.TryParseIpOrCidr(raw, out var net, out _, out var norm)
                    && net.AddressFamily == AddressFamily.InterNetwork
                    && NetworkAddressHelper.IsPublicRoutableIpv4(net))
                {
                    desired.Add(norm);
                }
            }
            else
            {
                if (IPAddress.TryParse(raw?.Trim(), out var ip) && NetworkAddressHelper.IsPublicRoutableIpv4(ip))
                {
                    desired.Add($"{ip}/32");
                }
            }
        }

        var commands = new List<string>();
        lock (_routeLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            var toRemove = routeMap.Keys.Where(k => !desired.Contains(k)).ToList();
            foreach (var key in toRemove)
            {
                commands.Add(routeMap[key]);
                routeMap.Remove(key);
            }

            if (!string.IsNullOrEmpty(PhysicalGateway) && PhysicalInterfaceIndex > 0)
            {
                foreach (var prefix in desired)
                {
                    if (routeMap.ContainsKey(prefix)) continue;
                    commands.Add($"interface ipv4 add route {prefix} interface={PhysicalInterfaceIndex} nexthop={PhysicalGateway} metric=5 store=active");
                    routeMap[prefix] = $"interface ipv4 delete route {prefix} interface={PhysicalInterfaceIndex} nexthop={PhysicalGateway} store=active";
                }
            }
        }

        if (commands.Count > 0)
            RunNetshBatch(commands);
    }

    private void QueueRouteV4(List<string> batch, string prefix, string nextHop, int ifIndex, int metric)
    {
        batch.Add($"interface ipv4 add route {prefix} interface={ifIndex} nexthop={nextHop} metric={metric} store=active");
        lock (_routeLock)
            _addedRouteCommands.Add($"interface ipv4 delete route {prefix} interface={ifIndex} nexthop={nextHop} store=active");
    }

    private void QueueRouteV6(List<string> batch, string prefix, string nextHop, int ifIndex, int metric)
    {
        batch.Add($"interface ipv6 add route {prefix} interface={ifIndex} nexthop={nextHop} metric={metric} store=active");
        lock (_routeLock)
            _addedRouteCommands.Add($"interface ipv6 delete route {prefix} interface={ifIndex} nexthop={nextHop} store=active");
    }

    private void AddRouteV4(string prefix, string nextHop, int ifIndex, int metric)
    {
        RunNetsh($"interface ipv4 add route {prefix} interface={ifIndex} nexthop={nextHop} metric={metric} store=active");
        _addedRouteCommands.Add($"interface ipv4 delete route {prefix} interface={ifIndex} nexthop={nextHop} store=active");
    }

    private static void RunNetshBatch(IReadOnlyList<string> commands)
    {
        if (commands.Count == 0) return;
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "netsh.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc is null) return;
            var drainOut = proc.StandardOutput.ReadToEndAsync();
            var drainErr = proc.StandardError.ReadToEndAsync();
            foreach (var cmd in commands)
                proc.StandardInput.WriteLine(cmd);
            proc.StandardInput.WriteLine("bye");
            proc.StandardInput.Close();
            proc.WaitForExit(8000);
            try { Task.WaitAll([drainOut, drainErr], 500); } catch { }
        }
        catch { /* Best-effort batched netsh call. */ }
    }

    private static void RunNetsh(string args)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "netsh.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(5000);
        }
        catch { /* Best-effort netsh call. */ }
    }

    private static void RunPowerShell(string command)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{command}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(5000);
        }
        catch { /* Best-effort PowerShell call. */ }
    }

    private static (string Ip, int Prefix) ParseCidr(string cidr, int defaultPrefix)
    {
        var trimmed = cidr.Trim();
        var slash = trimmed.IndexOf('/');
        if (slash < 0) return (trimmed, defaultPrefix);
        var ip = trimmed[..slash];
        return int.TryParse(trimmed[(slash + 1)..], out var prefix) ? (ip, prefix) : (ip, defaultPrefix);
    }

    private static string PrefixToMaskV4(int prefix)
    {
        uint mask = prefix == 0 ? 0 : 0xFFFFFFFFu << (32 - Math.Clamp(prefix, 0, 32));
        return $"{(mask >> 24) & 0xFF}.{(mask >> 16) & 0xFF}.{(mask >> 8) & 0xFF}.{mask & 0xFF}";
    }

    private static string? ExtractIpFromEndpoint(string endpoint)
    {
        var raw = endpoint.Trim();
        if (raw.StartsWith('['))
        {
            var end = raw.IndexOf(']');
            return end > 1 ? raw[1..end] : null;
        }
        var colon = raw.IndexOf(':');
        var host = colon > 0 ? raw[..colon] : raw;
        return IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork ? host : null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        List<string> deleteCmds;
        List<IpHelperNative.MibIpForwardRow2> nativeRoutes;
        lock (_routeLock)
        {
            deleteCmds = [.. _addedRouteCommands];
            _addedRouteCommands.Clear();
            nativeRoutes = [.. _nativeDynamicRoutes];
            _nativeDynamicRoutes.Clear();
            if (!string.IsNullOrEmpty(_managedSiteTunnelDeleteCmd))
            {
                deleteCmds.Add(_managedSiteTunnelDeleteCmd);
                _managedSiteTunnelDeleteCmd = null;
                _managedSiteTunnelIp = null;
            }
            if (_customCidrRoutes.Count > 0)
            {
                deleteCmds.AddRange(_customCidrRoutes.Values);
                _customCidrRoutes.Clear();
            }
            if (_systemProxyRoutes.Count > 0)
            {
                deleteCmds.AddRange(_systemProxyRoutes.Values);
                _systemProxyRoutes.Clear();
            }
        }
        foreach (var row in nativeRoutes)
            IpHelperNative.TryDeleteRoute(row);
        if (deleteCmds.Count > 0)
            RunNetshBatch(deleteCmds);
        CleanupSplitDnsNrptRules();
        IpHelperNative.FlushDnsCache();

        if (_session != 0)
        {
            try { WintunNative.WintunEndSession(_session); } catch { }
            _session = 0;
        }
        if (_adapter != 0)
        {
            try { WintunNative.WintunCloseAdapter(_adapter); } catch { }
            _adapter = 0;
        }
    }
}
