using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using xPrivacyGuard.Models;

namespace xPrivacyGuard.Services;

/// <summary>
/// Lightweight local Named Pipe IPC server so companion apps (e.g. xSecurityCenter)
/// can query xPrivacyGuard's exact live VPN connection state directly without guessing
/// from Windows network adapters or triggering false offline alerts while connecting.
/// </summary>
public sealed class StatusIpcServer : IDisposable
{
    public const string PipeName = "xPrivacyGuard_StatusIpc_v1";

    private readonly Func<VpnRuntimeSnapshot> _snapshotProvider;
    private readonly Func<AppSettings> _settingsProvider;
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenTask;
    private int _disposed;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public StatusIpcServer(
        Func<VpnRuntimeSnapshot> snapshotProvider,
        Func<AppSettings> settingsProvider)
    {
        _snapshotProvider = snapshotProvider;
        _settingsProvider = settingsProvider;
    }

    public void Start()
    {
        if (_listenTask is not null) return;
        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateServerStream();
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                var snap = _snapshotProvider();
                var settings = _settingsProvider();
                var payload = new
                {
                    protocolVersion = 1,
                    pid = Environment.ProcessId,
                    status = snap.Status.ToString(),
                    statusMessage = snap.StatusMessage ?? "",
                    isConnected = snap.Status == TunnelStatus.Connected,
                    isConnecting = snap.Status is TunnelStatus.Connecting or TunnelStatus.Reconnecting,
                    killSwitchEnabled = settings.KillSwitchEnabled,
                    alwaysOnVpn = settings.AlwaysOnVpn,
                    assignedIpv4 = snap.AssignedIpv4 ?? "",
                    activePeer = snap.ActivePeer ?? "",
                    carrier = snap.Carrier ?? "",
                    uptimeSeconds = (long)Math.Max(0, (DateTime.UtcNow - _startedUtc).TotalSeconds),
                    timestampUtc = DateTime.UtcNow
                };

                var json = JsonSerializer.Serialize(payload, JsonOpts) + "\n";
                var bytes = Encoding.UTF8.GetBytes(json);
                try
                {
                    await server.WriteAsync(bytes, ct).ConfigureAwait(false);
                    await server.FlushAsync(ct).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // Client closed the pipe after reading the status payload — normal for one-shot IPC polling.
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                // Transient client disconnect before write completed — ignore quietly.
            }
            catch (Exception ex)
            {
                VpnLogger.Warn("IPC", $"StatusIpcServer loop error: {ex.Message}");
                try { await Task.Delay(250, ct).ConfigureAwait(false); } catch { break; }
            }
            finally
            {
                if (server is not null)
                {
                    try { if (server.IsConnected) server.Disconnect(); } catch { }
                    try { server.Dispose(); } catch { }
                }
            }
        }
    }

    private static NamedPipeServerStream CreateServerStream()
    {
        // Allow both elevated and standard local user processes (e.g. xSecurityCenter) to query status.
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 4,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 512,
            outBufferSize: 4096,
            security);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _cts.Cancel(); } catch { }
        try { _cts.Dispose(); } catch { }
    }
}
