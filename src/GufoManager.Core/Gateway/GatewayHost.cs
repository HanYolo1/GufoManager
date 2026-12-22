using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GufoManager.Core.Mcp;
using GufoManager.Core.Util;

namespace GufoManager.Core.Gateway;

/// <summary>One request the Gateway passed on (or refused). No content: names, status and timings only.</summary>
/// <param name="ClientPort">The app's own TCP port, to find which program sent it.</param>
/// <param name="Asked">The model name the app sent ("" for none).</param>
/// <param name="ServedBy">The server that answered, or null when refused.</param>
public sealed record GatewayRecord(DateTime Time, int ClientPort, string Method, string Path, string Asked,
    string? ServedBy, string? Model, int Status, long Milliseconds, long? FirstByteMilliseconds, string? Error, string? ServerId = null, bool Started = false,
    string? From = null, string? ConnectionId = null, string? ConnectionName = null);

/// <summary>
/// 0.45.0: the Gateway. One OpenAI-compatible address on 127.0.0.1 that passes each request to the Gufo server
/// running the model it names (a setup's name, or a model's own name for its default setup). The body passes unchanged, except the
/// "model" field, which is set to the name the server answers to. Answers stream back as they come. Each answer
/// says who answered in an X-Gufo-Served-By header. Nothing is stored.
/// </summary>
public sealed class GatewayHost : IDisposable
{
    public const int DefaultPort = 41100;
    /// <summary>Images and audio files can be large.</summary>
    public const int MaxBody = 100 << 20;
    public const string ServedByHeader = "X-Gufo-Served-By";
    /// <summary>Security review (0.61.0): other devices get their own, smaller share, so they can't crowd out this PC's apps.</summary>
    public const int MaxRemoteConnections = 16;
    private int _active;

    // 0.62.0 review: wrong keys from one address: after 5 within a minute, that address is refused for a minute.
    private readonly Dictionary<string, (int Fails, DateTime Since, DateTime Until, string? Only)> _badKeys = new();
    public const int BadKeyLimit = 5;
    public const int MaxThrottled = 4096;

    /// <summary>0.62.1 review: what wrong keys are counted against: an IPv4 address, or an IPv6 address's /64 (one
    /// device can pick any address in its /64).</summary>
    public static string ThrottleKey(string address)
    {
        if (!IPAddress.TryParse(address, out var ip)) return address;
        ip = ip.Normalize();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();
        var b = ip.GetAddressBytes();
        Array.Clear(b, 8, 8);
        return new IPAddress(b) + "/64";
    }

    /// <summary>0.62.1 review: a full table drops what has expired, then the oldest that aren't blocked; addresses blocked
    /// now stay blocked. False when every entry is blocked (a new address is then refused).</summary>
    private bool MakeRoom(DateTime now)
    {
        foreach (var k in _badKeys.Where(kv => now >= kv.Value.Until && now - kv.Value.Since > BadKeyBlock).Select(kv => kv.Key).ToList())
            _badKeys.Remove(k);
        if (_badKeys.Count < MaxThrottled) return true;
        var oldest = _badKeys.Where(kv => now >= kv.Value.Until).OrderBy(kv => kv.Value.Since).Take(_badKeys.Count - MaxThrottled + 1).Select(kv => kv.Key).ToList();
        foreach (var k in oldest) _badKeys.Remove(k);
        return _badKeys.Count < MaxThrottled;
    }
    /// <summary>The clock for the throttle (tests move it).</summary>
    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;
    public static readonly TimeSpan BadKeyBlock = TimeSpan.FromMinutes(1);

    /// <summary>Whether this address is refused for now because of wrong keys; counts a wrong key when <paramref name="failed"/>,
    /// forgets the address on a right one (<paramref name="ok"/>). 0.65.3: only when every wrong key came from that same
    /// address: in an IPv6 /64 (a home network), another device's right key doesn't clear the count.</summary>
    public bool KeyThrottle(string address, bool failed = false, bool ok = false)
    {
        var exact = address;
        address = ThrottleKey(address);
        lock (_badKeys)
        {
            var now = Now();
            // 0.62.1 review: a table full of blocked addresses refuses new ones rather than letting them in uncounted.
            if (!_badKeys.TryGetValue(address, out var e) && _badKeys.Count >= MaxThrottled && !MakeRoom(now)) return true;
            if (now < e.Until) return true;                       // refused until the minute is up
            if (ok) { if (e.Only == exact) _badKeys.Remove(address); return false; }
            if (now - e.Since > BadKeyBlock) e = (0, now, default, null);  // older wrong keys are forgotten
            if (!failed) return false;
            e = (e.Fails + 1, e.Fails == 0 ? now : e.Since, default, e.Fails == 0 || e.Only == exact ? exact : null);
            if (e.Fails >= BadKeyLimit) e = (0, now, now + BadKeyBlock, null);
            if (!_badKeys.ContainsKey(address) && _badKeys.Count >= MaxThrottled && !MakeRoom(now)) return true;
            _badKeys[address] = e;
            return false;
        }
    }
    private int _remoteActive;
    private int _admitFailed;

    private readonly Func<CancellationToken, Task<GatewaySnapshot>> _snapshot;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private int _inFlight;

    public int Port { get; private set; }
    /// <summary>Requests being answered now.</summary>
    public int InFlight => Volatile.Read(ref _inFlight);

