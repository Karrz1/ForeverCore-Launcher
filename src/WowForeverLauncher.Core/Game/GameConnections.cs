using System.Globalization;
using System.Runtime.InteropServices;

namespace WowForeverLauncher.Core.Game;

/// <summary>
/// The TCP connections a process has open, as their local ports: what the key patcher watches to know that the game opened a new
/// connection (Log in, a realm change, a reconnect), the moment new key copies appear in its memory. Reading the list starts no process
/// and reads none of the game's memory: Windows asks the IP Helper table, Linux reads the process' socket links and its /proc net table.
/// </summary>
public static partial class GameConnections
{
    /// <summary>
    /// A reader of the local ports of <paramref name="pid"/>'s TCP connections, or null where none is available (macOS).
    /// <paramref name="remotePorts"/>: only connections to these ports of the other side count (the server's login and world ports: the
    /// connections that bring new key copies). 0.1.41 counted every connection, and a game that opens other connections every few seconds
    /// (a telemetry or voice host it cannot reach, retried) kept the fast full memory scans going for the whole session: the launcher at
    /// 36-56% of the CPU every 1-2 s in the game, microstutters (a player, GitHub #48, 0.1.41.1). Null: every connection.
    /// </summary>
    public static Func<IReadOnlySet<int>?>? For(int pid, IReadOnlySet<int>? remotePorts = null) =>
        OperatingSystem.IsWindows() ? () => Windows(pid, remotePorts)
        : OperatingSystem.IsLinux() ? () => Linux(pid, remotePorts: remotePorts)
        : null;

    // ---- Linux ------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The local ports of the connected (not listening) TCP sockets of <paramref name="pid"/>, from /proc/&lt;pid&gt;/fd (socket:[inode]) and
    /// /proc/&lt;pid&gt;/net/tcp and tcp6 (the process' own network namespace). Null when the process cannot be read.
    /// <paramref name="procRoot"/> is injectable for the tests.
    /// </summary>
    public static IReadOnlySet<int>? Linux(int pid, string procRoot = "/proc", IReadOnlySet<int>? remotePorts = null)
    {
        var dir = Path.Combine(procRoot, pid.ToString(CultureInfo.InvariantCulture));
        var inodes = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var fd in Directory.EnumerateFileSystemEntries(Path.Combine(dir, "fd")))
            {
                string? target;
                try
                {
                    target = new FileInfo(fd).LinkTarget;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    continue;   // closed while the folder was read
                }
                if (target is not null && target.StartsWith("socket:[", StringComparison.Ordinal) && target.EndsWith(']'))
                    inodes.Add(target[8..^1]);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        var ports = new HashSet<int>();
        foreach (var table in new[] { "tcp", "tcp6" })
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(Path.Combine(dir, "net", table));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            AddPorts(lines, inodes, ports, remotePorts);
        }
        return ports;
    }

    /// <summary>Adds the local ports of the rows of a /proc net/tcp or tcp6 table whose socket inode is one of <paramref name="inodes"/>.</summary>
    internal static void AddPorts(IEnumerable<string> lines, IReadOnlySet<string> inodes, ISet<int> ports, IReadOnlySet<int>? remotePorts = null)
    {
        foreach (var line in lines.Skip(1))
        {
            // sl local_address rem_address st tx_queue:rx_queue tr:tm->when retrnsmt uid timeout inode ...
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 10 || f[3] == "0A" || !inodes.Contains(f[9]))
                continue;   // 0A: listening
            if (remotePorts is not null && !(RowPort(f[2]) is { } remote && remotePorts.Contains(remote)))
                continue;   // not a connection to the server
            if (RowPort(f[1]) is { } port)
                ports.Add(port);
        }
    }

    /// <summary>The port of a /proc net table address ("0100007F:1F95").</summary>
    private static int? RowPort(string address)
    {
        var colon = address.LastIndexOf(':');
        return colon > 0 && int.TryParse(address.AsSpan(colon + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var port) ? port : null;
    }

    // ---- Windows ----------------------------------------------------------------------------------------------------------------

    private const int AfInet = 2, AfInet6 = 23;
    private const int TcpTableOwnerPidConnections = 4;   // TCP_TABLE_OWNER_PID_CONNECTIONS: every row but the listening ones
    private const uint ErrorInsufficientBuffer = 122;

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(nint table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int af, int tableClass, uint reserved);

    /// <summary>The local ports of <paramref name="pid"/>'s connected TCP sockets (IPv4 and IPv6); null when the table cannot be read.</summary>
    public static IReadOnlySet<int>? Windows(int pid, IReadOnlySet<int>? remotePorts = null)
    {
        var ports = new HashSet<int>();
        // MIB_TCPROW_OWNER_PID: state, local addr, local port, remote addr, remote port, pid (6 x 4 bytes)
        // MIB_TCP6ROW_OWNER_PID: local addr (16), scope, local port, remote addr (16), scope, remote port, state, pid (56 bytes)
        bool v4 = ReadTable(AfInet, 24, 8, 16, 20, pid, remotePorts, ports);
        bool v6 = ReadTable(AfInet6, 56, 20, 44, 52, pid, remotePorts, ports);
        return v4 || v6 ? ports : null;
    }

    private static bool ReadTable(int af, int rowSize, int portOffset, int remotePortOffset, int pidOffset, int pid, IReadOnlySet<int>? remotePorts,
        HashSet<int> ports)
    {
        int size = 0;
        if (GetExtendedTcpTable(0, ref size, false, af, TcpTableOwnerPidConnections, 0) is not (0 or ErrorInsufficientBuffer))
            return false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            size += 4096;   // connections opened between the two calls
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var result = GetExtendedTcpTable(buffer, ref size, false, af, TcpTableOwnerPidConnections, 0);
                if (result == ErrorInsufficientBuffer)
                    continue;
                if (result != 0)
                    return false;
                int count = Marshal.ReadInt32(buffer);
                for (int i = 0; i < count; i++)
                {
                    var row = buffer + 4 + i * rowSize;
                    if (Marshal.ReadInt32(row + pidOffset) != pid)
                        continue;
                    if (remotePorts is not null && !remotePorts.Contains(NetPort(Marshal.ReadInt32(row + remotePortOffset))))
                        continue;   // not a connection to the server
                    ports.Add(NetPort(Marshal.ReadInt32(row + portOffset)));
                }
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        return false;
    }

    /// <summary>A port as the IP Helper table holds it: network byte order in the low 16 bits.</summary>
    private static int NetPort(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);
}
