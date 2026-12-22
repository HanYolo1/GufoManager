using GufoManager.Core.Settings;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

public class AppSnippetTests
{
    [Fact]
    public void Continue_entry_has_the_three_values()
    {
        var y = AppSnippets.Continue("http://127.0.0.1:8080/v1", "Qwen4-35B-A3B");
        Assert.Contains("provider: openai", y);
        Assert.Contains("model: Qwen4-35B-A3B", y);
        Assert.Contains("apiBase: http://127.0.0.1:8080/v1", y);
        Assert.Contains("apiKey: none", y);
        Assert.StartsWith("models:", y);
    }

    [Fact]
    public void Environment_lines_are_powershell()
    {
        var e = AppSnippets.EnvironmentVariables("http://127.0.0.1:8080/v1", "m");
        Assert.Contains("$env:OPENAI_BASE_URL = \"http://127.0.0.1:8080/v1\"", e);
        Assert.Contains("$env:OPENAI_API_KEY = \"none\"", e);
    }
}

public class DiagnosticsTests
{
    [Fact]
    public void The_machine_fingerprint_and_pci_ids_are_hidden()
    {
        const string diagnose = "=== Machine Fingerprint ===\r\nFingerprint ID      : e5fed50843a8c81656d12208104dcb2befaf39812d2c538a0a015d22a2874177\r\n" +
                                "      - pciId: 0000:c5:00.0\r\n      - pciId: unavailable\r\n      - pciId: \r\n      - computeUnits: 20\r\n";
        var r = Diagnostics.Redact(diagnose, null, null);
        Assert.DoesNotContain("e5fed508", r);
        Assert.DoesNotContain("c5:00.0", r);
        Assert.Contains("Fingerprint ID      : <hidden>", r);
        Assert.Contains("- pciId: unavailable", r);   // nothing to hide
        Assert.Contains("- computeUnits: 20", r);
        Assert.Contains("=== Machine Fingerprint ===", r); // the heading stays
    }
    private static DiagnosticsInput Input(string settings = "{}", params string[] log) => new(
        "Gufo Manager 0.1.0", "Windows 11", "0.40.0", "Running", @"C:\Gufo\gufo.exe serve --port 8080",
        settings, @"C: 500 GB free", "all good", log, Array.Empty<string>());

    [Fact]
    public void Hides_the_user_folder_and_name()
    {
        var text = Diagnostics.Build(Input("{ \"LogDir\": \"C:\\\\Users\\\\pat\\\\logs\" }", @"opened C:\Users\pat\llm\x.gguf", "user pat started it"),
            userProfile: @"C:\Users\pat", userName: "pat");
        Assert.DoesNotContain("pat", text.Replace("path", ""), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"%USERPROFILE%\llm\x.gguf", text);
        Assert.Contains("%USERPROFILE%\\\\logs", text);
        Assert.Contains("user <user> started", text);
    }

    [Theory]
    [InlineData("token hf_abcdefghijklmnopqrstuvwxyz1234", "hf_abcdefghijklmnopqrstuvwxyz1234")]
    [InlineData("gufo serve --api-key s3cret --port 1", "s3cret")]
    [InlineData("HF token=abc123def", "abc123def")]
    [InlineData("\"password\": \"hunter22\"", "hunter22")]
    public void Hides_secrets(string line, string secret)
    {
        var text = Diagnostics.Redact(line, null, null);
        Assert.DoesNotContain(secret, text);
    }

    [Fact]
    public void Has_every_section()
    {
        var text = Diagnostics.Build(Input(log: "line one"));
        foreach (var s in new[] { "Gufo: 0.40.0", "## Text server", "Command line:", "## Disk", "## Settings", "## gufo diagnose", "all good", "line one", "errors.log", "(empty)" })
            Assert.Contains(s, text);
    }
}

public class DiskSpaceTests
{
    private const long GB = 1L << 30;

    [Fact]
    public void Enough_room_is_fine() =>
        Assert.Null(DiskSpace.CheckUpdate(600_000_000, 2 * GB, @"C:\Gufo", 50 * GB, @"C:\Users\x\AppData\Local\GufoManager\downloads", 50 * GB));

    [Fact]
    public void Too_little_room_on_the_gufo_drive_says_so()
    {
        var msg = DiskSpace.CheckUpdate(600_000_000, 2 * GB, @"D:\Gufo", 2 * GB);
        Assert.NotNull(msg);
        Assert.Contains("D: has", msg);
        Assert.Contains("nothing was changed", msg);
    }

