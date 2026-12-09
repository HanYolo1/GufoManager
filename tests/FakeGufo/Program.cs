// A stand-in gufo.exe for Gufo Manager's UI smoke tests. It prints what a real Gufo 0.40.0 printed for the
// same command (recorded under tests/GufoManager.Tests/Fixtures/gufo-0.40.0) and refuses to serve anything.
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
    Console.Error.WriteLine("fake gufo: serving is not supported in tests");
    return 1;
}
return 0;   // diagnose, verify...: nothing to report

