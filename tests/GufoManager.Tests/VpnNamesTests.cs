using System.Net;
using GufoManager.Core.Gateway;

namespace GufoManager.Tests;

/// <summary>Ideas: VPN adapters named for their VPN, and where another device's address comes from.</summary>
public class VpnNamesTests
{
    [Theory]
    [InlineData("wt0", "WireGuard Tunnel", "NetBird")]
    [InlineData("NetBird", "NetBird Tunnel", "NetBird")]
    [InlineData("Tailscale", "Tailscale Tunnel", "Tailscale")]
    [InlineData("ZeroTier One [8056c2e21c000001]", "ZeroTier Virtual Port", "ZeroTier")]
    [InlineData("Office", "WireGuard Tunnel", "WireGuard")]
    [InlineData("Ethernet 2", "TAP-Windows Adapter V9", "OpenVPN")]
    [InlineData("Ethernet", "Realtek PCIe 2.5GbE Family Controller", null)]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 7 BE200", null)]
    public void Vpn_adapters_get_their_vpns_name(string name, string description, string? vpn) =>
        Assert.Equal(vpn, VpnNames.Of(name, description));

    [Fact]
    public void A_device_is_named_by_the_network_it_comes_from()
    {
        IpRange R(string t) { IpRange.TryParse(t, out var r, out _); return r!; }
        var local = new[]
        {
            new LocalNetwork(R("192.168.1.0/24"), "Ethernet", IPAddress.Parse("192.168.1.10")),
            new LocalNetwork(R("100.64.0.0/10"), "wt0", IPAddress.Parse("100.92.1.2"), Vpn: "NetBird"),
        };
        var ranges = new[] { "10.8.0.0/24 Office VPN", "10.9.0.0/24" };
        Assert.Equal("Ethernet", VpnNames.Where(IPAddress.Parse("192.168.1.20"), local, ranges));
        Assert.Equal("NetBird", VpnNames.Where(IPAddress.Parse("100.92.14.7"), local, ranges));
        Assert.Equal("Office VPN", VpnNames.Where(IPAddress.Parse("10.8.0.5"), local, ranges));
        Assert.Equal("", VpnNames.Where(IPAddress.Parse("10.9.0.5"), local, ranges));
        Assert.Equal("NetBird", local[1].Name);
        Assert.Equal("Ethernet", local[0].Name);
    }
}
