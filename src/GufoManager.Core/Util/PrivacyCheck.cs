using System.Net;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Util;

public enum PrivacyTone { Good, Note, Problem }

/// <summary>What a privacy item's button does (none: information only).</summary>
public enum PrivacyAction { None, RestartServer, TurnOnThisDevice, OpenAgentTools, OpenUpdates, OpenGateway }

/// <summary>One line of the privacy check.</summary>
/// <param name="Port">The server the action is for (RestartServer).</param>
public sealed record PrivacyItem(PrivacyTone Tone, string Title, string Detail, PrivacyAction Action = PrivacyAction.None, string ActionText = "", int Port = 0);

/// <summary>A server as the check sees it.</summary>
public sealed record PrivacyServer(string Name, int Port, int? Pid, bool Running, bool AsksForNetwork);

/// <summary>Windows Firewall as read for the check: null parts weren't readable.</summary>
/// <param name="OffFor">The active network types it's turned off for ("Private", "Public", "Domain").</param>
/// <param name="OpenRules">Inbound "allow" rules that let other devices reach a Gufo or engine program, or a server's port.</param>
public sealed record FirewallState(IReadOnlyList<string> OffFor, IReadOnlyList<string> OpenRules);

/// <summary>The settings the check reports on.</summary>
public sealed record PrivacySettings(bool OnlyThisDevice, bool AppUpdates, bool GufoUpdates, bool GatewayOn, int GatewayPort,
    bool McpOn, int McpPort, bool McpControl, bool McpToken,
    bool GatewayNetwork = false, string GatewayNetworks = "", bool GatewayKey = false, bool GatewayMcp = false, bool GatewayMcpControl = false, bool GatewayRest = false, bool McpManage = false, bool GatewayManage = false);

/// <summary>
/// 0.57.0, the privacy check (Privacy page): whether servers can be reached from other devices, who is connected from
/// where, Windows Firewall, Gufo Manager's own local addresses, and what Gufo Manager sends over the internet. It only
/// reads; the one switch it has ("Only allow requests from this device") is a setting the user changes.
/// </summary>
public static class PrivacyCheck
{
    public static bool IsThisDevice(IPAddress? a) => a is not null && IPAddress.IsLoopback(a.Normalize());

    /// <summary>"0.0.0.0", "192.168.1.20": an address for people.</summary>
    public static string Show(IPAddress a) => a.Normalize().ToString();

