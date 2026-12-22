using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GufoManager.Core.Mcp;

/// <summary>
/// The MCP endpoint at http://127.0.0.1:PORT/mcp (MCP's "Streamable HTTP", answering in plain JSON). It listens on
/// the loopback address only, so nothing outside this PC reaches it, and turns away requests whose Host isn't this
/// PC or whose Origin is a web page elsewhere (so a web site open in a browser can't call it). A small HTTP/1.1
/// server of its own: Windows' HttpListener would need administrator rights to listen on 127.0.0.1.
/// </summary>
public sealed class McpHttpHost : IDisposable
{
    public const string PathName = "/mcp";
    public const int MaxBody = 1 << 20;
    /// <summary>
    /// 0.59.4: at most this many connections are served at once (each listener counts its own). One more gets
    /// "503 busy" at once and is closed, so a local program can't tie up the listener or its memory.
    /// </summary>
    public const int MaxConnections = 32;
    private int _active;
    public static string Url(int port) => $"http://127.0.0.1:{port}{PathName}";

    private readonly Func<string, bool, CancellationToken, Task<string?>> _handle;
    private readonly Func<string?> _token;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;

    /// <summary>The port it listens on (the chosen one when started with 0).</summary>
    public int Port { get; private set; }

    public McpHttpHost(int port, Func<string, CancellationToken, Task<string?>> handle)
        : this(port, (text, _, ct) => handle(text, ct), () => null) { }

    /// <summary>
    /// 0.44.0: with the MCP token. <paramref name="token"/> gives the token the user asks for (null: none asked for);
    /// <paramref name="handle"/> is told whether the request brought it ("Authorization: Bearer ...").
    /// </summary>
    public McpHttpHost(int port, Func<string, bool, CancellationToken, Task<string?>> handle, Func<string?> token)
    {
        Port = port;
        _handle = handle;
        _token = token;
    }

