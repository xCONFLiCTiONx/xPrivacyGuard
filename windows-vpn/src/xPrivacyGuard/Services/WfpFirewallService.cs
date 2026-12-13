using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using xPrivacyGuard.Native;

namespace xPrivacyGuard.Services;

/// <summary>
/// Always-on Windows Filtering Platform (WFP) policy engine:
/// 1. Transport-socket bypass for xPrivacyGuard.exe (Aether MASQUE sockets).
/// 2. Loopback and optional RFC1918 LAN permits.
/// 3. Split-tunnel bypass permits for excluded executables (games/clients/streaming apps) and dynamically resolved streaming/game IPs.
/// 4. Always-on full-traffic enforcement with fail-closed kill switch.
/// </summary>
public sealed class WfpFirewallService : IDisposable
{
    private static readonly Guid SubLayerGuid = new("d4c9a1e2-6b73-4f88-9a21-3e5c8b0f7a11");
    private nint _engine;
    private int _disposed;
    private readonly object _engineLock = new();
    private readonly ConcurrentDictionary<string, byte> _permittedRemoteIps = new();
    private ulong _siteTunnelFilterId;
    private string? _siteTunnelBypassIp;
    private readonly Dictionary<ulong, (ulong V4Id, ulong V6Id)> _allowedAdapterFilterIds = new();
    private readonly Dictionary<string, (ulong V4Id, ulong V6Id)> _excludedExeFilterIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _customCidrFilterIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _systemProxyFilterIds = new(StringComparer.OrdinalIgnoreCase);

    public bool IsActive => _engine != 0 && Volatile.Read(ref _disposed) == 0;

