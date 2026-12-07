// A stand-in gufo.exe for Gufo Manager's UI smoke tests. It prints what a real Gufo 0.40.0 printed for the
// same command (recorded under tests/GufoManager.Tests/Fixtures/gufo-0.40.0) and refuses to serve anything.
var dir = Path.Combine(AppContext.BaseDirectory, "fixtures");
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
if (file is not null && File.Exists(Path.Combine(dir, file)))
{
    Console.Out.Write(File.ReadAllText(Path.Combine(dir, file)));
    return 0;
}
if (args.Length > 0 && args[0] == "serve")
{
    Console.Error.WriteLine("fake gufo: serving is not supported in tests");
    return 1;
}
return 0;   // diagnose, verify...: nothing to report
