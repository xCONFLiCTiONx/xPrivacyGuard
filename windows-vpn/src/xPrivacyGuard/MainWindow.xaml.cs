using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using xPrivacyGuard.Models;
using xPrivacyGuard.Native;
using xPrivacyGuard.Services;
using Forms = System.Windows.Forms;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace xPrivacyGuard;

public partial class MainWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

    private readonly SettingsStore _settingsStore = new();
    private readonly WindowStateStore _windowStateStore = new();
    private readonly StartupManager _startupManager = new();
    private readonly VpnEngineService _vpnEngine;
    private readonly StatusIpcServer _statusIpcServer;

    private AppSettings _settings = new();
    private readonly ObservableCollection<TrafficLogEntry> _trafficLog = [];
    private readonly ConcurrentQueue<TrafficLogEntry> _pendingTrafficLogs = new();
    private AetherEmailSignIn? _activeOtpSession;
    private bool _isInitializing = true;
    private int _autoConnectStarted;
    private readonly DispatcherTimer _telemetryTimer;

    public event Action? RequestExit;
    public event Action<string, TunnelStatus>? TrayStatusChanged;
    public bool AllowClose { get; set; }

    private static readonly BitmapImage AppBrandConnectingPng =
        new(new Uri("pack://application:,,,/Assets/xprivacyguard.png"));
    private static readonly BitmapImage AppBrandConnectedPng =
        new(new Uri("pack://application:,,,/Assets/xprivacyguard-connected.png"));
    private static readonly BitmapImage AppBrandDisconnectedPng =
        new(new Uri("pack://application:,,,/Assets/xprivacyguard-disconnected.png"));

    public MainWindow()
    {
        InitializeComponent();
        Icon = AppBrandDisconnectedPng;
        BrandIconImage.Source = AppBrandDisconnectedPng;
        _vpnEngine = new VpnEngineService(_settingsStore);
        _vpnEngine.StateChanged += OnVpnStateChanged;
        _vpnEngine.ProxyBypassIpChanged += _ =>
            Dispatcher.BeginInvoke(() => UpdateSystemProxyStatusUi(_settings.SplitTunnel.BypassSystemProxy, _vpnEngine.ActiveSystemProxySummary, _vpnEngine.ActiveProxyBypassIp));
        _vpnEngine.SystemProxyBypassChanged += summary =>
            Dispatcher.BeginInvoke(() => UpdateSystemProxyStatusUi(_settings.SplitTunnel.BypassSystemProxy, summary, _vpnEngine.ActiveProxyBypassIp));
        _vpnEngine.TrafficLogged += OnTrafficLogged;
        _vpnEngine.IdentityEnrolled += OnIdentityEnrolled;

        _statusIpcServer = new StatusIpcServer(() => _vpnEngine.Snapshot, () => _settings);
        _statusIpcServer.Start();

        TrafficLogList.ItemsSource = _trafficLog;

        _windowStateStore.Restore(this);
        LoadAllState();

        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _telemetryTimer.Tick += (_, _) => RefreshTelemetryMetrics();
        _telemetryTimer.Start();

        _isInitializing = false;
        Loaded += MainWindow_Loaded;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyDarkWindowChrome(this);
    }

    private static void ApplyDarkWindowChrome(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == 0) return;

            var dark = 1;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

            var captionColor = 0x00181515; // #151518
            var borderColor = 0x00332C2C;  // #2C2C33
            var textColor = 0x00F5F4F4;    // #F4F4F5
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref textColor, sizeof(int));
        }
        catch { }
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        StartAutoConnectIfEnabled();
    }

    public async void StartAutoConnectIfEnabled()
    {
        if (Interlocked.Exchange(ref _autoConnectStarted, 1) != 0) return;
        if (_settings.AlwaysOnVpn && _settings.CloudflareOne.CanConnect)
        {
            try
            {
                await Task.Run(() => _vpnEngine.ConnectAsync(_settings));
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Auto-connect failed: {ex.Message}";
            }
        }
    }

    private void LoadAllState()
    {
        _settings = _settingsStore.Load();

        if (AetherRawTunnel.IsNativeLibraryAvailable(out var verOrErr))
            NativeEngineText.Text = $"Aether Core: v{verOrErr}";
        else
            NativeEngineText.Text = "Aether Core: DLL missing";

        AdminStatusText.Text = WindowsSecurityChecker.IsAdministrator() ? "Elevated (Administrator)" : "Standard User";

        // Dashboard toggles
        DashAlwaysOnCheck.IsChecked = _settings.AlwaysOnVpn;
        DashKillSwitchCheck.IsChecked = _settings.KillSwitchEnabled;

        // Cloudflare One fields
        var cf = _settings.CloudflareOne;
        CfTeamBox.Text = cf.TeamName;
        CfEmailBox.Text = cf.UserEmail;
        CfClientIdBox.Text = cf.ServiceClientId;
        CfClientSecretBox.Password = cf.ServiceClientSecret;
        CfCustomPeerBox.Text = cf.CustomPeerEndpoint;
        CfPreferHttp2Check.IsChecked = cf.PreferHttp2;
        CfEnableEchCheck.IsChecked = cf.EnableEch;
        UpdateEnrolledSummaryUi();

        // DNS fields
        var dns = _settings.ZeroTrustDns;
        DnsV4PrimaryBox.Text = dns.Ipv4Primary;
        DnsV4SecondaryBox.Text = dns.Ipv4Secondary;
        DnsDohBox.Text = dns.DohEndpoint;
        DnsDotBox.Text = dns.DotEndpoint;
        DnsPrivateDomainBox.Text = dns.PrivateDomain;
        DnsPrivateServerBox.Text = dns.PrivateDnsServer;

        // Split Tunnel Exclusions
        var split = _settings.SplitTunnel;
        SplitOneDriveChip.IsChecked = split.BypassOneDrive;
        SplitGoogleDriveChip.IsChecked = split.BypassGoogleDrive;
        SplitNetflixChip.IsChecked = split.BypassNetflix;
        SplitHuluChip.IsChecked = split.BypassHulu;
        SplitPrimeVideoChip.IsChecked = split.BypassPrimeVideo;
        SplitDisneyPlusChip.IsChecked = split.BypassDisneyPlus;
        SplitMaxChip.IsChecked = split.BypassMax;
        SplitAppleTvChip.IsChecked = split.BypassAppleTv;
        SplitAppleOneChip.IsChecked = split.BypassAppleOne;
        SplitPeacockChip.IsChecked = split.BypassPeacock;
        SplitYouTubeChip.IsChecked = split.BypassYouTube;
        SplitYouTubeTvChip.IsChecked = split.BypassYouTubeTv;
        SplitSlingTvChip.IsChecked = split.BypassSlingTv;
        SplitPlutoChip.IsChecked = split.BypassPlutoTv;
        SplitParamountPlusChip.IsChecked = split.BypassParamountPlus;
        SplitEspnPlusChip.IsChecked = split.BypassEspnPlus;
        SplitSpotifyChip.IsChecked = split.BypassSpotify;
        SplitTubiChip.IsChecked = split.BypassTubi;
        SplitPhoneLinkChip.IsChecked = split.BypassPhoneLink;
        SplitGamingChip.IsChecked = split.BypassGamingClients;
        SplitOtherVpnsToggle.IsChecked = split.BypassOtherVpns;
        SplitSystemProxyToggle.IsChecked = split.BypassSystemProxy;
        UpdateSystemProxyStatusUi(split.BypassSystemProxy, _vpnEngine.ActiveSystemProxySummary, _vpnEngine.ActiveProxyBypassIp);
        RefreshCustomCidrList();
        RefreshSplitDomainsList();
        RefreshSplitAppsList();

        // Security & Settings
        XSecDomainBox.Text = _settings.XSecurityDomain;
        XSecApiKeyBox.Password = _settings.XSecurityApiKey;
        StartWithWindowsCheck.IsChecked = _startupManager.IsEnabled();
        LanBypassCheck.IsChecked = _settings.LanBypassEnabled;
        PopulateAllowedAdapters();
        UpdateLanProtectionBanner();
        UpdateExclusionBadges();

        RefreshLocalPosture();
        ApplySnapshotToUi(_vpnEngine.Snapshot);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;

        _windowStateStore.Save(this);
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            return;
        }

        _telemetryTimer.Stop();
        try { _statusIpcServer.Dispose(); } catch { }
        try { Task.Run(async () => await _vpnEngine.DisposeAsync().ConfigureAwait(false)).Wait(2000); } catch { }
    }

    public void TriggerToggleConnectionFromTray()
        => Dispatcher.Invoke(() => ConnectToggleButton_Click(this, new RoutedEventArgs()));

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || sender is not System.Windows.Controls.RadioButton rb || rb.Tag is not string tag) return;

        DashboardView.Visibility = tag == "Dashboard" ? Visibility.Visible : Visibility.Collapsed;
        StatsView.Visibility = tag == "Stats" ? Visibility.Visible : Visibility.Collapsed;
        CloudflareView.Visibility = tag == "Cloudflare" ? Visibility.Visible : Visibility.Collapsed;
        DnsView.Visibility = tag == "Dns" ? Visibility.Visible : Visibility.Collapsed;
        ExclusionsView.Visibility = tag == "Exclusions" ? Visibility.Visible : Visibility.Collapsed;
        SecurityView.Visibility = tag == "Security" ? Visibility.Visible : Visibility.Collapsed;

        // Keep Home screen clean & uncluttered like Android HomeScreen
        TopHeaderArea.Visibility = tag == "Dashboard" ? Visibility.Collapsed : Visibility.Visible;

        (PageTitleText.Text, PageSubtitleText.Text) = tag switch
        {
            "Stats" => ("Stats & Activity", "Live MASQUE telemetry, tunnel address, and split-tunnel bypass log"),
            "Cloudflare" => ("Cloudflare One", "Zero Trust team sign-in, device enrollment, and MASQUE transport"),
            "Dns" => ("Zero Trust DNS", "Cloudflare Gateway DNS Location and Split/Private LAN DNS"),
            "Exclusions" => ("Exclusions", "Cloud sync, streaming, proxies, other VPNs, and local LAN isolation"),
            "Security" => ("Settings", "xSecurity posture sync, startup preferences, and configuration backup"),
            _ => ("Home", "Always-on Cloudflare One MASQUE tunnel")
        };
    }

    private void ProtocolPill_Click(object sender, RoutedEventArgs e)
    {
        NavCloudflare.IsChecked = true;
    }

    // --- Connection Lifecycle ---

    private async void ConnectToggleButton_Click(object sender, RoutedEventArgs e)
    {
        var current = _vpnEngine.Snapshot.Status;
        if (current is TunnelStatus.Connected or TunnelStatus.Connecting or TunnelStatus.Reconnecting)
        {
            ConnectToggleButton.IsEnabled = false;
            try
            {
                await Task.Run(() => _vpnEngine.DisconnectAsync());
                StatusText.Text = "Tunnel disconnected";
            }
            finally
            {
                ConnectToggleButton.IsEnabled = true;
            }
            return;
        }

        ConnectToggleButton.IsEnabled = false;
        try
        {
            SaveSettingsSilent();
            await Task.Run(() => _vpnEngine.ConnectAsync(_settings));
            StatusText.Text = "Always-on MASQUE tunnel active";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            DarkMessageBox.Show(this, ex.Message, "xPrivacyGuard — Connection Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            ConnectToggleButton.IsEnabled = true;
        }
    }

    private void OnVpnStateChanged(VpnRuntimeSnapshot snapshot)
        => Dispatcher.BeginInvoke(() => ApplySnapshotToUi(snapshot));

    private void ApplySnapshotToUi(VpnRuntimeSnapshot s)
    {
        var isConnected = s.Status == TunnelStatus.Connected;
        var isConnecting = s.Status is TunnelStatus.Connecting or TunnelStatus.Reconnecting;
        var isError = s.Status == TunnelStatus.Error;

        HeaderStatusText.Text = s.Status switch
        {
            TunnelStatus.Connected => "Connected",
            TunnelStatus.Connecting => "Connecting…",
            TunnelStatus.Reconnecting => "Reconnecting…",
            TunnelStatus.Error => "Attention Needed",
            _ => "Disconnected"
        };
        TrayStatusChanged?.Invoke(s.StatusMessage, s.Status);
        var stateIcon = s.Status switch
        {
            TunnelStatus.Connected => AppBrandConnectedPng,
            TunnelStatus.Connecting or TunnelStatus.Reconnecting => AppBrandConnectingPng,
            _ => AppBrandDisconnectedPng
        };
        Icon = stateIcon;
        BrandIconImage.Source = stateIcon;

        var accentColor = s.Status switch
        {
            TunnelStatus.Connected => System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E),
            TunnelStatus.Connecting or TunnelStatus.Reconnecting => System.Windows.Media.Color.FromRgb(0xFA, 0xAD, 0x3F),
            _ => System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44)
        };
        var statusBrush = new SolidColorBrush(accentColor);
        var cfOrangeBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF3, 0x80, 0x20));
        var textPrimaryBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF4, 0xF4, 0xF5));
        var textMutedBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA1, 0xA1, 0xAA));
        var subtleBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x71, 0x71, 0x7A));
        var borderColor = System.Windows.Media.Color.FromRgb(0x2C, 0x2C, 0x33);

        StatusDot.Fill = statusBrush;
        BrandIconBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x8C, accentColor.R, accentColor.G, accentColor.B));

        // Update Futuristic Centerpiece Power Orb (exact match to Android HomeScreen)
        OrbCoreBorder.Stroke = statusBrush;
        OrbPowerIcon.Fill = statusBrush;
        OrbGlowStop0.Color = System.Windows.Media.Color.FromArgb(isConnected || isConnecting ? (byte)0x5C : (byte)0x38, accentColor.R, accentColor.G, accentColor.B);
        OrbGlowStop1.Color = System.Windows.Media.Color.FromArgb(isConnected || isConnecting ? (byte)0x1F : (byte)0x0E, accentColor.R, accentColor.G, accentColor.B);
        OrbGlowEllipse.Opacity = isConnected || isConnecting ? 0.95 : 0.55;
        OrbOuterRing.Stroke = new SolidColorBrush(isConnected || isConnecting
            ? System.Windows.Media.Color.FromArgb(0x38, accentColor.R, accentColor.G, accentColor.B)
            : System.Windows.Media.Color.FromArgb(0xB3, borderColor.R, borderColor.G, borderColor.B));
        OrbMidRing.Stroke = new SolidColorBrush(isConnected || isConnecting
            ? System.Windows.Media.Color.FromArgb(0x73, accentColor.R, accentColor.G, accentColor.B)
            : borderColor);
        OrbCoreCenterStop.Color = isConnected
            ? System.Windows.Media.Color.FromRgb(0x14, 0x29, 0x1D)
            : (isConnecting
                ? System.Windows.Media.Color.FromRgb(0x28, 0x1B, 0x11)
                : System.Windows.Media.Color.FromRgb(0x22, 0x22, 0x27));

        DashStateHeadline.Text = s.Status switch
        {
            TunnelStatus.Connected => "C O N N E C T E D",
            TunnelStatus.Connecting => "C O N N E C T I N G",
            TunnelStatus.Reconnecting => "R E C O N N E C T I N G",
            _ => "D I S C O N N E C T E D"
        };
        DashStateHeadline.Foreground = isConnected ? statusBrush : (isConnecting ? statusBrush : textPrimaryBrush);

        var carrierText = s.Carrier is not null
            ? $"Cloudflare MASQUE ({s.Carrier})"
            : (_settings.CloudflareOne.PreferHttp2 ? "Cloudflare MASQUE (H2)" : "Cloudflare MASQUE (H3)");
        DashStateDetail.Text = s.Status switch
        {
            TunnelStatus.Connected => $"{carrierText} • Encrypted",
            TunnelStatus.Connecting => string.IsNullOrWhiteSpace(s.StatusMessage) ? "Establishing tunnel…" : s.StatusMessage,
            TunnelStatus.Reconnecting => string.IsNullOrWhiteSpace(s.StatusMessage) ? "Reconnecting (Fail-Closed)…" : s.StatusMessage,
            TunnelStatus.Error => string.IsNullOrWhiteSpace(s.StatusMessage) ? "Connection error" : s.StatusMessage,
            _ => "Click to secure your connection"
        };
        DashStateDetail.Foreground = isError ? statusBrush : textMutedBrush;

        ProtocolDot.Fill = isConnected ? cfOrangeBrush : subtleBrush;
        ProtocolLabelText.Text = carrierText;
        AlwaysOnBadgeText.Visibility = _settings.AlwaysOnVpn ? Visibility.Visible : Visibility.Collapsed;

        MetricPeerText.Text = s.ActivePeer ?? _settings.CloudflareOne.DisplayEndpoint;
        MetricCarrierText.Text = s.Carrier is not null ? $"MASQUE {s.Carrier}" : (_settings.CloudflareOne.PreferHttp2 ? "MASQUE H2" : "MASQUE H3");
        MetricIpText.Text = s.AssignedIpv4 ?? _settings.CloudflareOne.DisplayAddresses;
        MetricMtuText.Text = $"MTU {s.Mtu}";

        RefreshTelemetryMetrics();
    }

    private void RefreshTelemetryMetrics()
    {
        if (Visibility != Visibility.Visible || WindowState == WindowState.Minimized)
            return;

        var s = _vpnEngine.Snapshot;
        MetricBypassText.Text = $"{s.BypassCount:N0} bypassed";
        MetricBytesText.Text = $"↑ {FormatBytes(s.TxBytes)}  ↓ {FormatBytes(s.RxBytes)}";
        MetricWfpText.Text = _settings.KillSwitchEnabled ? "WFP Kill Switch ON" : "WFP Kill Switch OFF";

        var drained = 0;
        while (drained < 10 && _pendingTrafficLogs.TryDequeue(out var entry))
        {
            _trafficLog.Insert(0, entry);
            drained++;
        }
        while (_trafficLog.Count > 80)
            _trafficLog.RemoveAt(_trafficLog.Count - 1);
    }

    private void OnTrafficLogged(TrafficLogEntry entry)
    {
        if (_pendingTrafficLogs.Count >= 80) return;
        _pendingTrafficLogs.Enqueue(entry);
    }

    private void OnIdentityEnrolled(AetherIdentitySummary summary)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var cf = _settings.CloudflareOne;
            cf.DeviceId = summary.DeviceId;
            cf.Ipv4Address = summary.Ipv4;
            cf.Ipv6Address = summary.Ipv6;
            cf.Organization = summary.Organization;
            cf.AssignedEndpoint = summary.AssignedEndpoint;
            cf.CertIssuedAt = summary.CertIssuedAt;
            SaveSettingsSilent();
            UpdateEnrolledSummaryUi();
        });
    }

    private void ClearTrafficLog_Click(object sender, RoutedEventArgs e) => _trafficLog.Clear();

    private void QuickToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.AlwaysOnVpn = DashAlwaysOnCheck.IsChecked == true;
        _settings.KillSwitchEnabled = DashKillSwitchCheck.IsChecked == true;
        SaveSettingsSilent();
    }

    // --- Split Tunnel Exclusions ---

    private sealed record SplitAppDisplayItem(string FileName, string DirectoryPath, string FullPath);

    private void ExclSubTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || sender is not System.Windows.Controls.RadioButton rb || rb.Tag is not string tag) return;
        ExclPresetsPanel.Visibility = tag == "Presets" ? Visibility.Visible : Visibility.Collapsed;
        ExclProxiesPanel.Visibility = tag == "Proxies" ? Visibility.Visible : Visibility.Collapsed;
        ExclCustomPanel.Visibility = tag == "Custom" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenDnsFromExclusions_Click(object sender, RoutedEventArgs e)
        => NavDns.IsChecked = true;

    private void CloudSyncAll_Click(object sender, RoutedEventArgs e) => SetCloudSyncChips(true);
    private void CloudSyncNone_Click(object sender, RoutedEventArgs e) => SetCloudSyncChips(false);

    private void SetCloudSyncChips(bool enabled)
    {
        _isInitializing = true;
        SplitOneDriveChip.IsChecked = enabled;
        SplitGoogleDriveChip.IsChecked = enabled;
        _isInitializing = false;
        SplitPreset_Changed(this, new RoutedEventArgs());
    }

    private void StreamingAll_Click(object sender, RoutedEventArgs e) => SetStreamingChips(true);
    private void StreamingNone_Click(object sender, RoutedEventArgs e) => SetStreamingChips(false);

    private void SetStreamingChips(bool enabled)
    {
        _isInitializing = true;
        SplitNetflixChip.IsChecked = enabled;
        SplitHuluChip.IsChecked = enabled;
        SplitPrimeVideoChip.IsChecked = enabled;
        SplitDisneyPlusChip.IsChecked = enabled;
        SplitMaxChip.IsChecked = enabled;
        SplitAppleTvChip.IsChecked = enabled;
        SplitAppleOneChip.IsChecked = enabled;
        SplitPeacockChip.IsChecked = enabled;
        SplitYouTubeChip.IsChecked = enabled;
        SplitYouTubeTvChip.IsChecked = enabled;
        SplitSlingTvChip.IsChecked = enabled;
        SplitPlutoChip.IsChecked = enabled;
        SplitParamountPlusChip.IsChecked = enabled;
        SplitEspnPlusChip.IsChecked = enabled;
        SplitSpotifyChip.IsChecked = enabled;
        SplitTubiChip.IsChecked = enabled;
        _isInitializing = false;
        SplitPreset_Changed(this, new RoutedEventArgs());
    }

    private void SplitPreset_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var split = _settings.SplitTunnel;
        split.BypassOneDrive = SplitOneDriveChip.IsChecked == true;
        split.BypassGoogleDrive = SplitGoogleDriveChip.IsChecked == true;
        split.BypassNetflix = SplitNetflixChip.IsChecked == true;
        split.BypassHulu = SplitHuluChip.IsChecked == true;
        split.BypassPrimeVideo = SplitPrimeVideoChip.IsChecked == true;
        split.BypassDisneyPlus = SplitDisneyPlusChip.IsChecked == true;
        split.BypassMax = SplitMaxChip.IsChecked == true;
        split.BypassAppleTv = SplitAppleTvChip.IsChecked == true;
        split.BypassAppleOne = SplitAppleOneChip.IsChecked == true;
        split.BypassPeacock = SplitPeacockChip.IsChecked == true;
        split.BypassYouTube = SplitYouTubeChip.IsChecked == true;
        split.BypassYouTubeTv = SplitYouTubeTvChip.IsChecked == true;
        split.BypassSlingTv = SplitSlingTvChip.IsChecked == true;
        split.BypassPlutoTv = SplitPlutoChip.IsChecked == true;
        split.BypassParamountPlus = SplitParamountPlusChip.IsChecked == true;
        split.BypassEspnPlus = SplitEspnPlusChip.IsChecked == true;
        split.BypassSpotify = SplitSpotifyChip.IsChecked == true;
        split.BypassTubi = SplitTubiChip.IsChecked == true;
        split.BypassPhoneLink = SplitPhoneLinkChip.IsChecked == true;
        split.BypassGamingClients = SplitGamingChip.IsChecked == true;
        split.BypassOtherVpns = SplitOtherVpnsToggle.IsChecked == true;
        split.BypassSystemProxy = SplitSystemProxyToggle.IsChecked == true;
        split.BypassProxyTraffic = split.BypassSystemProxy;

        split.InvalidateCache();
        SaveSettingsSilent();
        _vpnEngine.ApplySplitTunnelUpdatesLive(_settings);
        UpdateSystemProxyStatusUi(split.BypassSystemProxy, _vpnEngine.ActiveSystemProxySummary, _vpnEngine.ActiveProxyBypassIp);
        UpdateExclusionBadges();
        PopulateAllowedAdapters();
        StatusText.Text = "Updated split-tunnel exclusions (applied live)";
    }

    private void UpdateExclusionBadges()
    {
        var split = _settings.SplitTunnel;
        var cloudActive = (split.BypassOneDrive ? 1 : 0) + (split.BypassGoogleDrive ? 1 : 0);
        CloudSyncCountText.Text = $"{cloudActive} / 2 active";

        bool[] streamFlags =
        [
            split.BypassNetflix, split.BypassHulu, split.BypassPrimeVideo, split.BypassDisneyPlus,
            split.BypassMax, split.BypassAppleTv, split.BypassAppleOne, split.BypassPeacock,
            split.BypassYouTube, split.BypassYouTubeTv, split.BypassSlingTv, split.BypassPlutoTv,
            split.BypassParamountPlus, split.BypassEspnPlus, split.BypassSpotify, split.BypassTubi
        ];
        var streamActive = streamFlags.Count(x => x);
        StreamingCountText.Text = $"{streamActive} / {streamFlags.Length} active";

        var gameActive = (split.BypassGamingClients ? 1 : 0) + (split.BypassPhoneLink ? 1 : 0);
        GamingSystemCountText.Text = $"{gameActive} / 2 active";

        PresetsCountBadge.Text = $"{cloudActive + streamActive + gameActive}";

        var proxyCount = (split.BypassOtherVpns ? 1 : 0)
                         + (split.BypassSystemProxy ? 1 : 0)
                         + _settings.AllowedAdapters.Count
                         + split.CustomExcludedIpsOrCidrs.Count;
        ProxiesCountBadge.Text = $"{proxyCount}";

        var customCount = split.CustomExcludedDomains.Count + split.CustomExcludedExecutables.Count;
        CustomCountBadge.Text = $"{customCount}";
        ExcludedDomainsCountText.Text = $"{split.CustomExcludedDomains.Count}";
        ExcludedAppsCountText.Text = $"{split.CustomExcludedExecutables.Count}";
    }

    private void UpdateLanProtectionBanner()
    {
        var lanBypass = _settings.LanBypassEnabled;
        var dns = _settings.ZeroTrustDns;
        if (!lanBypass)
        {
            LanProtectionDot.Fill = (System.Windows.Media.Brush)FindResource("Warn");
            LanProtectionTitleText.Text = "Local LAN Bypass Disabled";
            LanProtectionDetailText.Text = "Enable 'Bypass Local LAN Subnets' in Settings to keep local servers direct.";
            return;
        }

        LanProtectionDot.Fill = (System.Windows.Media.Brush)FindResource("Success");
        LanProtectionTitleText.Text = "Private LAN & Local Server Isolation Active";
        if (dns.IsPrivateDnsConfigured)
        {
            LanProtectionDetailText.Text = $"Local subnets & *.{dns.PrivateDomain.Trim().Trim('.')} ({dns.PrivateDnsServer.Trim()}) stay strictly direct — never routed through Cloudflare.";
        }
        else
        {
            LanProtectionDetailText.Text = "RFC1918, IPv6 ULA, and local hostnames stay direct on your LAN — configure Split DNS in Zero Trust DNS for private domains.";
        }
    }

    private void UpdateSystemProxyStatusUi(bool enabled, string? summary, string? activeIpcIp = null)
    {
        if (!enabled)
        {
            SystemProxyStatusPillText.Text = "Proxy bypass: Disabled";
            SystemProxyStatusPillText.Foreground = (System.Windows.Media.Brush)FindResource("MutedText");
            return;
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(summary))
            parts.Add($"System proxy: {summary}");
        if (!string.IsNullOrWhiteSpace(activeIpcIp))
            parts.Add($"Local proxy IPC: {activeIpcIp}/32");

        if (parts.Count > 0)
        {
            SystemProxyStatusPillText.Text = $"Bypassing {string.Join("  •  ", parts)}";
            SystemProxyStatusPillText.Foreground = (System.Windows.Media.Brush)FindResource("AccentBlue");
        }
        else
        {
            SystemProxyStatusPillText.Text = "System proxy: None active in Windows Internet Settings";
            SystemProxyStatusPillText.Foreground = (System.Windows.Media.Brush)FindResource("MutedText");
        }
    }

    private void RefreshCustomCidrList()
    {
        var items = _settings.SplitTunnel.CustomExcludedIpsOrCidrs;
        CustomCidrList.ItemsSource = null;
        CustomCidrList.ItemsSource = items;
        CustomCidrEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CustomCidrInputBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            AddCustomCidr_Click(sender, new RoutedEventArgs());
        }
    }

    private void AddCustomCidr_Click(object sender, RoutedEventArgs e)
    {
        var raw = CustomCidrInputBox.Text.Trim();
        if (string.IsNullOrEmpty(raw)) return;

        if (!NetworkAddressHelper.TryParseIpOrCidr(raw, out _, out _, out var normalized))
        {
            DarkMessageBox.Show(this,
                "Enter a valid IPv4/IPv6 address or CIDR range (for example: 203.0.113.10 or 198.51.100.0/24).",
                "xPrivacyGuard — Invalid IP / CIDR",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var list = _settings.SplitTunnel.CustomExcludedIpsOrCidrs;
        if (!list.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(normalized);
            SaveSettingsSilent();
            _vpnEngine.ApplySplitTunnelUpdatesLive(_settings);
        }
        CustomCidrInputBox.Clear();
        RefreshCustomCidrList();
        UpdateExclusionBadges();
        StatusText.Text = $"Added IP/CIDR bypass {normalized}";
    }

    private void RemoveCustomCidr_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string cidr) return;
        _settings.SplitTunnel.CustomExcludedIpsOrCidrs.RemoveAll(x => x.Equals(cidr, StringComparison.OrdinalIgnoreCase));
        SaveSettingsSilent();
        _vpnEngine.ApplySplitTunnelUpdatesLive(_settings);
        RefreshCustomCidrList();
        UpdateExclusionBadges();
        StatusText.Text = $"Removed IP/CIDR bypass {cidr}";
    }

    private void RefreshSplitDomainsList()
    {
        var domains = _settings.SplitTunnel.CustomExcludedDomains;
        SplitDomainsList.ItemsSource = null;
        SplitDomainsList.ItemsSource = domains;
        SplitDomainsEmptyText.Visibility = domains.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CustomDomainInputBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            AddCustomDomain_Click(sender, new RoutedEventArgs());
        }
    }

    private void AddCustomDomain_Click(object sender, RoutedEventArgs e)
    {
        var raw = CustomDomainInputBox.Text.Trim().Trim('.').ToLowerInvariant();
        if (raw.StartsWith("https://", StringComparison.Ordinal)) raw = raw[8..];
        if (raw.StartsWith("http://", StringComparison.Ordinal)) raw = raw[7..];
        var slash = raw.IndexOf('/');
        if (slash >= 0) raw = raw[..slash];
        if (raw.StartsWith("*.", StringComparison.Ordinal)) raw = raw[2..];

        if (string.IsNullOrWhiteSpace(raw) || !raw.Contains('.') || raw.Contains(' '))
        {
            DarkMessageBox.Show(this,
                "Enter a valid domain name (for example: twitch.tv or proxy.example.com).",
                "xPrivacyGuard — Invalid Domain",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var list = _settings.SplitTunnel.CustomExcludedDomains;
        if (!list.Contains(raw, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(raw);
            _settings.SplitTunnel.InvalidateCache();
            SaveSettingsSilent();
            _vpnEngine.ApplySplitTunnelUpdatesLive(_settings);
        }
        CustomDomainInputBox.Clear();
        RefreshSplitDomainsList();
        UpdateExclusionBadges();
        StatusText.Text = $"Excluded domain {raw}";
    }

    private void RemoveCustomDomain_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string domain) return;
        _settings.SplitTunnel.CustomExcludedDomains.RemoveAll(x => x.Equals(domain, StringComparison.OrdinalIgnoreCase));
        _settings.SplitTunnel.InvalidateCache();
        SaveSettingsSilent();
        _vpnEngine.ApplySplitTunnelUpdatesLive(_settings);
        RefreshSplitDomainsList();
        UpdateExclusionBadges();
        StatusText.Text = $"Removed domain {domain}";
    }

    private void SplitAppFilterBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => RefreshSplitAppsList();

    private void RefreshSplitAppsList()
    {
        var filter = SplitAppFilterBox?.Text?.Trim() ?? "";
        var all = _settings.SplitTunnel.CustomExcludedExecutables;
        var items = all
            .Where(p => string.IsNullOrEmpty(filter) || p.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Select(p => new SplitAppDisplayItem(
                Path.GetFileName(p),
                Path.GetDirectoryName(p) ?? "",
                p))
            .ToList();
        SplitAppsList.ItemsSource = items;
        SplitAppsEmptyText.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddSplitExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select game or application executable to exclude from VPN",
            Filter = "Executable files (*.exe)|*.exe|All files (*.*)|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog(this) != true) return;

        var list = _settings.SplitTunnel.CustomExcludedExecutables;
        foreach (var file in dlg.FileNames)
        {
            if (!list.Contains(file, StringComparer.OrdinalIgnoreCase))
                list.Add(file);
        }
        SaveSettingsSilent();
        _vpnEngine.ApplySplitTunnelUpdatesLive(_settings);
        RefreshSplitAppsList();
        UpdateExclusionBadges();
        StatusText.Text = $"Excluded {dlg.FileNames.Length} executable(s) from VPN";
    }

    private async void AddSplitFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new Forms.FolderBrowserDialog
        {
            Description = "Select a game drive or SteamLibrary folder — all .exe files inside will be excluded from VPN"
        };
        if (dlg.ShowDialog() != Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath)) return;

        var selectedPath = dlg.SelectedPath;
        StatusText.Text = $"Scanning {selectedPath} for game executables...";
        try
        {
            var exes = await Task.Run(() =>
            {
                var opts = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
                };
                return Directory.EnumerateFiles(selectedPath, "*.exe", opts)
                    .Take(500)
                    .ToList();
            });

            var list = _settings.SplitTunnel.CustomExcludedExecutables;
            var added = 0;
            foreach (var exe in exes)
            {
                if (!list.Contains(exe, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(exe);
                    added++;
                }
            }
            SaveSettingsSilent();
            _vpnEngine.ApplySplitTunnelUpdatesLive(_settings);
            RefreshSplitAppsList();
            UpdateExclusionBadges();
            StatusText.Text = $"Added {added} game executable(s) from {selectedPath}";
        }
        catch (Exception ex)
        {
            DarkMessageBox.Show(this, $"Could not scan folder:\n\n{ex.Message}", "xPrivacyGuard", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RemoveSplitExe_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string exePath) return;
        _settings.SplitTunnel.CustomExcludedExecutables.RemoveAll(x => x.Equals(exePath, StringComparison.OrdinalIgnoreCase));
        SaveSettingsSilent();
        _vpnEngine.ApplySplitTunnelUpdatesLive(_settings);
        RefreshSplitAppsList();
        UpdateExclusionBadges();
    }

    // --- Cloudflare One Tab ---

    private async void CfRequestCode_Click(object sender, RoutedEventArgs e)
    {
        var team = CloudflareOneConfig.NormalizeTeamName(CfTeamBox.Text);
        var email = CfEmailBox.Text.Trim();
        if (string.IsNullOrEmpty(team) || string.IsNullOrEmpty(email))
        {
            CfAuthStatusText.Text = "Enter both your Cloudflare Zero Trust team name and email address.";
            return;
        }

        CfRequestCodeBtn.IsEnabled = false;
        CfAuthStatusText.Text = "Requesting one-time code from Cloudflare Access...";
        try
        {
            if (_activeOtpSession is not null) await _activeOtpSession.DisposeAsync();
            _activeOtpSession = await AetherEmailSignIn.RequestCodeAsync(team, email);
            _settings.CloudflareOne.TeamName = team;
            _settings.CloudflareOne.UserEmail = email;
            SaveSettingsSilent();
            CfAuthStatusText.Text = $"Verification code sent to {_activeOtpSession.Email}. Enter the code and click Verify.";
        }
        catch (Exception ex)
        {
            CfAuthStatusText.Text = $"Failed to request code: {ex.Message}";
        }
        finally
        {
            CfRequestCodeBtn.IsEnabled = true;
        }
    }

    private async void CfSubmitCode_Click(object sender, RoutedEventArgs e)
    {
        if (_activeOtpSession is null)
        {
            CfAuthStatusText.Text = "Request an email code first.";
            return;
        }
        var code = CfOtpCodeBox.Text.Trim();
        if (string.IsNullOrEmpty(code))
        {
            CfAuthStatusText.Text = "Enter the 6-digit verification code from your email.";
            return;
        }

        CfSubmitCodeBtn.IsEnabled = false;
        CfAuthStatusText.Text = "Verifying code and enrolling device...";
        try
        {
            var token = await _activeOtpSession.SubmitCodeAsync(code);
            if (string.IsNullOrWhiteSpace(token))
            {
                CfAuthStatusText.Text = "Cloudflare did not return an Access token. Check the code and try again.";
                return;
            }

            _settings.CloudflareOne.AccessToken = token;
            SaveSettingsSilent();

            Directory.CreateDirectory(_settingsStore.IdentityDirectory);
            var idPath = Path.Combine(_settingsStore.IdentityDirectory, "aether.toml");
            await using var identity = await AetherIdentity.OpenAsync(idPath, _settings.CloudflareOne);
            OnIdentityEnrolled(identity.Info.Summary);
            CfAuthStatusText.Text = $"Enrolled device {identity.Info.Summary.DeviceId} ({identity.Info.Summary.Ipv4}). Ready to connect!";
            CfOtpCodeBox.Clear();
        }
        catch (Exception ex)
        {
            CfAuthStatusText.Text = $"Verification/enrollment failed: {ex.Message}";
        }
        finally
        {
            CfSubmitCodeBtn.IsEnabled = true;
        }
    }

    private async void CfResendCode_Click(object sender, RoutedEventArgs e)
    {
        if (_activeOtpSession is null) return;
        try
        {
            await _activeOtpSession.ResendCodeAsync();
            CfAuthStatusText.Text = $"Resent verification code to {_activeOtpSession.Email}.";
        }
        catch (Exception ex)
        {
            CfAuthStatusText.Text = $"Resend failed: {ex.Message}";
        }
    }

    private void OpenCfServiceTokens_Click(object sender, RoutedEventArgs e)
        => OpenUrl("https://one.dash.cloudflare.com/?to=/:account/access/service-auth/service-tokens");

    private void OpenCfDnsLocations_Click(object sender, RoutedEventArgs e)
        => OpenUrl("https://one.dash.cloudflare.com/?to=/:account/gateway/locations");

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not open browser: {ex.Message}";
        }
    }

    private void SaveCloudflare_Click(object sender, RoutedEventArgs e)
    {
        var cf = _settings.CloudflareOne;
        cf.TeamName = CfTeamBox.Text.Trim();
        cf.UserEmail = CfEmailBox.Text.Trim();
        cf.ServiceClientId = CfClientIdBox.Text.Trim();
        cf.ServiceClientSecret = CfClientSecretBox.Password.Trim();
        cf.CustomPeerEndpoint = CfCustomPeerBox.Text.Trim();
        cf.PreferHttp2 = CfPreferHttp2Check.IsChecked == true;
        cf.EnableEch = CfEnableEchCheck.IsChecked == true;
        SaveSettingsSilent();
        UpdateEnrolledSummaryUi();
        StatusText.Text = "Saved Cloudflare One configuration";
    }

    private void ClearEnrollment_Click(object sender, RoutedEventArgs e)
    {
        var cf = _settings.CloudflareOne;
        cf.AccessToken = "";
        cf.DeviceId = "";
        cf.Organization = "";
        cf.Ipv4Address = "";
        cf.Ipv6Address = "";
        cf.AssignedEndpoint = "";
        cf.CertIssuedAt = 0;
        try { AetherIdentity.ClearCachedTeamToken(); } catch { }
        try
        {
            if (Directory.Exists(_settingsStore.IdentityDirectory))
                Directory.Delete(_settingsStore.IdentityDirectory, recursive: true);
        }
        catch { }
        SaveSettingsSilent();
        UpdateEnrolledSummaryUi();
        CfAuthStatusText.Text = "Enrollment cleared.";
    }

    private void UpdateEnrolledSummaryUi()
    {
        var cf = _settings.CloudflareOne;
        CfEnrolledSummaryText.Text = cf.IsEnrolled
            ? $"Status:       Enrolled\nOrganization: {cf.Organization}\nDevice ID:    {cf.DeviceId}\nIPv4:         {cf.Ipv4Address}\nIPv6:         {cf.Ipv6Address}\nEndpoint:     {cf.DisplayEndpoint}"
            : "Status: Not enrolled yet. Sign in with Email OTP or configure a Service Token above.";
    }

    // --- DNS Tab ---

    private void SaveDns_Click(object sender, RoutedEventArgs e)
    {
        var dns = _settings.ZeroTrustDns;
        dns.Ipv4Primary = DnsV4PrimaryBox.Text.Trim();
        dns.Ipv4Secondary = DnsV4SecondaryBox.Text.Trim();
        dns.DohEndpoint = DnsDohBox.Text.Trim();
        dns.DotEndpoint = DnsDotBox.Text.Trim();
        dns.PrivateDomain = DnsPrivateDomainBox.Text.Trim();
        dns.PrivateDnsServer = DnsPrivateServerBox.Text.Trim();
        SaveSettingsSilent();
        _vpnEngine.RefreshPrivateDnsLive(_settings);
        UpdateLanProtectionBanner();
        StatusText.Text = $"Saved DNS config ({dns.ActiveModeSummary()})";
    }

    // --- Security & Settings Tab ---

    private void RefreshLocalPosture()
    {
        var snap = _vpnEngine.Snapshot;
        var rep = WindowsSecurityChecker.CollectReport(snap.Status == TunnelStatus.Connected, 0, snap.BypassCount);
        SecurityReportText.Text =
            $"Machine:       {rep.MachineName}\n" +
            $"OS:            {rep.OsVersion}\n" +
            $"Administrator: {(rep.IsAdministrator ? "Yes" : "No")}\n" +
            $"Defender RTP:  {(rep.DefenderEnabled ? "Enabled" : "Disabled / Unknown")}\n" +
            $"Win Firewall:  {(rep.FirewallEnabled ? "Enabled" : "Disabled")}\n" +
            $"Secure Boot:   {(rep.SecureBootEnabled ? "Enabled" : "Disabled / Unsupported")}\n" +
            $"UAC:           {(rep.UacEnabled ? "Enabled" : "Disabled")}\n" +
            $"VPN Tunnel:    {(rep.VpnConnected ? "Connected" : "Disconnected")}";
    }

    private void RefreshPosture_Click(object sender, RoutedEventArgs e) => RefreshLocalPosture();

    private async void SyncXSecurity_Click(object sender, RoutedEventArgs e)
    {
        _settings.XSecurityDomain = XSecDomainBox.Text.Trim();
        _settings.XSecurityApiKey = XSecApiKeyBox.Password.Trim();
        SaveSettingsSilent();

        var snap = _vpnEngine.Snapshot;
        var rep = WindowsSecurityChecker.CollectReport(snap.Status == TunnelStatus.Connected, 0, snap.BypassCount);
        StatusText.Text = "Syncing Windows posture to xSecurity...";
        var res = await WindowsSecurityChecker.SyncReportToXServerAsync(_settings.XSecurityDomain, _settings.XSecurityApiKey, rep);
        StatusText.Text = res.Ok
            ? $"{res.Message}" + (res.PostureScore.HasValue ? $" (Score: {res.PostureScore})" : "")
            : res.Message;
        if (!res.Ok)
            DarkMessageBox.Show(this, res.Message, "xSecurity Sync", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void SettingToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.LanBypassEnabled = LanBypassCheck.IsChecked == true;
        SaveSettingsSilent();
        UpdateLanProtectionBanner();
    }

    private void StartWithWindowsCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _isInitializing) return;
        try
        {
            _startupManager.SetEnabled(StartWithWindowsCheck.IsChecked == true);
            StatusText.Text = StartWithWindowsCheck.IsChecked == true
                ? "Startup enabled — launches elevated in tray"
                : "Startup disabled";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            DarkMessageBox.Show(this, $"Could not update Windows startup.\n\n{ex.Message}", "xPrivacyGuard", MessageBoxButton.OK, MessageBoxImage.Error);
            StartWithWindowsCheck.IsChecked = _startupManager.IsEnabled();
        }
    }

    private enum BackupExportChoice
    {
        Cancel,
        StripSecrets,
        IncludeSecrets
    }

    private BackupExportChoice ShowBackupSecretsDialog(AppSettings settings)
    {
        var presentSecrets = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.CloudflareOne?.AccessToken))
            presentSecrets.Add("Cloudflare One Access Token");
        if (!string.IsNullOrWhiteSpace(settings.CloudflareOne?.ServiceClientSecret))
            presentSecrets.Add("Cloudflare One Service Client Secret");
        if (!string.IsNullOrWhiteSpace(settings.XSecurityApiKey))
            presentSecrets.Add("xSecurity API Key");

        var choice = BackupExportChoice.Cancel;
        var bgBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x12, 0x12, 0x14));
        var surfaceBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1A, 0x1A, 0x1E));
        var borderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2C, 0x2C, 0x33));
        var accentBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF3, 0x80, 0x20));
        var dangerBgBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x33, 0x14, 0x17));
        var dangerBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44));
        var raisedBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x22, 0x22, 0x27));
        var textBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF4, 0xF4, 0xF5));
        var mutedBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA1, 0xA1, 0xAA));

        var workArea = SystemParameters.WorkArea;
        var dialog = new Window
        {
            Title = "Backup Export — Credentials Detected",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = Math.Min(560, workArea.Width - 32),
            MaxWidth = Math.Min(640, workArea.Width - 32),
            MaxHeight = Math.Min(580, workArea.Height - 32),
            ShowInTaskbar = false,
            Background = bgBrush,
            Foreground = textBrush
        };
        dialog.SourceInitialized += (_, _) => ApplyDarkWindowChrome(dialog);
        dialog.Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            if (dialog.Left < wa.Left) dialog.Left = wa.Left + 8;
            if (dialog.Top < wa.Top) dialog.Top = wa.Top + 8;
            if (dialog.Left + dialog.ActualWidth > wa.Right) dialog.Left = Math.Max(wa.Left, wa.Right - dialog.ActualWidth - 8);
            if (dialog.Top + dialog.ActualHeight > wa.Bottom) dialog.Top = Math.Max(wa.Top, wa.Bottom - dialog.ActualHeight - 8);
        };

        var card = new System.Windows.Controls.Border
        {
            Background = surfaceBrush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18),
            Margin = new Thickness(16)
        };

        var root = new System.Windows.Controls.StackPanel();
        root.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "CREDENTIALS IN SETTINGS",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = accentBrush,
            Margin = new Thickness(0, 0, 0, 6)
        });
        root.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Your current configuration contains stored credentials:",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = textBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });
        root.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = string.Join("\n", presentSecrets.Select(s => $"•  {s}")),
            FontSize = 12,
            Foreground = textBrush,
            Margin = new Thickness(6, 0, 0, 10)
        });
        root.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Secrets are encrypted on this PC with Windows DPAPI, but including them in a backup writes them in unencrypted plaintext to the JSON file. Export without secrets unless you specifically need to migrate credentials to another machine.",
            FontSize = 12,
            Foreground = mutedBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16)
        });

        var actionsGrid = new System.Windows.Controls.Grid();
        actionsGrid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
        actionsGrid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var cancelBtn = new System.Windows.Controls.Button
        {
            Content = "Cancel",
            IsCancel = true,
            Background = raisedBrush,
            BorderBrush = borderBrush,
            Foreground = textBrush,
            Padding = new Thickness(12, 7, 12, 7)
        };
        cancelBtn.Click += (_, _) =>
        {
            choice = BackupExportChoice.Cancel;
            dialog.DialogResult = false;
        };
        System.Windows.Controls.Grid.SetColumn(cancelBtn, 0);

        var rightActions = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        System.Windows.Controls.Grid.SetColumn(rightActions, 1);

        var includeBtn = new System.Windows.Controls.Button
        {
            Content = "Include Secrets",
            Background = dangerBgBrush,
            BorderBrush = dangerBrush,
            Foreground = dangerBrush,
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(12, 0, 8, 0)
        };
        includeBtn.Click += (_, _) =>
        {
            choice = BackupExportChoice.IncludeSecrets;
            dialog.DialogResult = true;
        };

        var stripBtn = new System.Windows.Controls.Button
        {
            Content = "Export Without Secrets (Recommended)",
            IsDefault = true,
            Background = accentBrush,
            BorderBrush = accentBrush,
            Foreground = bgBrush,
            Padding = new Thickness(12, 7, 12, 7)
        };
        stripBtn.Click += (_, _) =>
        {
            choice = BackupExportChoice.StripSecrets;
            dialog.DialogResult = true;
        };

        rightActions.Children.Add(includeBtn);
        rightActions.Children.Add(stripBtn);
        actionsGrid.Children.Add(cancelBtn);
        actionsGrid.Children.Add(rightActions);
        root.Children.Add(actionsGrid);

        card.Child = root;
        dialog.Content = card;
        dialog.ShowDialog();
        return choice;
    }

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var hasSecrets = SettingsStore.HasSecrets(_settings);
        var includeSecrets = false;
        if (hasSecrets)
        {
            var choice = ShowBackupSecretsDialog(_settings);
            if (choice == BackupExportChoice.Cancel) return;
            includeSecrets = choice == BackupExportChoice.IncludeSecrets;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Export xPrivacyGuard settings backup",
            FileName = "xprivacyguard-backup.json",
            Filter = "JSON backup (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            _settingsStore.ExportBackup(
                dlg.FileName,
                _settings,
                _settings.SplitTunnel.CustomExcludedExecutables,
                includeSecrets);
            StatusText.Text = !hasSecrets
                ? $"Exported backup to {Path.GetFileName(dlg.FileName)}"
                : includeSecrets
                    ? $"Exported backup (with plaintext secrets) to {Path.GetFileName(dlg.FileName)}"
                    : $"Exported backup (secrets stripped) to {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            DarkMessageBox.Show(this, $"Backup export failed:\n\n{ex.Message}", "xPrivacyGuard", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import xPrivacyGuard settings backup",
            Filter = "JSON backup (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var backup = _settingsStore.ImportBackup(dlg.FileName);
            if (backup is null) return;

            backup.Settings.CloudflareOne ??= new CloudflareOneConfig();
            if (backup.SecretsExcluded)
            {
                if (string.IsNullOrWhiteSpace(backup.Settings.CloudflareOne.AccessToken))
                    backup.Settings.CloudflareOne.AccessToken = _settings.CloudflareOne.AccessToken;
                if (string.IsNullOrWhiteSpace(backup.Settings.CloudflareOne.ServiceClientSecret))
                    backup.Settings.CloudflareOne.ServiceClientSecret = _settings.CloudflareOne.ServiceClientSecret;
                if (string.IsNullOrWhiteSpace(backup.Settings.XSecurityApiKey))
                    backup.Settings.XSecurityApiKey = _settings.XSecurityApiKey;
            }

            _settingsStore.Save(backup.Settings);
            LoadAllState();
            StatusText.Text = backup.SecretsExcluded
                ? "Imported settings backup (existing local credentials preserved)"
                : "Imported settings backup";
        }
        catch (Exception ex)
        {
            DarkMessageBox.Show(this, $"Backup import failed:\n\n{ex.Message}", "xPrivacyGuard", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PopulateAllowedAdapters()
    {
        AllowedAdaptersPanel.Children.Clear();
        var adapterMap = new SortedDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                if (nic.Name.Equals("xPrivacyGuard", StringComparison.OrdinalIgnoreCase)) continue;
                var isAutoVpn = _settings.SplitTunnel.BypassOtherVpns && VpnEngineService.IsThirdPartyVpnAdapter(nic);
                adapterMap[nic.Name] = isAutoVpn;
            }
        }
        catch { }
        foreach (var saved in _settings.AllowedAdapters)
        {
            if (!adapterMap.ContainsKey(saved))
                adapterMap[saved] = false;
        }

        var style = (Style)FindResource("ExclusionChipStyle");
        foreach (var (name, isAutoVpn) in adapterMap)
        {
            var isManual = _settings.AllowedAdapters.Contains(name, StringComparer.OrdinalIgnoreCase);
            var chip = new ToggleButton
            {
                Style = style,
                Content = isAutoVpn ? $"{name} (Auto)" : name,
                Tag = name,
                IsChecked = isManual || isAutoVpn,
                IsEnabled = !isAutoVpn || isManual,
                ToolTip = isAutoVpn
                    ? "Automatically permitted by 'Other VPN Adapters & Clients'"
                    : "Click to permit this adapter through the kill switch"
            };
            if (!isAutoVpn || isManual)
            {
                chip.Checked += AllowedAdapter_Changed;
                chip.Unchecked += AllowedAdapter_Changed;
            }
            AllowedAdaptersPanel.Children.Add(chip);
        }
    }

    private void AllowedAdapter_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.AllowedAdapters = AllowedAdaptersPanel.Children
            .OfType<ToggleButton>()
            .Where(c => c.IsEnabled && c.IsChecked == true)
            .Select(c => c.Tag?.ToString() ?? "")
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        SaveSettingsSilent();
        _vpnEngine.SetAllowedAdapters(_settings.AllowedAdapters);
        UpdateExclusionBadges();
    }

    private void RefreshAdapters_Click(object sender, RoutedEventArgs e) => PopulateAllowedAdapters();

    private void SaveSettingsSilent()
    {
        try { _settingsStore.Save(_settings); } catch { }
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e) => RequestExit?.Invoke();

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }
}
