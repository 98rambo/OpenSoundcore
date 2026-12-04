using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using OpenSoundcore.Protocol;

namespace OpenSoundcore.Services;

/// <summary>
/// Minimal HTTP server for remote control & scripting (same idea as OpenFreebuds):
///   GET /                 - small web page with buttons
///   GET /list_shortcuts   - JSON list of action ids
///   GET /state            - JSON with the current device state
///   GET /{action}         - run an action, e.g. /next_eq
/// When a secret is configured it must be sent as "X-Secret" header or "?secret=" query parameter.
/// </summary>
public sealed class HttpRemote : IDisposable
{
    private readonly AppActions _actions;
    private readonly DeviceManager _manager;
    private readonly SynchronizationContext _ui;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public string? Error { get; private set; }
    public bool IsRunning => _listener != null;

    public HttpRemote(AppActions actions, DeviceManager manager, SynchronizationContext ui)
    {
        _actions = actions;
        _manager = manager;
        _ui = ui;
    }

    public void Apply()
    {
        Stop();
        Error = null;
        var config = Config.Current;
        if (!config.HttpEnabled) return;
        try
        {
            _listener = new TcpListener(config.HttpAllowLan ? IPAddress.Any : IPAddress.Loopback, config.HttpPort);
            _listener.Start();
            _cts = new CancellationTokenSource();
            _ = AcceptLoopAsync(_listener, _cts.Token);
            Log.Info($"HTTP remote control listening on port {config.HttpPort}");
        }
        catch (Exception e)
        {
            Error = e.Message;
            Log.Warn("HTTP server failed to start: " + e.Message);
            _listener = null;
        }
    }

    private void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { /* ignore */ }
        _listener = null;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(token); }
            catch { break; }
            _ = Task.Run(() => HandleClientAsync(client, token), token);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 5000;
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync(token);
                if (requestLine == null) return;
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(token)))
                {
                    int colon = line.IndexOf(':');
                    if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                }

                var parts = requestLine.Split(' ');
                if (parts.Length < 2)
                {
                    await WriteAsync(stream, 400, "application/json", "{\"error\":\"Bad request\"}");
                    return;
                }
                var target = parts[1];
                var path = target.Split('?')[0].Trim('/');
                var query = target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "";
                var (status, type, body) = await RouteAsync(parts[0], path, query, headers);
                await WriteAsync(stream, status, type, body);
            }
            catch (Exception e)
            {
                Log.Info("HTTP request failed: " + e.Message);
            }
        }
    }

    private async Task<(int, string, string)> RouteAsync(string method, string path, string query, Dictionary<string, string> headers)
    {
        var secret = Config.Current.HttpSecret;
        if (!string.IsNullOrEmpty(secret))
        {
            headers.TryGetValue("X-Secret", out var given);
            if (given == null)
            {
                foreach (var pair in query.Split('&'))
                    if (pair.StartsWith("secret=", StringComparison.Ordinal)) given = Uri.UnescapeDataString(pair[7..]);
            }
            if (given != secret) return (401, "application/json", "{\"error\":\"Unauthorized\"}");
        }
        if (method != "GET" && method != "POST") return (405, "application/json", "{\"error\":\"Method not allowed\"}");

        if (path == "") return (200, "text/html; charset=utf-8", IndexHtml());
        if (path == "list_shortcuts")
            return (200, "application/json", JsonSerializer.Serialize(_actions.All.Select(a => a.Id)));
        if (path == "state") return (200, "application/json", await OnUiAsync(StateJson));

        var action = _actions.Find(path);
        if (action == null) return (404, "application/json", "{\"error\":\"Not found\"}");
        var ok = await OnUiAsync(() => _actions.RunAsync(path));
        return ok ? (200, "application/json", "{\"result\":true}") : (500, "application/json", "{\"error\":\"Failed\"}");
    }

    private Task<T> OnUiAsync<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(_ =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception e) { tcs.SetException(e); }
        }, null);
        return tcs.Task;
    }

    private async Task<bool> OnUiAsync(Func<Task<bool>> func)
    {
        var task = await OnUiAsync<Task<bool>>(func);
        return await task;
    }

    private string StateJson()
    {
        var s = _manager.State;
        var eq = s?.Equalizer;
        var obj = new Dictionary<string, object?>
        {
            ["device"] = _manager.DeviceName,
            ["status"] = _manager.Status.ToString(),
            ["model"] = s?.ModelId,
            ["battery_left"] = s?.Left?.Percent,
            ["battery_right"] = s?.Right?.Percent,
            ["battery_case"] = s?.Case?.Percent,
            ["charging_left"] = s?.Left?.Charging,
            ["charging_right"] = s?.Right?.Charging,
            ["firmware_left"] = s?.FirmwareLeft,
            ["firmware_right"] = s?.FirmwareRight,
            ["serial"] = s?.Serial,
            ["eq_preset_id"] = eq?.PresetId,
            ["eq_preset"] = eq == null ? null : eq.PresetId == VSeries.CustomPresetId ? "Custom" : VSeries.FindPreset(eq.PresetId)?.Name,
            ["gaming_mode"] = s?.GamingMode,
            ["voice_prompt"] = s?.VoicePrompt,
            ["dual_connections"] = s?.DualConnectionsEnabled,
            ["dual_devices"] = s?.DualDevices.Select(d => new { name = d.Name, mac = d.MacString, connected = d.Connected }),
        };
        return JsonSerializer.Serialize(obj);
    }

    private string IndexHtml()
    {
        var buttons = string.Join("\n", _actions.All.Select(a =>
            $"<button onclick=\"run('{a.Id}')\">{WebUtility.HtmlEncode(a.Title)}</button>"));
        return $$"""
<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>OpenSoundcore</title>
<style>
body{font-family:Segoe UI,system-ui,sans-serif;max-width:640px;margin:24px auto;padding:0 12px;background:#111;color:#eee}
button{display:block;width:100%;margin:6px 0;padding:12px;border:0;border-radius:8px;background:#2d7ff9;color:#fff;font-size:15px;cursor:pointer}
pre{background:#1d1d1d;padding:12px;border-radius:8px;white-space:pre-wrap}
</style></head><body>
<h2>OpenSoundcore</h2>
{{buttons}}
<h3>State</h3><pre id="state">...</pre>
<script>
const secret=new URLSearchParams(location.search).get('secret')||'';
const q=secret?('?secret='+encodeURIComponent(secret)):'';
async function run(a){await fetch('/'+a+q);setTimeout(load,600);}
async function load(){const r=await fetch('/state'+q);document.getElementById('state').textContent=JSON.stringify(await r.json(),null,2);}
load();setInterval(load,5000);
</script></body></html>
""";
    }

    private static async Task WriteAsync(NetworkStream stream, int status, string type, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
        var header = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\n" +
                     "Access-Control-Allow-Origin: *\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
        await stream.WriteAsync(bytes);
    }

    public void Dispose() => Stop();
}
