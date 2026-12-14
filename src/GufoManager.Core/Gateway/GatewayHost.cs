using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GufoManager.Core.Mcp;

namespace GufoManager.Core.Gateway;

/// <summary>One request the Gateway passed on (or refused). No content: names, status and timings only.</summary>
/// <param name="ClientPort">The app's own TCP port, to find which program sent it.</param>
/// <param name="Asked">The model name the app sent ("" for none).</param>
/// <param name="ServedBy">The server that answered, or null when refused.</param>
public sealed record GatewayRecord(DateTime Time, int ClientPort, string Method, string Path, string Asked, string? Alias,
    string? ServedBy, string? Model, int Status, long Milliseconds, long? FirstByteMilliseconds, string? Error);

/// <summary>
/// 0.45.0: the Gateway. One OpenAI-compatible address on 127.0.0.1 that passes each request to the Gufo server
/// running the model it names (or an alias of the active task profile). The body passes unchanged, except the
/// "model" field, which is set to the name the server answers to. Answers stream back as they come. Each answer
/// says who answered in an X-Gufo-Served-By header. Nothing is stored.
/// </summary>
public sealed class GatewayHost : IDisposable
{
    public const int DefaultPort = 41100;
    /// <summary>Images and audio files can be large.</summary>
    public const int MaxBody = 100 << 20;
    public const string ServedByHeader = "X-Gufo-Served-By";

    private readonly Func<CancellationToken, Task<GatewaySnapshot>> _snapshot;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private int _inFlight;

    public int Port { get; private set; }
    /// <summary>Requests being answered now.</summary>
    public int InFlight => Volatile.Read(ref _inFlight);
    /// <summary>After each request (on a worker thread).</summary>
    public event Action<GatewayRecord>? Served;

    public static string Url(int port) => $"http://127.0.0.1:{port}/v1";

