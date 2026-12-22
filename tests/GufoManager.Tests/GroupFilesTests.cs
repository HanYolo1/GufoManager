using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

public class GroupFilesTests
{
    private static readonly RunnableModel Qwen = new("qwen4-35b", "Qwen4 35B", ServerKind.Llm, "qwen4-35b", 20L << 30);
    private static readonly RunnableModel Voice = new("whisper", "Whisper", ServerKind.Asr, "whisper", 1L << 30);

    private static AppSettings WithGroup(out ModelGroup p)
    {
        var s = new AppSettings();
        Setups.FreshStart(s, null);
        Setups.Ensure(s, new[] { Qwen, Voice });
        var chat = Setups.For(s, Qwen)[0];
        chat.Port = 9999; chat.Context = 65536; chat.Host = "0.0.0.0"; chat.ExtraArgs = "--api-key secret123";
        p = new ModelGroup { Id = "p", Name = "Chat", Models = { chat.Id, Setups.For(s, Voice)[0].Id } };
        s.Groups.Add(p);
        return s;
    }

    [Fact]
    public void Export_carries_no_keys_addresses_or_ports()
    {
        var s = WithGroup(out var p);
        var json = GroupFiles.Export(p, s);
        Assert.DoesNotContain("secret123", json);
        Assert.DoesNotContain("0.0.0.0", json);
        Assert.DoesNotContain("9999", json);
        Assert.Contains("\"context\": 65536", json);
    }

    [Fact]
    public void Import_uses_setups_it_has_makes_new_ones_and_skips_missing_models()
    {
        var s = WithGroup(out var p);
        var json = GroupFiles.Export(p, s).Replace("\"whisper\"", "\"not-here\"");
        Setups.For(s, Qwen)[0].Context = 0;             // the PC it's imported on has other settings
        var r = GroupFiles.Import(json, s, new[] { Qwen, Voice });
        Assert.Equal("Chat 2", r.Group.Name);
        Assert.Single(r.Added);                         // 64K context differs from the default setup's: a new setup
        Assert.Equal(65536, r.Added[0].Context);
        Assert.NotEqual(9999, r.Added[0].Port);
        Assert.Equal(new[] { "not-here" }, r.Skipped);
        Assert.Throws<FormatException>(() => GroupFiles.Import("{\"kind\":\"other\"}", s, new[] { Qwen }));
        Assert.Throws<FormatException>(() => GroupFiles.Import("not json", s, new[] { Qwen }));
        // Wrong types anywhere: a plain refusal, never a crash
        foreach (var bad in new[] { "{\"kind\":1}", "{\"kind\":\"gufo-manager-group\",\"format\":\"1\"}", "{\"kind\":\"gufo-manager-group\",\"format\":1.5}" })
            Assert.Throws<FormatException>(() => GroupFiles.Import(bad, s, new[] { Qwen }));
    }

    [Fact]
    public void Wrong_typed_setups_are_skipped_and_nothing_is_left_behind_on_failure()
    {
        var s = new AppSettings(); Setups.FreshStart(s, null); s.Servers.Clear();
        var r = GroupFiles.Import("{\"kind\":\"gufo-manager-group\",\"format\":1,\"name\":7,\"setups\":[{\"model\":5},{\"model\":\"qwen4-35b\",\"label\":[1],\"context\":\"x\"}]}",
                                    s, new[] { Qwen });
        Assert.Equal("Imported group", r.Group.Name);
        Assert.Single(r.Group.Models);
        Assert.Contains(r.Added, a => a.IsDefaultSetup);   // the default setup it made is part of the import (Undo removes it)
        int servers = s.Servers.Count, groups = s.Groups.Count;
        Assert.Throws<FormatException>(() => GroupFiles.Import(new string(' ', 300 * 1024), s, new[] { Qwen }));
        Assert.Equal(servers, s.Servers.Count);
        Assert.Equal(groups, s.Groups.Count);
    }
}
