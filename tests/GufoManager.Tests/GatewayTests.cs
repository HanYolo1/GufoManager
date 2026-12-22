using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>0.45.0: the Gateway's routing and its pass-through.</summary>
public class GatewayTests
{
    private static GatewayServer Text(bool running = true, int port = 8080) =>
        new("text", "Text model", "llm", $"http://127.0.0.1:{port}/v1", running ? "Qwen4-35B-A3B" : "", "qwen4-35b-a3b-q4", running, false, "best");
    private static GatewayServer Small(bool running = true) =>
        new("text-2", "Small text", "llm", "http://127.0.0.1:8090/v1", running ? "Qwen4-4B" : "", "qwen4-4b-q4", running, false, "fast");

    private static ModelGroup Coding() => new() { Id = "coding", Name = "Coding", Models = { "text", "text-2" } };

    private static GatewaySnapshot Now(ModelGroup? active, params GatewayServer[] servers)
    {
        var voice = new ModelGroup { Id = "voice", Name = "Voice" };
        return new GatewaySnapshot(servers, active is null ? Array.Empty<ModelGroup>() : new[] { active }, active is null ? new[] { voice } : new[] { active, voice });
    }

    [Fact]
    public void Setup_names_and_real_names_route_to_the_server_by_its_served_name()
    {
        var now = Now(Coding(), Text(), Small());
        var best = GatewayRouter.Resolve("best", now);
        Assert.Equal(("Text model", "Qwen4-35B-A3B"), (best.Server!.Name, best.Model));
        Assert.Equal("Small text", GatewayRouter.Resolve("FAST", now).Server!.Name);
        var real = GatewayRouter.Resolve("qwen4-35b-a3b-q4", now);
        Assert.Equal(("Text model", "Qwen4-35B-A3B"), (real.Server!.Name, real.Model));
        Assert.Equal("Qwen4-4B", GatewayRouter.Resolve("Qwen4-4B", Now(null, Text(), Small())).Model);
    }

    [Fact]
    public void It_never_guesses_and_says_why_it_refuses()
    {
        var none = GatewayRouter.Resolve(null, Now(Coding(), Text()));
        Assert.Equal(400, none.Status);
        Assert.Contains("Available now: best", none.Error);

        var unknown = GatewayRouter.Resolve("gpt-4o", Now(Coding(), Text()));
        Assert.Equal(404, unknown.Status);
        Assert.Contains("No Gufo server here answers to \"gpt-4o\"", unknown.Error);

        var stopped = GatewayRouter.Resolve("fast", Now(Coding(), Text(), Small(running: false)));
        Assert.Equal(503, stopped.Status);
        Assert.Contains("\"fast\" (Small text) isn't running", stopped.Error);

        Assert.Contains("isn't running", GatewayRouter.Resolve("qwen4-4b-q4", Now(null, Text(), Small(running: false))).Error);
        Assert.Equal(404, GatewayRouter.Resolve("voice", Now(Coding(), Text())).Status);   // old aliases mean nothing now
        // A setup's name works without an active group too.
        Assert.True(GatewayRouter.Resolve("best", Now(null, Text())).Ok);
        Assert.Contains("No Gufo servers are running", GatewayRouter.Resolve("x", Now(null, Text(running: false))).Error);
    }

    [Fact]
    public void The_model_list_names_running_setups_by_their_names()
    {
        var list = JsonNode.Parse(GatewayRouter.ModelList(Now(Coding(), Text(), Small(running: false))))!;
        var ids = list["data"]!.AsArray().Select(d => (string?)d!["id"]).ToList();
        Assert.Equal(new[] { "best" }, ids);
        Assert.Equal("Text model", (string?)list["data"]![0]!["gufo_server"]);
        Assert.Null(list["data"]![0]!["gufo_alias"]);
        Assert.Equal(true, (bool?)list["data"]![0]!["gufo_running"]);
    }

    [Fact]
    public void With_start_on_demand_the_model_list_also_names_what_it_can_start()
    {
        var now = Now(Coding(), Text(), Small(running: false));
        var list = JsonNode.Parse(GatewayRouter.ModelList(now, startable: true))!["data"]!.AsArray();
        Assert.Equal(new[] { "best", "fast" }, list.Select(d => (string?)d!["id"]));
        Assert.Equal(new bool?[] { true, false }, list.Select(d => (bool?)d!["gufo_running"]));
        // Each listed stopped name is one a request may start.
        Assert.NotNull(GatewayRouter.Resolve("fast", now).Startable);
        Assert.NotNull(GatewayRouter.Resolve("qwen4-4b-q4", now).Startable);
        // A stopped server outside the group isn't listed.
        var other = new GatewayServer("img", "Images", "image", "http://127.0.0.1:8100/v1", "", "flux-q4", false);
        var ids = JsonNode.Parse(GatewayRouter.ModelList(Now(Coding(), Text(), other), startable: true))!["data"]!.AsArray().Select(d => (string?)d!["id"]);
        Assert.DoesNotContain("flux-q4", ids);
        // Without an active group, nothing stopped.
        Assert.Single(JsonNode.Parse(GatewayRouter.ModelList(Now(null, Text(), Small(running: false)), startable: true))!["data"]!.AsArray());
    }

    [Fact]
    public void A_removed_server_leaves_its_groups()
    {
        var p = Coding();
        ModelGroups.Forget(new[] { p }, "text-2");
        Assert.Equal(new[] { "text" }, p.Models);
    }

