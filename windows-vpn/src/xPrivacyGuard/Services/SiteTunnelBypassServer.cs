using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace xPrivacyGuard.Services;

/// <summary>
/// Loopback-only HTTP endpoint (127.0.0.1:47910) allowing SiteTunnel to atomically set,
/// replace, or clear a single managed proxy IP bypass route so Cloudflare Zero Trust
/// never double-tunnels SiteTunnel proxy traffic and old IPs are never left behind.
/// </summary>
public sealed class SiteTunnelBypassServer : IDisposable
{
    public const string Prefix = "http://127.0.0.1:47910/api/sitetunnel-bypass/";

    private readonly Func<string?, string?> _setBypassIp;
    private readonly Func<(bool VpnConnected, string? BypassIp)> _getStatus;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _runCts;
    private HttpListener? _listener;
    private Task? _listenTask;
    private int _disposed;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public SiteTunnelBypassServer(
        Func<string?, string?> setBypassIp,
        Func<(bool VpnConnected, string? BypassIp)> getStatus)
    {
        _setBypassIp = setBypassIp;
        _getStatus = getStatus;
    }

    public bool IsRunning
    {
        get
        {
            lock (_stateLock) return _listener is { IsListening: true };
        }
    }

    public void Start()
    {
        lock (_stateLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_listener is { IsListening: true }) return;
            try
            {
                var cts = new CancellationTokenSource();
                var listener = new HttpListener();
                listener.Prefixes.Add(Prefix);
                listener.Start();
                _runCts = cts;
                _listener = listener;
                _listenTask = Task.Run(() => ListenLoopAsync(listener, cts.Token));
                VpnLogger.Info("SITETUNNEL", $"Proxy bypass sync enabled at {Prefix}");
            }
            catch (Exception ex)
            {
                VpnLogger.Warn("SITETUNNEL", $"Could not start proxy bypass server: {ex.Message}");
            }
        }
    }

    public void Stop()
    {
        lock (_stateLock)
        {
            if (_listener is null && _runCts is null) return;
            try { _runCts?.Cancel(); } catch { }
            try { _listener?.Stop(); } catch { }
            try { _listener?.Close(); } catch { }
            try { _runCts?.Dispose(); } catch { }
            _runCts = null;
            _listener = null;
            _listenTask = null;
            VpnLogger.Info("SITETUNNEL", "Proxy bypass sync stopped (disabled by setting)");
        }
    }

    private async Task ListenLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext? ctx = null;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
                await HandleRequestAsync(ctx).ConfigureAwait(false);
            }
            catch (HttpListenerException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                VpnLogger.Warn("SITETUNNEL", $"Bypass request error: {ex.Message}");
                if (ctx is not null)
                {
                    try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
                }
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;

        res.Headers["Access-Control-Allow-Origin"] = "*";
        res.Headers["Access-Control-Allow-Methods"] = "GET, POST, DELETE, OPTIONS";
        res.Headers["Access-Control-Allow-Headers"] = "Content-Type";

        if (string.Equals(req.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
        {
            res.StatusCode = 204;
            res.Close();
            return;
        }

        if (string.Equals(req.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
        {
            var (vpnConnected, bypassIp) = _getStatus();
            await WriteJsonAsync(res, 200, new { ok = true, vpnConnected, bypassIp }).ConfigureAwait(false);
            return;
        }

        if (string.Equals(req.HttpMethod, "DELETE", StringComparison.OrdinalIgnoreCase))
        {
            _setBypassIp(null);
            var (vpnConnected, bypassIp) = _getStatus();
            await WriteJsonAsync(res, 200, new { ok = true, vpnConnected, bypassIp }).ConfigureAwait(false);
            return;
        }

        if (string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
        {
            string body;
            using (var reader = new StreamReader(req.InputStream, Encoding.UTF8))
                body = await reader.ReadToEndAsync().ConfigureAwait(false);

            string? requestedIp = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("ip", out var ipProp) && ipProp.ValueKind == JsonValueKind.String)
                    requestedIp = ipProp.GetString();
            }

            if (!string.IsNullOrWhiteSpace(requestedIp))
            {
                if (!IsPublicIpv4(requestedIp))
                {
                    await WriteJsonAsync(res, 400, new { ok = false, error = "Invalid public IPv4 address" }).ConfigureAwait(false);
                    return;
                }
                _setBypassIp(requestedIp.Trim());
            }
            else
            {
                _setBypassIp(null);
            }

            var (vpnConnected, bypassIp) = _getStatus();
            await WriteJsonAsync(res, 200, new { ok = true, vpnConnected, bypassIp }).ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(res, 405, new { ok = false, error = "Method not allowed" }).ConfigureAwait(false);
    }

    private static bool IsPublicIpv4(string raw)
    {
        if (!IPAddress.TryParse(raw.Trim(), out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var b = ip.GetAddressBytes();
        if (b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224) return false;
        if (b[0] == 169 && b[1] == 254) return false;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
        if (b[0] == 192 && b[1] == 168) return false;
        return true;
    }

    private static async Task WriteJsonAsync(HttpListenerResponse res, int statusCode, object payload)
    {
        res.StatusCode = statusCode;
        res.ContentType = "application/json; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts));
        res.ContentLength64 = bytes.Length;
        await res.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        res.Close();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Stop();
    }
}
