using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Gufo;

public sealed record GufoVersion(string Version, string? Commit)
{
    public Version? Parsed => GufoCli.ParseVersionNumber(Version);
}

public sealed record CommandResult(int ExitCode, string Output)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Runs gufo.exe commands with the environment Gufo Manager is configured for.</summary>
public sealed partial class GufoCli
{
    private readonly Func<AppSettings> _settings;

    /// <param name="exeOverride">Run this gufo.exe instead of the configured one (used to test a staged update).</param>
    public GufoCli(Func<AppSettings> settings, string? exeOverride = null)
    {
        _settings = settings;
        ExeOverride = exeOverride;
    }

    public string? ExeOverride { get; }
    public string Exe => ExeOverride ?? _settings().GufoExe;
    public bool Exists => File.Exists(Exe);

    /// <summary>Sets the variables gufo reads, whatever the environment this app was started with.</summary>
    public static void ApplyEnvironment(IDictionary<string, string?> env, AppSettings s)
    {
        env["GUFO_MODELS_DIR"] = s.ModelsDir;
        env["HF_HOME"] = s.HfHome;
        if (!env.TryGetValue("HF_TOKEN", out var tok) || string.IsNullOrEmpty(tok))
        {
            var userTok = Environment.GetEnvironmentVariable("HF_TOKEN", EnvironmentVariableTarget.User);
            if (!string.IsNullOrEmpty(userTok)) env["HF_TOKEN"] = userTok;
        }
    }

    public ProcessStartInfo StartInfo(IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(Exe) ?? Environment.CurrentDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        ApplyEnvironment(psi.Environment, _settings());
        return psi;
    }

    /// <summary>Runs gufo to completion. <paramref name="onText"/> receives output as it arrives.</summary>
    public Task<CommandResult> RunAsync(IEnumerable<string> args, Action<string>? onText = null, CancellationToken ct = default) =>
        RunAsync(args, onText, null, ct);

    /// <param name="onStarted">0.63.0: gets the process id once gufo has started.</param>
    public async Task<CommandResult> RunAsync(IEnumerable<string> args, Action<string>? onText, Action<int>? onStarted, CancellationToken ct)
    {
        using var p = new Process { StartInfo = StartInfo(args) };
        var all = new StringBuilder();
        var gate = new object();
        void Emit(string s) { lock (gate) { all.Append(s); onText?.Invoke(s); } }

        p.Start();
        onStarted?.Invoke(p.Id);
        p.StandardInput.Close();
        var outTask = Pump(p.StandardOutput, Emit, ct);
        var errTask = Pump(p.StandardError, Emit, ct);
        try
        {
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
        return new CommandResult(p.ExitCode, all.ToString());
    }

    private static async Task Pump(StreamReader r, Action<string> emit, CancellationToken ct)
    {
        var buf = new char[4096];
        try
        {
            int n;
            while ((n = await r.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0) emit(new string(buf, 0, n));
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
    }

    public async Task<GufoVersion?> GetVersionAsync(CancellationToken ct = default)
    {
        if (!Exists) return null;
        var r = await RunAsync(new[] { "--version" }, null, ct).ConfigureAwait(false);
        return r.Ok ? ParseVersion(r.Output) : null;
    }

    public static GufoVersion? ParseVersion(string output)
    {
        var m = VersionRegex().Match(output);
        if (!m.Success) return null;
        return new GufoVersion(m.Groups[1].Value, m.Groups[2].Success ? m.Groups[2].Value : null);
    }

    /// <summary>"v0.40.0", "0.40.0" or "0.41.0-rc.1" to a comparable version (pre-release part dropped).</summary>
    public static Version? ParseVersionNumber(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim().TrimStart('v', 'V');
        var dash = t.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) t = t[..dash];
        return System.Version.TryParse(t, out var v) ? v : null;
    }

    /// <summary>Every model gufo offers (with <paramref name="registry"/>, also those of registry extensions).</summary>
    public async Task<ModelCatalog?> GetCatalogAsync(bool registry, CancellationToken ct = default)
    {
        if (!Exists) return null;
        var args = new List<string> { "model", "list", "--json" };
        if (registry) args.Add("--registry");
        var r = await RunAsync(args, null, ct).ConfigureAwait(false);
        if (!r.Ok) return null;
        return ModelCatalog.Parse(ExtractJson(r.Output));
    }

    /// <summary>gufo may print warnings around its JSON; keep the outermost object.</summary>
    public static string ExtractJson(string output)
    {
        int start = output.IndexOf('{'), end = output.LastIndexOf('}');
        return start >= 0 && end > start ? output[start..(end + 1)] : output;
    }

    [GeneratedRegex(@"gufo version\s+(\S+)(?:\s+\(([0-9a-fA-F]+)\))?")]
    private static partial Regex VersionRegex();
}