    private readonly object _useGate = new();
    private readonly Dictionary<string, int> _inUse = new(StringComparer.Ordinal);
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);

    /// <summary>Requests one server is answering through the Gateway now, by its id.</summary>
    public int InFlightFor(string id) { lock (_useGate) return _inUse.GetValueOrDefault(id); }

    /// <summary>
    /// Before a server is stopped automatically: true when it answers nothing, and from then on new requests for it wait
    /// until <see cref="Unhold"/>. So a request can't arrive between the check and the stop.
    /// </summary>
    public bool TryHold(string id)
    {
        lock (_useGate) return !_inUse.ContainsKey(id) && _held.Add(id);
    }

    /// <param name="stoppedFor">It was stopped to make room for this model: requests that waited are told so, rather than starting it again.</param>
    public void Unhold(string id, string? stoppedFor = null)
    {
        lock (_useGate)
        {
            _held.Remove(id);
            if (stoppedFor is null) _madeRoom.Remove(id); else _madeRoom[id] = (stoppedFor, Environment.TickCount64);
        }
    }

    private readonly Dictionary<string, (string For, long At)> _madeRoom = new(StringComparer.Ordinal);

    private string? MadeRoomFor(string id)
    {
        lock (_useGate) return !_held.Contains(id) && _madeRoom.TryGetValue(id, out var m) && Environment.TickCount64 - m.At < 5000 ? m.For : null;
    }

    private bool Enter(string? id)
    {
        if (id is null) return true;
        lock (_useGate)
        {
            if (_held.Contains(id)) return false;
            _inUse[id] = _inUse.GetValueOrDefault(id) + 1;
            return true;
        }
    }

    private void Leave(string? id)
    {
        if (id is null) return;
        lock (_useGate)
            if (_inUse.GetValueOrDefault(id) is > 1 and var n) _inUse[id] = n - 1; else _inUse.Remove(id);
    }

    /// <summary>Counts the request as the server's. While that server is being stopped, waits and looks again who answers.</summary>
    private async Task<GatewayRoute> EnterAsync(string? asked, GatewayRoute route, Func<Task<GatewaySnapshot>> snapshot, CancellationToken ct)
    {
        while (route.Ok && !Enter(route.Server!.Id))
        {
            var waitedFor = route.Server!;
            await Task.Delay(100, ct);
            if (waitedFor.Id is { } id && MadeRoomFor(id) is { } other)
                return GatewayRoute.Fail($"{waitedFor.Name} was just stopped to make room for {other}. Try again shortly.", 503);
            route = GatewayRouter.Resolve(asked, await snapshot());
        }
        return route;
    }
    /// <summary>
    /// 0.46.0: start on demand. Given a stopped server of the group and who asks, starts it and waits
    /// until it answers; returns null when it does, or why not. Null (the default): never start anything.
    /// </summary>
    public Func<GatewayServer, GatewayCaller, CancellationToken, Task<string?>>? StartOnDemand { get; set; }

    /// <summary>0.62.0: answers an MCP request from another device (null when there's nothing to send back): the body, the
    /// device's address, whether control tools are allowed (<see cref="NetworkAccess.McpControlInEffect"/>), and how it
    /// came ("MCP", or "REST" for a /gufo/v1 request turned into the same tool call).</summary>
    public Func<string, GatewayCaller, bool, string, CancellationToken, Task<string?>>? Mcp { get; set; }
    /// <summary>While a server starts, streaming requests get a comment line this often (so apps don't time out).</summary>
    public TimeSpan KeepAliveEvery { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>After each request (on a worker thread).</summary>
    public event Action<GatewayRecord>? Served;

    /// <summary>
    /// 0.61.0: other devices allowed in, or null for programs on this PC only. Set before <see cref="Start"/> to listen
    /// on the network; changing who is allowed later (another range, a new key) needs no restart.
    /// </summary>
    public NetworkAccess? Network { get => Volatile.Read(ref _network); set => Volatile.Write(ref _network, value); }
    private NetworkAccess? _network;
    /// <summary>Whether it listens on the network (it was started with <see cref="Network"/> set).</summary>
    public bool OnNetwork { get; private set; }

    /// <summary>
    /// The connections, each with its own key. Replacing the list ends what a removed, paused or re-keyed connection is
    /// still receiving; the others go on.
    /// </summary>
    public IReadOnlyList<Connection> Connections
    {
        get => Volatile.Read(ref _connections);
        set
        {
            var list = value.Select(c => c.Copy()).ToList();
            Volatile.Write(ref _connections, list);
            List<CancellationTokenSource> end;
            lock (_calls)
                end = _calls.Where(kv => !StillValid(kv.Value, list)).Select(kv => kv.Key).ToList();
            foreach (var c in end) try { c.Cancel(); } catch (ObjectDisposedException) { }
        }
    }
    private IReadOnlyList<Connection> _connections = Array.Empty<Connection>();
    private readonly Dictionary<CancellationTokenSource, Connection> _calls = new();

    /// <summary>Same key, not paused, and not narrowed since: a call that started with more rights ends.</summary>
    private static bool StillValid(Connection was, IReadOnlyList<Connection> now) =>
        now.FirstOrDefault(c => c.Id == was.Id) is { Paused: false, Approved: true } c && c.KeyHash == was.KeyHash
        && c.Level >= was.Level && c.Kind == was.Kind && c.OnlyFrom == was.OnlyFrom && (c.AllModels || (!was.AllModels && was.Groups.All(c.Groups.Contains)));

    /// <summary>Whether requests without a connection may start a stopped model; a connection's own permission decides for it.</summary>
    public bool OthersMayStart { get; set; } = true;

    /// <summary>A key was used for the first time: the user must approve it (on a worker thread; once a request).</summary>
    public event Action<Connection, string>? ApprovalNeeded;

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
        // 0.61.0: with other devices allowed, every address of this PC (IPv4 and IPv6); each request is checked below.
        OnNetwork = Network is not null;
        if (!OnNetwork) _listener = Listen(IPAddress.Loopback, false);
        else
        {
            // Security review: without IPv6 (turned off on the adapter or in Windows), IPv4 only, rather than not at all.
            try { _listener = Listen(IPAddress.IPv6Any, true); }
            catch (SocketException e) when (e.SocketErrorCode is not (SocketError.AddressAlreadyInUse or SocketError.AccessDenied))
            {
                _listener = Listen(IPAddress.Any, false);
            }
        }
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    private TcpListener Listen(IPAddress address, bool dual)
    {
        var l = new TcpListener(address, Port);
        try
        {
            if (dual) l.Server.DualMode = true;
            l.Server.ExclusiveAddressUse = true;
            l.Start();
            return l;
        }
        catch { l.Stop(); throw; }
    }

    /// <summary>"MCP tools/call list_models": what an MCP request asked, for Recent requests.</summary>
    public static string McpWhat(string body)
    {
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(body);
            if (node is System.Text.Json.Nodes.JsonArray) return "MCP (batch)";
            var method = (string?)node?["method"] ?? "";
            var tool = method == "tools/call" ? (string?)node?["params"]?["name"] : null;
            return tool is null ? $"MCP {method}" : $"MCP {method} {tool}";
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException) { return "MCP"; }
    }

    /// <summary>The local address it listens on (for tests and the page).</summary>
    public IPEndPoint? Endpoint => _listener?.LocalEndpoint as IPEndPoint;

    /// <summary>What to do with a new connection, before anything is read from it.</summary>
    public enum Admission { Local, Remote, NotAllowed, Busy }

    /// <summary>
    /// Security review (0.61.0): another device whose address isn't allowed is turned away at once, holding no slot;
    /// one that is allowed takes one of <see cref="MaxRemoteConnections"/>, apart from this PC's.
    /// </summary>
    public Admission Admit(IPAddress? address)
    {
        address = address?.Normalize();
        // Security review (N3): on the network, a connection whose address can't be told is refused, not taken as this PC's.
        if (address is null && (OnNetwork || Network is not null)) return Admission.NotAllowed;
        bool local = address is null || IPAddress.IsLoopback(address);
        if (!local && Network?.Allows(address) != true) return Admission.NotAllowed;
        if (Interlocked.Increment(ref _active) > McpHttpHost.MaxConnections) { Interlocked.Decrement(ref _active); return Admission.Busy; }
        if (local) return Admission.Local;
        if (Interlocked.Increment(ref _remoteActive) > MaxRemoteConnections)
        {
            Interlocked.Decrement(ref _remoteActive); Interlocked.Decrement(ref _active);
            return Admission.Busy;
        }
        return Admission.Remote;
    }

    /// <summary>Gives back the slot <see cref="Admit"/> took.</summary>
    public void Release(Admission a)
    {
        if (a is Admission.Local or Admission.Remote) Interlocked.Decrement(ref _active);
        if (a == Admission.Remote) Interlocked.Decrement(ref _remoteActive);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync(_cts.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            client.NoDelay = true;
            IPEndPoint? remote = null;
            Admission admission;
            string why = "isn't on a network the Gateway accepts";
            try
            {
                remote = client.Client.RemoteEndPoint as IPEndPoint;
                admission = Admit(remote?.Address);
            }
            catch (Exception e)
            {
                // Security review (N2): an unexpected adapter or Windows error refuses this connection only; the Gateway keeps
                // serving this PC's apps. Recorded once, so a repeating error doesn't flood Recent requests.
                admission = Admission.NotAllowed;
                if (Interlocked.Exchange(ref _admitFailed, 1) == 0) why = "couldn't be checked: " + e.Message;
            }
            if (admission == Admission.NotAllowed)
            {
                // Closed at once, nothing read; Recent requests and Activity count it.
                var from = remote is null ? "unknown address" : remote.Address.Normalize().ToString();
                try { client.Client.LingerState = new LingerOption(true, 0); } catch (Exception) { }
                client.Dispose();
                try
                {
                    Served?.Invoke(new GatewayRecord(DateTime.Now, remote?.Port ?? 0, "", "(connection)", "", null, null, 403, 0, null,
                        $"{from} {why}", From: from));
                }
                catch (Exception) { /* a listener's problem must never break the Gateway */ }
                continue;
            }
            // 0.59.4: at most McpHttpHost.MaxConnections requests at once (other devices: MaxRemoteConnections); one more is told it's busy.
            if (admission == Admission.Busy)
            {
                _ = McpHttpHost.RefuseBusyAsync(client, "Busy: Gufo Manager's Gateway is answering as many requests as it takes. Try again shortly.");
                continue;
            }
            _ = Task.Run(async () =>
            {
                try { await ServeAsync(client); }
                finally { Release(admission); }
            });
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            var clock = Stopwatch.StartNew();
            var remote = client.Client.RemoteEndPoint as IPEndPoint;
            int clientPort = remote?.Port ?? 0;
            // 0.61.0: another device's address ("192.168.1.31"); null for a program on this PC.
            var address = remote?.Address.Normalize();
            string? from = address is null || IPAddress.IsLoopback(address) ? null : address.ToString();
            McpHttpHost.Head? head = null;
            // Kept out here so a failure later still records what was asked and which server was used.
            string? asked = null;
            GatewayRoute? route = null;
            bool started = false;
            Connection? connection = null;
            var caller = new GatewayCaller(clientPort, from, null);
            CancellationTokenSource? mine = null;
            string? entered = null;   // the server this request counts for (EnterAsync), given back below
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

                // Host and Origin first, before reading a body of up to 100 MB. 0.61.0: another device also needs an
                // allowed address and, when one is asked for, the key.
                if (from is not null && KeyThrottle(from))
                {
                    const string slow = "Too many requests: wrong keys from this device. Wait a minute, then send the Gateway's key.";
                    await WriteErrorAsync(stream, 429, slow, _cts.Token, "rate_limit_error", null);
                    Record(caller, head, "", null, 429, clock, null, slow);
                    return;
                }
                // A connection's own key says who it is. An unused key that ran out counts as unknown.
                connection = ConnectionStore.Find(Connections, Keys.Sent(head["authorization"], head["x-api-key"]));
                if (connection is not null && (connection.Expired(Now()) || !connection.UsableFrom(from is null ? null : address))) connection = null;
                caller = new GatewayCaller(clientPort, from, connection);
                var refusal = from is null ? Refusal(head, Port) ?? OldKeyRefusal(head, connection) ?? (connection is null ? null : ConnectionRefusal(connection)) : RemoteRefusal(head, Port, address!, Network, connection);
                if (from is not null && refusal is not { Status: 403 }) KeyThrottle(from, failed: refusal is { Status: 401 }, ok: refusal is null || refusal.Value.Status != 401);
                if (refusal is { } r)
                {
                    // Only a request that would otherwise be let in asks the user: the network, Host and Origin were fine.
                    if (connection is { Approved: false, Paused: false } && ConnectionRefusal(connection) == refusal)
                        try { ApprovalNeeded?.Invoke(connection, from ?? "this PC"); } catch (Exception) { }
                    await WriteErrorAsync(stream, r.Status, r.Text, _cts.Token, r.Status == 401 ? "authentication_error" : "forbidden", null);
                    Record(caller, head, "", null, r.Status, clock, null, r.Text);
                    return;
                }

                byte[] body;
                // 0.62.0 review: MCP bodies are limited to 1 MB while reading, not after reading up to 100 MB.
                bool mcpPath = head.Target.Split('?')[0] is "/mcp" || head.Target.StartsWith("/gufo/", StringComparison.Ordinal);
                try { body = await reader.ReadBodyAsync(head, idle.Token, mcpPath ? McpHttpHost.MaxBody : null); }
                catch (InvalidDataException e)
                {
                    await WriteErrorAsync(stream, e.Message.Contains("large", StringComparison.Ordinal) ? 413 : 400, e.Message, _cts.Token);
                    return;
                }

                // The app hanging up cancels the request to Gufo (we answer with Connection: close, so nothing more is read).
                using var call = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                _ = WatchHangUpAsync(stream, call);
                if (connection is not null)
                {
                    lock (_calls) _calls[call] = connection;
                    mine = call;
                    // Removed or changed while its body was being read: checked again now that the call can be ended.
                    if (!StillValid(connection, Connections)) return;
                }
                async Task<GatewaySnapshot> Seen()
                {
                    var all = await _snapshot(call.Token);
                    return connection is null ? all with { StartAllowed = OthersMayStart } : all.For(connection);
                }

                var path = head.Target.Split('?')[0];
                if (path == "/mcp")
                {
                    // 0.62.0: other devices (RemoteRefusal let them through) and connections; other programs here have the MCP endpoint itself.
                    if ((from is null && connection is null) || Mcp is null)
                    {
                        await WriteErrorAsync(stream, 404, "Not found: without a connection's key, programs on this PC use Gufo Manager's MCP endpoint (Connect, On this PC).", call.Token);
                        Record(caller, head, "", null, 404, clock, null, "MCP here needs a connection's key");
                        return;
                    }
                    if (head.Method != "POST")
                    {
                        await WriteErrorAsync(stream, 405, "Method not allowed: send MCP requests with POST", call.Token);
                        return;
                    }
                    var text = Encoding.UTF8.GetString(body);
                    var answer = await Mcp(text, caller, MayControl(connection), "MCP", call.Token);
                    if (answer is null) await WriteAsync(stream, 202, "application/json", Array.Empty<byte>(), null, call.Token);
                    else await WriteAsync(stream, 200, "application/json", Encoding.UTF8.GetBytes(answer), null, call.Token);
                    Record(caller, head, McpWhat(text), "Gufo Manager (MCP)", answer is null ? 202 : 200, clock, null, null);
                    return;
                }
                if (path.StartsWith("/gufo/", StringComparison.Ordinal))
                {
                    // REST for other devices only (RemoteRefusal let it through): the same MCP tool call, gates and Activity.
                    if (from is null || Mcp is null || RestTool(head.Method, path) is not { } rest)
                    {
                        await WriteErrorAsync(stream, 404, "Not found: the REST API is for other devices; programs on this PC use Gufo Manager's MCP endpoint.", call.Token);
                        Record(caller, head, "", null, 404, clock, null, "REST is for other devices here");
                        return;
                    }
                    if (RestArguments(rest.Arguments, rest.Body, body, out var bodyError) is not { } restArgs)
                    {
                        await WriteErrorAsync(stream, 400, bodyError!, call.Token);
                        Record(caller, head, $"REST {head.Method} {path}", null, 400, clock, null, bodyError);
                        return;
                    }
                    var rpc = new System.Text.Json.Nodes.JsonObject
                    {
                        ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
                        ["params"] = new System.Text.Json.Nodes.JsonObject { ["name"] = rest.Tool, ["arguments"] = restArgs },
                    }.ToJsonString(McpJson.Compact);
                    var (status, json, why) = RestAnswer(await Mcp(rpc, caller, MayControl(connection), "REST", call.Token));
                    await WriteAsync(stream, status, "application/json", Encoding.UTF8.GetBytes(json), null, call.Token);
                    Record(caller, head, $"REST {head.Method} {path}", "Gufo Manager (REST)", status, clock, null, why);
                    return;
                }
                if (head.Method == "GET" && path is "/v1/models" or "/models")
                {
                    // 0.61.0: with start on demand, stopped models it can start are listed too, so apps (a phone's) can pick them.
                    var seen = await Seen();
                    var list = GatewayRouter.ModelList(seen, StartOnDemand is not null && seen.StartAllowed);
                    await WriteAsync(stream, 200, "application/json", Encoding.UTF8.GetBytes(list), null, call.Token);
                    return;
                }

                asked = ModelOf(head, body);
                var view = await Seen();
                route = await EnterAsync(asked, GatewayRouter.Resolve(asked, view), Seen, call.Token);
                if (route.Ok) entered = route.Server!.Id;
                if (!route.Ok && route.Startable is { } wanted && view.StartAllowed && StartOnDemand is { } start)
                {
                    // Start it for the app. A streaming request gets its answer's head now and comment lines while it loads.
                    bool sent = progress.HeadSent = IsStream(head, body);
                    if (sent) await WriteHeadAsync(stream, 200, "text/event-stream", wanted.Name, wanted.ServedModel.Length > 0 ? wanted.ServedModel : wanted.ConfiguredModel, call.Token);
                    var starting = start(wanted, caller, call.Token);
                    while (sent && await Task.WhenAny(starting, Task.Delay(KeepAliveEvery, call.Token)) != starting)
                        await WriteChunkAsync(stream, Encoding.UTF8.GetBytes($": Gufo Manager is starting {Ascii(wanted.Name)} for this request\n\n"), call.Token);
                    var why = await starting;
                    route = why is null ? await EnterAsync(asked, GatewayRouter.Resolve(asked, await Seen()), Seen, call.Token) : GatewayRoute.Fail(why, 503);
                    if (route.Ok) entered = route.Server!.Id;
                    started = route.Ok;
                    if (!route.Ok && sent)
                    {
                        await WriteChunkAsync(stream, Encoding.UTF8.GetBytes("data: " + GatewayRouter.ErrorBody(ErrorFor(caller.Label, asked, route), "server_error", null) + "\n\n"), call.Token);
                        await stream.WriteAsync("0\r\n\r\n"u8.ToArray(), call.Token);
                        Record(caller, head, asked ?? "", wanted.Name, 503, clock, null, route.Error, null, wanted.Id);
                        return;
                    }
                }
                if (!route.Ok)
                {
                    await WriteErrorAsync(stream, route.Status, ErrorFor(caller.Label, asked, route), call.Token);
                    Record(caller, head, asked ?? "", null, route.Status, clock, null, route.Error);
                    return;
                }

                Interlocked.Increment(ref _inFlight);
                try
                {
                    var (status, firstByte) = await ForwardAsync(stream, head, body, asked, route, clock, progress, call.Token);
                    Record(caller, head, asked ?? "", route.Server!.Name, status, clock, firstByte, null, route.Model, route.Server.Id, started);
                }
                catch (Exception e) when (e is HttpIOException or HttpRequestException && progress.Answering)
                {
                    // The server stopped while answering (it crashed or was stopped). The app sees the answer end
                    // without its last chunk; Recent requests says what happened.
                    Record(caller, head, asked ?? "", route.Server!.Name, 502, clock, progress.FirstByte,
                        $"{route.Server.Name} stopped while answering.", route.Model, route.Server.Id, started);
                }
                catch (HttpRequestException e)
                {
                    var detail = $"{route.Server!.Name} didn't answer: {e.Message}";
                    var text = from is null ? detail : $"{route.Server.Name} didn't answer.";   // no details for other devices
                    if (progress.HeadSent)
                    {
                        await WriteChunkAsync(stream, Encoding.UTF8.GetBytes("data: " + GatewayRouter.ErrorBody(text, "server_error", null) + "\n\n"), call.Token);
                        await stream.WriteAsync("0\r\n\r\n"u8.ToArray(), call.Token);
                    }
                    else await WriteErrorAsync(stream, 502, text, call.Token, "server_error", null);
                    Record(caller, head, asked ?? "", route.Server.Name, 502, clock, null, detail, route.Model, route.Server.Id, started);
                }
                finally { Interlocked.Decrement(ref _inFlight); }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or InvalidDataException or ObjectDisposedException)
            {
                if (head is not null && e is OperationCanceledException && !_cts.IsCancellationRequested)
                    Record(caller, head, asked ?? "", route?.Server?.Name, 499, clock, progress.FirstByte,
                        "The app hung up before the answer finished.", route?.Model, route?.Server?.Id, started);
            }
            catch (Exception e)
            {
                // Anything else (a bug): answer 500 if nothing was sent yet, and record it, rather than just closing.
                // Security review: another device gets no details (paths, internals); they go to Recent requests here.
                if (stream is not null && !progress.HeadSent)
                    try { await WriteErrorAsync(stream, 500, from is null ? "Gufo Manager's Gateway failed: " + e.Message : "Gufo Manager's Gateway failed. Details are on the PC running it.", _cts.Token, "server_error", null); }
                    catch (Exception w) when (w is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
                if (head is not null)
                    Record(caller, head, asked ?? "", route?.Server?.Name, 500, clock, null, "The Gateway failed: " + e.Message, route?.Model);
            }
            finally
            {
                Leave(entered);
                if (mine is not null) lock (_calls) _calls.Remove(mine);
            }
        }
    }

    /// <summary>Starting and stopping through the tools: by the connection's own permission, else as set for existing devices.</summary>
    private bool MayControl(Connection? c) => c?.MayStart ?? Network?.McpControlInEffect == true;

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

    private void Record(GatewayCaller by, McpHttpHost.Head h, string asked, string? servedBy, int status, Stopwatch clock,
        long? firstByte, string? error, string? model = null, string? serverId = null, bool started = false)
    {
        try
        {
            // Manage review M-L1: what the caller sent (its path, the model it asked for) without hidden characters, and cut.
            Served?.Invoke(new GatewayRecord(DateTime.Now, by.Port, SafeText.Line(h.Method, 16), SafeText.Line(h.Target.Split('?')[0], 200), SafeText.Line(asked, 200),
                servedBy, model, status, clock.ElapsedMilliseconds, firstByte, error is null ? null : SafeText.Line(error, 2000), serverId, started, by.From, by.Connection?.Id, by.Connection?.Name));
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
        if (path != "/models" && path != "/mcp" && !path.StartsWith("/v1/", StringComparison.Ordinal))
            return (404, "Not found: Gufo Manager's Gateway answers under /v1 (for example /v1/chat/completions)");
        return null;
    }

    /// <summary>Hash of the shared key ("Existing devices"); programs here may still send it.</summary>
    public string? SharedKeyHash { get; set; }

    /// <summary>
    /// A program on this PC that sends one of Gufo Manager's keys nobody has any more: a removed connection. Without this
    /// it would go on as a program without a key.
    /// </summary>
    private (int Status, string Text)? OldKeyRefusal(McpHttpHost.Head h, Connection? connection) =>
        connection is null && Keys.Sent(h["authorization"], h["x-api-key"]) is { } sent && sent.StartsWith("gm-", StringComparison.Ordinal)
            && !Keys.Matches(sent, SharedKeyHash) && !Keys.Matches(sent, Network?.KeyHash)
            ? (401, "Unauthorized: this key isn't in use any more. Make a new one on Gufo Manager's Connect page.") : null;

    /// <summary>
    /// 0.61.0: the same checks for a request from another device: its address must be in an allowed network, the key
    /// sent when one is asked for, Host this PC (an address, or its name with any suffix such as .local or a VPN's
    /// domain) with this port, and no web page's Origin (a page on that device could otherwise use the models).
    /// </summary>
    public static (int Status, string Text)? RemoteRefusal(McpHttpHost.Head h, int port, IPAddress address, NetworkAccess? network, Connection? connection = null)
    {
        if (network is not null && network.IsBlocked(address))
            return (403, "Forbidden: this device is blocked on Gufo Manager's Connect > Other devices.");
        if (network is null || !network.Allows(address))
            return (403, $"Forbidden: {address} isn't on a network Gufo Manager's Gateway accepts. Add it on the Connect page, under Other devices.");
        if (!IsThisPcHost(h["host"], port)) return (403, "Forbidden: wrong Host");
        // Security review: refuses requests web pages send (fetch, forms: Origin and/or Sec-Fetch-*). An http:// address
        // typed into a browser arrives without either and gets the key check like any app; that's acceptable only
        // because GET answers here (/v1/models) change nothing and a page can't read them. Keep GET side-effect free.
        if (h["origin"] is not null || h.Headers.Keys.Any(k => k.StartsWith("sec-fetch-", StringComparison.OrdinalIgnoreCase)))
            return (403, "Forbidden: requests from web pages aren't allowed");
        if (connection is null && !network.KeyOk(h["authorization"], h["x-api-key"]))
            return (401, "Unauthorized: send this device's key as the API key (Gufo Manager's Connect page makes one).");
        if (connection is not null && ConnectionRefusal(connection) is { } no) return no;
        var path = h.Target.Split('?')[0];
        if (path.StartsWith("/gufo/", StringComparison.Ordinal))
            return connection is null && !network.RestInEffect
                    ? (404, "Not found: the REST API for other devices is off. It can be turned on on the Connect page, under Other devices.")
                : RestMethods(path) is not { Count: > 0 } methods ? (404, "Not found: see Gufo Manager's guide (Gateway, Other devices) for the REST API's paths.")
                : !methods.Contains(h.Method) ? (405, $"Method not allowed: send {string.Join(" or ", methods)}")
                : null;
        if (path == "/mcp")
            return connection is null && !network.Mcp ? (404, "Not found: MCP for other devices is off. It can be turned on on the Connect page, under Other devices.")
                : h.Method != "POST" ? (405, "Method not allowed: send MCP requests with POST")
                : null;
        if (path != "/models" && !path.StartsWith("/v1/", StringComparison.Ordinal))
            return (404, "Not found: Gufo Manager's Gateway answers under /v1 (for example /v1/chat/completions)");
        return null;
    }

    /// <summary>Whether a request's key header is meant for the Gateway: there are keys here, or it looks like one of its own.</summary>
    private bool KeepsKeys(string value) => Network?.KeyHash is not null || Connections.Count > 0 || value.Contains("gm-", StringComparison.Ordinal);

    /// <summary>Why a known connection's request is refused now: paused, or not approved yet. Null when it may go on.</summary>
    public static (int Status, string Text)? ConnectionRefusal(Connection c) =>
        c.Paused ? (403, "Forbidden: this connection is paused in Gufo Manager.")
        : !c.Approved ? (403, "Waiting for approval: open Gufo Manager on the PC and allow this connection on the Connect page, then try again.")
        : null;

    /// <summary>
    /// The REST API (for other devices), each route an MCP tool: GET /gufo/v1/models and /gufo/v1/groups; POST
    /// /gufo/v1/models/{name}/start and /stop; POST /gufo/v1/groups/{name}/switch; and, behind their own switch, POST
    /// /gufo/v1/groups, PATCH and DELETE /gufo/v1/groups/{name}, POST /gufo/v1/setups, PATCH and DELETE
    /// /gufo/v1/setups/{name}, POST /gufo/v1/setups/{name}/default; and for connections that may run tasks, GET and POST
    /// /gufo/v1/tasks, GET /gufo/v1/task-choices, POST /gufo/v1/tasks/{id}/stop. A name is one path segment, percent-decoded (a setup's
    /// name, a model's name, or a group's name or id: the same rule as MCP). Body: the tool's other arguments (JSON).
    /// </summary>
    private static List<(string Method, string Tool, JsonObject Arguments, bool Body)> RestRoutes(string path)
    {
        var routes = new List<(string, string, JsonObject, bool)>();
        var parts = path.Split('/');
        if (parts.Length < 4 || parts[0] != "" || parts[1] != "gufo" || parts[2] != "v1") return routes;
        if (parts.Length == 4)
        {
            if (parts[3] == "models") routes.Add(("GET", "list_models", new(), false));
            if (parts[3] == "groups") { routes.Add(("GET", "list_groups", new(), false)); routes.Add(("POST", "create_group", new(), true)); }
            if (parts[3] == "setups") routes.Add(("POST", "add_setup", new(), true));
            if (parts[3] == "tasks") { routes.Add(("GET", "list_tasks", new(), false)); routes.Add(("POST", "start_task", new(), true)); }
            if (parts[3] == "task-choices") routes.Add(("GET", "task_choices", new(), false));
            return routes;
        }
        if (parts.Length is not (5 or 6)) return routes;
        var name = Uri.UnescapeDataString(parts[4]).Trim();
        // Review L2: no control characters, bidi overrides or other format characters, or line and paragraph separators.
        if (name.Length is 0 or > 200 || SafeText.HasHidden(name))
            return routes;
        JsonObject One(string key) => new() { [key] = name };
        if (parts.Length == 5)
        {
            if (parts[3] == "groups") { routes.Add(("PATCH", "edit_group", One("group"), true)); routes.Add(("DELETE", "delete_group", One("group"), false)); }
            if (parts[3] == "setups") { routes.Add(("PATCH", "edit_setup", One("setup"), true)); routes.Add(("DELETE", "delete_setup", One("setup"), false)); }
            return routes;
        }
        switch (parts[3], parts[5])
        {
            case ("tasks", "stop"): routes.Add(("POST", "stop_task", One("id"), false)); break;
            case ("models", "start"): routes.Add(("POST", "start_model", One("name"), false)); break;
            case ("models", "stop"): routes.Add(("POST", "stop_model", One("name"), false)); break;
            case ("groups", "switch"): routes.Add(("POST", "switch_group", One("group"), false)); break;
            case ("setups", "default"): routes.Add(("POST", "set_default_setup", One("setup"), false)); break;
        }
        return routes;
    }

    /// <summary>The methods a REST path takes (empty: no such path).</summary>
    public static IReadOnlyList<string> RestMethods(string path) => RestRoutes(path).Select(r => r.Method).ToList();

    /// <summary>The MCP tool a REST request is, with the arguments from its path, and whether it takes a JSON body. Null: no such route.</summary>
    public static (string Method, string Tool, JsonObject Arguments, bool Body)? RestTool(string method, string path) =>
        RestRoutes(path).Where(r => r.Method == method).Select(r => ((string, string, JsonObject, bool)?)r).FirstOrDefault();

    /// <summary>
    /// The arguments of a REST request: its path's, plus a JSON object body's other keys (the path's can't be replaced).
    /// Null with an error when the body isn't a JSON object.
    /// </summary>
    public static JsonObject? RestArguments(JsonObject fromPath, bool takesBody, byte[] body, out string? error)
    {
        error = null;
        var args = (JsonObject)fromPath.DeepClone();
        if (!takesBody || body.Length == 0 || Encoding.UTF8.GetString(body).Trim().Length == 0) return args;
        JsonNode? node;
        // Manage review L5: a key given twice is refused, not left to whichever one the parser keeps.
        try
        {
            node = JsonNode.Parse(body, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 16 });
            if (node is not JsonObject o) { error = "The body must be a JSON object."; return null; }
            foreach (var (k, v) in o)
                if (!args.ContainsKey(k)) args[k] = v?.DeepClone();
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            error = "The body must be a JSON object, with each key once.";
            return null;
        }
        return args;
    }

    /// <summary>
    /// A REST answer from the MCP one: the tool's JSON as it is (a sentence as {"message": ...}) with 200; a refusal as
    /// {"error": {"message": ...}} with 403 (not allowed: control off, or not from other devices) or 409 (refused: not
    /// found, busy, memory); anything else 500. Also the error text, for Recent requests.
    /// </summary>
    public static (int Status, string Json, string? Error) RestAnswer(string? mcpAnswer)
    {
        static string Err(string message, string type) =>
            new System.Text.Json.Nodes.JsonObject { ["error"] = new System.Text.Json.Nodes.JsonObject { ["message"] = message, ["type"] = type } }.ToJsonString(McpJson.Compact);
        System.Text.Json.Nodes.JsonNode? node = null;
        try { node = mcpAnswer is null ? null : System.Text.Json.Nodes.JsonNode.Parse(mcpAnswer); }
        catch (System.Text.Json.JsonException) { }
        if (node?["error"]?["message"]?.GetValue<string>() is { } rpcError) return (403, Err(rpcError, "forbidden"), rpcError);
        if (node?["result"] is not System.Text.Json.Nodes.JsonObject result || result["content"]?[0]?["text"]?.GetValue<string>() is not { } text)
            return (500, Err("Gufo Manager gave no answer.", "server_error"), "no answer");
        if (result["isError"]?.GetValue<bool>() == true)
        {
            bool notAllowed = text == McpServer.NotFromOtherDevices || text == McpServer.NeedsToken || text == McpServer.ManageOff || text.StartsWith("Turned off", StringComparison.Ordinal);
            return notAllowed ? (403, Err(text, "forbidden"), text) : (409, Err(text, "refused"), text);
        }
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(text) is System.Text.Json.Nodes.JsonObject or System.Text.Json.Nodes.JsonArray) return (200, text, null);
        }
        catch (System.Text.Json.JsonException) { }
        return (200, new System.Text.Json.Nodes.JsonObject { ["message"] = text }.ToJsonString(McpJson.Compact), null);
    }

    /// <summary>
    /// A Host for this PC from another device, with this port: an address, this PC's name alone, or with ".local" or
    /// one of this PC's DNS suffixes (its domain, an adapter's suffix such as a VPN's). Security review: not with any
    /// domain, which a DNS-rebinding page could use.
    /// </summary>
    public static bool IsThisPcHost(string? host, int port, string? machine = null, IReadOnlyCollection<string>? suffixes = null)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        host = host.Trim();
        int colon = host.LastIndexOf(':');
        if (colon < 0 || host.EndsWith(']')) return false;   // the port is required, as apps send it
        if (host[(colon + 1)..] != port.ToString(CultureInfo.InvariantCulture)) return false;
        var name = host[..colon];
        if (name.StartsWith('[') && name.EndsWith(']')) return IPAddress.TryParse(name[1..^1], out _);
        if (IPAddress.TryParse(name, out _)) return Ip.TryParseStrict(name, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork;
        machine ??= Environment.MachineName;
        var dot = name.IndexOf('.');
        var first = dot < 0 ? name : name[..dot];
        if (first.Length == 0 || !string.Equals(first, machine, StringComparison.OrdinalIgnoreCase)) return false;
        if (dot < 0) return true;
        var suffix = name[(dot + 1)..].TrimEnd('.');
        return suffix.Equals("local", StringComparison.OrdinalIgnoreCase)
               || (suffixes ?? DnsSuffixes()).Any(s => string.Equals(s.Trim('.'), suffix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>This PC's DNS suffixes: its domain and each adapter's connection suffix (a VPN's, for example).</summary>
    public static IReadOnlyCollection<string> DnsSuffixes()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var domain = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName;
            if (!string.IsNullOrWhiteSpace(domain)) set.Add(domain.Trim('.'));
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                if (nic.GetIPProperties().DnsSuffix is { Length: > 0 } s) set.Add(s.Trim('.'));
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { }
        return set;
    }

    /// <summary>
    /// 0.65.3: why a request wasn't routed. This PC's programs get the full reason; another device (<paramref name="from"/>)
    /// gets no server or group names, only what it asked for. The full reason is in Recent requests.
    /// </summary>
    public static string ErrorFor(string? from, string? asked, GatewayRoute route) =>
        from is null ? route.Error! : route.Status switch
        {
            400 => "Name a model in the request's \"model\" field. /v1/models lists them.",
            404 => $"No model here answers to \"{SafeText.Line(asked?.Trim())}\". /v1/models lists them.",
            _ => $"\"{SafeText.Line(asked?.Trim())}\" isn't available right now. On the PC running Gufo Manager, Recent requests (Connect > Other devices) says why.",
        };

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

    /// <summary>
    /// How far an answer got: whether a head went to the app (then errors go out as an event, not a status), whether
    /// the server's own answer was being passed on, and when its first byte came.
    /// </summary>
    private sealed class Progress
    {
        public bool HeadSent;
        public bool Answering;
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
            // 0.61.0: keys for the Gateway aren't passed on (or written to a server's log), a removed connection's included.
            if (KeepsKeys(value) && (name.Equals("authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("x-api-key", StringComparison.OrdinalIgnoreCase)))
                continue;
            if (!req.Headers.TryAddWithoutValidation(name, value)) req.Content?.Headers.TryAddWithoutValidation(name, value);
        }

        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        long firstByte = started.ElapsedMilliseconds;
        progress.Answering = true;
        if (progress.HeadSent)
        {
            // The head went out while the server started: pass the body on, or its error as one event.
            if (!res.IsSuccessStatusCode)
            {
                var err = await res.Content.ReadAsStringAsync(ct);
                await WriteChunkAsync(stream, Encoding.UTF8.GetBytes("data: " + err.ReplaceLineEndings(" ") + "\n\n"), ct);
                await stream.WriteAsync("0\r\n\r\n"u8.ToArray(), ct);
                return ((int)res.StatusCode, firstByte);
            }
            return ((int)res.StatusCode, await CopyBodyAsync(stream, res, started, progress, ct) ?? firstByte);
        }
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {(int)res.StatusCode} {res.ReasonPhrase ?? "OK"}\r\n");
        foreach (var (name, values) in res.Headers.Concat(res.Content.Headers))
            if (!NotPassedOn.Contains(name))
                foreach (var v in values) sb.Append(name).Append(": ").Append(v).Append("\r\n");
        sb.Append(ServedByHeader).Append(": ").Append(Ascii(target.Name)).Append(" (").Append(Ascii(route.Model ?? "")).Append(")\r\n");
        if (!res.Headers.Contains("Cache-Control")) sb.Append("Cache-Control: no-store\r\n");
        // HEAD, 204 and 304 answers have no body: no chunked framing (clients would misread the next bytes).
        int code = (int)res.StatusCode;
        if (head.Method == "HEAD" || code is 204 or 304 || code < 200)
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
        return (code, await CopyBodyAsync(stream, res, started, progress, ct) ?? firstByte);
    }

    /// <summary>Passes the answer's body on as it comes, in chunks; returns when its first part arrived.</summary>
    private static async Task<long?> CopyBodyAsync(Stream stream, HttpResponseMessage res, Stopwatch started, Progress progress, CancellationToken ct)
    {
        await using var from = await res.Content.ReadAsStreamAsync(ct);
        var buf = new byte[16384];
        int n;
        long? firstByte = null;
        while ((n = await from.ReadAsync(buf, ct)) > 0)
        {
            firstByte ??= started.ElapsedMilliseconds;
            progress.FirstByte ??= firstByte;
            await WriteChunkAsync(stream, buf.AsMemory(0, n), ct);
        }
        await stream.WriteAsync("0\r\n\r\n"u8.ToArray(), ct);
        return firstByte;
    }

    private static async Task WriteChunkAsync(Stream stream, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(data.Length.ToString("x", CultureInfo.InvariantCulture) + "\r\n"), ct);
        await stream.WriteAsync(data, ct);
        await stream.WriteAsync("\r\n"u8.ToArray(), ct);
        await stream.FlushAsync(ct);
    }

    private static Task WriteHeadAsync(Stream stream, int status, string type, string server, string model, CancellationToken ct) =>
        stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} OK\r\nContent-Type: {type}\r\n{ServedByHeader}: {Ascii(server)} ({Ascii(model)})\r\n" +
                                                  "Cache-Control: no-store\r\nConnection: close\r\nTransfer-Encoding: chunked\r\n\r\n"), ct).AsTask();

    /// <summary>Whether the app asked for a streamed answer ("stream": true in a JSON body).</summary>
    public static bool IsStream(McpHttpHost.Head h, byte[] body)
    {
        if (body.Length == 0 || (h["content-type"] ?? "").Contains("multipart", StringComparison.OrdinalIgnoreCase)) return false;
        try { return JsonNode.Parse(body) is JsonObject o && o["stream"] is JsonValue v && v.GetValueKind() == JsonValueKind.True; }
        catch (JsonException) { return false; }
    }

    private static string Ascii(string s) => new(s.Select(c => c is >= ' ' and <= '~' ? c : '?').ToArray());

    private static Task WriteErrorAsync(Stream s, int status, string message, CancellationToken ct,
        string type = "invalid_request_error", string? code = "model_not_found") =>
        WriteAsync(s, status, "application/json", Encoding.UTF8.GetBytes(GatewayRouter.ErrorBody(message, type, status is 404 or 503 ? code : null)), null, ct);

    private static async Task WriteAsync(Stream s, int status, string type, byte[] body, string? extra, CancellationToken ct)
    {
        var reason = status switch
        {
            200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 413 => "Content Too Large", 429 => "Too Many Requests",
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
