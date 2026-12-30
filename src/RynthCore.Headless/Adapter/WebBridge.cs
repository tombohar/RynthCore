// ============================================================================
//  WebBridge - RynthLink for a browser. A web page can't open the TCP socket SPEC.md describes, so this
//  listens for WebSockets on 127.0.0.1 and passes the same frames to this process's own AdapterServer.
//  Same job as RynthLink/tools/web-bridge/bridge.mjs, without Node. Two things it adds:
//
//   - the token: the page sends HELLO with an empty token and the bridge fills it in, so the page never
//     sees it and no web page can learn it;
//   - an Origin check: browsers let any page open a socket to localhost, so only the origins listed may.
//
//  Everything after HELLO is passed through byte for byte. One binary WebSocket message = a chunk of the
//  RynthLink byte stream (cut anywhere on the way in; whole writes on the way out).
// ============================================================================

using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace RynthCore.Headless.Adapter;

public sealed class WebBridge : IDisposable
{
    /// <summary>The port DreamWeave Web's client dials.</summary>
    public const int DefaultPort = 9191;
    /// <summary>The pages that may connect by default: DreamWeave Web, live and stage.</summary>
    public static readonly string[] DefaultOrigins =
    {
        "https://play.acdreamweave.com",
        "https://web-stage.acdreamweave.com",
    };

    private const byte HelloType = 0x01;
    private const int HelloMax = 64 * 1024;           // as the host: the first frame under 64 KiB ...
    private const int HelloTimeoutMs = 5000;          // ... and within 5 s
    private const int RequestMax = 8 * 1024;
    private const string WsGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    private readonly TcpListener _listener;
    private readonly HashSet<string> _origins;
    private readonly Func<(int Port, string Token)> _target;
    private readonly string? _datDir;
    private readonly bool _allowNoOrigin;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _stop = new();
    private int _clients;

    public int Port { get; }