    /// <summary>
    /// Whether a request brought the token: always true when none is asked for (null), never when one is asked for
    /// but there is none (""). Compared in constant time.
    /// </summary>
    public static bool Authorized(Head h, string? token)
    {
        if (token is null) return true;
        if (token.Length == 0) return false;
        var sent = h["authorization"] is { } a && a.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? a[7..].Trim() : "";
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(sent), Encoding.UTF8.GetBytes(token));
    }

    /// <summary>Starts listening; throws <see cref="SocketException"/> when the port is taken.</summary>
    public void Start()
    {
        _listener = new TcpListener(IPAddress.Loopback, Port);
        _listener.Server.ExclusiveAddressUse = true;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync(_listener, _cts.Token);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            if (Interlocked.Increment(ref _active) > MaxConnections)
            {
                Interlocked.Decrement(ref _active);
                _ = RefuseBusyAsync(client, "Busy: Gufo Manager's MCP endpoint is serving " + MaxConnections + " connections. Try again shortly.");
                continue;
            }
            _ = Task.Run(async () =>
            {
                try { await ServeAsync(client, ct); }
                finally { Interlocked.Decrement(ref _active); }
            }, CancellationToken.None);
        }
    }

    /// <summary>0.59.4: answers "503 busy" when <see cref="MaxConnections"/> are already being served, then closes.</summary>
    internal static async Task RefuseBusyAsync(TcpClient client, string text)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var body = Encoding.UTF8.GetBytes(text);
                var head = Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nContent-Type: text/plain; charset=utf-8\r\n" +
                    $"Content-Length: {body.Length}\r\nRetry-After: 1\r\nConnection: close\r\n\r\n");
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await stream.WriteAsync(head, cts.Token);
                await stream.WriteAsync(body, cts.Token);
                await DrainAsync(client, stream);
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    /// <summary>A parsed request head.</summary>
    public sealed record Head(string Method, string Target, Dictionary<string, string> Headers)
    {
        public string? this[string name] => Headers.TryGetValue(name, out var v) ? v : null;
    }

    /// <summary>
    /// Whether a request may go through: (status, message) to refuse it, null to handle it. Only POST to /mcp;
    /// Host must be this PC with this port; an Origin, if sent, must be a page on this PC.
    /// </summary>
    public static (int Status, string Text)? Refusal(Head h, int port)
    {
        var path = h.Target.Split('?')[0];
        if (path != PathName) return (404, "Not found: Gufo Manager's MCP endpoint is " + PathName);
        if (!IsLocalHost(h["host"], port)) return (403, "Forbidden: wrong Host");
        if (h["origin"] is { } origin && !IsLocalOrigin(origin)) return (403, "Forbidden: requests from web pages aren't allowed");
        if (h.Method != "POST") return (405, "Method not allowed: send MCP messages with POST");
        return null;
    }

    /// <summary>The Host and Origin names that mean this PC (a fixed list: headers name the address as typed).</summary>
    private static readonly string[] LocalNames = { "127.0.0.1", "localhost", "[::1]" };

    public static bool IsLocalHost(string? host, int port) =>
        host is not null && LocalNames.Any(n => string.Equals(host.Trim(), $"{n}:{port}", StringComparison.OrdinalIgnoreCase));

    public static bool IsLocalOrigin(string origin) =>
        Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var u) && (u.Scheme is "http" or "https") &&
        (LocalNames.Contains(u.Host, StringComparer.OrdinalIgnoreCase) || u.Host == "::1");

    /// <summary>The refusal text for a chunk size that isn't a size: answered with 400, not 413.</summary>
    private const string BadChunk = "Bad chunk size";

    private async Task ServeAsync(TcpClient client, CancellationToken appCt)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var reader = new Reader(stream);
                for (int n = 0; n < 1000; n++)
                {
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(appCt);
                    idle.CancelAfter(TimeSpan.FromSeconds(n == 0 ? 15 : 60));
                    var head = await reader.ReadHeadAsync(idle.Token);
                    if (head is null) return;
                    bool close = string.Equals(head["connection"], "close", StringComparison.OrdinalIgnoreCase);
                    // 0.65.3: Host, Origin, path and method first, so a refused request's body isn't kept.
                    if (Refusal(head, Port) is { } r)
                    {
                        bool hasBody = head["transfer-encoding"] is not null || head["content-length"] is { } l && l.Trim() != "0";
                        await WriteAsync(stream, r.Status, "text/plain", r.Text, close || hasBody, appCt, r.Status == 405 ? "Allow: POST\r\n" : "");
                        if (hasBody) await DrainAsync(client, stream);
                        if (close || hasBody) return;
                        continue;
                    }
                    byte[] body;
                    try { body = await reader.ReadBodyAsync(head, idle.Token); }
                    catch (InvalidDataException e)
                    {
                        // A body that can't be read is a bad request (400); one that's too large, 413.
                        await WriteAsync(stream, e.Message == BadChunk ? 400 : 413, "text/plain", e.Message, true, appCt);
                        await DrainAsync(client, stream);
                        return;
                    }
                    var answer = await _handle(Encoding.UTF8.GetString(body), Authorized(head, _token()), appCt);
                    if (answer is null) await WriteAsync(stream, 202, null, null, close, appCt);
                    else await WriteAsync(stream, 200, "application/json; charset=utf-8", answer, close, appCt);
                    if (close) return;
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or InvalidDataException or ObjectDisposedException) { }
        }
    }

    /// <summary>
    /// After refusing a request before its body was read (too large, or not allowed): stop sending, then read and drop what the client still sends (a few
    /// seconds at most), so closing doesn't reset the connection before the client has read the refusal.
    /// </summary>
    internal static async Task DrainAsync(TcpClient client, Stream stream)
    {
        try
        {
            client.Client.Shutdown(SocketShutdown.Send);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var buf = new byte[65536];
            long total = 0;
            while (total < 8L * MaxBody && await stream.ReadAsync(buf, cts.Token) is > 0 and var n) total += n;
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    private static readonly Dictionary<int, string> Reasons = new()
    {
        [200] = "OK", [202] = "Accepted", [400] = "Bad Request", [403] = "Forbidden", [404] = "Not Found",
        [405] = "Method Not Allowed", [413] = "Content Too Large",
    };

    private static async Task WriteAsync(Stream s, int status, string? type, string? text, bool close, CancellationToken ct, string extra = "")
    {
        var body = text is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(text);
        var head = $"HTTP/1.1 {status} {Reasons.GetValueOrDefault(status, "Error")}\r\n" +
                   (type is null ? "" : $"Content-Type: {type}\r\n") +
                   $"Content-Length: {body.Length}\r\nCache-Control: no-store\r\n{extra}" +
                   (close ? "Connection: close\r\n" : "") + "\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        if (body.Length > 0) await s.WriteAsync(body, ct);
        await s.FlushAsync(ct);
    }

    /// <summary>
    /// Reads HTTP/1.1 request heads and bodies (Content-Length or chunked) from a connection; also used by the
    /// Gateway (0.45.0) with a larger body limit.
    /// </summary>
    public sealed class Reader(Stream s, int maxBody = MaxBody)
    {
        private readonly byte[] _buf = new byte[16384];
        private int _start, _end;

        private async Task<bool> FillAsync(CancellationToken ct)
        {
            if (_start > 0) { Buffer.BlockCopy(_buf, _start, _buf, 0, _end - _start); _end -= _start; _start = 0; }
            if (_end == _buf.Length) throw new InvalidDataException("Request head too large");
            int n = await s.ReadAsync(_buf.AsMemory(_end), ct);
            if (n == 0) return false;
            _end += n;
            return true;
        }

        private async Task<string?> ReadLineAsync(CancellationToken ct)
        {
            while (true)
            {
                int i = Array.IndexOf(_buf, (byte)'\n', _start, _end - _start);
                if (i >= 0)
                {
                    var line = Encoding.ASCII.GetString(_buf, _start, i - _start).TrimEnd('\r');
                    _start = i + 1;
                    return line;
                }
                if (!await FillAsync(ct)) return null;
            }
        }

        public async Task<Head?> ReadHeadAsync(CancellationToken ct)
        {
            var first = await ReadLineAsync(ct);
            while (first is { Length: 0 }) first = await ReadLineAsync(ct);
            if (first is null) return null;
            var parts = first.Split(' ');
            if (parts.Length < 3) throw new InvalidDataException("Bad request line");
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int n = 0; ; n++)
            {
                var line = await ReadLineAsync(ct) ?? throw new IOException("Connection closed");
                if (line.Length == 0) break;
                if (n > 100) throw new InvalidDataException("Too many headers");
                int c = line.IndexOf(':');
                if (c <= 0) continue;
                headers[line[..c].Trim()] = line[(c + 1)..].Trim();
            }
            return new Head(parts[0].ToUpperInvariant(), parts[1], headers);
        }

        private async Task<byte[]> ReadExactAsync(int count, CancellationToken ct)
        {
            var result = new byte[count];
            int got = 0;
            while (got < count)
            {
                if (_start == _end && !await FillAsync(ct)) throw new IOException("Connection closed");
                int take = Math.Min(count - got, _end - _start);
                Buffer.BlockCopy(_buf, _start, result, got, take);
                _start += take; got += take;
            }
            return result;
        }

        /// <param name="limit">0.62.0 review: a smaller limit for this body (the Gateway's /mcp: 1 MB), checked while reading.</param>
        public async Task<byte[]> ReadBodyAsync(Head h, CancellationToken ct, int? limit = null)
        {
            if (h["transfer-encoding"] is { } te && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                using var ms = new MemoryStream();
                while (true)
                {
                    var sizeLine = await ReadLineAsync(ct) ?? throw new IOException("Connection closed");
                    // 0.34.1: a size that isn't hex, or doesn't fit, is a bad request rather than an unhandled error.
                    if (!int.TryParse(sizeLine.Split(';')[0].Trim(), System.Globalization.NumberStyles.AllowHexSpecifier,
                            System.Globalization.CultureInfo.InvariantCulture, out var size) || size < 0)
                        throw new InvalidDataException(BadChunk);
                    if (size == 0) { while ((await ReadLineAsync(ct))?.Length > 0) { } break; }
                    if (ms.Length + size > (limit ?? maxBody)) throw new InvalidDataException("Request too large");
                    ms.Write(await ReadExactAsync(size, ct));
                    await ReadLineAsync(ct);
                }
                return ms.ToArray();
            }
            if (!int.TryParse(h["content-length"], out var length) || length <= 0) return Array.Empty<byte>();
            if (length > (limit ?? maxBody)) throw new InvalidDataException("Request too large");
            return await ReadExactAsync(length, ct);
        }
    }
}
