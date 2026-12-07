using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace HortonSSH.Terminal;

/// <summary>
/// The VNC page (noVNC) runs in the tab's web view and speaks VNC over a WebSocket. This small server,
/// only on 127.0.0.1 and only for this tab, serves that page and turns its WebSocket into a plain TCP
/// connection to the VNC server (directly, or to the local end of an SSH tunnel).
/// Every address carries a random token, and the WebSocket must come from the page itself (Origin),
/// so other programs on this computer cannot use the bridge.
/// The page is served over http://127.0.0.1 because browsers give such pages a "secure context",
/// which noVNC needs for RealVNC's and Apple's encrypted logins.
/// </summary>
public sealed class VncBridge : IDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    readonly byte[] _page;
    readonly CancellationTokenSource _cts = new();
    WebSocket? _ws;
    Stream? _target;
    bool _disposed;

    /// <summary>Opens the connection to the VNC server. Set before the page connects.</summary>
    public Func<CancellationToken, Task<Stream>>? OpenTarget { get; set; }

    /// <summary>The VNC connection could not be opened, or broke (shown in the tab).</summary>
    public event Action<string>? TargetError;

    public VncBridge(string html)
    {
        _page = Encoding.UTF8.GetBytes(html);
        _listener.Start();
        _ = AcceptLoop();
    }

    int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public string PageUrl => $"http://127.0.0.1:{Port}/{_token}/";
    public string WsUrl => $"ws://127.0.0.1:{Port}/{_token}/ws";
    string Origin => $"http://127.0.0.1:{Port}";

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch { return; }
            _ = Handle(c);
        }
    }

    async Task Handle(TcpClient client)
    {
        using var _ = client;
        client.NoDelay = true;
        var stream = client.GetStream();
        try
        {
            using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            headerCts.CancelAfter(TimeSpan.FromSeconds(10));
            var (path, headers) = await ReadRequest(stream, headerCts.Token);
            headers.TryGetValue("origin", out var org);
            VncLog.Write($"bridge: request {(path ?? "(none)").Replace(_token, "<token>")} upgrade={headers.GetValueOrDefault("upgrade")} origin={org} (expected {Origin})");
            if (path == null) return;

            if (path == $"/{_token}/")
            {
                await Respond(stream, "200 OK", "text/html; charset=utf-8", _page);
                return;
            }
            if (path == $"/{_token}/ws"
                && headers.TryGetValue("upgrade", out var up) && up.Equals("websocket", StringComparison.OrdinalIgnoreCase)
                && headers.TryGetValue("sec-websocket-key", out var key)
                && headers.TryGetValue("origin", out var origin) && origin == Origin)
            {
                await Bridge(stream, key);
                return;
            }
            await Respond(stream, "404 Not Found", "text/plain", Encoding.ASCII.GetBytes("not found"));
        }
        catch (Exception ex) { VncLog.Write("bridge: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>Reads "GET /path HTTP/1.1" and the headers (byte by byte: nothing after them is taken).</summary>
    static async Task<(string? Path, Dictionary<string, string> Headers)> ReadRequest(Stream s, CancellationToken ct)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        var one = new byte[1];
        while (sb.Length < 16384)
        {
            if (await s.ReadAsync(one, ct) == 0) return (null, headers);
            sb.Append((char)one[0]);
            if (sb.Length >= 4 && sb[^1] == '\n' && sb[^2] == '\r' && sb[^3] == '\n' && sb[^4] == '\r') break;
        }
        var lines = sb.ToString().Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 3 || first[0] != "GET") return (null, headers);
        foreach (var l in lines.Skip(1))
        {
            var i = l.IndexOf(':');
            if (i > 0) headers[l[..i].Trim()] = l[(i + 1)..].Trim();
        }
        return (first[1], headers);
    }

    static async Task Respond(Stream s, string status, string type, byte[] body)
    {
        var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n" +
                   "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
        await s.WriteAsync(body);
        await s.FlushAsync();
    }

    async Task Bridge(NetworkStream stream, string key)
    {
        // Only one VNC connection per tab: a new one (reconnect) replaces the old.
        CloseCurrent();

        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
            $"Sec-WebSocket-Accept: {accept}\r\n\r\n"));
        var ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(30) });
        _ws = ws;

        Stream target;
        try
        {
            if (OpenTarget == null) throw new InvalidOperationException("no target");
            target = await OpenTarget(_cts.Token);
        }
        catch (Exception ex)
        {
            VncLog.Write("bridge: target failed: " + ex.Message);
            TargetError?.Invoke(ex.Message);
            try { await ws.CloseAsync(WebSocketCloseStatus.InternalServerError, "connect failed", CancellationToken.None); } catch { }
            return;
        }
        _target = target;

        using var pump = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var toServer = Task.Run(async () =>
        {
            var buf = new byte[64 * 1024];
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf.AsMemory(), pump.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    await target.WriteAsync(buf.AsMemory(0, r.Count), pump.Token);
                }
            }
            catch { }
        });
        var toPage = Task.Run(async () =>
        {
            var buf = new byte[64 * 1024];
            try
            {
                int n;
                while ((n = await target.ReadAsync(buf, pump.Token)) > 0)
                    await ws.SendAsync(buf.AsMemory(0, n), WebSocketMessageType.Binary, true, pump.Token);
            }
            catch { }
        });
        await Task.WhenAny(toServer, toPage);
        VncLog.Write($"bridge: connection ended (page side done={toServer.IsCompleted}, server side done={toPage.IsCompleted}, ws={ws.State})");
        pump.Cancel();
        try { target.Dispose(); } catch { }
        try { if (ws.State == WebSocketState.Open) await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
        if (ReferenceEquals(_ws, ws)) { _ws = null; _target = null; }
    }

    void CloseCurrent()
    {
        try { _target?.Dispose(); } catch { }
        try { _ws?.Abort(); } catch { }
        _target = null;
        _ws = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        CloseCurrent();
        try { _listener.Stop(); } catch { }
    }
}
