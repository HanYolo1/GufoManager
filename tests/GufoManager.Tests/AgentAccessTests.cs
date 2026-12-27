using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>Programs without a connection and devices with the shared key each have their own permission; older settings never give more.</summary>
public class AgentAccessTests
{
    private const string Hash = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

    /// <summary>What was in effect before each permission stood on its own, as that version worked it out.</summary>
    private static (ToolAccess Programs, ToolAccess Devices, bool RestApi) Before(AppSettings s, string? hash)
    {
        var programs = !s.McpControl ? ToolAccess.Read : s.McpManage ? ToolAccess.Edit : ToolAccess.Start;
        bool key = s.GatewayRequireKey && hash is not null, tools = s.GatewayMcp && s.McpEnabled;
        bool start = tools && s.GatewayMcpControl && s.McpControl && key;
        return (programs, start && s.GatewayManage && s.McpManage ? ToolAccess.Edit : start ? ToolAccess.Start : tools ? ToolAccess.Read : ToolAccess.None,
            tools && s.GatewayRest && key);
    }

    private static (ToolAccess, ToolAccess, bool) Now(AppSettings s, string? hash)
    {
        var a = NetworkAccess.From(s, hash);
        return (AgentAccess.Programs(s), a.Tools, a.RestInEffect);
    }

    private static AppSettings Old(int bits) => new()
    {
        McpEnabled = (bits & 1) != 0, McpControl = (bits & 2) != 0, McpManage = (bits & 4) != 0, McpTokenRequired = (bits & 8) != 0,
        GatewayMcp = (bits & 16) != 0, GatewayMcpControl = (bits & 32) != 0, GatewayManage = (bits & 64) != 0, GatewayRest = (bits & 128) != 0,
        GatewayRequireKey = (bits & 256) != 0,
    };

    [Fact]
    public void Migrating_changes_nobodys_rights_whatever_was_ticked()
    {
        for (int bits = 0; bits < 512; bits++)
            foreach (var hash in new[] { Hash, null })
            {
                var s = Old(bits);
                var before = Before(s, hash);
                AgentAccess.Migrate(s);
                Assert.True(before == Now(s, hash), $"{bits}: {before} became {Now(s, hash)}");
                Assert.Equal((bits & 1) != 0, s.McpEnabled);
                Assert.Equal((bits & 8) != 0, s.McpTokenRequired);
                Assert.Equal((bits & 256) != 0, s.GatewayRequireKey);
            }
    }

    [Fact]
    public void A_tick_that_had_no_effect_never_comes_back_later()
    {
        for (int bits = 0; bits < 512; bits++)
        {
            var s = Old(bits);
            var (programs, _, _) = Before(s, Hash);
            AgentAccess.Migrate(s);
            // Letting programs do everything afterwards gives devices nothing more.
            var devices = AgentAccess.Devices(s);
            AgentAccess.SetPrograms(s, ToolAccess.Edit);
            Assert.Equal(devices, AgentAccess.Devices(s));
            Assert.True(devices <= programs || devices <= ToolAccess.Read);
        }
    }

    [Fact]
    public void Migrating_runs_once_and_says_what_it_turned_off()
    {
        var s = new AppSettings { McpManage = true, GatewayMcp = true, GatewayMcpControl = true, GatewayManage = true };
        Assert.Equal(2, AgentAccess.Migrate(s).Count);
        Assert.Equal((ToolAccess.Read, ToolAccess.Read), (AgentAccess.Programs(s), AgentAccess.Devices(s)));
        // A later choice for devices alone stays.
        AgentAccess.SetDevices(s, ToolAccess.Edit, rest: true);
        Assert.Empty(AgentAccess.Migrate(s));
        Assert.Equal(ToolAccess.Edit, AgentAccess.Devices(s));

        var same = new AppSettings { McpControl = true, GatewayMcp = true, GatewayMcpControl = true, GatewayRest = true };
        Assert.Empty(AgentAccess.Migrate(same));
        Assert.Empty(AgentAccess.Migrate(new AppSettings()));
    }

