using System.Net;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

public class PrivacyTests
{
    private static readonly PrivacySettings Defaults = new(true, true, true, false, 41100, true, 41180, false, false);
    private static TcpRow Listen(int port, int pid, string addr) => new(port, 0, pid, TcpState.Listen, IPAddress.Parse(addr));
    private static TcpRow Conn(int port, int pid, string remote) => new(port, 50000, pid, TcpState.Established, IPAddress.Loopback, IPAddress.Parse(remote));

    [Fact]
    public void A_server_on_127_0_0_1_is_this_PC_only()
    {
        var items = PrivacyCheck.Run(new[] { new PrivacyServer("Text model", 8080, 10, true, false) },
            new[] { Listen(8080, 10, "127.0.0.1") }, new FirewallState(Array.Empty<string>(), Array.Empty<string>()), Defaults);
        Assert.DoesNotContain(items, i => i.Tone == PrivacyTone.Problem);
        Assert.Contains(items, i => i.Title == "Text model (port 8080): this PC only");
        Assert.Equal("Everything is private to this PC.", PrivacyCheck.Summary(items));
    }

    [Fact]
    public void A_server_on_all_addresses_is_a_problem_with_a_restart()
    {
        var items = PrivacyCheck.Run(new[] { new PrivacyServer("Text model", 8080, 10, true, true) },
            new[] { Listen(8080, 10, "0.0.0.0") }, new FirewallState(Array.Empty<string>(), Array.Empty<string>()), Defaults);
        var p = Assert.Single(items, i => i.Tone == PrivacyTone.Problem);
        Assert.Equal(PrivacyAction.RestartServer, p.Action);
        Assert.Equal(8080, p.Port);
        Assert.Contains("0.0.0.0", p.Detail);
        // With the switch off, the button turns it on instead.
        var off = PrivacyCheck.Run(new[] { new PrivacyServer("Text model", 8080, 10, true, true) },
            new[] { Listen(8080, 10, "0.0.0.0") }, null, Defaults with { OnlyThisDevice = false });
        Assert.Contains(off, i => i.Action == PrivacyAction.TurnOnThisDevice);
    }

    [Fact]
    public void Another_device_connected_is_named_by_address()
    {
        var items = PrivacyCheck.Run(new[] { new PrivacyServer("Text model", 8080, 10, true, true) },
            new[] { Listen(8080, 10, "0.0.0.0"), Conn(8080, 10, "192.168.1.20"), Conn(8080, 10, "127.0.0.1") }, null, Defaults);
        var c = Assert.Single(items, i => i.Title == "Another device is connected now");
        Assert.Equal("192.168.1.20 to port 8080 (Text model).", c.Detail);
    }

    [Fact]
    public void Firewall_off_and_open_rules_are_reported()
    {
        var items = PrivacyCheck.Run(Array.Empty<PrivacyServer>(), Array.Empty<TcpRow>(),
            new FirewallState(new[] { "Private" }, new[] { "\"gufo\" for gufo.exe" }), Defaults);
        Assert.Contains(items, i => i.Tone == PrivacyTone.Problem && i.Title == "Windows Firewall is off for Private networks");
        Assert.Contains(items, i => i.Title == "The firewall lets other devices reach Gufo");
        Assert.Contains(PrivacyCheck.Run(Array.Empty<PrivacyServer>(), Array.Empty<TcpRow>(), null, Defaults), i => i.Title == "Windows Firewall couldn't be read");
    }

    [Fact]
    public void Control_tools_without_a_token_get_a_note()
    {
        var items = PrivacyCheck.Run(Array.Empty<PrivacyServer>(), Array.Empty<TcpRow>(), null, Defaults with { McpControl = true });
        Assert.Contains(items, i => i.Action == PrivacyAction.OpenAgentTools);
        Assert.DoesNotContain(PrivacyCheck.Run(Array.Empty<PrivacyServer>(), Array.Empty<TcpRow>(), null, Defaults with { McpControl = true, McpToken = true }),
            i => i.Action == PrivacyAction.OpenAgentTools);
    }