    public GatewayHost(int port, Func<CancellationToken, Task<GatewaySnapshot>> snapshot, HttpClient? http = null)
    {
        Port = port;
        _snapshot = snapshot;
        _ownsHttp = http is null;
        _http = http ?? new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
            { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>Starts listening; throws <see cref="SocketException"/> when the port is taken.</summary>
    public void Start()
    {
        _listener = new TcpListener(IPAddress.Loopback, Port);
        _listener.Server.ExclusiveAddressUse = true;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync(_cts.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            client.NoDelay = true;
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            var started = Stopwatch.StartNew();
            int clientPort = (client.Client.RemoteEndPoint as IPEndPoint)?.Port ?? 0;
            McpHttpHost.Head? head = null;
            // Kept out here so a failure later still records what was asked and which server was used.
            string asked = "";
            GatewayRoute? route = null;
            var progress = new Progress();
            NetworkStream? stream = null;
            try
            {
                stream = client.GetStream();
                var reader = new McpHttpHost.Reader(stream, MaxBody);
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                idle.CancelAfter(TimeSpan.FromSeconds(30));
                head = await reader.ReadHeadAsync(idle.Token);
                if (head is null) return;

                // Host and Origin first, before reading a body of up to 100 MB.
                if (Refusal(head, Port) is { } r)
                {
                    await WriteErrorAsync(stream, r.Status, r.Text, _cts.Token, "forbidden", null);
                    Record(clientPort, head, "", null, null, r.Status, started, null, r.Text);
                    return;
                }

                byte[] body;
                try { body = await reader.ReadBodyAsync(head, idle.Token); }
                catch (InvalidDataException e)
                {
                    await WriteErrorAsync(stream, e.Message.Contains("large", StringComparison.Ordinal) ? 413 : 400, e.Message, _cts.Token);
                    return;
                }

                // The app hanging up cancels the request to Gufo (we answer with Connection: close, so nothing more is read).
                using var call = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                _ = WatchHangUpAsync(stream, call);

                var path = head.Target.Split('?')[0];
                if (head.Method == "GET" && path is "/v1/models" or "/models")
                {
                    var list = GatewayRouter.ModelList(await _snapshot(call.Token));
                    await WriteAsync(stream, 200, "application/json", Encoding.UTF8.GetBytes(list), null, call.Token);
                    return;
                }

                var model = ModelOf(head, body);
                asked = model ?? "";
                route = GatewayRouter.Resolve(model, await _snapshot(call.Token));
                if (!route.Ok)
                {
                    await WriteErrorAsync(stream, route.Status, route.Error!, call.Token);
                    Record(clientPort, head, asked, route.Alias, null, route.Status, started, null, route.Error);
                    return;
                }

                Interlocked.Increment(ref _inFlight);
                try
                {
                    var (status, firstByte) = await ForwardAsync(stream, head, body, model, route, started, progress, call.Token);
                    Record(clientPort, head, asked, route.Alias, route.Server!.Name, status, started, firstByte, null, route.Model);
                }
                catch (HttpRequestException e) when (!progress.HeadSent)
                {
                    var text = $"{route.Server!.Name} didn't answer: {e.Message}";
                    await WriteErrorAsync(stream, 502, text, call.Token, "server_error", null);
                    Record(clientPort, head, asked, route.Alias, route.Server.Name, 502, started, null, text, route.Model);
                }
                catch (Exception e) when (e is HttpIOException or HttpRequestException && progress.HeadSent)
                {
                    // The server stopped while answering (it crashed or was stopped). The app sees the answer end
                    // without its last chunk; Recent requests says what happened.
                    Record(clientPort, head, asked, route.Alias, route.Server!.Name, 502, started, progress.FirstByte,
                        $"{route.Server.Name} stopped while answering.", route.Model);
                }
                finally { Interlocked.Decrement(ref _inFlight); }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or InvalidDataException or ObjectDisposedException)
            {
                if (head is not null && e is OperationCanceledException && !_cts.IsCancellationRequested)
                    Record(clientPort, head, asked, route?.Alias, route?.Server?.Name, 499, started, progress.FirstByte,
                        "The app hung up before the answer finished.", route?.Model);
            }
            catch (Exception e)
            {
                // Anything else (a bug): answer 500 if nothing was sent yet, and record it, rather than just closing.
                if (stream is not null && !progress.HeadSent)
                    try { await WriteErrorAsync(stream, 500, "Gufo Manager's Gateway failed: " + e.Message, _cts.Token, "server_error", null); }
                    catch (Exception w) when (w is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
                if (head is not null)
                    Record(clientPort, head, asked, route?.Alias, route?.Server?.Name, 500, started, null, "The Gateway failed: " + e.Message, route?.Model);
            }
        }
    }

    private static async Task WatchHangUpAsync(NetworkStream stream, CancellationTokenSource call)
    {
        try
        {
            var one = new byte[1];
            while (await stream.ReadAsync(one, call.Token) > 0) { }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or SocketException) { }
        try { call.Cancel(); } catch (ObjectDisposedException) { }
    }

    private void Record(int clientPort, McpHttpHost.Head h, string asked, string? alias, string? servedBy, int status, Stopwatch started,
        long? firstByte, string? error, string? model = null)
    {
        try
        {
            Served?.Invoke(new GatewayRecord(DateTime.Now, clientPort, h.Method, h.Target.Split('?')[0], asked, alias, servedBy, model,
                status, started.ElapsedMilliseconds, firstByte, error));
        }
        catch (Exception) { /* a listener's problem must never break a request */ }
    }

    /// <summary>
    /// Whether a request may go through: (status, message) to refuse it, null to handle it. Paths under /v1 only;
    /// Host must be this PC with this port; an Origin, if sent, must be a page on this PC.
    /// </summary>
    public static (int Status, string Text)? Refusal(McpHttpHost.Head h, int port)
    {
        var path = h.Target.Split('?')[0];
        if (!McpHttpHost.IsLocalHost(h["host"], port)) return (403, "Forbidden: wrong Host");
        if (h["origin"] is { } origin && !McpHttpHost.IsLocalOrigin(origin)) return (403, "Forbidden: requests from web pages aren't allowed");
        if (path != "/models" && !path.StartsWith("/v1/", StringComparison.Ordinal))
            return (404, "Not found: Gufo Manager's Gateway answers under /v1 (for example /v1/chat/completions)");
        return null;
    }

    /// <summary>The "model" the request names: a JSON body's field, or a form's "model" part; null when none.</summary>
    public static string? ModelOf(McpHttpHost.Head h, byte[] body)
    {
        if (body.Length == 0) return null;
        var type = h["content-type"] ?? "";
        if (type.Contains("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return Multipart.Find(body, Boundary(type)) is { } f ? Encoding.UTF8.GetString(body, f.Start, f.Length).Trim() : null;
        try
        {
            return JsonNode.Parse(body) is JsonObject o && o["model"] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? Boundary(string type) =>
        type.Split(';').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("boundary=", StringComparison.OrdinalIgnoreCase))?[9..].Trim('"');

    /// <summary>The body with its model set to <paramref name="model"/>; the same bytes when it already is, or isn't JSON or a form.</summary>
    public static byte[] WithModel(McpHttpHost.Head h, byte[] body, string model)
    {
        var type = h["content-type"] ?? "";
        if (type.Contains("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            if (Multipart.Find(body, Boundary(type)) is not { } f) return body;
            if (Encoding.UTF8.GetString(body, f.Start, f.Length).Trim() == model) return body;
            var value = Encoding.UTF8.GetBytes(model);
            var result = new byte[body.Length - f.Length + value.Length];
            Buffer.BlockCopy(body, 0, result, 0, f.Start);
            Buffer.BlockCopy(value, 0, result, f.Start, value.Length);
            Buffer.BlockCopy(body, f.Start + f.Length, result, f.Start + value.Length, body.Length - f.Start - f.Length);
            return result;
        }
        try
        {
            if (JsonNode.Parse(body) is not JsonObject o || (string?)o["model"] == model) return body;
            o["model"] = model;
            return Encoding.UTF8.GetBytes(o.ToJsonString(McpJson.Compact));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return body; }
    }

    private static readonly HashSet<string> NotPassedOn = new(StringComparer.OrdinalIgnoreCase)
    {
        "host", "content-length", "transfer-encoding", "connection", "keep-alive", "expect", "origin", "upgrade",
        "proxy-connection", "te", "trailer",
    };

    /// <summary>How far a forwarded answer got: whether its head went to the app, and when its first byte came.</summary>
    private sealed class Progress
    {
        public bool HeadSent;
        public long? FirstByte;
    }

    private async Task<(int Status, long? FirstByte)> ForwardAsync(NetworkStream stream, McpHttpHost.Head head, byte[] body, string? asked,
        GatewayRoute route, Stopwatch started, Progress progress, CancellationToken ct)
    {
        var target = route.Server!;
        var query = head.Target.Contains('?') ? head.Target[head.Target.IndexOf('?')..] : "";
        var rest = head.Target.Split('?')[0] is var p && p.StartsWith("/v1/", StringComparison.Ordinal) ? p[3..] : p;
        using var req = new HttpRequestMessage(new HttpMethod(head.Method), target.BaseUrl.TrimEnd('/') + rest + query);
        var send = asked is not null && route.Model is { } m && m != asked ? WithModel(head, body, m) : body;
        if (send.Length > 0 || head.Method is "POST" or "PUT" or "PATCH") req.Content = new ByteArrayContent(send);
        foreach (var (name, value) in head.Headers)
        {
            if (NotPassedOn.Contains(name)) continue;
            if (!req.Headers.TryAddWithoutValidation(name, value)) req.Content?.Headers.TryAddWithoutValidation(name, value);
        }

        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        long firstByte = started.ElapsedMilliseconds;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {(int)res.StatusCode} {res.ReasonPhrase ?? "OK"}\r\n");
        foreach (var (name, values) in res.Headers.Concat(res.Content.Headers))
            if (!NotPassedOn.Contains(name))
                foreach (var v in values) sb.Append(name).Append(": ").Append(v).Append("\r\n");
        sb.Append(ServedByHeader).Append(": ").Append(Ascii(target.Name)).Append(" (").Append(Ascii(route.Model ?? "")).Append(")\r\n");
        if (!res.Headers.Contains("Cache-Control")) sb.Append("Cache-Control: no-store\r\n");
        // HEAD, 204 and 304 answers have no body: no chunked framing (clients would misread the next bytes).
        int code = (int)res.StatusCode;
        bool noBody = head.Method == "HEAD" || code is 204 or 304 || code < 200;
        if (noBody)
        {
            if (head.Method == "HEAD" && res.Content.Headers.ContentLength is { } len) sb.Append(CultureInfo.InvariantCulture, $"Content-Length: {len}\r\n");
            sb.Append("Connection: close\r\n\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct);
            progress.HeadSent = true;
            await stream.FlushAsync(ct);
            return (code, firstByte);
        }
        sb.Append("Connection: close\r\nTransfer-Encoding: chunked\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct);
        progress.HeadSent = true;

        await using var from = await res.Content.ReadAsStreamAsync(ct);
        var buf = new byte[16384];
        int n;
        bool first = true;
        while ((n = await from.ReadAsync(buf, ct)) > 0)
        {
            if (first) { firstByte = started.ElapsedMilliseconds; progress.FirstByte = firstByte; first = false; }
            await stream.WriteAsync(Encoding.ASCII.GetBytes(n.ToString("x", CultureInfo.InvariantCulture) + "\r\n"), ct);
            await stream.WriteAsync(buf.AsMemory(0, n), ct);
            await stream.WriteAsync("\r\n"u8.ToArray(), ct);
            await stream.FlushAsync(ct);
        }
        await stream.WriteAsync("0\r\n\r\n"u8.ToArray(), ct);
        return ((int)res.StatusCode, firstByte);
    }

    private static string Ascii(string s) => new(s.Select(c => c is >= ' ' and <= '~' ? c : '?').ToArray());

    private static Task WriteErrorAsync(Stream s, int status, string message, CancellationToken ct,
        string type = "invalid_request_error", string? code = "model_not_found") =>
        WriteAsync(s, status, "application/json", Encoding.UTF8.GetBytes(GatewayRouter.ErrorBody(message, type, status is 404 or 503 ? code : null)), null, ct);

    private static async Task WriteAsync(Stream s, int status, string type, byte[] body, string? extra, CancellationToken ct)
    {
        var reason = status switch
        {
            200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 413 => "Content Too Large",
            502 => "Bad Gateway", 503 => "Service Unavailable", _ => "Error",
        };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n" +
                   $"Connection: close\r\nCache-Control: no-store\r\n{extra}\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        await s.WriteAsync(body, ct);
        await s.FlushAsync(ct);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { }
        if (_ownsHttp) _http.Dispose();
        _cts.Dispose();
    }
}

/// <summary>Finds the "model" part's value in a multipart/form-data body.</summary>
internal static class Multipart
{
    public static (int Start, int Length)? Find(byte[] body, string? boundary)
    {
        if (string.IsNullOrEmpty(boundary)) return null;
        var marker = Encoding.ASCII.GetBytes("--" + boundary);
        int at = 0;
        while ((at = IndexOf(body, marker, at)) >= 0)
        {
            int headStart = at + marker.Length;
            int headEnd = IndexOf(body, "\r\n\r\n"u8.ToArray(), headStart);
            if (headEnd < 0) return null;
            var partHead = Encoding.ASCII.GetString(body, headStart, headEnd - headStart);
            int valueStart = headEnd + 4;
            int next = IndexOf(body, Encoding.ASCII.GetBytes("\r\n--" + boundary), valueStart);
            if (next < 0) return null;
            if (partHead.Contains("name=\"model\"", StringComparison.OrdinalIgnoreCase) && !partHead.Contains("filename=", StringComparison.OrdinalIgnoreCase))
                return (valueStart, next - valueStart);
            at = next + 2;
        }
        return null;
    }

    private static int IndexOf(byte[] hay, byte[] needle, int from) =>
        from >= hay.Length ? -1 : hay.AsSpan(from).IndexOf(needle) is var i && i >= 0 ? i + from : -1;
}