    [Fact]
    public void Loading_settings_migrates_them_and_saving_keeps_it()
    {
        var dir = Directory.CreateTempSubdirectory("gm-access-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, """{"GufoDir":"C:\\Gufo","ModelsDir":"C:\\llm","GatewayMcp":true,"GatewayMcpControl":true,"McpToken":"abc","McpPort":41999}""");
            var store = new SettingsStore(path);
            var s = store.Load();
            Assert.Single(store.AccessChanges);
            Assert.Equal((ToolAccess.Read, AgentAccess.Version, "abc", 41999), (AgentAccess.Devices(s), s.AccessVersion, s.McpToken, s.McpPort));
            AgentAccess.SetDevices(s, ToolAccess.Start, rest: false);
            store.Save(s);
            var again = new SettingsStore(path);
            Assert.Equal(ToolAccess.Start, AgentAccess.Devices(again.Load()));
            Assert.Empty(again.AccessChanges);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData(ToolAccess.Read)]
    [InlineData(ToolAccess.Start)]
    [InlineData(ToolAccess.Edit)]
    public void Each_permission_is_its_own(ToolAccess access)
    {
        var s = new AppSettings { GatewayRequireKey = true };
        AgentAccess.SetPrograms(s, access);
        Assert.Equal((access, ToolAccess.None), (AgentAccess.Programs(s), NetworkAccess.From(s, Hash).Tools));
        AgentAccess.SetPrograms(s, ToolAccess.Read);
        AgentAccess.SetDevices(s, access, rest: true);
        Assert.Equal((ToolAccess.Read, access), (AgentAccess.Programs(s), NetworkAccess.From(s, Hash).Tools));
        Assert.True(NetworkAccess.From(s, Hash).RestInEffect);
    }

    [Fact]
    public void Devices_need_the_key_to_start_and_the_switch_turns_off_everything()
    {
        var s = new AppSettings { GatewayRequireKey = true };
        AgentAccess.SetDevices(s, ToolAccess.Edit, rest: true);
        Assert.Equal(ToolAccess.Read, NetworkAccess.From(s, null).Tools);
        s.GatewayRequireKey = false;
        Assert.Equal((ToolAccess.Read, false), (NetworkAccess.From(s, Hash).Tools, NetworkAccess.From(s, Hash).RestInEffect));
        s.GatewayRequireKey = true; s.McpEnabled = false;
        Assert.Equal((ToolAccess.None, false), (NetworkAccess.From(s, Hash).Tools, NetworkAccess.From(s, Hash).RestInEffect));
        AgentAccess.SetDevices(s, ToolAccess.None, rest: true);
        Assert.False(s.GatewayRest);
    }

    [Fact]
    public void A_loaded_file_changes_no_permission_here()
    {
        var here = new AppSettings();
        AgentAccess.Migrate(here);
        var other = new AppSettings { AccessVersion = 0 };
        AgentAccess.SetPrograms(other, ToolAccess.Edit);
        AgentAccess.SetDevices(other, ToolAccess.Edit, rest: true);
        SettingsTransfer.ApplyInto(here, other);
        Assert.Equal((ToolAccess.Read, ToolAccess.None, AgentAccess.Version), (AgentAccess.Programs(here), AgentAccess.Devices(here), here.AccessVersion));
    }

    /// <summary>A connection's tools follow its own level, whatever programs and the shared key may do.</summary>
    [Theory]
    [InlineData(ConnectionLevel.Use, false, false)]
    [InlineData(ConnectionLevel.Start, true, false)]
    [InlineData(ConnectionLevel.Edit, true, true)]
    public async Task A_connection_has_its_own_permission(ConnectionLevel level, bool starts, bool edits)
    {
        var c = new Connection { Id = "c", Name = "Agent", Kind = ConnectionKind.Agent, Level = level, AllModels = true };
        var tools = new Yes();
        var server = new McpServer(tools, "x");
        async Task<bool> Runs(string tool)
        {
            tools.Called = false;
            await server.HandleTextAsync($$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{} } }""",
                McpCaller.OtherDevice(c.MayStart, null, c.MayEdit, c));
            return tools.Called;
        }
        Assert.True(await Runs("list_models"));
        Assert.Equal(starts, await Runs("start_model"));
        Assert.Equal(edits, await Runs("create_group"));
        Assert.False(await Runs("edit_setup"));
    }

    private sealed class Yes : IMcpTools
    {
        public bool Called;
        public Task<McpToolResult> CallAsync(string name, System.Text.Json.Nodes.JsonObject arguments, CancellationToken ct)
        {
            Called = true;
            return Task.FromResult(new McpToolResult("ok"));
        }
    }
}
