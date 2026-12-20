using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using GufoManager.Core.Util;

namespace GufoManager.Core.Gateway;

/// <summary>A range of addresses written as "192.168.1.0/24" (IPv4 or IPv6); a single address counts as /32 or /128.</summary>
public sealed record IpRange(IPAddress Network, int Prefix)
{
    public static bool TryParse(string? text, out IpRange? range, out string? error)
    {
        range = null; error = null;
        var t = (text ?? "").Trim();
        if (t.Length == 0) { error = "Type a range, such as 192.168.1.0/24 or 100.64.0.0/10."; return false; }
        var slash = t.IndexOf('/');
        var addrText = slash < 0 ? t : t[..slash];
        if (!Ip.TryParseStrict(addrText, out var addr))
        { error = $"\"{addrText}\" isn't an address. Use four numbers, such as 192.168.1.0/24."; return false; }
        addr = addr.Normalize();
        int max = addr.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        int prefix = max;
        if (slash >= 0 && (!int.TryParse(t[(slash + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out prefix) || prefix < 0 || prefix > max))
        { error = $"The number after \"/\" must be 0 to {max}."; return false; }
        if (prefix < (max == 32 ? 8 : 16))
        { error = $"/{prefix} covers too much of the internet. Use a smaller range (/{(max == 32 ? 8 : 16)} or more)."; return false; }
        range = new IpRange(Masked(addr, prefix), prefix);
        return true;
    }

    public bool Contains(IPAddress? address)
    {
        if (address is null) return false;
        address = address.Normalize();
        if (address.AddressFamily != Network.AddressFamily) return false;
        return Masked(address, Prefix).Equals(Network);
    }

    private static IPAddress Masked(IPAddress a, int prefix)
    {
        var b = a.GetAddressBytes();
        for (int i = 0; i < b.Length; i++)
        {
            int bits = Math.Clamp(prefix - i * 8, 0, 8);
            b[i] &= (byte)(0xFF << (8 - bits));
        }
        return new IPAddress(b);
    }

    public override string ToString() => $"{Network}/{Prefix}";

    /// <summary>A saved entry, "100.64.0.0/10 NetBird": the range and its optional label; null range when unreadable.</summary>
    public static (IpRange? Range, string Label) FromEntry(string? entry)
    {
        var t = (entry ?? "").Trim();
        int space = t.IndexOf(' ');
        var label = space < 0 ? "" : t[(space + 1)..].Trim();
        return (TryParse(space < 0 ? t : t[..space], out var r, out _) ? r : null, label);
    }
}

/// <summary>A network this PC is on now: its range, the adapter's name, and this PC's address in it.</summary>
/// <param name="Dhcp">The address came from DHCP, so the router may give this PC another one later.</param>
/// <param name="Public">Windows calls the network Public (a café's Wi-Fi, a hotspot, an unidentified network).</param>
public sealed record LocalNetwork(IpRange Range, string Adapter, IPAddress Address, bool Dhcp = false, bool Public = false, string? Vpn = null)
{
    /// <summary>Ideas: what the page calls it: the VPN's name when the adapter is one ("NetBird"), else the adapter's.</summary>
    public string Name => Vpn ?? Adapter;
    /// <summary>Security review (0.61.0): wider than /16 (IPv4) or /64 (IPv6), such as a company VPN's 10.0.0.0/8.</summary>
    public bool TooWide => Range.Prefix < (Range.Network.AddressFamily == AddressFamily.InterNetwork ? 16 : 64);
    /// <summary>Trusted by "This PC's network": not Public in Windows, and not too wide. Others need adding by hand.</summary>
    public bool Trusted => !Public && !TooWide;
    /// <summary>Why it isn't trusted, for the page ("" when it is).</summary>
    public string WhyNot => Public ? "Windows calls it a Public network" : TooWide ? "it's wider than /16" : "";
}

/// <summary>
/// 0.61.0: who may use the Gateway from another device. Programs on this PC always may. Another device may when its
/// address is in a network this PC is on (when <see cref="OwnNetwork"/>) or in one of <see cref="Ranges"/>, and,
/// when there is a <see cref="Key"/>, when it sends that key as its API key.
/// </summary>
public sealed class NetworkAccess
{
    public bool OwnNetwork { get; init; }
    public IReadOnlyList<IpRange> Ranges { get; init; } = Array.Empty<IpRange>();
    /// <summary>
    /// 0.65.0: addresses blocked on Connect > Other devices, as <see cref="BlockKey"/> gives them: each one exact. Not by IPv6
    /// /64 (unlike the wrong-key throttle): on a home network every device, this PC included, shares one /64.
    /// </summary>
    public IReadOnlyCollection<string> Blocked { get; init; } = Array.Empty<string>();

    public bool IsBlocked(IPAddress? address) => address is not null && Blocked.Count > 0 && Blocked.Contains(AddressKey(address));

    /// <summary>
    /// 0.65.0: what a saved block entry blocks: exactly one address, written the same way every time ("::ffff:a.b.c.d" as
    /// the IPv4 address, an IPv6 address without its %zone). Null for anything else, including "123" and ranges: it
    /// blocks nothing, and the page shows it as not valid.
    /// </summary>
    public static string? BlockKey(string entry)
    {
        var e = entry.Trim();
        int zone = e.IndexOf('%', StringComparison.Ordinal);
        if (zone > 0) e = e[..zone];
        return e.Contains('/', StringComparison.Ordinal) || !Util.Ip.TryParseStrict(e, out var a) ? null : AddressKey(a);
    }

    private static string AddressKey(IPAddress a)
    {
        a = a.Normalize();
        if (a.AddressFamily == AddressFamily.InterNetworkV6 && a.ScopeId != 0) a = new IPAddress(a.GetAddressBytes());
        return a.ToString();
    }
    /// <summary>The key other devices must send (when <see cref="RequireKey"/>).</summary>
    public string? Key { get; init; }
    /// <summary>A key is asked for. Security review: with none stored, every other device is refused (fails closed).</summary>
    public bool RequireKey { get; init; }
    /// <summary>0.62.0: allowed devices may also use Gufo Manager's MCP tools at /mcp, the reading ones only.</summary>
    public bool Mcp { get; init; }
    /// <summary>0.62.0: with <see cref="Mcp"/>, they may also start, stop and switch. Only honoured with a key asked for and set.</summary>
    public bool McpControl { get; init; }
    /// <summary>Whether control through MCP is in effect for other devices: never without a key.</summary>
    public bool McpControlInEffect => Mcp && McpControl && RequireKey && !string.IsNullOrEmpty(Key);
    /// <summary>Redesign: with <see cref="Mcp"/>, the same tools as a REST API at /gufo/v1 (control as <see cref="McpControlInEffect"/>).</summary>
    public bool Rest { get; init; }
    /// <summary>Whether the REST API is in effect: always with a key, also for reading.</summary>
    public bool RestInEffect => Mcp && Rest && RequireKey && !string.IsNullOrEmpty(Key);
    /// <summary>Redesign: with control, they may also create, edit and delete profiles and setups.</summary>
    public bool Manage { get; init; }
    /// <summary>Only with control in effect (MCP, control, a key asked for and set).</summary>
    public bool ManageInEffect => McpControlInEffect && Manage;
    /// <summary>The networks this PC is on now (read again at most every 30 seconds by default).</summary>
    public Func<IReadOnlyList<LocalNetwork>> Local { get; init; } = LocalNetworks.Cached;

    public bool Allows(IPAddress? address)
    {
        if (address is null || IsBlocked(address)) return false;
        if (Ranges.Any(r => r.Contains(address))) return true;
        return OwnNetwork && Local().Any(n => n.Trusted && n.Range.Contains(address));
    }

    /// <summary>Whether a request brings the key ("Authorization: Bearer key" or "X-Api-Key: key"); true when none is asked for.</summary>
    public bool KeyOk(string? authorization, string? apiKey)
    {
        if (!RequireKey) return true;
        if (string.IsNullOrEmpty(Key)) return false;
        var sent = apiKey?.Trim();
        if (string.IsNullOrEmpty(sent) && authorization is { } a && a.TrimStart().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            sent = a.TrimStart()[7..].Trim();
        return sent is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent), Encoding.UTF8.GetBytes(Key));
    }

    /// <summary>The allowed ranges as a list for people: "192.168.1.0/24 (Wi-Fi), 100.64.0.0/10".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (OwnNetwork) parts.AddRange(Local().Where(n => n.Trusted).Select(n => $"{n.Range} ({n.Name})"));
        parts.AddRange(Ranges.Select(r => r.ToString()));
        return parts.Count == 0 ? "no networks" : string.Join(", ", parts.Distinct());
    }
}

