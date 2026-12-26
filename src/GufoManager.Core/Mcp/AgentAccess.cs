using GufoManager.Core.Gateway;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Mcp;

/// <summary>What callers without a connection of their own may do with the agent tools. Each step includes the ones before it.</summary>
public enum ToolAccess
{
    /// <summary>No tools.</summary>
    None,
    /// <summary>The reading tools: models, groups, GPU memory, errors, benchmarks.</summary>
    Read,
    /// <summary>Also start and stop models, and switch groups.</summary>
    Start,
    /// <summary>Also make, change and delete groups and model settings.</summary>
    Edit,
}

/// <summary>
/// Who may do what with the agent tools, for the two kinds of caller without a connection: programs on this PC, and
/// devices with the shared key. Each has its own permission, and neither changes the other's or a connection's (a
/// connection has <see cref="Connection.Level"/>). All are set on Connect > Connections. <see cref="AppSettings.McpEnabled"/>
/// turns the tools off for everyone, connections included.
/// </summary>
public static class AgentAccess
{
    /// <summary><see cref="AppSettings.AccessVersion"/> once each permission stands on its own.</summary>
    public const int Version = 1;

    /// <summary>Programs on this PC without a connection.</summary>
    public static ToolAccess Programs(AppSettings s) => !s.McpControl ? ToolAccess.Read : s.McpManage ? ToolAccess.Edit : ToolAccess.Start;

    public static void SetPrograms(AppSettings s, ToolAccess access)
    {
        s.McpControl = access >= ToolAccess.Start;
        s.McpManage = access >= ToolAccess.Edit;
    }

    /// <summary>Devices with the shared key, as chosen. See <see cref="NetworkAccess.Tools"/> for what is in effect.</summary>
    public static ToolAccess Devices(AppSettings s) => !s.GatewayMcp ? ToolAccess.None : !s.GatewayMcpControl ? ToolAccess.Read
        : s.GatewayManage ? ToolAccess.Edit : ToolAccess.Start;

    /// <param name="rest">The same tools as a REST API too; never without the tools themselves.</param>
    public static void SetDevices(AppSettings s, ToolAccess access, bool rest)
    {
        s.GatewayMcp = access >= ToolAccess.Read;
        s.GatewayMcpControl = access >= ToolAccess.Start;
        s.GatewayManage = access >= ToolAccess.Edit;
        s.GatewayRest = rest && s.GatewayMcp;
    }

    /// <summary>
    /// Settings from before each permission stood on its own: devices could start or edit only while programs on this PC
    /// could too. Whatever wasn't in effect because of that is turned off for good, so nobody may do more afterwards.
    /// Returns a line for Activity for each change.
    /// </summary>
    public static IReadOnlyList<string> Migrate(AppSettings s)
    {
        var lines = new List<string>();
        if (s.AccessVersion >= Version) return lines;
        var devices = Devices(s);
        var most = Programs(s);
        bool programs = s.McpManage && most < ToolAccess.Edit;
        bool shared = devices > most || (devices < ToolAccess.Start && s.GatewayMcpControl) || (devices < ToolAccess.Edit && s.GatewayManage) || (devices == ToolAccess.None && s.GatewayRest);
        SetPrograms(s, most);
        SetDevices(s, devices < most ? devices : most, s.GatewayRest);
        s.AccessVersion = Version;
        if (programs) lines.Add("Programs without a connection: changing groups and model settings was ticked but not in effect, so it's now off");
        if (shared) lines.Add("Existing devices: what was ticked for them but not in effect is now off. They may do what they could before (Connect > Connections)");
        return lines;
    }
}
