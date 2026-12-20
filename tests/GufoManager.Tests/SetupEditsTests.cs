using System.Text.Json.Nodes;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

/// <summary>Redesign: what agents and other devices may change about profiles and setups.</summary>
public class SetupEditsTests
{
    [Fact]
    public void Profile_names_follow_the_setup_name_rules_and_are_unique()
    {
        var s = new AppSettings();
        s.Profiles.Add(new TaskProfile { Id = "coding", Name = "Coding" });
        Assert.Null(SetupEdits.ProfileNameProblem(s, "Long chat 2.0"));
        Assert.NotNull(SetupEdits.ProfileNameProblem(s, "coding"));
        Assert.Null(SetupEdits.ProfileNameProblem(s, "Coding", s.Profiles[0]));   // its own name, when renaming
        foreach (var bad in new[] { "", "  ", "a/b", "x\u202Ey", "line\u2028two", new string('a', 41), "<script>" })
            Assert.NotNull(SetupEdits.ProfileNameProblem(s, bad));
    }

    [Fact]
    public void Only_safe_settings_change_and_a_bad_value_changes_nothing()
    {
        var p = new ServerProfile { Context = 32768, Sessions = 1, Port = 8080, ExtraArgs = "--x" };
        foreach (var key in new[] { "port", "extraArgs", "engine", "model", "ownModel", "diskCacheDir", "host", "key" })
        {
            var err = SetupEdits.ApplySafe(p, new JsonObject { [key] = "anything", ["context"] = 65536 }, new[] { "setup", "name" });
            Assert.Contains("can't be changed", err);
            Assert.Equal(32768, p.Context);
        }
        Assert.NotNull(SetupEdits.ApplySafe(p, new JsonObject { ["context"] = 65536, ["sessions"] = 99 }, new[] { "setup" }));
        Assert.Equal(32768, p.Context);   // checked first, so the good one didn't apply either
        Assert.NotNull(SetupEdits.ApplySafe(p, new JsonObject { ["mtp"] = "yes" }, new[] { "setup" }));
        Assert.NotNull(SetupEdits.ApplySafe(p, new JsonObject { ["context"] = -1 }, new[] { "setup" }));
        var before = SetupEdits.Snapshot(p);
        Assert.Null(SetupEdits.ApplySafe(p, new JsonObject { ["setup"] = "x", ["context"] = 131072, ["sessions"] = 2, ["mtp"] = false, ["npu"] = true,
            ["restartOnCrash"] = true, ["stopWhenIdleMinutes"] = 30 }, new[] { "setup", "name" }));
        Assert.Equal((131072, 2, false, true, true, 30), (p.Context, p.Sessions, p.Mtp, p.Npu, p.RestartOnCrash, p.StopWhenIdleMinutes));
        Assert.Equal((8080, "--x"), (p.Port, p.ExtraArgs));
        SetupEdits.Restore(p, before);
        Assert.Equal((32768, 1), (p.Context, p.Sessions));
        // Manage review L4: Undo puts back only what that edit changed.
        var snap = SetupEdits.Snapshot(p);
        SetupEdits.ApplySafe(p, new JsonObject { ["context"] = 65536 }, new[] { "setup" });
        p.Sessions = 4;   // changed in the app since
        SetupEdits.Restore(p, snap, new[] { "context" });
        Assert.Equal((32768, 4), (p.Context, p.Sessions));
    }

    [Fact]
    public void Lists_and_context_maps_are_checked()
    {
        Assert.Equal(new[] { "a", "b" }, SetupEdits.Names(new JsonObject { ["setups"] = new JsonArray("a ", "b") }, "setups", out var e1));
        Assert.Null(e1);
        SetupEdits.Names(new JsonObject { ["setups"] = new JsonArray(1) }, "setups", out var e2);
        Assert.NotNull(e2);
        Assert.Equal(65536, SetupEdits.Contexts(new JsonObject { ["context"] = new JsonObject { ["long"] = 65536 } }, "context", out _)!["LONG"]);
        SetupEdits.Contexts(new JsonObject { ["context"] = new JsonObject { ["long"] = 2_000_000 } }, "context", out var e3);
        Assert.NotNull(e3);
        Assert.Null(SetupEdits.Text(new JsonObject(), "name", out var e4));
        Assert.Null(e4);
        SetupEdits.Text(new JsonObject { ["name"] = 5 }, "name", out var e5);
        Assert.NotNull(e5);
    }

    [Fact]
    public void The_switches_are_off_by_default_never_imported_and_named_in_history()
    {
        var s = new AppSettings();
        Assert.False(s.McpManage || s.GatewayManage);
        SettingsTransfer.ApplyInto(s, new AppSettings { McpManage = true, GatewayManage = true });
        Assert.False(s.McpManage || s.GatewayManage);
        var access = new GufoManager.Core.Gateway.NetworkAccess { Mcp = true, McpControl = true, RequireKey = true, Key = "k", Manage = true };
        Assert.True(access.ManageInEffect);
        Assert.False(new GufoManager.Core.Gateway.NetworkAccess { Mcp = true, McpControl = true, RequireKey = false, Key = "k", Manage = true }.ManageInEffect);
        Assert.False(new GufoManager.Core.Gateway.NetworkAccess { Mcp = true, McpControl = false, RequireKey = true, Key = "k", Manage = true }.ManageInEffect);
    }
}