/// <summary>The networks this PC is on, from its network adapters.</summary>
public static class LocalNetworks
{
    private static (DateTime At, IReadOnlyList<LocalNetwork> List)? _cache;
    private static readonly object Lock = new();
    private static int _refreshing;

    /// <summary>The network changed: read the adapters again now, in the background.</summary>
    public static void Invalidate()
    {
        lock (Lock) if (_cache is { } c) _cache = (DateTime.MinValue, c.List);
        Refresh();
    }

    /// <summary>
    /// The list, at most 30 s old. Security review (N2): only the very first call reads the adapters itself; after
    /// that a stale list starts a refresh in the background, so connections never wait on Windows' network list.
    /// </summary>
    public static IReadOnlyList<LocalNetwork> Cached()
    {
        (DateTime At, IReadOnlyList<LocalNetwork> List)? now;
        lock (Lock) now = _cache;
        if (now is null)
        {
            var list = Read();
            lock (Lock) _cache ??= (DateTime.UtcNow, list);
            return list;
        }
        if (DateTime.UtcNow - now.Value.At >= TimeSpan.FromSeconds(30)) Refresh();
        return now.Value.List;
    }

    private static void Refresh()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try
            {
                var list = Read();
                lock (Lock) _cache = (DateTime.UtcNow, list);
            }
            catch (Exception) { /* keep the last list; the next call tries again */ }
            finally { Volatile.Write(ref _refreshing, 0); }
        });
    }

    /// <summary>
    /// Adapters that are up: each IPv4 network, and each IPv6 one that isn't link-local. Not loopback, and not Hyper-V's
    /// virtual switches (WSL and virtual machines), which aren't networks other devices are on.
    /// </summary>
    public static IReadOnlyList<LocalNetwork> Read()
    {
        var list = new List<LocalNetwork>();
        var categories = Categories();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (IsVirtualSwitch(nic.Name, nic.Description)) continue;
                var props = nic.GetIPProperties();
                bool isPublic = !categories.TryGetValue(Guid.TryParse(nic.Id, out var g) ? g : Guid.Empty, out var cat) || cat == 0;
                bool dhcp = false;
                try { dhcp = props.GetIPv4Properties()?.IsDhcpEnabled ?? false; }
                catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { }
                foreach (var u in props.UnicastAddresses)
                {
                    var a = u.Address;
                    if (IPAddress.IsLoopback(a) || a.IsIPv6LinkLocal || a.IsIPv6Multicast) continue;
                    if (a.AddressFamily == AddressFamily.InterNetwork && a.GetAddressBytes() is [169, 254, ..]) continue;   // no DHCP answer
                    int prefix = u.PrefixLength;
                    if (prefix <= 0) continue;
                    if (IpRange.TryParse($"{a}/{Math.Max(prefix, a.AddressFamily == AddressFamily.InterNetwork ? 8 : 16)}", out var r, out _))
                        list.Add(new LocalNetwork(r!, nic.Name, a, dhcp && a.AddressFamily == AddressFamily.InterNetwork, isPublic, VpnNames.Of(nic.Name, nic.Description)));
                }
            }
        }
        catch (NetworkInformationException) { }
        return list;
    }

    /// <summary>
    /// Each connected adapter's network category from Windows' Network List Manager: 0 Public, 1 Private, 2 Domain.
    /// An adapter missing here (or when it can't be read) counts as Public, so nothing is trusted by mistake.
    /// </summary>
    public static Dictionary<Guid, int> Categories()
    {
        var map = new Dictionary<Guid, int>();
        if (!OperatingSystem.IsWindows()) return map;
        object? manager = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
            if (type is null) return map;
            manager = Activator.CreateInstance(type);
            if (manager is not Nlm.INetworkListManager nlm) return map;
            var connections = nlm.GetNetworkConnections();
            while (connections.Next(1, out var connection, out var fetched) == 0 && fetched == 1 && connection is not null)
            {
                var adapter = connection.GetAdapterId();
                int category = connection.GetNetwork().GetCategory();
                // An adapter on two networks: the least trusted one counts.
                map[adapter] = map.TryGetValue(adapter, out var was) ? Math.Min(was, category) : category;
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or ArgumentException
                                   or TypeLoadException or NotSupportedException or System.Runtime.InteropServices.InvalidComObjectException) { }
        finally
        {
            if (manager is not null && System.Runtime.InteropServices.Marshal.IsComObject(manager)) System.Runtime.InteropServices.Marshal.ReleaseComObject(manager);
        }
        return map;
    }

    /// <summary>Hyper-V's virtual switches ("vEthernet (WSL)", "vEthernet (Default Switch)").</summary>
    public static bool IsVirtualSwitch(string name, string description) =>
        name.StartsWith("vEthernet", StringComparison.OrdinalIgnoreCase) || description.Contains("Hyper-V Virtual Ethernet", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Ideas: VPN names. A VPN's adapter often has a name only its maker would know ("wt0"); its description or name tells
/// which VPN it is, so the page and Activity can say "NetBird" instead.
/// </summary>
public static class VpnNames
{
    // Checked in order: NetBird and Tailscale before WireGuard, whose driver they use.
    private static readonly (string Match, string Name)[] Known =
    {
        ("netbird", "NetBird"), ("tailscale", "Tailscale"), ("zerotier", "ZeroTier"), ("twingate", "Twingate"),
        ("cloudflare warp", "Cloudflare WARP"), ("hamachi", "Hamachi"), ("nebula", "Nebula"), ("mullvad", "Mullvad"),
        ("protonvpn", "Proton VPN"), ("nordlynx", "NordVPN"), ("nordvpn", "NordVPN"), ("expressvpn", "ExpressVPN"),
        ("openvpn", "OpenVPN"), ("tap-windows", "OpenVPN"), ("wireguard", "WireGuard"),
    };

    /// <summary>The VPN an adapter belongs to, or null for an ordinary one.</summary>
    public static string? Of(string name, string description)
    {
        if (string.Equals(name.Trim(), "wt0", StringComparison.OrdinalIgnoreCase)) return "NetBird";   // NetBird's own adapter name
        var text = name + " " + description;
        foreach (var (match, vpn) in Known)
            if (text.Contains(match, StringComparison.OrdinalIgnoreCase)) return vpn;
        return null;
    }

    /// <summary>
    /// Where another device's address comes from, for the page and notifications: the network this PC shares with it
    /// ("NetBird", "Ethernet"), else the label of the allowed range it's in, else "".
    /// </summary>
    public static string Where(IPAddress? address, IEnumerable<LocalNetwork> local, IEnumerable<string> rangeEntries)
    {
        if (address is null) return "";
        if (local.Where(n => n.Range.Contains(address)).OrderByDescending(n => n.Range.Prefix).FirstOrDefault() is { } net) return net.Name;
        foreach (var e in rangeEntries)
            if (IpRange.FromEntry(e) is ({ } r, { Length: > 0 } label) && r.Contains(address)) return label;
        return "";
    }
}

/// <summary>Ideas: the devices that already used the Gateway, the first time the list is needed (after an upgrade).</summary>
public static class KnownDevices
{
    private static readonly System.Text.RegularExpressions.Regex Address = new(
        @"(?<![\w.:])(?:\d{1,3}(?:\.\d{1,3}){3}(?![\w.])|[0-9a-fA-F]{0,4}(?::[0-9a-fA-F]{0,4}){2,7}(?![\w.:]))", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The blocked devices, and every device address named in a Gateway line of Activity ("Gateway: device
    /// 100.92.1.5 used ...", "Gateway refused 3 request(s) from other devices (…)"), as <see cref="NetworkAccess.BlockKey"/>
    /// writes them. Programs on this PC (loopback) are left out.
    /// </summary>
    public static List<string> Seed(IEnumerable<string> blocked, IEnumerable<string> activityTexts)
    {
        var found = new List<string>();
        void Add(string text)
        {
            if (NetworkAccess.BlockKey(text) is { } key && IPAddress.TryParse(key, out var a) && !IPAddress.IsLoopback(a) && !found.Contains(key)) found.Add(key);
        }
        foreach (var b in blocked) Add(b);
        foreach (var t in activityTexts.Where(t => t.StartsWith("Gateway", StringComparison.Ordinal)))
            foreach (System.Text.RegularExpressions.Match m in Address.Matches(t)) Add(m.Value);
        return found;
    }
}

/// <summary>Windows' Network List Manager (netlistmgr.h), only as much as reading each adapter's network category needs.</summary>
internal static class Nlm
{
    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsDual)]
    internal interface INetworkListManager
    {
        object GetNetworks(int flags);
        INetwork GetNetwork(Guid id);
        IEnumNetworkConnections GetNetworkConnections();
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsDual)]
    internal interface IEnumNetworkConnections
    {
        object NewEnum();
        [System.Runtime.InteropServices.PreserveSig] int Next(uint count, out INetworkConnection? connection, out uint fetched);
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsDual)]
    internal interface INetworkConnection
    {
        INetwork GetNetwork();
        bool IsConnectedToInternet();
        bool IsConnected();
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsDual)]
    internal interface INetwork
    {
        string GetName();
        void SetName(string name);
        string GetDescription();
        void SetDescription(string description);
        Guid GetNetworkId();
        int GetDomainType();
        object GetNetworkConnections();
        void GetTimeCreatedAndConnected(out uint lowCreated, out uint highCreated, out uint lowConnected, out uint highConnected);
        bool IsConnectedToInternet();
        bool IsConnected();
        int GetConnectivity();
        int GetCategory();
    }
}
