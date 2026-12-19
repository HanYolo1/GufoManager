using System.Net;
using System.Net.Sockets;

namespace GufoManager.Core.Util;

/// <summary>0.62.2: IP helpers the Gateway, network access and privacy check share.</summary>
public static class Ip
{
    /// <summary>An IPv4 address as the dual-mode IPv6 listener sees it (::ffff:a.b.c.d) as itself; others unchanged.</summary>
    public static IPAddress Normalize(this IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;

    /// <summary>An address, with IPv4 written as four numbers (IPAddress.TryParse also takes "10.1" and "167772161").</summary>
    public static bool TryParseStrict(string text, out IPAddress address)
    {
        if (IPAddress.TryParse(text, out var a) && a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6
            && (a.AddressFamily != AddressFamily.InterNetwork || text.Count(c => c == '.') == 3))
        {
            address = a;
            return true;
        }
        address = IPAddress.None;
        return false;
    }
}