    private static McpHttpHost.Head H(string type, string method = "POST", string target = "/v1/chat/completions", string? host = "127.0.0.1:41100", string? origin = null)
    {
        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["content-type"] = type };
        if (host is not null) h["host"] = host;
        if (origin is not null) h["origin"] = origin;
        return new McpHttpHost.Head(method, target, h);
    }

    [Fact]
    public void The_model_is_read_and_replaced_in_JSON_and_forms_and_nothing_else_changes()
    {
        var json = Encoding.UTF8.GetBytes("""{"model":"best","messages":[{"role":"user","content":"hi"}],"stream":true,"temperature":0.70}""");
        var h = H("application/json");
        Assert.Equal("best", GatewayHost.ModelOf(h, json));
        var changed = JsonNode.Parse(GatewayHost.WithModel(h, json, "Qwen4-35B-A3B"))!;
        Assert.Equal("Qwen4-35B-A3B", (string?)changed["model"]);
        Assert.Equal("hi", (string?)changed["messages"]![0]!["content"]);
        Assert.Contains("0.70", changed.ToJsonString());
        Assert.Same(json, GatewayHost.WithModel(h, json, "best"));

        var form = Encoding.UTF8.GetBytes("--XyZ\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.wav\"\r\nContent-Type: audio/wav\r\n\r\nRIFF\0\u0001data\r\n" +
                                          "--XyZ\r\nContent-Disposition: form-data; name=\"model\"\r\n\r\nvoice\r\n--XyZ--\r\n");
        var fh = H("multipart/form-data; boundary=XyZ");
        Assert.Equal("voice", GatewayHost.ModelOf(fh, form));
        var newForm = Encoding.UTF8.GetString(GatewayHost.WithModel(fh, form, "whisper-turbo"));
        Assert.Contains("name=\"model\"\r\n\r\nwhisper-turbo\r\n--XyZ--", newForm);
        Assert.Contains("RIFF\0\u0001data", newForm);
        Assert.Null(GatewayHost.ModelOf(H("application/json"), Encoding.UTF8.GetBytes("not json")));
    }

    [Fact]
    public void Only_local_requests_under_v1_are_taken()
    {
        Assert.Null(GatewayHost.Refusal(H("application/json"), 41100));
        Assert.Null(GatewayHost.Refusal(H("", "GET", "/v1/models", "localhost:41100"), 41100));
        Assert.Equal(403, GatewayHost.Refusal(H("", host: "evil.example:41100"), 41100)?.Status);
        Assert.Equal(403, GatewayHost.Refusal(H("", host: null), 41100)?.Status);
        Assert.Equal(403, GatewayHost.Refusal(H("", origin: "https://evil.example"), 41100)?.Status);
        Assert.Equal(404, GatewayHost.Refusal(H("", target: "/admin"), 41100)?.Status);
    }

    /// <summary>A Gufo stand-in: records each request, then answers with three SSE chunks (or one, then waits for the hang-up).</summary>
    private sealed class FakeGufo : IDisposable
    {
        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        public List<(string Head, string Body)> Requests { get; } = new();
        public TaskCompletionSource HungUp { get; } = new();
        public bool Hold { get; set; }
        /// <summary>Drops the connection after the first chunk, as a server that crashes mid-answer.</summary>
        public bool Crash { get; set; }
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;

        public FakeGufo() { _l.Start(); _ = Task.Run(LoopAsync); }

        private async Task LoopAsync()
        {
            while (true)
            {
                TcpClient c;
                try { c = await _l.AcceptTcpClientAsync(); } catch (Exception) { return; }
                _ = Task.Run(async () =>
                {
                    using (c)
                    {
                        var s = c.GetStream();
                        var raw = new List<byte>();
                        var buf = new byte[65536];
                        string text;
                        while (true)
                        {
                            int n = await s.ReadAsync(buf);
                            if (n == 0) return;
                            raw.AddRange(buf.Take(n));
                            text = Encoding.UTF8.GetString(raw.ToArray());
                            int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                            if (end < 0) continue;
                            var len = text.Split("\r\n").FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) is { } cl ? int.Parse(cl[15..].Trim()) : 0;
                            if (Encoding.UTF8.GetByteCount(text) - end - 4 >= len) break;
                        }
                        int e = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        lock (Requests) Requests.Add((text[..e], text[(e + 4)..]));
                        await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n"));
                        async Task Chunk(string data)
                        {
                            var b = Encoding.UTF8.GetBytes(data);
                            await s.WriteAsync(Encoding.ASCII.GetBytes(b.Length.ToString("x") + "\r\n"));
                            await s.WriteAsync(b);
                            await s.WriteAsync("\r\n"u8.ToArray());
                            await s.FlushAsync();
                        }
                        await Chunk("data: {\"model\":\"Qwen4-35B-A3B\",\"n\":1}\n\n");
                        if (Crash)
                        {
                            c.Client.LingerState = new LingerOption(true, 0);   // closes with a reset, mid-answer
                            return;
                        }
                        if (Hold)
                        {
                            try { while (await s.ReadAsync(buf) > 0) { } } catch (IOException) { }
                            HungUp.TrySetResult();
                            return;
                        }
                        await Task.Delay(50);
                        await Chunk("data: {\"n\":2}\n\n");
                        await Chunk("data: [DONE]\n\n");
                        await s.WriteAsync("0\r\n\r\n"u8.ToArray());
                    }
                });
            }
        }

        public void Dispose() => _l.Stop();
    }

    [Fact]
    public async Task Requests_pass_through_and_answers_stream_back_with_who_answered()
    {
        using var gufo = new FakeGufo();
        var now = Now(Coding(), Text(port: gufo.Port), Small(running: false));
        var records = new List<GatewayRecord>();
        using var gw = new GatewayHost(0, _ => Task.FromResult(now));
        gw.Served += r => { lock (records) records.Add(r); };
        gw.Start();
        using var http = new HttpClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, GatewayHost.Url(gw.Port) + "/chat/completions?x=1")
        {
            Content = new StringContent("""{"model":"best","stream":true,"messages":[]}""", Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "sk-local");
        using var res = await http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/event-stream", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Text model (Qwen4-35B-A3B)", res.Headers.GetValues(GatewayHost.ServedByHeader).Single());
        Assert.Contains("\"n\":2", text);
        Assert.EndsWith("data: [DONE]\n\n", text);
        var (head, body) = gufo.Requests.Single();
        Assert.StartsWith("POST /v1/chat/completions?x=1 HTTP/1.1", head);
        Assert.Contains("Authorization: Bearer sk-local", head);
        Assert.Equal("Qwen4-35B-A3B", (string?)JsonNode.Parse(body)!["model"]);

        var models = JsonNode.Parse(await http.GetStringAsync(GatewayHost.Url(gw.Port) + "/models"))!;
        Assert.Equal("best", (string?)models["data"]![0]!["id"]);

        var refused = await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions", new StringContent("""{"model":"fast"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Contains("isn't running", (string?)JsonNode.Parse(await refused.Content.ReadAsStringAsync())!["error"]!["message"]);

        await Task.Delay(100);
        lock (records)
        {
            Assert.Contains(records, r => r is { Status: 200, Asked: "best", ServedBy: "Text model", Model: "Qwen4-35B-A3B" } && r.FirstByteMilliseconds is not null);
            Assert.Contains(records, r => r is { Status: 503, Asked: "fast", ServedBy: null });
        }
    }

    [Fact]
    public async Task An_app_hanging_up_cancels_the_request_to_Gufo()
    {
        using var gufo = new FakeGufo { Hold = true };
        var now = Now(null, Text(port: gufo.Port));
        using var gw = new GatewayHost(0, _ => Task.FromResult(now));
        gw.Start();
        using (var http = new HttpClient())
        {
            using var res = await http.SendAsync(new HttpRequestMessage(HttpMethod.Post, GatewayHost.Url(gw.Port) + "/chat/completions")
                { Content = new StringContent("""{"model":"Qwen4-35B-A3B","stream":true}""", Encoding.UTF8, "application/json") },
                HttpCompletionOption.ResponseHeadersRead);
            var s = await res.Content.ReadAsStreamAsync();
            var buf = new byte[256];
            Assert.True(await s.ReadAsync(buf) > 0);
            Assert.Equal(1, gw.InFlight);
        }
        var done = await Task.WhenAny(gufo.HungUp.Task, Task.Delay(5000));
        Assert.Same(gufo.HungUp.Task, done);
    }

    [Fact]
    public void Only_a_stopped_server_of_the_task_group_may_be_started()
    {
        var stopped = GatewayRouter.Resolve("fast", Now(Coding(), Text(), Small(running: false)));
        Assert.Equal("text-2", stopped.Startable?.Id);
        Assert.Equal("text-2", GatewayRouter.Resolve("qwen4-4b-q4", Now(Coding(), Text(), Small(running: false))).Startable?.Id);
        var notInGroup = new ModelGroup { Id = "c", Name = "Chat", Models = { "text" } };
        Assert.Null(GatewayRouter.Resolve("qwen4-4b-q4", Now(notInGroup, Text(), Small(running: false))).Startable);
        Assert.Null(GatewayRouter.Resolve("qwen4-4b-q4", Now(null, Text(), Small(running: false))).Startable);
    }

    /// <summary>Another server of the same model as Text, outside the Coding group, listed before it (as on the user's PC).</summary>
    private static GatewayServer Rag() => new("rag", "Search/RAG text", "llm", "http://127.0.0.1:8095/v1", "", "qwen4-35b-a3b-q4", false);

    [Fact]
    public void Every_name_the_model_list_offers_with_start_on_demand_is_one_a_request_can_use_or_start()
    {
        var snapshots = new[]
        {
            Now(Coding(), Rag(), Text(running: false), Small(running: false)),
            Now(Coding(), Text(running: false), Rag(), Small(running: true)),
            Now(Coding(), Text(), Small(running: false)),
            Now(null, Rag(), Text(running: false)),
        };
        foreach (var now in snapshots)
            foreach (var name in JsonNode.Parse(GatewayRouter.ModelList(now, startable: true))!["data"]!.AsArray().Select(d => (string)d!["id"]!))
            {
                var route = GatewayRouter.Resolve(name, now);
                Assert.True(route.Ok || route.Startable is not null, $"{name}: {route.Error}");
            }
        // The group's server is the one started, not the other server of that model.
        Assert.Equal("text", GatewayRouter.Resolve("qwen4-35b-a3b-q4", snapshots[0]).Startable?.Id);
        // Asked for by a model only a server outside the group has: says why it won't start.
        var outside = GatewayRouter.Resolve("qwen4-35b-a3b-q4", Now(Coding(), Rag()));
        Assert.Null(outside.Startable);
        Assert.Contains("only models of group \"Coding\"", outside.Error);
    }

    [Fact]
    public void A_server_whose_model_isnt_installed_isnt_offered_or_started()
    {
        var missing = Text(running: false) with { Missing = true };
        var now = Now(Coding(), missing, Small(running: false));
        var ids = JsonNode.Parse(GatewayRouter.ModelList(now, startable: true))!["data"]!.AsArray().Select(d => (string?)d!["id"]).ToList();
        Assert.DoesNotContain("best", ids);
        Assert.DoesNotContain("qwen4-35b-a3b-q4", ids);
        Assert.Contains("fast", ids);
        foreach (var name in new[] { "best", "qwen4-35b-a3b-q4" })
        {
            var route = GatewayRouter.Resolve(name, now);
            Assert.Null(route.Startable);
            Assert.Contains("isn't installed", route.Error);
        }
        // Another server of that model in the group that is installed wins.
        var both = new ModelGroup { Id = "c", Name = "Coding", Models = { "text", "rag" } };
        Assert.Equal("rag", GatewayRouter.Resolve("qwen4-35b-a3b-q4", Now(both, missing, Rag())).Startable?.Id);
    }

    [Fact]
    public void Any_of_your_servers_lists_and_starts_those_outside_the_group_too()
    {
        // Rag isn't in Coding: listed and startable only with "Any of your servers".
        var groupOnly = Now(Coding(), Text(running: true), Rag());
        Assert.DoesNotContain("qwen4-35b-a3b-q4", GatewayRouter.Names(groupOnly, startable: true).Where(n => !n.Server.Running).Select(n => n.Name));
        Assert.Null(GatewayRouter.Resolve("qwen4-35b-a3b-q4", Now(Coding(), Rag())).Startable);
        var any = Now(Coding(), Rag()) with { StartAny = true };
        Assert.Contains("qwen4-35b-a3b-q4", GatewayRouter.Names(any, startable: true).Select(n => n.Name));
        Assert.Equal("rag", GatewayRouter.Resolve("qwen4-35b-a3b-q4", any).Startable?.Id);
        // Still never one started elsewhere, or one whose model isn't installed.
        var elsewhere = Rag() with { Id = null };
        Assert.Null(GatewayRouter.Resolve("qwen4-35b-a3b-q4", Now(Coding(), elsewhere) with { StartAny = true }).Startable);
        Assert.Null(GatewayRouter.Resolve("qwen4-35b-a3b-q4", Now(Coding(), Rag() with { Missing = true }) with { StartAny = true }).Startable);
    }

    private static (GatewayHost Gw, Func<int> Starts) StartingGateway(FakeGufo gufo, string? fail = null)
    {
        bool running = false;
        int starts = 0;
        var gw = new GatewayHost(0, _ => Task.FromResult(Now(Coding(), Text(running, gufo.Port))))
        {
            KeepAliveEvery = TimeSpan.FromMilliseconds(100),
            StartOnDemand = async (server, _, ct) =>
            {
                Interlocked.Increment(ref starts);
                Assert.Equal("text", server.Id);
                await Task.Delay(350, ct);
                if (fail is not null) return fail;
                running = true;
                return null;
            },
        };
        gw.Start();
        return (gw, () => starts);
    }

    [Fact]
    public async Task A_stopped_group_server_is_started_and_a_streaming_app_gets_keep_alive_lines_meanwhile()
    {
        using var gufo = new FakeGufo();
        var (gw, starts) = StartingGateway(gufo);
        using (gw)
        {
            using var http = new HttpClient();
            var res = await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions",
                new StringContent("""{"model":"best","stream":true}""", Encoding.UTF8, "application/json"));
            var text = await res.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.StartsWith(": Gufo Manager is starting Text model for this request", text);
            Assert.EndsWith("data: [DONE]\n\n", text);
            Assert.Equal("Qwen4-35B-A3B", (string?)JsonNode.Parse(gufo.Requests.Single().Body)!["model"]);

            // Running now: the next request goes straight through.
            var plain = await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions", new StringContent("""{"model":"best"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
            Assert.Equal(1, starts());
        }
    }

    [Fact]
    public async Task A_start_that_fails_or_is_off_is_a_clear_error()
    {
        using var gufo = new FakeGufo();
        var (gw, _) = StartingGateway(gufo, fail: "Waited 120 s for GPU memory to free up.");
        using (gw)
        {
            using var http = new HttpClient();
            var plain = await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions", new StringContent("""{"model":"best"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, plain.StatusCode);
            Assert.Contains("GPU memory", await plain.Content.ReadAsStringAsync());
            var streamed = await (await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions",
                new StringContent("""{"model":"best","stream":true}""", Encoding.UTF8, "application/json"))).Content.ReadAsStringAsync();
            Assert.Contains("data: {\"error\":{\"message\":\"Waited 120 s", streamed);
            Assert.Empty(gufo.Requests);
            gw.StartOnDemand = null;
            var off = await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions", new StringContent("""{"model":"best"}""", Encoding.UTF8, "application/json"));
            Assert.Contains("isn't running", await off.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task A_model_held_for_a_stop_gets_no_new_request_and_a_busy_one_cant_be_held()
    {
        using var gufo = new FakeGufo();
        bool running = true;
        int starts = 0, looks = 0;
        using var gw = new GatewayHost(0, _ => { Interlocked.Increment(ref looks); return Task.FromResult(Now(Coding(), Text(running, gufo.Port))); })
        {
            StartOnDemand = (_, _, _) => { Interlocked.Increment(ref starts); running = true; return Task.FromResult<string?>(null); },
        };
        gw.Start();
        using var http = new HttpClient();
        Task<HttpResponseMessage> Send() => http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions",
            new StringContent("""{"model":"best"}""", Encoding.UTF8, "application/json"));

        Assert.True(gw.TryHold("text"));
        Assert.False(gw.TryHold("text"));   // one stop at a time
        var waiting = Send();
        await Task.Delay(400);
        Assert.False(waiting.IsCompleted);
        Assert.Empty(gufo.Requests);        // nothing reached the model that is being stopped
        running = false;                    // it stopped: the request starts it again instead of failing
        var res = await waiting.WaitAsync(TimeSpan.FromSeconds(2)).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : null);
        Assert.Null(res);                   // still held until the stop is over
        gw.Unhold("text");
        Assert.Equal(HttpStatusCode.OK, (await waiting).StatusCode);
        Assert.Equal(1, starts);
        for (int i = 0; i < 50 && gw.InFlightFor("text") > 0; i++) await Task.Delay(20);
        Assert.Equal(0, gw.InFlightFor("text"));
        Assert.True(gw.TryHold("text"));    // free again

        // Stopped to make room for another: the request that waited is told so, and doesn't start it again.
        // It looks who answers when it comes in, and again each time it waited: a second look means it's really held.
        int before = Volatile.Read(ref looks);
        var second = Send();
        for (int i = 0; i < 500 && Volatile.Read(ref looks) < before + 2; i++) await Task.Delay(20);
        Assert.True(Volatile.Read(ref looks) >= before + 2);
        running = false;
        gw.Unhold("text", "Gemma");
        var refused = await second;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Contains("stopped to make room for Gemma", await refused.Content.ReadAsStringAsync());
        Assert.Equal(1, starts);
    }

    [Fact]
    public async Task A_request_counts_for_its_model_until_the_answer_ends_even_when_the_app_hangs_up()
    {
        var open = new TaskCompletionSource();
        var connected = new TaskCompletionSource();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () => { using var c = await listener.AcceptTcpClientAsync(); connected.TrySetResult(); await open.Task; });
        try
        {
            using var gw = new GatewayHost(0, _ => Task.FromResult(Now(Coding(), Text(true, port))));
            gw.Start();
            using var http = new HttpClient();
            using var cts = new CancellationTokenSource();
            var call = http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions", new StringContent("""{"model":"best"}""", Encoding.UTF8, "application/json"), cts.Token);
            for (int i = 0; i < 100 && gw.InFlightFor("text") == 0; i++) await Task.Delay(20);
            Assert.Equal(1, gw.InFlightFor("text"));
            Assert.False(gw.TryHold("text"));
            await connected.Task.WaitAsync(TimeSpan.FromSeconds(20));   // cancelled before that, nobody ever connects
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
            for (int i = 0; i < 100 && gw.InFlightFor("text") > 0; i++) await Task.Delay(20);
            Assert.Equal(0, gw.InFlightFor("text"));
            Assert.True(gw.TryHold("text"));
        }
        finally { open.TrySetResult(); listener.Stop(); try { await server; } catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { } }
    }

    [Fact]
    public async Task A_server_stopping_mid_answer_is_recorded()
    {
        using var gufo = new FakeGufo { Crash = true };
        var now = Now(null, Text(port: gufo.Port));
        var records = new List<GatewayRecord>();
        using var gw = new GatewayHost(0, _ => Task.FromResult(now));
        gw.Served += r => { lock (records) records.Add(r); };
        gw.Start();
        using var http = new HttpClient();
        try
        {
            using var res = await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions",
                new StringContent("""{"model":"Qwen4-35B-A3B","stream":true}""", Encoding.UTF8, "application/json"));
            await res.Content.ReadAsStringAsync();
        }
        catch (HttpRequestException) { /* the answer ends without its last chunk: the app sees a broken answer */ }
        catch (IOException) { }
        for (int i = 0; i < 50 && records.Count == 0; i++) await Task.Delay(50);
        lock (records)
        {
            var r = Assert.Single(records);
            Assert.Equal(502, r.Status);
            Assert.Equal("Text model", r.ServedBy);
            Assert.Equal("Text model stopped while answering.", r.Error);
        }
        Assert.Equal(0, gw.InFlight);
    }

    [Fact]
    public async Task A_web_page_is_refused_before_its_body_is_read()
    {
        using var gw = new GatewayHost(0, _ => Task.FromResult(Now(null)));
        gw.Start();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, gw.Port);
        var s = tcp.GetStream();
        // Says 50 MB is coming but sends none of it: the refusal must come anyway.
        await s.WriteAsync(Encoding.ASCII.GetBytes($"POST /v1/chat/completions HTTP/1.1\r\nHost: 127.0.0.1:{gw.Port}\r\nOrigin: https://evil.example\r\nContent-Length: 52428800\r\n\r\n"));
        var buf = new byte[4096];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        int n = await s.ReadAsync(buf, cts.Token);
        Assert.StartsWith("HTTP/1.1 403", Encoding.ASCII.GetString(buf, 0, n));
    }

    [Fact]
    public async Task One_request_past_the_limit_is_told_it_is_busy()
    {
        using var gw = new GatewayHost(0, _ => Task.FromResult(Now(null)));
        gw.Start();
        var idle = new List<TcpClient>();
        try
        {
            for (int i = 0; i < McpHttpHost.MaxConnections; i++)
            {
                var c = new TcpClient();
                await c.ConnectAsync(IPAddress.Loopback, gw.Port);
                idle.Add(c);
            }
            await Task.Delay(300);
            using var extra = new TcpClient();
            await extra.ConnectAsync(IPAddress.Loopback, gw.Port);
            var answer = await new StreamReader(extra.GetStream()).ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.StartsWith("HTTP/1.1 503", answer);
            Assert.Contains("Gateway", answer);
        }
        finally { foreach (var c in idle) c.Dispose(); }
    }

    [Fact]
    public void A_taken_port_throws()
    {
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            using var gw = new GatewayHost(((IPEndPoint)holder.LocalEndpoint).Port, _ => Task.FromResult(GatewaySnapshot.Empty));
            Assert.ThrowsAny<SocketException>(gw.Start);
        }
        finally { holder.Stop(); }
    }

    // ---- 0.61.0: other devices

    [Fact]
    public void Ranges_are_read_like_people_write_them_and_too_wide_ones_are_refused()
    {
        Assert.True(IpRange.TryParse(" 192.168.1.77/24 ", out var lan, out _));
        Assert.Equal("192.168.1.0/24", lan!.ToString());
        Assert.True(lan.Contains(IPAddress.Parse("192.168.1.200")));
        Assert.True(lan.Contains(IPAddress.Parse("::ffff:192.168.1.5")));
        Assert.False(lan.Contains(IPAddress.Parse("192.168.2.1")));
        Assert.True(IpRange.TryParse("100.64.0.0/10", out var cgnat, out _));
        Assert.True(cgnat!.Contains(IPAddress.Parse("100.92.14.3")));
        Assert.False(cgnat.Contains(IPAddress.Parse("100.128.0.1")));
        Assert.True(IpRange.TryParse("10.8.0.5", out var one, out _));
        Assert.Equal("10.8.0.5/32", one!.ToString());
        Assert.True(IpRange.TryParse("fd00:1::/64", out var v6, out _));
        Assert.True(v6!.Contains(IPAddress.Parse("fd00:1::abcd")));

        Assert.False(IpRange.TryParse("0.0.0.0/0", out _, out var wide));
        Assert.Contains("too much", wide);
        Assert.False(IpRange.TryParse("10", out _, out var bad));
        Assert.Contains("isn't an address", bad);
        Assert.False(IpRange.TryParse("10.0.0.0/33", out _, out var prefix));
        Assert.Contains("0 to 32", prefix);
        Assert.False(IpRange.TryParse("", out _, out _));

        // Saved with an optional label
        Assert.Equal(("100.64.0.0/10", "NetBird"), (IpRange.FromEntry("100.64.0.0/10 NetBird").Range?.ToString(), IpRange.FromEntry("100.64.0.0/10 NetBird").Label));
        Assert.Equal(("10.8.0.0/24", "VPN clients"), (IpRange.FromEntry("10.8.0.0/24  VPN clients").Range?.ToString(), IpRange.FromEntry("10.8.0.0/24  VPN clients").Label));
        Assert.Null(IpRange.FromEntry("nonsense label").Range);
        Assert.True(LocalNetworks.IsVirtualSwitch("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter"));
        Assert.False(LocalNetworks.IsVirtualSwitch("NetBird", "WireGuard Tunnel"));
        Assert.False(LocalNetworks.IsVirtualSwitch("Wi-Fi", "Intel(R) Wi-Fi 7"));
        Assert.All(LocalNetworks.Categories().Values, c => Assert.InRange(c, 0, 2));   // reads Windows' network list without failing
    }

    [Fact]
    public void Another_device_needs_an_allowed_address_and_the_key_when_one_is_asked_for()
    {
        IpRange.TryParse("192.168.1.0/24", out var lan, out _);
        IpRange.TryParse("100.64.0.0/10", out var vpn, out _);
        var own = new NetworkAccess { OwnNetwork = true, Local = () => new[] { new LocalNetwork(lan!, "Wi-Fi", IPAddress.Parse("192.168.1.20")) } };
        Assert.True(own.Allows(IPAddress.Parse("192.168.1.31")));
        Assert.False(own.Allows(IPAddress.Parse("100.92.1.1")));
        Assert.False((new NetworkAccess { OwnNetwork = false, Local = own.Local }).Allows(IPAddress.Parse("192.168.1.31")));
        var both = new NetworkAccess { OwnNetwork = true, Local = own.Local, Ranges = new[] { vpn! }, Key = "gm-secret", RequireKey = true };
        Assert.True(both.Allows(IPAddress.Parse("100.92.1.1")));
        Assert.Equal("192.168.1.0/24 (Wi-Fi), 100.64.0.0/10", both.Describe());

        Assert.True(both.KeyOk("Bearer gm-secret", null));
        Assert.True(both.KeyOk(null, "gm-secret"));
        Assert.False(both.KeyOk("Bearer gm-wrong", null));
        Assert.False(both.KeyOk(null, null));
        Assert.True(own.KeyOk(null, null));   // no key asked for
        // Security review: a key asked for but none stored refuses everyone (fails closed).
        Assert.False(new NetworkAccess { RequireKey = true, Key = null }.KeyOk("Bearer ", null));
        Assert.False(new NetworkAccess { RequireKey = true, Key = "" }.KeyOk(null, ""));
        // An IPv4 address as IPv6 sees it (the dual-mode listener) counts as itself.
        Assert.True(both.Allows(IPAddress.Parse("::ffff:192.168.1.31")));

        var phone = IPAddress.Parse("100.92.1.1");
        McpHttpHost.Head Req(string? host = "192.168.1.20:41100", string? auth = "Bearer gm-secret", string? origin = null)
        {
            var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["content-type"] = "application/json" };
            if (host is not null) h["host"] = host;
            if (auth is not null) h["authorization"] = auth;
            if (origin is not null) h["origin"] = origin;
            return new McpHttpHost.Head("POST", "/v1/chat/completions", h);
        }
        Assert.Null(GatewayHost.RemoteRefusal(Req(), 41100, phone, both));
        Assert.Equal(403, GatewayHost.RemoteRefusal(Req(), 41100, IPAddress.Parse("8.8.8.8"), both)?.Status);
        Assert.Equal(403, GatewayHost.RemoteRefusal(Req(), 41100, phone, null)?.Status);
        // 0.65.0: a blocked device is refused with the right key on an allowed network, also as IPv6 sees it.
        var blocked = new NetworkAccess { Ranges = both.Ranges, OwnNetwork = both.OwnNetwork, Local = both.Local, RequireKey = true, Key = "gm-secret", Blocked = new[] { NetworkAccess.BlockKey(phone.ToString())! } };
        Assert.Contains("blocked", GatewayHost.RemoteRefusal(Req(), 41100, phone, blocked)?.Text);
        Assert.Equal(403, GatewayHost.RemoteRefusal(Req(), 41100, IPAddress.Parse("::ffff:100.92.1.1"), blocked)?.Status);
        Assert.False(blocked.Allows(phone));
        Assert.Null(GatewayHost.RemoteRefusal(Req(), 41100, IPAddress.Parse("100.92.1.2"), blocked));
        // Re-check of 0.65.0: each address exactly; on a home network every IPv6 device shares one /64, so no wider.
        Assert.Equal("fd00:1:2:3:aaaa:bbbb:cccc:dddd", NetworkAccess.BlockKey("FD00:1:2:3:AAAA:BBBB:CCCC:DDDD"));
        Assert.Equal("fe80::1", NetworkAccess.BlockKey("fe80::1%12"));
        Assert.Equal("100.92.1.1", NetworkAccess.BlockKey("::ffff:100.92.1.1"));
        Assert.Null(NetworkAccess.BlockKey("not an address"));
        Assert.Null(NetworkAccess.BlockKey("123"));            // IPAddress.TryParse would make it 0.0.0.123
        Assert.Null(NetworkAccess.BlockKey("10.0.0.0/8"));
        Assert.Null(NetworkAccess.BlockKey("fd00:1:2:3::/64"));
        var v6 = new NetworkAccess { Blocked = new[] { NetworkAccess.BlockKey("fd00:1:2:3::1")! } };
        Assert.True(v6.IsBlocked(IPAddress.Parse("fd00:1:2:3::1")));
        Assert.False(v6.IsBlocked(IPAddress.Parse("fd00:1:2:3:9999::42")));   // another device on the same network
        var ll = new NetworkAccess { Blocked = new[] { NetworkAccess.BlockKey("fe80::1")! } };
        Assert.True(ll.IsBlocked(IPAddress.Parse("fe80::1%7")));
        // Blocked addresses stay on this PC: not in a saved settings file.
        Assert.DoesNotContain("100.92.1.77", GufoManager.Core.Settings.SettingsTransfer.Export(new GufoManager.Core.Settings.AppSettings { GatewayBlocked = new() { "100.92.1.77" } }));
        Assert.Equal(401, GatewayHost.RemoteRefusal(Req(auth: null), 41100, phone, both)?.Status);
        Assert.Equal(403, GatewayHost.RemoteRefusal(Req(origin: "http://192.168.1.20:41100"), 41100, phone, both)?.Status);
        Assert.Equal(403, GatewayHost.RemoteRefusal(Req(host: "evil.example:41100"), 41100, phone, both)?.Status);
        // Browsers send Sec-Fetch-* even on a GET with no Origin: refused.
        var get = Req(host: "192.168.1.20:41100");
        get.Headers["sec-fetch-mode"] = "cors";
        Assert.Equal(403, GatewayHost.RemoteRefusal(get, 41100, phone, both)?.Status);
    }

    [Fact]
    public void Another_device_may_name_this_pc_by_address_or_by_its_name_with_any_domain()
    {
        Assert.True(GatewayHost.IsThisPcHost("192.168.1.20:41100", 41100, "STRIX"));
        Assert.True(GatewayHost.IsThisPcHost("[fd00::5]:41100", 41100, "STRIX"));
        Assert.True(GatewayHost.IsThisPcHost("strix:41100", 41100, "STRIX"));
        Assert.True(GatewayHost.IsThisPcHost("strix.netbird.cloud:41100", 41100, "STRIX", new[] { "netbird.cloud" }));
        Assert.True(GatewayHost.IsThisPcHost("strix.local:41100", 41100, "STRIX", Array.Empty<string>()));
        // Security review: not with any domain (a DNS-rebinding page's).
        Assert.False(GatewayHost.IsThisPcHost("strix.attacker.example:41100", 41100, "STRIX", new[] { "netbird.cloud" }));
        Assert.False(GatewayHost.IsThisPcHost("strix:8080", 41100, "STRIX"));
        Assert.False(GatewayHost.IsThisPcHost("strix", 41100, "STRIX"));
        Assert.False(GatewayHost.IsThisPcHost("attacker.example:41100", 41100, "STRIX"));
        Assert.False(GatewayHost.IsThisPcHost("10.1:41100", 41100, "STRIX"));
    }

    [Fact]
    public void Public_and_too_wide_networks_of_this_pc_arent_trusted_on_their_own()
    {
        IpRange.TryParse("192.168.1.0/24", out var home, out _);
        IpRange.TryParse("10.20.0.0/24", out var cafe, out _);
        IpRange.TryParse("10.0.0.0/8", out var corp, out _);
        var nets = new[]
        {
            new LocalNetwork(home!, "Ethernet", IPAddress.Parse("192.168.1.20")),
            new LocalNetwork(cafe!, "Wi-Fi", IPAddress.Parse("10.20.0.7"), Public: true),
            new LocalNetwork(corp!, "Company VPN", IPAddress.Parse("10.1.2.3")),
        };
        var access = new NetworkAccess { OwnNetwork = true, Local = () => nets };
        Assert.True(access.Allows(IPAddress.Parse("192.168.1.31")));
        Assert.False(access.Allows(IPAddress.Parse("10.20.0.9")));
        Assert.False(access.Allows(IPAddress.Parse("10.200.0.1")));
        Assert.Equal("Windows calls it a Public network", nets[1].WhyNot);
        Assert.Equal("it's wider than /16", nets[2].WhyNot);
        Assert.Equal("192.168.1.0/24 (Ethernet)", access.Describe());
        // Added by hand, it is trusted.
        Assert.True(new NetworkAccess { OwnNetwork = true, Local = () => nets, Ranges = new[] { cafe! } }.Allows(IPAddress.Parse("10.20.0.9")));
    }

    [Fact]
    public void Devices_that_arent_allowed_take_no_slot_and_allowed_ones_have_their_own_cap()
    {
        IpRange.TryParse("192.168.1.0/24", out var lan, out _);
        using var gw = new GatewayHost(0, _ => Task.FromResult(Now(null)))
        {
            Network = new NetworkAccess { Ranges = new[] { lan! }, Local = () => Array.Empty<LocalNetwork>() },
        };
        var stranger = IPAddress.Parse("8.8.8.8");
        for (int i = 0; i < 100; i++) Assert.Equal(GatewayHost.Admission.NotAllowed, gw.Admit(stranger));
        var device = IPAddress.Parse("::ffff:192.168.1.31");
        var taken = Enumerable.Range(0, GatewayHost.MaxRemoteConnections).Select(_ => gw.Admit(device)).ToList();
        Assert.All(taken, a => Assert.Equal(GatewayHost.Admission.Remote, a));
        Assert.Equal(GatewayHost.Admission.Busy, gw.Admit(device));
        // This PC's apps still get in.
        Assert.Equal(GatewayHost.Admission.Local, gw.Admit(IPAddress.Loopback));
        gw.Release(GatewayHost.Admission.Local);
        gw.Release(taken[0]);
        Assert.Equal(GatewayHost.Admission.Remote, gw.Admit(device));
        // On the network, a connection whose address can't be told is refused (not taken as this PC's).
        Assert.Equal(GatewayHost.Admission.NotAllowed, gw.Admit(null));
        // Without Other devices, nobody from outside gets in.
        using var off = new GatewayHost(0, _ => Task.FromResult(Now(null)));
        Assert.Equal(GatewayHost.Admission.NotAllowed, off.Admit(IPAddress.Parse("192.168.1.31")));
        Assert.Equal(GatewayHost.Admission.Local, off.Admit(null));   // loopback-only listener: only this PC can connect
    }

    [Fact]
    public void Switched_off_it_listens_on_this_pc_only()
    {
        using var gw = new GatewayHost(0, _ => Task.FromResult(Now(null)));
        gw.Start();
        Assert.False(gw.OnNetwork);
        Assert.True(IPAddress.IsLoopback(gw.Endpoint!.Address));
    }

    [Fact]
    public async Task On_the_network_it_checks_each_device_and_keeps_its_key_from_the_server()
    {
        // Listening on the network makes Windows ask about the firewall on a PC with a person at it: CI only.
        if (Environment.GetEnvironmentVariable("CI") != "true") return;
        var lan = LocalNetworks.Read().FirstOrDefault(n => n.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
        if (lan is null) return;
        using var gufo = new FakeGufo();
        var now = Now(Coding(), Text(port: gufo.Port));
        var records = new List<GatewayRecord>();
        IpRange.TryParse(lan + "/32", out var just, out _);
        using var gw = new GatewayHost(0, _ => Task.FromResult(now))
        {
            Network = new NetworkAccess { Ranges = new[] { just! }, Key = "gm-test-key", RequireKey = true, Local = () => Array.Empty<LocalNetwork>() },
        };
        gw.Served += r => { lock (records) records.Add(r); };
        gw.Start();
        Assert.True(gw.OnNetwork);
        using var http = new HttpClient();
        var url = $"http://{lan}:{gw.Port}/v1/chat/completions";
        HttpRequestMessage Req(string? key)
        {
            var m = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent("""{"model":"best","messages":[]}""", Encoding.UTF8, "application/json") };
            if (key is not null) m.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
            return m;
        }
        using (var noKey = await http.SendAsync(Req(null))) Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);
        using (var ok = await http.SendAsync(Req("gm-test-key")))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            await ok.Content.ReadAsStringAsync();
        }
        Assert.DoesNotContain("gm-test-key", gufo.Requests.Single().Head);
        // The key as X-Api-Key works too, and isn't passed on either.
        using (var viaHeader = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent("""{"model":"best","messages":[]}""", Encoding.UTF8, "application/json") })
        {
            viaHeader.Headers.Add("X-Api-Key", "gm-test-key");
            using var res = await http.SendAsync(viaHeader);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            await res.Content.ReadAsStringAsync();
        }
        Assert.All(gufo.Requests, r => Assert.DoesNotContain("gm-test-key", r.Head));

        // Programs on this PC need no key; a device that isn't allowed is refused.
        using (var local = await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions", new StringContent("""{"model":"best"}""", Encoding.UTF8, "application/json")))
            Assert.Equal(HttpStatusCode.OK, local.StatusCode);
        gw.Network = new NetworkAccess { Ranges = Array.Empty<IpRange>(), Local = () => Array.Empty<LocalNetwork>() };
        // Not allowed: cut off before anything is read (no answer at all), and counted.
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => http.SendAsync(Req("gm-test-key")));

        await Task.Delay(100);
        lock (records)
        {
            Assert.Contains(records, r => r.Status == 200 && r.From == lan.ToString());
            Assert.Contains(records, r => r.Status == 200 && r.From is null);
            Assert.Contains(records, r => r.Status == 401 && r.From == lan.ToString());
            Assert.Contains(records, r => r.Status == 403 && r.From == lan.ToString() && r.Path == "(connection)");
        }
    }

    [Fact]
    public async Task Another_device_can_start_a_listed_stopped_model()
    {
        // Listening on the network: CI only (see above).
        if (Environment.GetEnvironmentVariable("CI") != "true") return;
        var lan = LocalNetworks.Read().FirstOrDefault(n => n.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
        if (lan is null) return;
        using var gufo = new FakeGufo();
        bool running = false;
        int starts = 0;
        IpRange.TryParse(lan + "/32", out var just, out _);
        using var gw = new GatewayHost(0, _ => Task.FromResult(Now(Coding(), Rag(), Text(running, gufo.Port))))
        {
            Network = new NetworkAccess { Ranges = new[] { just! }, Key = "gm-test-key", RequireKey = true, Local = () => Array.Empty<LocalNetwork>() },
            StartOnDemand = (server, _, _) =>
            {
                Interlocked.Increment(ref starts);
                Assert.Equal("text", server.Id);
                running = true;
                return Task.FromResult<string?>(null);
            },
        };
        gw.Start();
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "gm-test-key");
        var models = JsonNode.Parse(await http.GetStringAsync($"http://{lan}:{gw.Port}/v1/models"))!["data"]!.AsArray();
        Assert.Contains(models, m => (string?)m!["id"] == "best" && (bool?)m["gufo_running"] == false);
        using var res = await http.PostAsync($"http://{lan}:{gw.Port}/v1/chat/completions",
            new StringContent("""{"model":"qwen4-35b-a3b-q4","messages":[]}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await res.Content.ReadAsStringAsync();
        Assert.Equal(1, starts);
    }
}