    public void ApplyPolicy(
        ulong tunnelLuid,
        bool killSwitchEnabled,
        bool lanBypassEnabled,
        IReadOnlyCollection<string> excludedExecutables,
        string? privateDnsServer = null,
        IReadOnlyCollection<string>? customBypassCidrs = null)
    {
        lock (_engineLock)
        {
            ClearPolicyInternal();
            _permittedRemoteIps.Clear();

            var session = new WfpNative.FwpmSession0
            {
                Flags = WfpNative.FwpmSessionFlagDynamic,
                DisplayData = new WfpNative.FwpmDisplayData0
                {
                    Name = "xPrivacyGuard Dynamic WFP Session",
                    Description = "Always-on VPN kill switch and split-tunnel exclusions"
                }
            };

            var rc = WfpNative.FwpmEngineOpen0(null, WfpNative.RpcCAuthnWinnt, 0, ref session, out _engine);
            if (rc != 0)
                throw new InvalidOperationException($"FwpmEngineOpen0 failed with Win32 status 0x{rc:X8}. Run as Administrator.");

            rc = WfpNative.FwpmTransactionBegin0(_engine, 0);
            if (rc != 0)
            {
                ClearPolicyInternal();
                throw new InvalidOperationException($"FwpmTransactionBegin0 failed with status 0x{rc:X8}.");
            }

            try
            {
                var subLayer = new WfpNative.FwpmSublayer0
                {
                    SubLayerKey = SubLayerGuid,
                    DisplayData = new WfpNative.FwpmDisplayData0
                    {
                        Name = "xPrivacyGuard Policy Sublayer",
                        Description = "Enforces always-on WARP MASQUE and split-tunnel exclusions"
                    },
                    Weight = 0xFFFF
                };
                rc = WfpNative.FwpmSubLayerAdd0(_engine, ref subLayer, 0);
                if (rc != 0) throw new InvalidOperationException($"FwpmSubLayerAdd0 failed (0x{rc:X8}).");

                // 1. Always permit our own process (Aether MASQUE transport sockets)
                var selfPath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(selfPath) && File.Exists(selfPath))
                {
                    AddAppFilter("xPrivacyGuard Self Permit V4", WfpNative.FwpmLayerAleAuthConnectV4, selfPath, WfpNative.FwpActionPermit, weight: 15);
                    AddAppFilter("xPrivacyGuard Self Permit V6", WfpNative.FwpmLayerAleAuthConnectV6, selfPath, WfpNative.FwpActionPermit, weight: 15);
                }

                // 2. Always permit loopback (IPv4 127.0.0.0/8 AND IPv6 ::1/128)
                AddSubnetV4Filter("xPrivacyGuard Loopback Permit V4", 0x7F000000u, 0xFF000000u, WfpNative.FwpActionPermit, weight: 14);
                AddSubnetV6Filter("xPrivacyGuard Loopback Permit V6", IPAddress.IPv6Loopback, 128, WfpNative.FwpActionPermit, weight: 14);

                // 2b. Always permit DHCPv4 (UDP 68->67) and DHCPv6 (UDP 546->547) so physical NICs
                //     can renew leases after sleep/resume even while the fail-closed kill switch is active.
                AddUdpPortPairFilter("xPrivacyGuard DHCPv4 Permit", WfpNative.FwpmLayerAleAuthConnectV4, localPort: 68, remotePort: 67, WfpNative.FwpActionPermit, weight: 14);
                AddUdpPortPairFilter("xPrivacyGuard DHCPv6 Permit", WfpNative.FwpmLayerAleAuthConnectV6, localPort: 546, remotePort: 547, WfpNative.FwpActionPermit, weight: 14);

                // 2c. During the brief pre-connect bootstrap phase (tunnelLuid == 0), permit UDP/53 so
                //     Windows DNS Client (Dnscache) can resolve Cloudflare enrollment/auth endpoints
                //     immediately instead of timing out for 15-24s on public primary DNS servers like 1.1.1.1.
                //     Removed automatically the moment ApplyPolicy is called with the active tunnelLuid.
                if (tunnelLuid == 0 && killSwitchEnabled)
                {
                    AddUdpRemotePortFilter("xPrivacyGuard Bootstrap DNS V4", WfpNative.FwpmLayerAleAuthConnectV4, remotePort: 53, WfpNative.FwpActionPermit, weight: 14);
                    AddUdpRemotePortFilter("xPrivacyGuard Bootstrap DNS V6", WfpNative.FwpmLayerAleAuthConnectV6, remotePort: 53, WfpNative.FwpActionPermit, weight: 14);
                }

                // 3. Permit LAN subnets, link-local (Bluetooth PAN / Wi-Fi Direct), multicast (mDNS/SSDP/CDP),
                //    and broadcast when LAN bypass is enabled so local devices & Windows Phone Link work directly.
                if (lanBypassEnabled)
                {
                    AddSubnetV4Filter("xPrivacyGuard LAN 192.168/16", 0xC0A80000u, 0xFFFF0000u, WfpNative.FwpActionPermit, weight: 13);
                    AddSubnetV4Filter("xPrivacyGuard LAN 10/8", 0x0A000000u, 0xFF000000u, WfpNative.FwpActionPermit, weight: 13);
                    AddSubnetV4Filter("xPrivacyGuard LAN 172.16/12", 0xAC100000u, 0xFFF00000u, WfpNative.FwpActionPermit, weight: 13);
                    AddSubnetV4Filter("xPrivacyGuard LinkLocal 169.254/16", 0xA9FE0000u, 0xFFFF0000u, WfpNative.FwpActionPermit, weight: 13);
                    AddSubnetV4Filter("xPrivacyGuard Multicast 224/4", 0xE0000000u, 0xF0000000u, WfpNative.FwpActionPermit, weight: 13);
                    AddSubnetV4Filter("xPrivacyGuard Broadcast 255.255.255.255/32", 0xFFFFFFFFu, 0xFFFFFFFFu, WfpNative.FwpActionPermit, weight: 13);
                    AddSubnetV6Filter("xPrivacyGuard LAN fe80::/10", IPAddress.Parse("fe80::"), 10, WfpNative.FwpActionPermit, weight: 13);
                    AddSubnetV6Filter("xPrivacyGuard LAN fc00::/7", IPAddress.Parse("fc00::"), 7, WfpNative.FwpActionPermit, weight: 13);
                    AddSubnetV6Filter("xPrivacyGuard Multicast ff00::/8", IPAddress.Parse("ff00::"), 8, WfpNative.FwpActionPermit, weight: 13);
                }

                if (!lanBypassEnabled && !string.IsNullOrWhiteSpace(privateDnsServer) && IPAddress.TryParse(privateDnsServer.Trim(), out var pDnsIp))
                {
                    if (pDnsIp.AddressFamily == AddressFamily.InterNetwork)
                    {
                        var b = pDnsIp.GetAddressBytes();
                        uint hostOrder = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
                        AddSubnetV4Filter("xPrivacyGuard PrivateDNS V4", hostOrder, 0xFFFFFFFFu, WfpNative.FwpActionPermit, weight: 13);
                    }
                    else if (pDnsIp.AddressFamily == AddressFamily.InterNetworkV6)
                    {
                        AddSubnetV6Filter("xPrivacyGuard PrivateDNS V6", pDnsIp, 128, WfpNative.FwpActionPermit, weight: 13);
                    }
                }

                // 4. Split-tunnel exclusions for user-excluded games, gaming clients, cloud sync, VPNs, and streaming apps
                foreach (var exePath in excludedExecutables)
                {
                    if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) continue;
                    var label = Path.GetFileName(exePath);
                    var v4Id = AddAppFilterReturningId($"xPrivacyGuard Bypass {label} V4", WfpNative.FwpmLayerAleAuthConnectV4, exePath, WfpNative.FwpActionPermit, weight: 12);
                    var v6Id = AddAppFilterReturningId($"xPrivacyGuard Bypass {label} V6", WfpNative.FwpmLayerAleAuthConnectV6, exePath, WfpNative.FwpActionPermit, weight: 12);
                    _excludedExeFilterIds[exePath] = (v4Id, v6Id);
                }

                // 4b. Custom IP / CIDR exclusions (e.g. external proxies, custom VPN servers)
                if (customBypassCidrs is not null)
                {
                    foreach (var rawCidr in customBypassCidrs)
                    {
                        if (!NetworkAddressHelper.TryParseIpOrCidr(rawCidr, out var net, out var prefix, out var norm)) continue;
                        if (_customCidrFilterIds.ContainsKey(norm)) continue;
                        var fid = AddCidrPermitReturningId($"xPrivacyGuard CIDR {norm}", net, prefix, weight: 12);
                        if (fid != 0) _customCidrFilterIds[norm] = fid;
                    }
                }

                // 5. Permit traffic going out of Wintun interface
                if (tunnelLuid != 0)
                {
                    AddInterfaceFilter("xPrivacyGuard Tunnel Permit V4", WfpNative.FwpmLayerAleAuthConnectV4, tunnelLuid, WfpNative.FwpActionPermit, weight: 10);
                    AddInterfaceFilter("xPrivacyGuard Tunnel Permit V6", WfpNative.FwpmLayerAleAuthConnectV6, tunnelLuid, WfpNative.FwpActionPermit, weight: 10);
                }

                // 6. Always-on fail-closed kill switch blocks non-tunnel outbound traffic (unless explicitly excluded above)
                if (killSwitchEnabled)
                {
                    AddCatchAllFilter("xPrivacyGuard KillSwitch Block V4", WfpNative.FwpmLayerAleAuthConnectV4, WfpNative.FwpActionBlock, weight: 1);
                    AddCatchAllFilter("xPrivacyGuard KillSwitch Block V6", WfpNative.FwpmLayerAleAuthConnectV6, WfpNative.FwpActionBlock, weight: 1);
                }

                rc = WfpNative.FwpmTransactionCommit0(_engine);
                if (rc != 0) throw new InvalidOperationException($"FwpmTransactionCommit0 failed (0x{rc:X8}).");
            }
            catch
            {
                WfpNative.FwpmTransactionAbort0(_engine);
                ClearPolicyInternal();
                throw;
            }
        }
    }

    /// <summary>
    /// Synchronizes permitted third-party adapters (by LUID) live so user-selected or auto-detected
    /// VPN adapters can connect alongside xPrivacyGuard and removed adapters are immediately un-permitted.
    /// </summary>
    public void SyncAllowedAdapters(IReadOnlyCollection<ulong> desiredLuids)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_engineLock)
        {
            if (_engine == 0) return;
            var desiredSet = desiredLuids.Where(l => l != 0).ToHashSet();

            var toRemove = _allowedAdapterFilterIds.Keys.Where(l => !desiredSet.Contains(l)).ToList();
            foreach (var luid in toRemove)
            {
                var (v4Id, v6Id) = _allowedAdapterFilterIds[luid];
                DeleteFilterQuietly(v4Id);
                DeleteFilterQuietly(v6Id);
                _allowedAdapterFilterIds.Remove(luid);
            }

            foreach (var luid in desiredSet)
            {
                if (_allowedAdapterFilterIds.ContainsKey(luid)) continue;
                try
                {
                    var v4Id = AddInterfaceFilterReturningId($"xPrivacyGuard Allowed Adapter 0x{luid:X} V4", WfpNative.FwpmLayerAleAuthConnectV4, luid, WfpNative.FwpActionPermit, weight: 12);
                    var v6Id = AddInterfaceFilterReturningId($"xPrivacyGuard Allowed Adapter 0x{luid:X} V6", WfpNative.FwpmLayerAleAuthConnectV6, luid, WfpNative.FwpActionPermit, weight: 12);
                    _allowedAdapterFilterIds[luid] = (v4Id, v6Id);
                }
                catch { /* Best-effort dynamic adapter permit. */ }
            }
        }
    }

    public void SyncExcludedExecutables(IReadOnlyCollection<string> desiredExes)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_engineLock)
        {
            if (_engine == 0) return;
            var desiredSet = new HashSet<string>(
                desiredExes.Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p)),
                StringComparer.OrdinalIgnoreCase);

            var toRemove = _excludedExeFilterIds.Keys.Where(p => !desiredSet.Contains(p)).ToList();
            foreach (var exePath in toRemove)
            {
                var (v4Id, v6Id) = _excludedExeFilterIds[exePath];
                DeleteFilterQuietly(v4Id);
                DeleteFilterQuietly(v6Id);
                _excludedExeFilterIds.Remove(exePath);
            }

            foreach (var exePath in desiredSet)
            {
                if (_excludedExeFilterIds.ContainsKey(exePath)) continue;
                try
                {
                    var label = Path.GetFileName(exePath);
                    var v4Id = AddAppFilterReturningId($"xPrivacyGuard Bypass {label} V4", WfpNative.FwpmLayerAleAuthConnectV4, exePath, WfpNative.FwpActionPermit, weight: 12);
                    var v6Id = AddAppFilterReturningId($"xPrivacyGuard Bypass {label} V6", WfpNative.FwpmLayerAleAuthConnectV6, exePath, WfpNative.FwpActionPermit, weight: 12);
                    _excludedExeFilterIds[exePath] = (v4Id, v6Id);
                }
                catch { /* Best-effort dynamic app permit. */ }
            }
        }
    }

    public void SyncCustomBypassCidrs(IReadOnlyCollection<string> desiredCidrs)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_engineLock)
        {
            if (_engine == 0) return;
            var desiredMap = new Dictionary<string, (IPAddress Net, int Prefix)>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in desiredCidrs)
            {
                if (NetworkAddressHelper.TryParseIpOrCidr(raw, out var net, out var prefix, out var norm))
                    desiredMap[norm] = (net, prefix);
            }

            var toRemove = _customCidrFilterIds.Keys.Where(k => !desiredMap.ContainsKey(k)).ToList();
            foreach (var norm in toRemove)
            {
                DeleteFilterQuietly(_customCidrFilterIds[norm]);
                _customCidrFilterIds.Remove(norm);
            }

            foreach (var (norm, target) in desiredMap)
            {
                if (_customCidrFilterIds.ContainsKey(norm)) continue;
                try
                {
                    var fid = AddCidrPermitReturningId($"xPrivacyGuard CIDR {norm}", target.Net, target.Prefix, weight: 12);
                    if (fid != 0) _customCidrFilterIds[norm] = fid;
                }
                catch { /* Best-effort dynamic CIDR permit. */ }
            }
        }
    }

    public void SyncSystemProxyBypassIps(IReadOnlyCollection<string> desiredIpv4s)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_engineLock)
        {
            if (_engine == 0) return;
            var desiredMap = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in desiredIpv4s)
            {
                if (IPAddress.TryParse(raw?.Trim(), out var ip) && NetworkAddressHelper.IsPublicRoutableIpv4(ip))
                {
                    var b = ip.GetAddressBytes();
                    uint hostOrder = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
                    desiredMap[ip.ToString()] = hostOrder;
                }
            }

            var toRemove = _systemProxyFilterIds.Keys.Where(k => !desiredMap.ContainsKey(k)).ToList();
            foreach (var ip in toRemove)
            {
                DeleteFilterQuietly(_systemProxyFilterIds[ip]);
                _systemProxyFilterIds.Remove(ip);
            }

            foreach (var (ip, hostOrder) in desiredMap)
            {
                if (_systemProxyFilterIds.ContainsKey(ip)) continue;
                try
                {
                    var fid = AddSubnetV4FilterReturningId($"xPrivacyGuard SysProxy {ip}", hostOrder, 0xFFFFFFFFu, WfpNative.FwpActionPermit, weight: 12);
                    if (fid != 0) _systemProxyFilterIds[ip] = fid;
                }
                catch { /* Best-effort dynamic system proxy permit. */ }
            }
        }
    }

    private void DeleteFilterQuietly(ulong filterId)
    {
        if (_engine == 0 || filterId == 0) return;
        try { WfpNative.FwpmFilterDeleteById0(_engine, filterId); } catch { }
    }

    public void PermitDynamicBypassIpv4(string ipv4)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (!IPAddress.TryParse(ipv4, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return;
        if (!_permittedRemoteIps.TryAdd(ipv4, 0)) return;

        var bytes = ip.GetAddressBytes();
        uint hostOrder = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];

        lock (_engineLock)
        {
            if (_engine == 0) return;
            try
            {
                AddSubnetV4Filter($"xPrivacyGuard SplitIP {ipv4}", hostOrder, 0xFFFFFFFFu, WfpNative.FwpActionPermit, weight: 11);
            }
            catch { /* Best-effort dynamic permit. */ }
        }
    }

    public void SetManagedSiteTunnelBypassIpv4(string? ipv4)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        string? cleanIp = null;
        uint hostOrder = 0;
        if (!string.IsNullOrWhiteSpace(ipv4) &&
            IPAddress.TryParse(ipv4.Trim(), out var ip) &&
            ip.AddressFamily == AddressFamily.InterNetwork)
        {
            cleanIp = ip.ToString();
            var bytes = ip.GetAddressBytes();
            hostOrder = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        }

        lock (_engineLock)
        {
            if (string.Equals(_siteTunnelBypassIp, cleanIp, StringComparison.Ordinal))
            {
                if (cleanIp is null || _siteTunnelFilterId != 0) return;
            }

            if (_engine != 0 && _siteTunnelFilterId != 0)
            {
                try { WfpNative.FwpmFilterDeleteById0(_engine, _siteTunnelFilterId); } catch { }
                _siteTunnelFilterId = 0;
            }

            _siteTunnelBypassIp = cleanIp;

            if (_engine != 0 && cleanIp is not null)
            {
                try
                {
                    _siteTunnelFilterId = AddSubnetV4FilterReturningId(
                        $"xPrivacyGuard SiteTunnel {cleanIp}",
                        hostOrder,
                        0xFFFFFFFFu,
                        WfpNative.FwpActionPermit,
                        weight: 12);
                }
                catch { /* Best-effort managed bypass permit. */ }
            }
        }
    }

    public void ClearPolicy()
    {
        lock (_engineLock)
        {
            ClearPolicyInternal();
            _permittedRemoteIps.Clear();
        }
    }

    private void ClearPolicyInternal()
    {
        var handle = Interlocked.Exchange(ref _engine, 0);
        _siteTunnelFilterId = 0;
        _allowedAdapterFilterIds.Clear();
        _excludedExeFilterIds.Clear();
        _customCidrFilterIds.Clear();
        _systemProxyFilterIds.Clear();
        if (handle != 0)
        {
            try { WfpNative.FwpmEngineClose0(handle); } catch { }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            ClearPolicy();
    }

    private void AddAppFilter(string name, Guid layer, string exePath, uint action, byte weight)
        => _ = AddAppFilterReturningId(name, layer, exePath, action, weight);

    private ulong AddAppFilterReturningId(string name, Guid layer, string exePath, uint action, byte weight)
    {
        var rc = WfpNative.FwpmGetAppIdFromFileName0(exePath, out var appIdPtr);
        if (rc != 0 || appIdPtr == 0) return 0;
        try
        {
            var cond = new WfpNative.FwpmFilterCondition0
            {
                FieldKey = WfpNative.FwpmConditionAleAppId,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0
                {
                    Type = WfpNative.FwpByteBlobType,
                    ByteBlobPtr = appIdPtr
                }
            };
            return AddFilterWithConditionsReturningId(name, layer, action, weight, [cond]);
        }
        finally
        {
            WfpNative.FwpmFreeMemory0(ref appIdPtr);
        }
    }

    private void AddInterfaceFilter(string name, Guid layer, ulong luid, uint action, byte weight)
        => _ = AddInterfaceFilterReturningId(name, layer, luid, action, weight);

    private ulong AddInterfaceFilterReturningId(string name, Guid layer, ulong luid, uint action, byte weight)
    {
        var luidPtr = Marshal.AllocHGlobal(sizeof(ulong));
        try
        {
            Marshal.WriteInt64(luidPtr, unchecked((long)luid));
            var cond = new WfpNative.FwpmFilterCondition0
            {
                FieldKey = WfpNative.FwpmConditionIpLocalInterface,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0
                {
                    Type = WfpNative.FwpUint64,
                    Uint64Ptr = luidPtr
                }
            };
            return AddFilterWithConditionsReturningId(name, layer, action, weight, [cond]);
        }
        finally
        {
            Marshal.FreeHGlobal(luidPtr);
        }
    }

    private ulong AddCidrPermitReturningId(string name, IPAddress networkAddress, int prefixLength, byte weight)
    {
        if (networkAddress.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = networkAddress.GetAddressBytes();
            uint addr = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
            uint mask = prefixLength == 0 ? 0u : 0xFFFFFFFFu << (32 - Math.Clamp(prefixLength, 0, 32));
            return AddSubnetV4FilterReturningId(name, addr, mask, WfpNative.FwpActionPermit, weight);
        }
        if (networkAddress.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return AddSubnetV6FilterReturningId(name, networkAddress, (byte)Math.Clamp(prefixLength, 0, 128), WfpNative.FwpActionPermit, weight);
        }
        return 0;
    }

    private void AddSubnetV4Filter(string name, uint addr, uint mask, uint action, byte weight)
    {
        _ = AddSubnetV4FilterReturningId(name, addr, mask, action, weight);
    }

    private ulong AddSubnetV4FilterReturningId(string name, uint addr, uint mask, uint action, byte weight)
    {
        var addrMaskPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WfpNative.FwpV4AddrAndMask>());
        try
        {
            Marshal.StructureToPtr(new WfpNative.FwpV4AddrAndMask { Addr = addr, Mask = mask }, addrMaskPtr, false);
            var cond = new WfpNative.FwpmFilterCondition0
            {
                FieldKey = WfpNative.FwpmConditionIpRemoteAddress,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0
                {
                    Type = WfpNative.FwpV4AddrMask,
                    V4AddrMaskPtr = addrMaskPtr
                }
            };
            return AddFilterWithConditionsReturningId(name, WfpNative.FwpmLayerAleAuthConnectV4, action, weight, [cond]);
        }
        finally
        {
            Marshal.FreeHGlobal(addrMaskPtr);
        }
    }

    private void AddSubnetV6Filter(string name, IPAddress address, byte prefixLength, uint action, byte weight)
        => _ = AddSubnetV6FilterReturningId(name, address, prefixLength, action, weight);

    private unsafe ulong AddSubnetV6FilterReturningId(string name, IPAddress address, byte prefixLength, uint action, byte weight)
    {
        var addrMaskPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WfpNative.FwpV6AddrAndMask>());
        try
        {
            var v6 = new WfpNative.FwpV6AddrAndMask { PrefixLength = prefixLength };
            var bytes = address.GetAddressBytes();
            for (var i = 0; i < 16 && i < bytes.Length; i++)
                v6.Addr[i] = bytes[i];
            Marshal.StructureToPtr(v6, addrMaskPtr, false);

            var cond = new WfpNative.FwpmFilterCondition0
            {
                FieldKey = WfpNative.FwpmConditionIpRemoteAddress,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0
                {
                    Type = WfpNative.FwpV6AddrMask,
                    V6AddrMaskPtr = addrMaskPtr
                }
            };
            return AddFilterWithConditionsReturningId(name, WfpNative.FwpmLayerAleAuthConnectV6, action, weight, [cond]);
        }
        finally
        {
            Marshal.FreeHGlobal(addrMaskPtr);
        }
    }

    private void AddCatchAllFilter(string name, Guid layer, uint action, byte weight)
        => AddFilterWithConditions(name, layer, action, weight, []);

    private void AddUdpRemotePortFilter(string name, Guid layer, ushort remotePort, uint action, byte weight)
    {
        WfpNative.FwpmFilterCondition0[] conditions =
        [
            new()
            {
                FieldKey = WfpNative.FwpmConditionIpProtocol,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0 { Type = WfpNative.FwpUint8, Uint8 = WfpNative.IpProtoUdp }
            },
            new()
            {
                FieldKey = WfpNative.FwpmConditionIpRemotePort,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0 { Type = WfpNative.FwpUint16, Uint16 = remotePort }
            }
        ];
        AddFilterWithConditions(name, layer, action, weight, conditions);
    }

    private void AddUdpPortPairFilter(string name, Guid layer, ushort localPort, ushort remotePort, uint action, byte weight)
    {
        WfpNative.FwpmFilterCondition0[] conditions =
        [
            new()
            {
                FieldKey = WfpNative.FwpmConditionIpProtocol,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0 { Type = WfpNative.FwpUint8, Uint8 = WfpNative.IpProtoUdp }
            },
            new()
            {
                FieldKey = WfpNative.FwpmConditionIpLocalPort,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0 { Type = WfpNative.FwpUint16, Uint16 = localPort }
            },
            new()
            {
                FieldKey = WfpNative.FwpmConditionIpRemotePort,
                MatchType = WfpNative.FwpMatchEqual,
                ConditionValue = new WfpNative.FwpValue0 { Type = WfpNative.FwpUint16, Uint16 = remotePort }
            }
        ];
        AddFilterWithConditions(name, layer, action, weight, conditions);
    }

    private void AddFilterWithConditions(string name, Guid layer, uint action, byte weight, WfpNative.FwpmFilterCondition0[] conditions)
    {
        _ = AddFilterWithConditionsReturningId(name, layer, action, weight, conditions);
    }

    private ulong AddFilterWithConditionsReturningId(string name, Guid layer, uint action, byte weight, WfpNative.FwpmFilterCondition0[] conditions)
    {
        var condPtr = nint.Zero;
        if (conditions.Length > 0)
        {
            var size = Marshal.SizeOf<WfpNative.FwpmFilterCondition0>();
            condPtr = Marshal.AllocHGlobal(size * conditions.Length);
            for (var i = 0; i < conditions.Length; i++)
                Marshal.StructureToPtr(conditions[i], condPtr + i * size, false);
        }

        try
        {
            var filter = new WfpNative.FwpmFilter0
            {
                FilterKey = Guid.NewGuid(),
                DisplayData = new WfpNative.FwpmDisplayData0 { Name = name },
                LayerKey = layer,
                SubLayerKey = SubLayerGuid,
                Weight = new WfpNative.FwpValue0 { Type = WfpNative.FwpUint8, Uint8 = weight },
                NumFilterConditions = (uint)conditions.Length,
                FilterCondition = condPtr,
                Action = new WfpNative.FwpmAction0 { Type = action }
            };
            var rc = WfpNative.FwpmFilterAdd0(_engine, ref filter, 0, out var filterId);
            if (rc != 0) throw new InvalidOperationException($"FwpmFilterAdd0('{name}') failed (0x{rc:X8}).");
            return filterId;
        }
        finally
        {
            if (condPtr != 0) Marshal.FreeHGlobal(condPtr);
        }
    }
}
