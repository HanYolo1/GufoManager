using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

public class ProfileFilesTests
{
    private static readonly RunnableModel Qwen = new("qwen4-35b", "Qwen4 35B", ServerKind.Llm, "qwen4-35b", 20L << 30);
    private static readonly RunnableModel Voice = new("whisper", "Whisper", ServerKind.Asr, "whisper", 1L << 30);

    private static AppSettings WithProfile(out TaskProfile p)
    {
        var s = new AppSettings();
        Setups.FreshStart(s, null);
        Setups.Ensure(s, new[] { Qwen, Voice });
        var chat = Setups.For(s, Qwen)[0];
        chat.Port = 9999; chat.Host = "0.0.0.0"; chat.ExtraArgs = "--api-key secret123";
        p = new TaskProfile { Id = "p", Name = "Chat", Servers = { chat.Id, Setups.For(s, Voice)[0].Id }, Context = { [chat.Id] = 65536 } };
        s.Profiles.Add(p);
        return s;
    }

    [Fact]
    public void Export_carries_no_keys_addresses_or_ports()
    {
        var s = WithProfile(out var p);
        var json = ProfileFiles.Export(p, s);
        Assert.DoesNotContain("secret123", json);
        Assert.DoesNotContain("0.0.0.0", json);
        Assert.DoesNotContain("9999", json);
        Assert.Contains("\"context\": 65536", json);
    }

    [Fact]
    public void Import_uses_setups_it_has_makes_new_ones_and_skips_missing_models()
    {
        var s = WithProfile(out var p);
        var json = ProfileFiles.Export(p, s).Replace("\"whisper\"", "\"not-here\"");
        var r = ProfileFiles.Import(json, s, new[] { Qwen, Voice });
        Assert.Equal("Chat 2", r.Profile.Name);
        Assert.Single(r.Added);                         // 64K context differs from the default setup's: a new setup
        Assert.Equal(65536, r.Added[0].Context);
        Assert.NotEqual(9999, r.Added[0].Port);
        Assert.Equal(new[] { "not-here" }, r.Skipped);
        Assert.Throws<FormatException>(() => ProfileFiles.Import("{\"kind\":\"other\"}", s, new[] { Qwen }));
        Assert.Throws<FormatException>(() => ProfileFiles.Import("not json", s, new[] { Qwen }));
        // Wrong types anywhere: a plain refusal, never a crash
        foreach (var bad in new[] { "{\"kind\":1}", "{\"kind\":\"gufo-manager-profile\",\"format\":\"1\"}", "{\"kind\":\"gufo-manager-profile\",\"format\":1.5}" })
            Assert.Throws<FormatException>(() => ProfileFiles.Import(bad, s, new[] { Qwen }));
    }

    [Fact]
    public void Wrong_typed_setups_are_skipped_and_nothing_is_left_behind_on_failure()
    {
        var s = new AppSettings(); Setups.FreshStart(s, null); s.Servers.Clear();
        var r = ProfileFiles.Import("{\"kind\":\"gufo-manager-profile\",\"format\":1,\"name\":7,\"setups\":[{\"model\":5},{\"model\":\"qwen4-35b\",\"label\":[1],\"context\":\"x\"}]}",
                                    s, new[] { Qwen });
        Assert.Equal("Imported profile", r.Profile.Name);
        Assert.Single(r.Profile.Servers);
        Assert.Contains(r.Added, a => a.IsDefaultSetup);   // the default setup it made is part of the import (Undo removes it)
        int servers = s.Servers.Count, profiles = s.Profiles.Count;
        Assert.Throws<FormatException>(() => ProfileFiles.Import(new string(' ', 300 * 1024), s, new[] { Qwen }));
        Assert.Equal(servers, s.Servers.Count);
        Assert.Equal(profiles, s.Profiles.Count);
    }
}
