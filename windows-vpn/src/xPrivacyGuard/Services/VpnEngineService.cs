using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using xPrivacyGuard.Models;
using xPrivacyGuard.Native;

namespace xPrivacyGuard.Services;

public sealed record VpnRuntimeSnapshot(
    TunnelStatus Status,
    string StatusMessage,
    string? ActivePeer,
    string? AssignedIpv4,
    string? AssignedIpv6,
    string? Carrier,
    int Mtu,
    long BypassCount,
    long TxBytes,
    long RxBytes);

public sealed class VpnEngineService : IAsyncDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly ZeroTrustDnsResolver _dnsResolver = new();
    private readonly WfpFirewallService _wfp = new();
    private readonly SystemConnectivityMonitor _connectivityMonitor = new();
    private readonly SiteTunnelBypassServer _siteTunnelBypassServer;
    private string? _managedSiteTunnelBypassIp;
    private readonly object _siteTunnelLock = new();

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly SemaphoreSlim _privateDnsConcurrency = new(8, 8);
    private readonly SemaphoreSlim _reconnectWakeSignal = new(0, 1);

    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _reconnectCts;
    private AetherMasqueTransport? _transport;
    private WintunAdapter? _wintun;
    private Task? _pumpTask;
    private volatile AppSettings? _activeSettings;

    private const ushort HealthProbeIcmpId = 0x5047; // "PG"
    private int _reconnecting;
    private volatile bool _isSuspended;
    private volatile bool _recoveryRequested;
    private volatile string? _recoveryReason;
    private long _lastRxTickMs;
    private long _lastKeepaliveTickMs;
    private long _outboundSinceRxTickMs;
    private int _stallProbeSent;
    private int _healthProbeSeq;
    private int _migrationAttemptedForStall;

    private TunnelStatus _status = TunnelStatus.Disconnected;
    private string _statusMessage = "Disconnected";
    private string? _activePeer;
    private string? _assignedIpv4;
    private string? _assignedIpv6;
    private string? _carrier;
    private int _mtu = 1280;
    private long _bypassCount;
    private long _txBytes;
    private long _rxBytes;

    private readonly ConcurrentQueue<TrafficLogEntry> _recentLogs = new();
    private const int MaxLogEntries = 80;
    private long _lastLogTickMs;

    public event Action<VpnRuntimeSnapshot>? StateChanged;
    public event Action<TrafficLogEntry>? TrafficLogged;
    public event Action<AetherIdentitySummary>? IdentityEnrolled;
    public event Action<string?>? ProxyBypassIpChanged;

    public string? ActiveProxyBypassIp
    {
        get
        {
            lock (_siteTunnelLock) return _managedSiteTunnelBypassIp;
        }
    }

    private string[] _allowedAdapters = [];
    private readonly System.Threading.Timer _allowedAdapterTimer;

    /// <summary>Updates adapter names that bypass the kill switch (applied immediately and re-checked every 2s).</summary>
    public void SetAllowedAdapters(IEnumerable<string> names)
    {
        _allowedAdapters = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        SyncAllowedAdapters();
    }

    private void SyncAllowedAdapters()
    {
        try
        {
            var names = _allowedAdapters;
            if (names.Length == 0 || !_wfp.IsActive) return;
            var luids = new List<ulong>();
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!names.Contains(nic.Name, StringComparer.OrdinalIgnoreCase)) continue;
                if (!Guid.TryParse(nic.Id, out var guid)) continue;
                if (IpHelperNative.ConvertInterfaceGuidToLuid(ref guid, out var luid) == 0 && luid != 0)
                    luids.Add(luid);
            }
            if (luids.Count > 0) _wfp.SyncAllowedAdapters(luids);
        }
        catch { /* best effort; retried on next tick */ }
    }

    public VpnEngineService(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        _allowedAdapters = settingsStore.Load().AllowedAdapters.ToArray();
        _allowedAdapterTimer = new System.Threading.Timer(_ => SyncAllowedAdapters(), null, 2000, 2000);
        _connectivityMonitor.SystemSuspending += OnSystemSuspending;
        _connectivityMonitor.SystemResumed += OnSystemResumed;
        _connectivityMonitor.NetworkChanged += OnNetworkChanged;
        _siteTunnelBypassServer = new SiteTunnelBypassServer(
            SetManagedSiteTunnelBypassIp,
            () => (_status == TunnelStatus.Connected, _managedSiteTunnelBypassIp));
        if (_settingsStore.Load().SplitTunnel.BypassProxyTraffic)
        {
            _siteTunnelBypassServer.Start();
        }
    }

    public void SetProxyBypassEnabled(bool enabled)
    {
        if (enabled)
        {
            _siteTunnelBypassServer.Start();
        }
        else
        {
            _siteTunnelBypassServer.Stop();
            SetManagedSiteTunnelBypassIp(null);
        }
    }

    public string? SetManagedSiteTunnelBypassIp(string? ipv4)
    {
        string? cleanIp = null;
        if (!string.IsNullOrWhiteSpace(ipv4) &&
            IPAddress.TryParse(ipv4.Trim(), out var ip) &&
            ip.AddressFamily == AddressFamily.InterNetwork)
        {
            cleanIp = ip.ToString();
        }

        bool changed;
        lock (_siteTunnelLock)
        {
            var prev = _managedSiteTunnelBypassIp;
            _managedSiteTunnelBypassIp = cleanIp;
            _wintun?.SetManagedSiteTunnelBypassIp(cleanIp);
            _wfp.SetManagedSiteTunnelBypassIpv4(cleanIp);

            changed = !string.Equals(prev, cleanIp, StringComparison.Ordinal);
            if (changed)
            {
                VpnLogger.Info("SITETUNNEL", cleanIp is not null
                    ? $"Active proxy bypass updated: {prev ?? "none"} -> {cleanIp}/32"
                    : $"Active proxy bypass cleared (was {prev ?? "none"})");
            }
        }

        if (changed)
        {
            ProxyBypassIpChanged?.Invoke(cleanIp);
        }
        return cleanIp;
    }

    public VpnRuntimeSnapshot Snapshot => new(
        _status,
        _statusMessage,
        _activePeer,
        _assignedIpv4,
        _assignedIpv6,
        _carrier,
        _mtu,
        Interlocked.Read(ref _bypassCount),
        Interlocked.Read(ref _txBytes),
        Interlocked.Read(ref _rxBytes));

    public IReadOnlyList<TrafficLogEntry> RecentLogs => _recentLogs.ToArray();

    public async Task ConnectAsync(AppSettings settings)
    {
        // Abort any in-flight reconnect or stalled connect attempt before acquiring the lifecycle lock.
        CancelReconnectLoop();
        CancelCurrentRun();

        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopInternalAsync(clearWfp: true).ConfigureAwait(false);
            _activeSettings = settings;
            _recoveryRequested = false;
            _recoveryReason = null;
            await ConnectCoreAsync(settings, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            VpnLogger.Error("CONNECT", "ConnectAsync failed", ex);
            _activeSettings = null;
            await StopInternalAsync(clearWfp: true).ConfigureAwait(false);
            UpdateState(TunnelStatus.Error, ex.Message);
            throw;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task ConnectCoreAsync(AppSettings settings, CancellationToken externalCt, bool reuseTransport = false)
    {
        if (!WindowsSecurityChecker.IsAdministrator())
            throw new InvalidOperationException("Administrator privileges are required to create the Wintun adapter and install WFP routing rules.");

        if (!AetherRawTunnel.IsNativeLibraryAvailable(out var errOrVer))
            throw new InvalidOperationException($"Native aether.dll is not available: {errOrVer}");

        if (!WintunAdapter.HasActivePhysicalNetwork())
            throw new InvalidOperationException("No active physical network interface with an IPv4 gateway is available.");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        VpnLogger.Info("CONNECT", $"Starting connection (alwaysOn={settings.AlwaysOnVpn}, killSwitch={settings.KillSwitchEnabled}, lanBypass={settings.LanBypassEnabled}, reuseIdentity={reuseTransport})");

        UpdateState(TunnelStatus.Connecting, "Initializing Cloudflare One MASQUE...");
        _runCts = externalCt.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(externalCt)
            : new CancellationTokenSource();
        var ct = _runCts.Token;

        var excludedExes = settings.SplitTunnel.GetEffectiveExcludedExecutables();

        if (settings.KillSwitchEnabled)
        {
            VpnLogger.Info("WFP", $"Applying pre-connect fail-closed policy (lanBypass={settings.LanBypassEnabled}, excludedExes={excludedExes.Count})");
            _wfp.ApplyPolicy(0, true, settings.LanBypassEnabled, excludedExes);
            SyncAllowedAdapters();
        }

        var canReuse = reuseTransport && _transport is { HasReusableIdentity: true };
        if (!canReuse)
        {
            if (_transport is not null)
            {
                try { await _transport.DisconnectAsync().ConfigureAwait(false); } catch { }
            }
            _transport = new AetherMasqueTransport(
                _settingsStore.IdentityDirectory,
                settings.CloudflareOne,
                msg => UpdateState(TunnelStatus.Connecting, msg),
                summary => IdentityEnrolled?.Invoke(summary));
        }

        var session = await _transport!.ConnectAsync(ct, reuseIdentity: canReuse).ConfigureAwait(false);

        UpdateState(TunnelStatus.Connecting, "Configuring Wintun adapter and routes...");
        var dnsServers = settings.ZeroTrustDns.ConfiguredIpv4List();
        var dnsServersV6 = settings.ZeroTrustDns.ConfiguredIpv6List();
        _wintun = new WintunAdapter();
        _wintun.Open(
            ipv4Cidr: session.Ipv4,
            ipv6Cidr: session.Ipv6,
            mtu: session.Mtu,
            peerEndpoint: session.Peer,
            lanBypass: settings.LanBypassEnabled,
            dnsServers: dnsServers,
            dnsSearchDomain: settings.ZeroTrustDns.PrivateDomain,
            dnsServersV6: dnsServersV6);
        VpnLogger.Info("WINTUN", $"Adapter ready: luid=0x{_wintun.InterfaceLuid:X}, ifIndex={_wintun.InterfaceIndex}, physGw={_wintun.PhysicalGateway}, physIfIndex={_wintun.PhysicalInterfaceIndex}");

        _wfp.ApplyPolicy(
            _wintun.InterfaceLuid,
            settings.KillSwitchEnabled,
            settings.LanBypassEnabled,
            excludedExes);
        SyncAllowedAdapters();
        VpnLogger.Info("WFP", $"Applied active tunnel policy (luid=0x{_wintun.InterfaceLuid:X}, killSwitch={settings.KillSwitchEnabled})");

        // Re-apply any active SiteTunnel managed bypass IP after tunnel & WFP come up
        lock (_siteTunnelLock)
        {
            if (!string.IsNullOrEmpty(_managedSiteTunnelBypassIp))
            {
                _wintun.SetManagedSiteTunnelBypassIp(_managedSiteTunnelBypassIp);
                _wfp.SetManagedSiteTunnelBypassIpv4(_managedSiteTunnelBypassIp);
                VpnLogger.Info("SITETUNNEL", $"Re-applied active proxy bypass {_managedSiteTunnelBypassIp}/32");
            }
        }

        _activePeer = session.Peer;
        _assignedIpv4 = session.Ipv4;
        _assignedIpv6 = session.Ipv6;
        _carrier = session.Carrier.ToUpperInvariant();
        _mtu = session.Mtu;

        VpnLogger.Info("CONNECT", $"Connected via {_carrier} ({_activePeer}) in {sw.ElapsedMilliseconds}ms");
        UpdateState(TunnelStatus.Connected, $"Connected via {_carrier} ({_activePeer})");

        _pumpTask = Task.Run(() => RunPacketLoopsAsync(settings, ct), ct);
    }

    public async Task DisconnectAsync()
    {
        // Clear desired state and cancel active/reconnecting operations immediately so Disconnect never hangs.
        _activeSettings = null;
        _recoveryRequested = false;
        _recoveryReason = null;
        CancelReconnectLoop();
        CancelCurrentRun();
        SignalReconnectWake();

        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            _activeSettings = null;
            await StopInternalAsync(clearWfp: true).ConfigureAwait(false);
            UpdateState(TunnelStatus.Disconnected, "Disconnected");
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private void OnSystemSuspending()
    {
        _isSuspended = true;
        VpnLogger.Info("POWER", "System suspending (sleep/hibernation)");
    }

    private void OnSystemResumed()
    {
        _isSuspended = false;
        VpnLogger.Info("POWER", $"System resumed from sleep (vpnActive={_activeSettings is not null}, status={_status})");
        var settings = _activeSettings;
        if (settings is null) return;

        TriggerRecovery(settings, "System resumed from sleep");
    }

    private void OnNetworkChanged()
    {
        SignalReconnectWake();
        if (_isSuspended) return;

        var settings = _activeSettings;
        if (settings is null) return;

        if (_status == TunnelStatus.Connected && _wintun is { } activeWintun)
        {
            if (WintunAdapter.TryGetActivePhysicalNetwork(out var gw, out var ifIndex)
                && (!string.Equals(gw, activeWintun.PhysicalGateway, StringComparison.OrdinalIgnoreCase)
                    || ifIndex != activeWintun.PhysicalInterfaceIndex))
            {
                VpnLogger.Info("NET", $"Physical gateway changed: {activeWintun.PhysicalGateway} (if={activeWintun.PhysicalInterfaceIndex}) -> {gw} (if={ifIndex})");
                TriggerRecovery(settings, "Physical network interface changed");
            }
        }
    }

    private void TriggerRecovery(AppSettings settings, string reason)
    {
        if (_activeSettings is null) return;

        VpnLogger.Warn("RECOVERY", $"Triggering recovery: {reason}");
        _recoveryReason = reason;
        _recoveryRequested = true;
        CancelCurrentRun();
        SignalReconnectWake();
        StartReconnectLoop(settings);
    }

    private void StartReconnectLoop(AppSettings settings)
    {
        if (Interlocked.CompareExchange(ref _reconnecting, 1, 0) != 0)
            return;

        _ = Task.Run(() => ReconnectLoopAsync(settings));
    }

    private void CancelCurrentRun()
    {
        var cts = _runCts;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }
    }

    private void CancelReconnectLoop()
    {
        var cts = Interlocked.Exchange(ref _reconnectCts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            try { cts.Dispose(); } catch { }
        }
    }

    private void SignalReconnectWake()
    {
        try
        {
            if (_reconnectWakeSignal.CurrentCount == 0)
                _reconnectWakeSignal.Release();
        }
        catch { }
    }

    private async Task StopInternalAsync(bool clearWfp, bool preserveIdentity = false)
    {
        if (_runCts is not null)
        {
            try { _runCts.Cancel(); } catch { }
        }

        if (_pumpTask is not null)
        {
            try { await Task.WhenAny(_pumpTask, Task.Delay(1500)).ConfigureAwait(false); } catch { }
            _pumpTask = null;
        }

        if (clearWfp)
            _wfp.ClearPolicy();

        if (_wintun is not null)
        {
            try { _wintun.Dispose(); } catch { }
            _wintun = null;
        }

        if (_transport is not null)
        {
            if (preserveIdentity && _transport.HasReusableIdentity)
            {
                try { await _transport.DisconnectTunnelOnlyAsync().ConfigureAwait(false); } catch { }
            }
            else
            {
                try { await _transport.DisconnectAsync().ConfigureAwait(false); } catch { }
                _transport = null;
            }
        }

        _runCts?.Dispose();
        _runCts = null;

        _activePeer = null;
        _assignedIpv4 = null;
        _assignedIpv6 = null;
        _carrier = null;
    }

    private async Task RunPacketLoopsAsync(AppSettings settings, CancellationToken ct)
    {
        var wintun = _wintun;
        var transport = _transport;
        if (wintun is null || transport is null) return;

        var nowTick = Environment.TickCount64;
        Interlocked.Exchange(ref _lastRxTickMs, nowTick);
        Interlocked.Exchange(ref _lastKeepaliveTickMs, nowTick);
        Interlocked.Exchange(ref _outboundSinceRxTickMs, 0);
        Interlocked.Exchange(ref _stallProbeSent, 0);
        Interlocked.Exchange(ref _migrationAttemptedForStall, 0);

        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pumpCt = pumpCts.Token;

        // Proactively resolve and install direct routes for core split-tunneled services (e.g. Spotify)
        // in parallel so apps work immediately even when Windows uses cached DNS or DoH.
        _ = Task.Run(() => PreResolveSplitTunnelHostsAsync(wintun, settings, pumpCt), pumpCt);

        var outboundTask = Task.Run(() => OutboundPump(wintun, transport, settings, pumpCt), pumpCt);
        var inboundTask = Task.Run(() => InboundPump(wintun, transport, settings, pumpCt), pumpCt);

        await Task.WhenAny(outboundTask, inboundTask).ConfigureAwait(false);
        try { pumpCts.Cancel(); } catch { }
        try { await Task.WhenAny(Task.WhenAll(outboundTask, inboundTask), Task.Delay(500)).ConfigureAwait(false); } catch { }

        if (_activeSettings is not null && (!ct.IsCancellationRequested || _recoveryRequested))
        {
            if (settings.AlwaysOnVpn || _recoveryRequested)
            {
                StartReconnectLoop(settings);
            }
            else
            {
                UpdateState(TunnelStatus.Error, "MASQUE tunnel connection closed unexpectedly.");
            }
        }
    }

    private async Task ReconnectLoopAsync(AppSettings settings)
    {
        var cts = new CancellationTokenSource();
        var prevCts = Interlocked.Exchange(ref _reconnectCts, cts);
        if (prevCts is not null)
        {
            try { prevCts.Cancel(); } catch { }
            try { prevCts.Dispose(); } catch { }
        }

        var reconnectCt = cts.Token;

        try
        {
            // Immediately tear down stale tunnel & Wintun routes (preserving WFP kill switch if active
            // and keeping the valid Cloudflare identity handle warm for fast reconnects).
            await _lifecycleLock.WaitAsync(reconnectCt).ConfigureAwait(false);
            try
            {
                if (_activeSettings is null) return;
                await StopInternalAsync(clearWfp: false, preserveIdentity: true).ConfigureAwait(false);
            }
            finally
            {
                _lifecycleLock.Release();
            }

            var delaySec = 1;
            while (_activeSettings is not null && !reconnectCt.IsCancellationRequested)
            {
                if (_isSuspended)
                {
                    await WaitForWakeOrTimeoutAsync(TimeSpan.FromSeconds(1), reconnectCt).ConfigureAwait(false);
                    continue;
                }

                var reason = _recoveryReason ?? "Tunnel dropped";
                if (!WintunAdapter.HasActivePhysicalNetwork())
                {
                    UpdateState(TunnelStatus.Reconnecting, $"{reason} — waiting for network interface...");
                    while (_activeSettings is not null && !reconnectCt.IsCancellationRequested && !WintunAdapter.HasActivePhysicalNetwork())
                    {
                        await WaitForWakeOrTimeoutAsync(TimeSpan.FromMilliseconds(250), reconnectCt).ConfigureAwait(false);
                    }

                    if (_activeSettings is null || reconnectCt.IsCancellationRequested) return;

                    // Brief settle after the NIC reports Up so DHCP/default routes finish installing.
                    await Task.Delay(400, reconnectCt).ConfigureAwait(false);
                    delaySec = 1;
                }

                UpdateState(TunnelStatus.Reconnecting, $"{reason} — reconnecting...");

                await _lifecycleLock.WaitAsync(reconnectCt).ConfigureAwait(false);
                try
                {
                    if (_activeSettings is null || reconnectCt.IsCancellationRequested) return;
                    await StopInternalAsync(clearWfp: false, preserveIdentity: true).ConfigureAwait(false);
                    await ConnectCoreAsync(settings, reconnectCt, reuseTransport: true).ConfigureAwait(false);
                    _recoveryRequested = false;
                    _recoveryReason = null;
                    return;
                }
                catch (OperationCanceledException) when (_activeSettings is null || reconnectCt.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    VpnLogger.Error("RECONNECT", $"Reconnect attempt failed (retrying in {delaySec}s)", ex);
                    UpdateState(TunnelStatus.Reconnecting, $"Reconnect failed ({ex.Message}) — retrying in {delaySec}s...");
                }
                finally
                {
                    _lifecycleLock.Release();
                }

                var wokenEarly = await WaitForWakeOrTimeoutAsync(TimeSpan.FromSeconds(delaySec), reconnectCt).ConfigureAwait(false);
                delaySec = wokenEarly ? 1 : Math.Min(delaySec * 2, 10);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            Interlocked.Exchange(ref _reconnecting, 0);
        }
    }

    private async Task<bool> WaitForWakeOrTimeoutAsync(TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            return await _reconnectWakeSignal.WaitAsync(timeout, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private void OutboundPump(WintunAdapter wintun, AetherMasqueTransport transport, AppSettings settings, CancellationToken ct)
    {
        var buf = new byte[65535];
        var localDnsServer = !string.IsNullOrWhiteSpace(settings.ZeroTrustDns.PrivateDnsServer)
                             && IsPrivateLanIp(settings.ZeroTrustDns.PrivateDnsServer)
            ? settings.ZeroTrustDns.PrivateDnsServer.Trim()
            : (settings.LanBypassEnabled
               && !string.IsNullOrWhiteSpace(wintun.PhysicalGateway)
               && IsPrivateLanIp(wintun.PhysicalGateway)
                ? wintun.PhysicalGateway
                : null);

        while (!ct.IsCancellationRequested)
        {
            var len = wintun.ReceivePacket(buf, 150);
            if (len < 0) break;
            if (len == 0)
            {
                if (!transport.IsAlive) break;
                continue;
            }

            // Local LAN & Private Split-DNS (never send local hostnames like xserver/router/*.lan out to Zero Trust)
            if (localDnsServer is not null)
            {
                var dnsQ = PacketInspector.ParseOutboundDnsQuery(buf, len);
                if (dnsQ is not null)
                {
                    var isLocalOnly = ZeroTrustDnsConfig.IsLocalLanHostname(dnsQ.Value.QName);
                    var isPrivateDomain = settings.ZeroTrustDns.IsPrivateDnsConfigured
                                          && settings.ZeroTrustDns.MatchesPrivateDomain(dnsQ.Value.QName);
                    if ((isLocalOnly || isPrivateDomain) && _privateDnsConcurrency.Wait(0))
                    {
                        var origCopy = new byte[len];
                        Buffer.BlockCopy(buf, 0, origCopy, 0, len);
                        var dnsPayload = dnsQ.Value.DnsQueryPayload;
                        var serverIp = localDnsServer;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var dnsResp = await _dnsResolver.ResolveLocalQueryAsync(
                                    dnsPayload, serverIp, ct).ConfigureAwait(false);
                                if (dnsResp is not null)
                                {
                                    var replyPkt = PacketInspector.BuildDnsReplyFromUpstream(origCopy, origCopy.Length, dnsResp);
                                    if (replyPkt is not null) wintun.SendPacket(replyPkt, replyPkt.Length);
                                    return;
                                }
                            }
                            catch { }
                            finally
                            {
                                _privateDnsConcurrency.Release();
                            }
                            if (!isLocalOnly)
                            {
                                transport.SendPacketFast(origCopy, origCopy.Length);
                            }
                        }, ct);
                        continue;
                    }
                }
            }

            var sendRc = transport.SendPacketFast(buf, len);
            if (sendRc == 0)
            {
                Interlocked.Add(ref _txBytes, len);
                Interlocked.CompareExchange(ref _outboundSinceRxTickMs, Environment.TickCount64, 0);
            }
            else if (sendRc == -1)
            {
                // Underlying MASQUE tunnel is closed/dead; break immediately so reconnect starts.
                VpnLogger.Warn("PUMP", "OutboundPump: SendPacketFast returned -1 (tunnel closed)");
                break;
            }
        }
    }

    private void InboundPump(
        WintunAdapter wintun,
        AetherMasqueTransport transport,
        AppSettings settings,
        CancellationToken ct)
    {
        var buf = new byte[65535];
        var lastWallUtc = DateTimeOffset.UtcNow;

        while (!ct.IsCancellationRequested)
        {
            var len = transport.ReceivePacketInto(buf, 200);
            if (len < 0)
            {
                VpnLogger.Warn("PUMP", $"InboundPump: ReceivePacketInto returned {len} (tunnel closed)");
                break;
            }

            var nowWallUtc = DateTimeOffset.UtcNow;
            if ((nowWallUtc - lastWallUtc).TotalSeconds > 15)
            {
                // Fallback sleep/resume detection if OS power notifications were missed (e.g. Modern Standby).
                VpnLogger.Warn("PUMP", $"InboundPump: wall-clock jump of {(nowWallUtc - lastWallUtc).TotalSeconds:F1}s detected");
                _recoveryReason = "System resume detected";
                _recoveryRequested = true;
                break;
            }
            lastWallUtc = nowWallUtc;

            if (len == 0)
            {
                var nowMs = Environment.TickCount64;
                var lastRxMs = Interlocked.Read(ref _lastRxTickMs);
                var outboundStart = Interlocked.Read(ref _outboundSinceRxTickMs);

                // Periodic idle keepalive (every 12s without inbound traffic) keeps MikroTik/router UDP NAT
                // mappings and Cloudflare edge H2/H3 streams warm so idle tunnels never silently expire.
                if (nowMs - lastRxMs >= 12_000 && nowMs - Interlocked.Read(ref _lastKeepaliveTickMs) >= 12_000)
                {
                    Interlocked.Exchange(ref _lastKeepaliveTickMs, nowMs);
                    if (SendHealthProbe(transport))
                    {
                        Interlocked.CompareExchange(ref _outboundSinceRxTickMs, nowMs, 0);
                        outboundStart = Interlocked.Read(ref _outboundSinceRxTickMs);
                    }
                }

                if (outboundStart != 0)
                {
                    var stalledMs = nowMs - outboundStart;
                    var isHttp2 = string.Equals(_carrier, "H2", StringComparison.OrdinalIgnoreCase);

                    // Stage 1 (8s): silently send an active ICMP Echo probe inside the tunnel.
                    // If the tunnel is healthy (just saw a one-way UDP/ICMPv6 packet), the reply arrives in ~25ms
                    // and resets the timer with zero disruption.
                    if (stalledMs >= 8_000 && Interlocked.CompareExchange(ref _stallProbeSent, 1, 0) == 0)
                    {
                        SendHealthProbe(transport);
                    }
                    // Stage 2 (13s): probe #1 received no reply for 5s — path is genuinely stalled.
                    // Request QUIC migration on H3 and send probe #2 to alternate target.
                    else if (stalledMs >= 13_000 && Interlocked.CompareExchange(ref _stallProbeSent, 2, 1) == 1)
                    {
                        if (!isHttp2 && Interlocked.Exchange(ref _migrationAttemptedForStall, 1) == 0)
                        {
                            VpnLogger.Warn("PUMP", $"No inbound traffic for {stalledMs}ms after health probe; requesting QUIC migration");
                            transport.RequestMigration();
                        }
                        SendHealthProbe(transport);
                    }
                    // Stage 3 (19s): both probes (and QUIC migration on H3) got zero response — force reconnect.
                    else if (stalledMs >= 19_000 && Volatile.Read(ref _stallProbeSent) >= 2)
                    {
                        VpnLogger.Warn("PUMP", $"No inbound traffic for {stalledMs}ms after health probes; forcing reconnect");
                        _recoveryReason = "Tunnel unresponsive";
                        _recoveryRequested = true;
                        break;
                    }
                }
                continue;
            }

            Interlocked.Exchange(ref _lastRxTickMs, Environment.TickCount64);
            Interlocked.Exchange(ref _outboundSinceRxTickMs, 0);
            Interlocked.Exchange(ref _stallProbeSent, 0);
            Interlocked.Exchange(ref _migrationAttemptedForStall, 0);

            // Swallow replies to our own synthetic in-tunnel health probes after marking the tunnel alive.
            if (PacketInspector.IsIcmpEchoReplyV4(buf, len, HealthProbeIcmpId))
                continue;

            // Inspect inbound DNS responses for split-tunneled streaming & gaming domains
            var dnsAns = PacketInspector.ParseInboundDnsResponse(buf, len);
            if (dnsAns is not null && settings.SplitTunnel.IsDomainExcluded(dnsAns.Value.QName))
            {
                if (dnsAns.Value.Ipv4Answers.Count > 0)
                {
                    Interlocked.Increment(ref _bypassCount);
                    RecordLog("SPLIT", dnsAns.Value.QName, false, "SPLIT_BYPASS", $"Direct route ({dnsAns.Value.Ipv4Answers.Count} IP)");
                    foreach (var ip in dnsAns.Value.Ipv4Answers)
                    {
                        // Install WFP permit + native /32 physical route SYNCHRONOUSLY BEFORE delivering the
                        // DNS reply to Wintun (~50µs via CreateIpForwardEntry2) so the app's very first TCP SYN
                        // routes cleanly over the physical NIC with zero mid-handshake asymmetric routing.
                        _wfp.PermitDynamicBypassIpv4(ip);
                        wintun.AddDynamicBypassIp(ip);
                    }
                }
                else if (dnsAns.Value.QType == 28 && !wintun.HasPhysicalIpv6Gateway)
                {
                    // On IPv4-only LANs, suppress AAAA for split-tunneled domains so apps use their direct IPv4 bypass cleanly.
                    var noData = PacketInspector.BuildNoDataFromInboundDnsResponse(buf, len);
                    if (noData is not null)
                    {
                        if (wintun.SendPacket(noData, noData.Length))
                            Interlocked.Add(ref _rxBytes, noData.Length);
                        continue;
                    }
                }
            }

            if (wintun.SendPacket(buf, len))
                Interlocked.Add(ref _rxBytes, len);
        }
    }

    private bool SendHealthProbe(AetherMasqueTransport transport)
    {
        var seq = (ushort)Interlocked.Increment(ref _healthProbeSeq);
        // Alternate between 1.1.1.1 and 1.0.0.1 so a single ICMP drop/rate-limit never false-triggers a stall.
        var target = (seq & 1) == 0 ? "1.0.0.1" : "1.1.1.1";
        var probe = PacketInspector.BuildIcmpEchoRequestV4(_assignedIpv4, target, HealthProbeIcmpId, seq);
        if (probe is null) return false;
        return transport.SendPacketFast(probe, probe.Length) == 0;
    }

    private async Task PreResolveSplitTunnelHostsAsync(
        WintunAdapter wintun,
        AppSettings settings,
        CancellationToken ct)
    {
        var hosts = settings.SplitTunnel.GetPreResolveSplitTunnelHosts();
        if (hosts.Count == 0) return;

        var added = 0;
        var failed = 0;
        var seen = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);

        await Parallel.ForEachAsync(
            hosts,
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct },
            async (host, token) =>
            {
                try
                {
                    using var perHostCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    perHostCts.CancelAfter(TimeSpan.FromSeconds(3));
                    var addrs = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, perHostCts.Token)
                        .ConfigureAwait(false);
                    foreach (var addr in addrs)
                    {
                        var ip = addr.ToString();
                        if (seen.TryAdd(ip, 0))
                        {
                            _wfp.PermitDynamicBypassIpv4(ip);
                            wintun.AddDynamicBypassIp(ip);
                            Interlocked.Increment(ref added);
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch
                {
                    Interlocked.Increment(ref failed);
                }
            }).ConfigureAwait(false);

        VpnLogger.Info("SPLIT", $"Pre-resolved {added} direct bypass IPv4 route(s) for {hosts.Count} split-tunnel host(s) (unresolved={failed})");
    }

    private static bool IsPrivateLanIp(string rawIp)
    {
        if (!IPAddress.TryParse(rawIp.Trim(), out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10
               || (b[0] == 192 && b[1] == 168)
               || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
    }

    private void RecordLog(string protocol, string targetHost, bool blocked, string? rule, string? source)
    {
        var nowMs = Environment.TickCount64;
        var prev = Interlocked.Read(ref _lastLogTickMs);
        if (nowMs - prev < 100) return;
        Interlocked.Exchange(ref _lastLogTickMs, nowMs);

        var entry = new TrafficLogEntry(DateTimeOffset.UtcNow, protocol, targetHost, blocked, rule, source);
        _recentLogs.Enqueue(entry);
        while (_recentLogs.Count > MaxLogEntries)
            _recentLogs.TryDequeue(out _);
        TrafficLogged?.Invoke(entry);
    }

    private void UpdateState(TunnelStatus status, string message)
    {
        _status = status;
        _statusMessage = message;
        VpnLogger.Info("STATE", $"{status}: {message}");
        StateChanged?.Invoke(Snapshot);
    }

    public async ValueTask DisposeAsync()
    {
        _allowedAdapterTimer.Dispose();
        _siteTunnelBypassServer.Dispose();
        _connectivityMonitor.Dispose();
        await DisconnectAsync().ConfigureAwait(false);
        _wfp.Dispose();
        _lifecycleLock.Dispose();
        _privateDnsConcurrency.Dispose();
        _reconnectWakeSignal.Dispose();
    }
}
