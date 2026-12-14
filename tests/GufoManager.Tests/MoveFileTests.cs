using System.Text.Json.Nodes;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.42.0: the saved settings file's optional parts.</summary>
public class MoveFileTests
{
    private static AppSettings S() => new() { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm" };

    private static readonly CheckServer[] Servers = { new("Text model", 8080, "Qwen4-35B-A3B", true, 65536), new("Embeddings", 8083, "embeddinggemma-2", false, null) };

    private static MoveContext Here(params (string, string)[] files) => new(Servers, 41180, files);

    private const string Hermes = "model:\n  base_url: http://127.0.0.1:8080/v1\nmcp_servers:\n  gufo-manager:\n    url: 'http://127.0.0.1:41180/mcp'\n";
    private const string Continue = "models:\n  - apiBase: http://localhost:8083/v1\n  - apiBase: http://localhost:11434\n";

    [Fact]
    public void Sections_are_saved_and_read_back_and_connected_apps_say_what_to_do()
    {
        var json = MoveFile.Write(S(), null, Here(("Hermes", Hermes), ("Continue", Continue), ("OpenCode", "{}")), new[] { "connectApps" });
        Assert.DoesNotContain(@"C:\\Users", json);
        var file = MoveFile.Read(json);
        Assert.Equal(2, file.Format);
        Assert.Equal(@"C:\Gufo", file.Settings.GufoDir);
        Assert.Empty(file.Notes);
        var preview = new ConnectAppsSection().Preview(file.Sections["connectApps"], Here(("Hermes", Hermes)));
        Assert.Equal(new[]
        {
            "Hermes (Text model, Gufo Manager's tools): already set up on this PC.",
            "Continue (Embeddings): set it up on Connect apps.",
        }, preview);
        Assert.Equal("Hermes, Continue", new ConnectAppsSection().Summary(Here(("Hermes", Hermes), ("Continue", Continue))));
        Assert.Equal("none found on this PC", new ConnectAppsSection().Summary(Here()));
    }

    [Fact]
    public void Unticked_sections_are_left_out_and_old_files_still_load()
    {
        var file = MoveFile.Read(MoveFile.Write(S(), null, Here(("Hermes", Hermes)), Array.Empty<string>()));
        Assert.Empty(file.Sections);
        var old = MoveFile.Read(SettingsTransfer.Export(S()));
        Assert.Equal(1, old.Format);
        Assert.Equal(@"C:\llm", old.Settings.ModelsDir);
    }

    [Fact]
    public void Parts_from_a_newer_version_are_skipped_with_a_note()
    {
        var root = JsonNode.Parse(MoveFile.Write(S(), null, Here(), new[] { "connectApps" }))!;
        root["format"] = 7;
        root["sections"]!["benchmarks"] = new JsonObject { ["x"] = 1 };
        var file = MoveFile.Read(root.ToJsonString());
        Assert.Equal(new[] { "This file has a part (\"benchmarks\") from a newer Gufo Manager; it was skipped." }, file.Notes);
        Assert.True(file.Sections.ContainsKey("connectApps"));
        root["sections"]!.AsObject().Remove("settings");
        Assert.Throws<InvalidDataException>(() => MoveFile.Read(root.ToJsonString()));
        Assert.Throws<InvalidDataException>(() => MoveFile.Read("[1]"));
    }
}