    public static IReadOnlyList<PrivacyItem> Run(IReadOnlyList<PrivacyServer> servers, IReadOnlyList<TcpRow> tcp, FirewallState? firewall, PrivacySettings s)
    {
        var items = new List<PrivacyItem>();

        // 1. Each running server: the addresses it listens on.
        var running = servers.Where(x => x.Running).ToList();
        var here = new List<(PrivacyServer Server, string On)>();
        foreach (var sv in running)
        {
            var listens = tcp.Where(r => r.State == TcpState.Listen && r.LocalPort == sv.Port && (sv.Pid is null || r.Pid == sv.Pid) && r.Local is not null)
                             .Select(r => r.Local!).ToList();
            var open = listens.Where(a => !IsThisDevice(a)).Select(Show).Distinct().ToList();
            if (open.Count > 0)
                items.Add(new PrivacyItem(PrivacyTone.Problem, $"{sv.Name} (port {sv.Port}) accepts requests from other devices",
                    $"It listens on {string.Join(" and ", open)}, so any device on your network can use it. Gufo servers have no password.",
                    s.OnlyThisDevice ? PrivacyAction.RestartServer : PrivacyAction.TurnOnThisDevice,
                    s.OnlyThisDevice ? "Restart it on this PC only" : "Only allow this device", sv.Port));
            else if (listens.Count > 0)
                here.Add((sv, string.Join(" and ", listens.Select(Show).Distinct())));
        }
        // The fine ones on one line, so one that isn't stands out.
        if (here.Count == 1) items.Add(new PrivacyItem(PrivacyTone.Good, $"{here[0].Server.Name} (port {here[0].Server.Port}): this PC only", $"It listens on {here[0].On}."));
        else if (here.Count > 1)
            items.Add(new PrivacyItem(PrivacyTone.Good, $"{here.Count} servers: this PC only",
                $"{string.Join(", ", here.Select(h => $"{h.Server.Name} (port {h.Server.Port})"))} listen on {string.Join(" and ", here.Select(h => h.On).Distinct())}."));
        if (running.Count == 0)
        {
            var asking = servers.Where(x => x.AsksForNetwork).Select(x => x.Name).ToList();
            items.Add(s.OnlyThisDevice || asking.Count == 0
                ? new PrivacyItem(PrivacyTone.Good, "No servers are running", "When they run, they listen on this PC only.")
                : new PrivacyItem(PrivacyTone.Note, "No servers are running",
                    $"{string.Join(", ", asking)} {(asking.Count == 1 ? "is" : "are")} set to listen on the network when started (an address in its settings or extra options)."));
        }

        // 2. Connections from other devices, to a server or to Gufo Manager's own addresses.
        var ports = servers.Select(x => x.Port).Append(s.GatewayOn ? s.GatewayPort : -1).Append(s.McpOn ? s.McpPort : -1).Where(p => p > 0).ToHashSet();
        var remote = tcp.Where(r => r.State == TcpState.Established && ports.Contains(r.LocalPort) && r.Remote is not null && !IsThisDevice(r.Remote))
                        .Select(r => (Address: Show(r.Remote!), r.LocalPort)).Distinct().ToList();
        // 0.61.0: devices you let use the Gateway are expected there: listed, not a problem.
        bool viaGateway(int port) => s.GatewayOn && s.GatewayNetwork && port == s.GatewayPort;
        var gatewayUsers = remote.Where(r => viaGateway(r.LocalPort)).Select(r => r.Address).Distinct().ToList();
        remote = remote.Where(r => !viaGateway(r.LocalPort)).ToList();
        if (gatewayUsers.Count > 0)
            items.Add(new PrivacyItem(PrivacyTone.Note, gatewayUsers.Count == 1 ? "Another device is using the Gateway now" : $"{gatewayUsers.Count} other devices are using the Gateway now",
                string.Join(", ", gatewayUsers) + ". You allow other devices on Connect > Other devices.", PrivacyAction.OpenGateway, "Gateway settings"));
        if (remote.Count > 0)
            items.Add(new PrivacyItem(PrivacyTone.Problem, "Another device is connected now",
                string.Join("; ", remote.Select(r => $"{r.Address} to port {r.LocalPort} ({NameOf(r.LocalPort, servers, s)})")) + "."));
        else if (gatewayUsers.Count == 0)
            items.Add(new PrivacyItem(PrivacyTone.Good, "No other device is connected", "Only programs on this PC are connected to your servers right now."));

        // 3. Gufo Manager's own addresses: always this PC only.
        var own = new List<string>();
        if (s.GatewayOn && s.GatewayNetwork)
            items.Add(new PrivacyItem(s.GatewayKey ? PrivacyTone.Note : PrivacyTone.Problem,
                $"Gateway: open to {s.GatewayNetworks} · {(s.GatewayKey ? "key required" : "no key")}",
                $"Devices on those networks can use your running models through port {s.GatewayPort}" +
                (s.GatewayKey ? " when they send the Gateway's key." : ". Anyone on those networks can, since no key is asked for.") +
                (s.GatewayMcpControl ? " They can also use Gufo Manager's MCP tools: start servers, switch groups, and stop servers, even ones programs on this PC are using."
                    : s.GatewayMcp ? " They can also read Gufo Manager's MCP tools (servers, models, GPU memory, errors), never start or stop anything" +
                        (s.GatewayKey ? "." : "; with no key asked for, anyone on those networks can read them.") : "") +
                (s.GatewayManage ? " They can also create, edit and delete your groups and model settings (not their engine, options, paths or ports)." : "") +
                (s.GatewayRest ? " The same tools answer as a REST API at /gufo/v1, with the key only." : "") +
                " Your servers themselves still listen on this PC only.", PrivacyAction.OpenGateway, "Gateway settings"));
        else if (s.GatewayOn) own.Add($"the Gateway (port {s.GatewayPort})");
        if (s.McpOn) own.Add($"agent tools (port {s.McpPort})");
        if (own.Count > 0)
            items.Add(new PrivacyItem(PrivacyTone.Good, "Gufo Manager's own addresses: this PC only",
                $"{Capital(string.Join(" and ", own))} listen on 127.0.0.1, whatever the switch above says. The Gateway keeps no request text."));
        if (s.McpOn && s.McpControl && s.McpManage)
            items.Add(new PrivacyItem(PrivacyTone.Note, "Programs without a connection can change your groups and model settings",
                "They can create, edit and delete groups and model settings (names, context and a few run settings; never engines, options, paths or ports). " +
                "Each change is in Activity and can be undone.", PrivacyAction.OpenAgentTools, "Open Connections"));
        if (s.McpOn && s.McpControl && !s.McpToken)
            items.Add(new PrivacyItem(PrivacyTone.Note, "Programs without a connection can start and stop servers without a token",
                "Any program on this PC can use them. A token limits them to the apps you give it to.", PrivacyAction.OpenAgentTools, "Open Connections"));

        // 4. Windows Firewall.
        if (firewall is null)
            items.Add(new PrivacyItem(PrivacyTone.Note, "Windows Firewall couldn't be read", "Check it in Windows Security > Firewall & network protection."));
        else
        {
            if (firewall.OffFor.Count > 0)
                items.Add(new PrivacyItem(PrivacyTone.Problem, $"Windows Firewall is off for {string.Join(" and ", firewall.OffFor)} networks",
                    "Then nothing stops other devices from reaching a server that listens on the network. Turn it on in Windows Security."));
            else
                items.Add(new PrivacyItem(PrivacyTone.Good, "Windows Firewall is on", "For the networks this PC is on now."));
            if (firewall.OpenRules.Count > 0)
                items.Add(new PrivacyItem(PrivacyTone.Note, "The firewall lets other devices reach Gufo",
                    $"Rules: {string.Join("; ", firewall.OpenRules.Take(4))}{(firewall.OpenRules.Count > 4 ? $" and {firewall.OpenRules.Count - 4} more" : "")}. " +
                    "This matters only for a server that listens on the network. Windows adds such a rule when you click Allow on its question."));
        }

        // 5. What Gufo Manager itself sends over the internet.
        var net = new List<string>();
        if (s.AppUpdates) net.Add("asks GitHub for new Gufo Manager versions");
        if (s.GufoUpdates) net.Add("asks GitHub for new Gufo releases at start");
        items.Add(new PrivacyItem(PrivacyTone.Good, "Your prompts and replies stay on this PC",
            (net.Count > 0 ? $"Gufo Manager {string.Join(" and ", net)}, sending nothing about you. " : "Gufo Manager checks for nothing on its own (update checks are off). ") +
            "Updates and models download only when you start them. Usage numbers and Activity stay in files on this PC.",
            PrivacyAction.OpenUpdates, "Update settings"));
        return items;
    }

    private static string NameOf(int port, IReadOnlyList<PrivacyServer> servers, PrivacySettings s) =>
        servers.FirstOrDefault(x => x.Port == port)?.Name ?? (port == s.GatewayPort ? "the Gateway" : port == s.McpPort ? "agent tools" : "a server");

    private static string Capital(string t) => t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t[1..];

    /// <summary>A one-line summary for the page's header and the Overview: "All private" or the problems' count.</summary>
    /// <param name="gatewayOpen">0.61.0: other devices may use the Gateway, so "everything is private" would be wrong.</param>
    public static string Summary(IReadOnlyList<PrivacyItem> items, bool gatewayOpen = false)
    {
        int problems = items.Count(i => i.Tone == PrivacyTone.Problem);
        return problems == 0 ? (gatewayOpen ? "Open to your network through the Gateway; nothing else needs a look." : "Everything is private to this PC.") : problems == 1 ? "1 thing needs a look." : $"{problems} things need a look.";
    }
}
