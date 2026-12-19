using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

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
        if (!IPAddress.TryParse(addrText, out var addr) || addr.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
            || (addr.AddressFamily == AddressFamily.InterNetwork && addrText.Count(c => c == '.') != 3))
        { error = $"\"{addrText}\" isn't an address. Use four numbers, such as 192.168.1.0/24."; return false; }
        if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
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
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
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
public sealed record LocalNetwork(IpRange Range, string Adapter, IPAddress Address, bool Dhcp = false);

/// <summary>
/// 0.61.0: who may use the Gateway from another device. Programs on this PC always may. Another device may when its
/// address is in a network this PC is on (when <see cref="OwnNetwork"/>) or in one of <see cref="Ranges"/>, and,
/// when there is a <see cref="Key"/>, when it sends that key as its API key.
/// </summary>
public sealed class NetworkAccess
{
    public bool OwnNetwork { get; init; }
    public IReadOnlyList<IpRange> Ranges { get; init; } = Array.Empty<IpRange>();
    /// <summary>Null or empty: no key asked for.</summary>
    public string? Key { get; init; }
    /// <summary>The networks this PC is on now (read again at most every 30 seconds by default).</summary>
    public Func<IReadOnlyList<LocalNetwork>> Local { get; init; } = LocalNetworks.Cached;

    public bool Allows(IPAddress? address)
    {
        if (address is null) return false;
        if (Ranges.Any(r => r.Contains(address))) return true;
        return OwnNetwork && Local().Any(n => n.Range.Contains(address));
    }

    /// <summary>Whether a request brings the key ("Authorization: Bearer key" or "X-Api-Key: key"); true when none is asked for.</summary>
    public bool KeyOk(string? authorization, string? apiKey)
    {
        if (string.IsNullOrEmpty(Key)) return true;
        var sent = apiKey?.Trim();
        if (string.IsNullOrEmpty(sent) && authorization is { } a && a.TrimStart().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            sent = a.TrimStart()[7..].Trim();
        return sent is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent), Encoding.UTF8.GetBytes(Key));
    }

    /// <summary>The allowed ranges as a list for people: "192.168.1.0/24 (Wi-Fi), 100.64.0.0/10".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (OwnNetwork) parts.AddRange(Local().Select(n => $"{n.Range} ({n.Adapter})"));
        parts.AddRange(Ranges.Select(r => r.ToString()));
        return parts.Count == 0 ? "no networks" : string.Join(", ", parts.Distinct());
    }
}

/// <summary>The networks this PC is on, from its network adapters.</summary>
public static class LocalNetworks
{
    private static (DateTime At, IReadOnlyList<LocalNetwork> List) _cache = (DateTime.MinValue, Array.Empty<LocalNetwork>());
    private static readonly object Lock = new();

    /// <summary>Forget the cached list (the network changed).</summary>
    public static void Invalidate() { lock (Lock) _cache = (DateTime.MinValue, Array.Empty<LocalNetwork>()); }

    public static IReadOnlyList<LocalNetwork> Cached()
    {
        lock (Lock)
        {
            if (DateTime.UtcNow - _cache.At < TimeSpan.FromSeconds(30)) return _cache.List;
        }
        var list = Read();
        lock (Lock) _cache = (DateTime.UtcNow, list);
        return list;
    }

    /// <summary>
    /// Adapters that are up: each IPv4 network, and each IPv6 one that isn't link-local. Not loopback, and not Hyper-V's
    /// virtual switches (WSL and virtual machines), which aren't networks other devices are on.
    /// </summary>
    public static IReadOnlyList<LocalNetwork> Read()
    {
        var list = new List<LocalNetwork>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (IsVirtualSwitch(nic.Name, nic.Description)) continue;
                var props = nic.GetIPProperties();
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
                        list.Add(new LocalNetwork(r!, nic.Name, a, dhcp && a.AddressFamily == AddressFamily.InterNetwork));
                }
            }
        }
        catch (NetworkInformationException) { }
        return list;
    }

    /// <summary>Hyper-V's virtual switches ("vEthernet (WSL)", "vEthernet (Default Switch)").</summary>
    public static bool IsVirtualSwitch(string name, string description) =>
        name.StartsWith("vEthernet", StringComparison.OrdinalIgnoreCase) || description.Contains("Hyper-V Virtual Ethernet", StringComparison.OrdinalIgnoreCase);
}
