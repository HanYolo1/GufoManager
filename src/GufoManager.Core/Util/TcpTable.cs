using System.Runtime.InteropServices;

namespace GufoManager.Core.Util;

public enum TcpState { Other = 0, Listen = 2, Established = 5 }

/// <summary>One TCP connection or listener on this PC and the process that owns it.</summary>
/// <param name="Local">0.57.0: the address it listens or connects on (null where not read), for the privacy check.</param>
/// <param name="Remote">0.57.0: the other end's address (null where not read).</param>
public sealed record TcpRow(int LocalPort, int RemotePort, int Pid, TcpState State,
    System.Net.IPAddress? Local = null, System.Net.IPAddress? Remote = null);

/// <summary>This PC's TCP connections with their owning processes (GetExtendedTcpTable; no admin needed).</summary>
public static class TcpTable
{
    private const int AfInet = 2, AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);

    /// <summary>IPv4 and IPv6 rows; empty when Windows doesn't answer.</summary>
    public static List<TcpRow> Read()
    {
        var rows = new List<TcpRow>();
        ReadFamily(AfInet, rows);
        ReadFamily(AfInet6, rows);
        return rows;
    }

    private static void ReadFamily(int af, List<TcpRow> rows)
    {
        int size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, TcpTableOwnerPidAll, 0);
        for (int attempt = 0; attempt < 3 && size > 0; attempt++)
        {
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                var err = GetExtendedTcpTable(buf, ref size, false, af, TcpTableOwnerPidAll, 0);
                if (err == 122) continue;   // ERROR_INSUFFICIENT_BUFFER: the table grew; size is updated
                if (err != 0) return;
                int n = Marshal.ReadInt32(buf);
                // MIB_TCPROW_OWNER_PID: state, local addr, local port, remote addr, remote port, pid (24 bytes).
                // MIB_TCP6ROW_OWNER_PID: local addr[16], scope, local port, remote addr[16], scope, remote port, state, pid (56 bytes).
                int rowSize = af == AfInet ? 24 : 56;
                for (int i = 0; i < n; i++)
                {
                    var row = buf + 4 + i * rowSize;
                    if (af == AfInet)
                        rows.Add(new TcpRow(Port(Marshal.ReadInt32(row, 8)), Port(Marshal.ReadInt32(row, 16)),
                            Marshal.ReadInt32(row, 20), State(Marshal.ReadInt32(row, 0)),
                            new System.Net.IPAddress((uint)Marshal.ReadInt32(row, 4)), new System.Net.IPAddress((uint)Marshal.ReadInt32(row, 12))));
                    else
                        rows.Add(new TcpRow(Port(Marshal.ReadInt32(row, 20)), Port(Marshal.ReadInt32(row, 44)),
                            Marshal.ReadInt32(row, 52), State(Marshal.ReadInt32(row, 48)), V6(row, 0), V6(row, 24)));
                }
                return;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }

    private static System.Net.IPAddress V6(IntPtr row, int offset)
    {
        var b = new byte[16];
        Marshal.Copy(row + offset, b, 0, 16);
        return new System.Net.IPAddress(b);
    }

    /// <summary>Ports are stored in network byte order in the low 16 bits.</summary>
    private static int Port(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);

    private static TcpState State(int s) => s switch { 2 => TcpState.Listen, 5 => TcpState.Established, _ => TcpState.Other };
}