    /// <param name="port">0 = any free port.</param>
    /// <param name="origins">Exact origins, e.g. https://play.example.com (no path, no trailing slash).</param>
    /// <param name="target">Where the host listens and its token, read when a page connects.</param>
    /// <param name="datDir">Filled into HELLO's datDir when the page sent none (a page can't know where the dats are).</param>
    public WebBridge(int port, IEnumerable<string> origins, Func<(int Port, string Token)> target, string? datDir = null,
        Action<string>? log = null, bool allowNoOrigin = false)
    {
        _origins = new HashSet<string>(origins.Select(o => o.TrimEnd('/')), StringComparer.OrdinalIgnoreCase);
        _target = target;
        _datDir = string.IsNullOrEmpty(datDir) ? null : datDir;
        _allowNoOrigin = allowNoOrigin;
        _log = log ?? (_ => { });
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start(16);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoop);
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            client.NoDelay = true;
            int id = Interlocked.Increment(ref _clients);
            try
            {
                NetworkStream stream = client.GetStream();
                using var handshakeTimeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                handshakeTimeout.CancelAfter(HelloTimeoutMs);
                if (!await Handshake(stream, handshakeTimeout.Token)) return;
                using WebSocket ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true });
                await Bridge(ws, id);
            }
            catch (Exception ex) when (ex is IOException or SocketException or WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                // A page that went away, or one that was too slow.
            }
            catch (Exception ex)
            {
                _log($"web client {id}: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    // ── HTTP upgrade ─────────────────────────────────────────────────────────────

    private async Task<bool> Handshake(NetworkStream stream, CancellationToken token)
    {
        var request = new List<byte>();
        var one = new byte[1];
        while (request.Count < RequestMax)
        {
            if (await stream.ReadAsync(one, token) == 0) return false;
            request.Add(one[0]);
            int n = request.Count;
            if (n >= 4 && request[n - 4] == '\r' && request[n - 3] == '\n' && request[n - 2] == '\r' && request[n - 1] == '\n') break;
        }
        string text = Encoding.ASCII.GetString(request.ToArray());
        string[] lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        if (lines.Length == 0 || !lines[0].StartsWith("GET ", StringComparison.Ordinal)
            || !headers.TryGetValue("Sec-WebSocket-Key", out string? key) || key.Length == 0
            || !(headers.TryGetValue("Upgrade", out string? up) && up.Equals("websocket", StringComparison.OrdinalIgnoreCase))
            || !(headers.TryGetValue("Connection", out string? conn) && conn.Contains("upgrade", StringComparison.OrdinalIgnoreCase))
            || !(headers.TryGetValue("Sec-WebSocket-Version", out string? ver) && ver == "13"))
        {
            await Refuse(stream, "400 Bad Request", token);
            return false;
        }
        // A page on another site can still open a socket to localhost; only the listed pages may.
        headers.TryGetValue("Origin", out string? origin);
        bool ok = origin != null ? _origins.Contains(origin.TrimEnd('/')) : _allowNoOrigin;
        if (!ok)
        {
            _log($"web page refused: origin {origin ?? "(none)"} is not on the list");
            await Refuse(stream, "403 Forbidden", token);
            return false;
        }
        // A DNS-rebinding page names its own host here; ours is the loopback address.
        if (headers.TryGetValue("Host", out string? host) && !IsLoopbackHost(host))
        {
            _log($"web page refused: host {host}");
            await Refuse(stream, "403 Forbidden", token);
            return false;
        }
        string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WsGuid)));
        byte[] reply = Encoding.ASCII.GetBytes(
            "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
            $"Sec-WebSocket-Accept: {accept}\r\n\r\n");
        await stream.WriteAsync(reply, token);
        return true;
    }

    private static bool IsLoopbackHost(string host)
    {
        int colon = host.LastIndexOf(':');
        string name = (colon > 0 && !host.EndsWith(']') ? host[..colon] : host).Trim('[', ']');
        return name.Equals("127.0.0.1", StringComparison.Ordinal) || name.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task Refuse(NetworkStream stream, string status, CancellationToken token)
    {
        try { await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), token); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { /* gone */ }
    }

    // ── One page <-> the host ────────────────────────────────────────────────────

    private async Task Bridge(WebSocket ws, int id)
    {
        var buffer = new byte[64 * 1024];
        var hello = new List<byte>();
        TcpClient? host = null;
        Task? toPage = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(HelloTimeoutMs);
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                WebSocketReceiveResult r = await ws.ReceiveAsync(buffer, host == null ? timeout.Token : _stop.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                if (r.MessageType != WebSocketMessageType.Binary)
                {
                    await ws.CloseOutputAsync(WebSocketCloseStatus.InvalidMessageType, "binary only", CancellationToken.None);
                    break;
                }
                if (host != null)
                {
                    await host.GetStream().WriteAsync(buffer.AsMemory(0, r.Count), _stop.Token);
                    continue;
                }

                hello.AddRange(buffer.AsSpan(0, r.Count).ToArray());
                if (hello.Count < 4) continue;
                uint len = BitConverter.ToUInt32(hello.GetRange(0, 4).ToArray(), 0);
                if (len < 1 || len > HelloMax)
                {
                    await ws.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, "bad hello", CancellationToken.None);
                    break;
                }
                if (hello.Count < 4 + len) continue;
                byte[] all = hello.ToArray();
                if (all[4] != HelloType)
                {
                    await ws.CloseOutputAsync(WebSocketCloseStatus.ProtocolError, "first frame must be HELLO", CancellationToken.None);
                    break;
                }
                JsonObject? json;
                try { json = JsonNode.Parse(all.AsSpan(5, (int)len - 1).ToArray()) as JsonObject; }
                catch (System.Text.Json.JsonException) { json = null; }
                if (json == null)
                {
                    await ws.CloseOutputAsync(WebSocketCloseStatus.ProtocolError, "bad hello json", CancellationToken.None);
                    break;
                }
                var (port, token) = _target();
                json["token"] = token;
                if (_datDir != null && string.IsNullOrEmpty((string?)json["datDir"])) json["datDir"] = _datDir;
                byte[] body = Encoding.UTF8.GetBytes(json.ToJsonString());
                var first = new byte[5 + body.Length];
                BitConverter.GetBytes((uint)(1 + body.Length)).CopyTo(first, 0);
                first[4] = HelloType;
                body.CopyTo(first, 5);

                host = new TcpClient { NoDelay = true };
                await host.ConnectAsync(IPAddress.Loopback, port, _stop.Token);
                NetworkStream hs = host.GetStream();
                await hs.WriteAsync(first, _stop.Token);
                int rest = all.Length - (4 + (int)len);
                if (rest > 0) await hs.WriteAsync(all.AsMemory(4 + (int)len, rest), _stop.Token);
                _log($"web client {id} linked: {(string?)json["client"] ?? "?"}, account {(string?)json["account"] ?? "?"}");
                toPage = PumpToPage(host, ws);
            }
        }
        finally
        {
            host?.Dispose();               // ends PumpToPage
            if (toPage != null) { try { await toPage; } catch (Exception) { /* closing */ } }
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); }
                catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException) { /* gone */ }
            }
        }
    }

    private async Task PumpToPage(TcpClient host, WebSocket ws)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            NetworkStream hs = host.GetStream();
            while (ws.State == WebSocketState.Open)
            {
                int n = await hs.ReadAsync(buffer, _stop.Token);
                if (n == 0) break;
                await ws.SendAsync(buffer.AsMemory(0, n), WebSocketMessageType.Binary, true, _stop.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            // The host or the page went away.
        }
        // The host ended or failed: ending the page's socket too, so its next connect starts clean.
        try { if (ws.State == WebSocketState.Open) await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "host ended", CancellationToken.None); }
        catch (Exception) { /* gone */ }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}
