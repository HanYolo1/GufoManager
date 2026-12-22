using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Updates;

namespace GufoManager.Tests;

/// <summary>0.65.4: nothing starts Gufo from its folder while an update swaps it.</summary>
public class UpdateStartGuardTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gm-guard-" + Guid.NewGuid().ToString("N"));
    private readonly AppSettings _s;
    private readonly ServerManager _servers;
    // No model: past the guard, Start stops at "Choose a model first." and never runs anything.
    private readonly ServerProfile _p = new() { Id = "x", Name = "X", Port = 58231, Model = "" };

    public UpdateStartGuardTests()
    {
        _s = new AppSettings { GufoDir = Path.Combine(_root, "Gufo") };
        MakeGufo(_s.GufoDir, "0.43.0");
        _servers = new ServerManager(() => _s, new GufoCli(() => _s));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private static void MakeGufo(string dir, string version)
    {
        Directory.CreateDirectory(dir);
        // A real program that ends at once: the update asks the installed gufo.exe for its version.
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), Path.Combine(dir, "gufo.exe"));
        File.WriteAllText(Path.Combine(dir, "version.txt"), version);
    }

    [Fact]
    public async Task Starts_and_restarts_are_refused_while_held_and_work_again_after()
    {
        var before = _servers.Start(_p);
        Assert.NotEqual(ServerManager.StartsHeldText, before);
        var hold = await _servers.HoldStartsAsync();
        Assert.True(_servers.StartsHeld);
        Assert.Equal(ServerManager.StartsHeldText, _servers.Start(_p));
        Assert.Equal(ServerManager.StartsHeldText, await _servers.RestartAsync(_p));
        Assert.Equal(before, hold.Start(_p));   // the update itself may
        await Assert.ThrowsAsync<InvalidOperationException>(() => _servers.HoldStartsAsync());
        hold.Dispose();
        hold.Dispose();
        Assert.False(_servers.StartsHeld);
        Assert.Equal(before, _servers.Start(_p));
        Assert.Throws<ObjectDisposedException>(() => hold.Start(_p));
    }

    [Fact]
    public async Task Another_engines_server_isnt_held_back()
    {
        using var hold = await _servers.HoldStartsAsync();
        Assert.NotEqual(ServerManager.StartsHeldText, _servers.Start(new ServerProfile { Id = "e", Name = "E", Port = 58232, Engine = "none-such" }));
    }

    [Fact]
    public async Task The_hold_waits_for_a_start_that_just_happened()
    {
        _servers.Start(_p);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var hold = await _servers.HoldStartsAsync();
        Assert.True(clock.ElapsedMilliseconds >= 1000, $"held after {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task A_download_waits_for_the_update_and_an_update_for_a_download_thats_starting()
    {
        var starting = _servers.TryBeginStart();
        Assert.NotNull(starting);
        var holding = _servers.HoldStartsAsync();
        Assert.Null(_servers.TryBeginStart());   // the next one in the queue
        await Task.Delay(2000);
        Assert.False(holding.IsCompleted);       // its gufo.exe isn't there yet to be stopped
        starting.Dispose();
        starting.Dispose();
        using (await holding.WaitAsync(TimeSpan.FromSeconds(20))) Assert.Null(_servers.TryBeginStart());
        using var after = _servers.TryBeginStart();
        Assert.NotNull(after);
    }

    /// <summary>Asks for a server during the check in place, as an app or an agent would.</summary>
    private sealed class AsksDuringSwap(string gufoDir, Func<string?> start, bool pass) : IGufoValidator
    {
        public string? Answer;
        public Task<ValidationReport> ValidateAsync(string dir, string? expected, CancellationToken ct)
        {
            bool inPlace = string.Equals(dir, gufoDir, StringComparison.OrdinalIgnoreCase);
            if (inPlace) Answer = start();
            return Task.FromResult(new ValidationReport("0.44.0", new[] { new CheckResult("version", pass || !inPlace, "") }));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // a failed update, put back, lets go too
    public async Task An_app_asking_during_an_update_starts_nothing_until_it_ends(bool pass)
    {
        var zip = Path.Combine(_root, "gufo-v0.44.0-windows-x86_64.zip");
        MakeGufo(Path.Combine(_root, "new"), "0.44.0");
        System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(_root, "new"), zip);
        var asks = new AsksDuringSwap(_s.GufoDir, () => _servers.Start(_p), pass);
        var updates = new UpdateService(() => _s, new GufoCli(() => _s), _servers, new GufoInstaller(() => _s, asks));

        var run = updates.InstallZipAsync(zip, "0.44.0", new Progress<UpdateProgress>(), CancellationToken.None);
        if (pass) await run; else await Assert.ThrowsAsync<InvalidOperationException>(() => run);

        Assert.Equal(ServerManager.StartsHeldText, asks.Answer);
        Assert.False(_servers.StartsHeld);
        Assert.Equal(pass ? "0.44.0" : "0.43.0", File.ReadAllText(Path.Combine(_s.GufoDir, "version.txt")));
    }
}