    [Fact]
    public void Download_counts_on_the_same_drive()
    {
        // 3.2 GB free: enough to unpack (2 GB + 1 GB margin) but not also to download 0.6 GB first.
        Assert.NotNull(DiskSpace.CheckUpdate(600_000_000, 2 * GB, @"C:\Gufo", (long)(3.2 * GB), @"C:\cache", (long)(3.2 * GB)));
        Assert.Null(DiskSpace.CheckUpdate(600_000_000, 2 * GB, @"C:\Gufo", (long)(3.2 * GB), @"E:\cache", 10 * GB));
    }

    [Fact]
    public void Unknown_free_space_does_not_block() => Assert.Null(DiskSpace.CheckUpdate(600_000_000, 2 * GB, @"C:\Gufo", null));

    [Fact]
    public void Model_update_needs_its_download_plus_the_margin()
    {
        // Qwen4's update is up to 39.4 GB: 40 GB free is short once the 1 GB margin is counted.
        var msg = DiskSpace.CheckModelUpdate("Qwen4 35B-A3B", (long)(39.4 * GB), @"D:\llm\gufo", 40 * GB);
        Assert.NotNull(msg);
        Assert.Contains("D: has", msg);
        Assert.Contains("Qwen4 35B-A3B", msg);
        Assert.Null(DiskSpace.CheckModelUpdate("Qwen4 35B-A3B", (long)(39.4 * GB), @"D:\llm\gufo", 41 * GB));
    }

    [Fact]
    public void Model_update_of_unknown_size_or_free_space_does_not_block()
    {
        Assert.Null(DiskSpace.CheckModelUpdate("x", 0, @"C:\llm", 1));
        Assert.Null(DiskSpace.CheckModelUpdate("x", 5 * GB, @"C:\llm", null));
    }

    [Fact]
    public void Counts_files_in_subfolders()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-disk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "a"));
        File.WriteAllBytes(Path.Combine(dir, "x.bin"), new byte[100]);
        File.WriteAllBytes(Path.Combine(dir, "a", "y.bin"), new byte[50]);
        try { Assert.Equal(150, DiskSpace.FolderBytes(dir)); }
        finally { Directory.Delete(dir, true); }
        Assert.Equal(0, DiskSpace.FolderBytes(dir));
    }
}

public class SettingsTransferTests
{
    [Fact]
    public void Export_then_import_round_trips_without_the_window()
    {
        var s = SettingsStore.CreateDefaults();
        s.Servers.Add(SettingsStore.DefaultTextServer());
        s.Servers[0].Context = 131072;
        s.Window = new WindowBounds(1, 2, 3, 4);
        var json = SettingsTransfer.Export(s);
        Assert.DoesNotContain("\"Window\": {", json);
        var back = SettingsTransfer.Read(json);
        Assert.Equal(131072, back.Servers[0].Context);
        Assert.Equal(s.GufoDir, back.GufoDir);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{ \"name\": \"something else\" }")]
    [InlineData("{ \"GufoDir\": \"\" }")]
    public void Rejects_other_files(string json) =>
        Assert.Throws<InvalidDataException>(() => SettingsTransfer.Read(json));

    [Fact]
    public void Apply_keeps_the_server_objects_and_the_window()
    {
        var current = SettingsStore.CreateDefaults();
        current.Servers.Add(SettingsStore.DefaultTextServer());
        current.Window = new WindowBounds(1, 2, 3, 4);
        var server = current.Servers[0];

        var imported = SettingsStore.CreateDefaults();
        imported.Layout = GufoManager.Core.Servers.Setups.Layout;
        imported.GufoDir = @"D:\Gufo";
        imported.Servers.Add(SettingsStore.DefaultTextServer());
        imported.Servers[0].Sessions = 2;
        imported.Servers.Add(new GufoManager.Core.Servers.ServerProfile { Id = "img", Name = "Images", Port = 8081 });

        Assert.Contains(SettingsTransfer.Differences(current, imported), d => d.StartsWith("Gufo folder"));
        SettingsTransfer.ApplyInto(current, imported);

        Assert.Same(server, current.Servers[0]);
        Assert.Equal(2, server.Sessions);
        Assert.Equal(@"D:\Gufo", current.GufoDir);
        Assert.Equal(new WindowBounds(1, 2, 3, 4), current.Window);
        Assert.Equal(2, current.Servers.Count);
    }

    [Fact]
    public void A_loaded_file_never_turns_agent_tools_on_here()
    {
        var here = SettingsStore.CreateDefaults();
        here.McpEnabled = false;
        var other = SettingsStore.CreateDefaults();
        other.McpEnabled = true; other.McpControl = true; other.McpPort = 41999; other.GatewayEnabled = true;
        Assert.Equal(3, SettingsTransfer.KeptHere(here, other).Count);
        SettingsTransfer.ApplyInto(here, other);
        Assert.False(here.McpEnabled);
        Assert.False(here.McpControl);
        Assert.NotEqual(41999, here.McpPort);
        Assert.False(here.GatewayEnabled);
    }
}
