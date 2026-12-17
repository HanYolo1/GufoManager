// A stand-in gufo.exe for Gufo Manager's UI smoke tests. It prints what a real Gufo 0.40.0 printed for the
// same command (recorded under tests/GufoManager.Tests/Fixtures/gufo-0.40.0) and refuses to serve anything
// (unless FAKE_GUFO_SERVE=1, for the busy-state pictures).
var dir = Path.Combine(AppContext.BaseDirectory, "fixtures");
// FAKE_GUFO_FIXTURES: another fixture folder to answer from first (e.g. gufo-future, a made-up later Gufo).
var over = Environment.GetEnvironmentVariable("FAKE_GUFO_FIXTURES");
string? file = args switch
{
    ["--version"] => "version.txt",
    [] or ["--help"] => "help.txt",
    ["model", "list", "--json", ..] => "model-list.json",
    ["model", "--help"] => "model-help.txt",
    ["serve", "--help"] => "serve-help.txt",
    ["serve", var kind, "--help"] => $"serve-{kind}-help.txt",
    _ => null,
};
if (file is not null && over is { Length: > 0 } && File.Exists(Path.Combine(over, file)))
{
    Console.Out.Write(File.ReadAllText(Path.Combine(over, file)));
    return 0;
}
if (file is not null && File.Exists(Path.Combine(dir, file)))
{
    Console.Out.Write(File.ReadAllText(Path.Combine(dir, file)));
    return 0;
}
if (args is ["eval", ..])
{
    // gufo eval: prints the recorded progress lines and writes the recorded --output JSON (a real 3-question run).
    // FAKE_GUFO_EVAL=missing-data answers like Gufo 0.40.0 when it can't find its questions file.
    if (Environment.GetEnvironmentVariable("FAKE_GUFO_EVAL") == "missing-data")
    {
        Console.Error.WriteLine("eval: cannot open evaluation data");
        return 1;
    }
    var outIndex = Array.IndexOf(args, "--output");
    foreach (var line in File.ReadAllLines(Path.Combine(dir, "eval-output.txt")))
    {
        if (line.StartsWith("eval: wrote", StringComparison.Ordinal) && outIndex < 0) continue;
        Console.Out.WriteLine(line);
        Console.Out.Flush();
        Thread.Sleep(300);
    }
    if (outIndex >= 0 && outIndex + 1 < args.Length) File.Copy(Path.Combine(dir, "eval-result.json"), args[outIndex + 1], overwrite: true);
    return 0;
}
if (args.Length > 0 && args[0] == "serve")
{
    // FAKE_GUFO_SERVE=1 (the busy-state pictures): answer /models like a loaded server, log one load and one request in
    // progress, and run until stopped. Otherwise serving is refused, as before.
    if (Environment.GetEnvironmentVariable("FAKE_GUFO_SERVE") == "1") return FakeServe(args);
    Console.Error.WriteLine("fake gufo: serving is not supported in tests");
    return 1;
}
return 0;   // diagnose, verify...: nothing to report

static int FakeServe(string[] args)
{
    string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
    int port = int.TryParse(Arg("--port") ?? Arg("-p"), out var p) ? p : 8080;
    var model = Arg("--model") ?? "fake-model";
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
    try { listener.Start(); }
    catch (System.Net.Sockets.SocketException e) { Console.Error.WriteLine($"fake gufo: port {port}: {e.Message}"); return 1; }
    string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
    Console.Out.WriteLine($"{Now()} [INFO] [loader] event=load_completed model={model} context_tokens=131072 sessions=2 speculative=mtp gpu_device_used_mib=31744 gpu_device_total_mib=98304");
    Console.Out.WriteLine($"{Now()} [INFO] [http] request=r1 event=received path=/v1/chat/completions");
    Console.Out.Flush();
    var body = System.Text.Json.JsonSerializer.Serialize(new { @object = "list", data = new[] { new { id = model, @object = "model", context_length = 131072 } } });
    while (true)
    {
        using var client = listener.AcceptTcpClient();
        using var stream = client.GetStream();
        var buf = new byte[8192];
        int n = stream.Read(buf, 0, buf.Length);
        var first = System.Text.Encoding.ASCII.GetString(buf, 0, n).Split('\n')[0];
        bool models = first.Contains("/models", StringComparison.Ordinal);
        var content = models ? body : "{\"error\":\"fake gufo answers /models only\"}";
        var bytes = System.Text.Encoding.UTF8.GetBytes(content);
        var head = $"HTTP/1.1 {(models ? "200 OK" : "404 Not Found")}\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
        stream.Write(System.Text.Encoding.ASCII.GetBytes(head));
        stream.Write(bytes);
    }
}