    [Fact]
    public void The_internet_line_follows_the_update_settings()
    {
        var on = PrivacyCheck.Run(Array.Empty<PrivacyServer>(), Array.Empty<TcpRow>(), null, Defaults);
        Assert.Contains(on, i => i.Detail.Contains("asks GitHub for new Gufo Manager versions"));
        var off = PrivacyCheck.Run(Array.Empty<PrivacyServer>(), Array.Empty<TcpRow>(), null, Defaults with { AppUpdates = false, GufoUpdates = false });
        Assert.Contains(off, i => i.Detail.Contains("checks for nothing on its own"));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("localhost", true)]
    [InlineData("::1", true)]
    [InlineData("[::1]", true)]
    [InlineData("", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("192.168.1.5", false)]
    public void Knows_which_addresses_are_this_PC(string host, bool local) => Assert.Equal(local, ServerArgs.IsThisDevice(host));

    [Fact]
    public void The_switch_drops_a_network_address_from_the_command_line()
    {
        var p = new ServerProfile { Kind = ServerKind.Llm, Model = "m", Port = 8080, Host = "0.0.0.0", ExtraArgs = "--host 192.168.1.5 -i 0.0.0.0 --max-pending 4" };
        var old = ServerArgs.OnlyThisDeviceSource;
        try
        {
            ServerArgs.OnlyThisDeviceSource = () => true;
            var on = ServerArgs.Build(p, null);
            Assert.DoesNotContain("--host", on);
            Assert.DoesNotContain("-i", on);
            Assert.Contains("--max-pending", on);
            Assert.True(ServerArgs.AsksForNetwork(p));

            ServerArgs.OnlyThisDeviceSource = () => false;
            var off = ServerArgs.Build(p, null);
            Assert.Equal("192.168.1.5", off[off.IndexOf("--host") + 1]);   // the typed one; Gufo 0.46.0 refuses two
            Assert.Single(off, a => a == "--host");

            // A server without an address is the same either way: Gufo's default is 127.0.0.1.
            var plain = new ServerProfile { Kind = ServerKind.Llm, Model = "m", Port = 8080 };
            Assert.False(ServerArgs.AsksForNetwork(plain));
            ServerArgs.OnlyThisDeviceSource = () => true;
            var a = ServerArgs.Build(plain, null);
            ServerArgs.OnlyThisDeviceSource = () => false;
            Assert.Equal(a, ServerArgs.Build(plain, null));
            // 127.0.0.1 typed by hand stays.
            ServerArgs.OnlyThisDeviceSource = () => true;
            Assert.Contains("127.0.0.1", ServerArgs.Build(new ServerProfile { Kind = ServerKind.Llm, Model = "m", Port = 8080, ExtraArgs = "--host 127.0.0.1" }, null));
        }
        finally { ServerArgs.OnlyThisDeviceSource = old; }
    }

    [Theory]
    [InlineData("8080", true)]
    [InlineData("8000-8100", true)]
    [InlineData("80,443", false)]
    [InlineData("9000-9100,8080", true)]
    public void Reads_a_firewall_rules_ports(string spec, bool hit) => Assert.Equal(hit, Firewall.PortsInclude(spec, new[] { 8080 }));

    [Fact]
    public void Devices_you_let_use_the_gateway_are_listed_and_a_missing_key_is_a_problem()
    {
        var withKey = Defaults with { GatewayOn = true, GatewayNetwork = true, GatewayNetworks = "192.168.1.0/24 (Wi-Fi)", GatewayKey = true };
        var tcp = new[] { Conn(41100, 1, "192.168.1.31") };
        var items = PrivacyCheck.Run(Array.Empty<PrivacyServer>(), tcp, new FirewallState(Array.Empty<string>(), Array.Empty<string>()), withKey);
        Assert.Contains(items, i => i is { Tone: PrivacyTone.Note, Title: "Another device is using the Gateway now", Action: PrivacyAction.OpenGateway });
        Assert.Contains(items, i => i.Title == "Gateway: open to 192.168.1.0/24 (Wi-Fi) · key required");
        Assert.DoesNotContain(items, i => i.Tone == PrivacyTone.Problem);
        Assert.StartsWith("Open to your network through the Gateway", PrivacyCheck.Summary(items, gatewayOpen: true));

        var noKey = PrivacyCheck.Run(Array.Empty<PrivacyServer>(), tcp, new FirewallState(Array.Empty<string>(), Array.Empty<string>()), withKey with { GatewayKey = false });
        Assert.Contains(noKey, i => i is { Tone: PrivacyTone.Problem, Title: "Gateway: open to 192.168.1.0/24 (Wi-Fi) · no key" });

        // Without "other devices", a device on the Gateway's port is still a problem.
        var off = PrivacyCheck.Run(Array.Empty<PrivacyServer>(), tcp, null, withKey with { GatewayNetwork = false });
        Assert.Contains(off, i => i is { Tone: PrivacyTone.Problem, Title: "Another device is connected now" });
    }
}
