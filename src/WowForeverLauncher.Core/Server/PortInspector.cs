using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace WowForeverLauncher.Core.Server;

public enum PortState { Free, Busy, Reserved }

/// <summary>Who holds a TCP port. Pid and name are null when the platform or permissions do not tell.</summary>
public readonly record struct PortStatus(PortState State, int? OwnerPid = null, string? OwnerName = null)
{
    public bool IsFree => State == PortState.Free;

    public static readonly PortStatus Free = new(PortState.Free);

    /// <summary>Throws <see cref="PortBusyException"/> unless the port is free.</summary>
    public void ThrowIfBusy(int port)
    {
        if (State != PortState.Free)
            throw new PortBusyException(port, OwnerName, OwnerPid, State == PortState.Reserved, State == PortState.Busy ? PortForwarding.Find(port) : null);
    }
}

public interface IPortInspector
{
    /// <summary>True when some program listens on the port. Cheap enough for a status poll.</summary>
    bool IsListening(int port);

    /// <summary>Like <see cref="IsListening"/> but also names the owner; may scan every process.</summary>
    PortStatus Inspect(int port);

    /// <summary>
    /// The processes that listen on the port: empty when none does, null when one does but the system does not tell which. Asked before
    /// something is sent to whatever answers there; it never tries to open the port itself.
    /// </summary>
    IReadOnlyList<int>? ListenerPids(int port) => !IsListening(port) ? [] : Inspect(port).OwnerPid is { } pid ? [pid] : null;
}

public static class PortInspectors
{
    public static IPortInspector Create()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsPortInspector();
        if (OperatingSystem.IsMacOS())
            return new MacPortInspector();
        return new LinuxPortInspector();
    }
}

/// <summary>
/// macOS: listening sockets, owner from <c>lsof</c>, which reads the per-process file tables. The owner is only known for processes the
/// launcher's user may inspect; the pid and name are left empty otherwise.
/// The kernel's TCP table (.NET's <c>GetActiveTcpListeners</c>, and <c>netstat</c> too) can come back empty for the launcher while the same
/// call from a terminal sees every socket, so no server ever looked "listening" and Start waited forever. The ports are therefore the
/// union of lsof (the launcher's user's own servers), netstat and .NET's table.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
public sealed class MacPortInspector : IPortInspector
{
    private const string Lsof = "/usr/sbin/lsof";
    private const string Netstat = "/usr/sbin/netstat";

    public bool IsListening(int port) => ReadListeningPorts().Contains(port);

    private static HashSet<int> ReadListeningPorts()
    {
        var ports = new HashSet<int>();
        if (Run(Lsof, ["-nP", "-iTCP", "-sTCP:LISTEN", "-F", "n"], TimeSpan.FromSeconds(10)) is { } lsof)
            ports.UnionWith(LsofListeners.Ports(lsof));
        if (Run(Netstat, ["-an", "-p", "tcp"], TimeSpan.FromSeconds(5)) is { } netstat)
            ports.UnionWith(NetstatListeners.Parse(netstat));
        ports.UnionWith(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port));
        return ports;
    }

    public PortStatus Inspect(int port)
    {
        if (!IsListening(port))
            return PortStatus.Free;
        foreach (var (pid, command) in LsofListeners.Parse(Run(Lsof, ["-nP", $"-iTCP:{port}", "-sTCP:LISTEN", "-F", "pcn"], TimeSpan.FromSeconds(10)) ?? "", port))
            return new PortStatus(PortState.Busy, pid, Game.MacProcessTree.InfoOf(pid)?.Name ?? command);
        return new PortStatus(PortState.Busy);
    }

    /// <summary>The standard output of <paramref name="program"/>; null when it is missing, fails or is too slow.</summary>
    private static string? Run(string program, string[] arguments, TimeSpan limit)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            if (process is null)
                return null;
            process.StandardInput.Close();
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(limit))
            {
                process.Kill();
                return null;
            }
            _ = error.Result;
            // lsof exits 1 when it finds nothing; netstat only fails when it cannot read the table.
            return program == Netstat && process.ExitCode != 0 ? null : output.Result;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>Parser of <c>netstat -an -p tcp</c> on macOS: "tcp4 0 0 127.0.0.1.3307 *.* LISTEN", "tcp6 0 0 *.5000 *.* LISTEN" (the port follows the last dot).</summary>
internal static class NetstatListeners
{
    public static HashSet<int> Parse(string output)
    {
        var ports = new HashSet<int>();
        foreach (var raw in output.Split('\n'))
        {
            var f = raw.TrimEnd('\r').Split(' ', StringSplitOptions.RemoveEmptyEntries);   // text with Windows line ends too
            if (f.Length < 6 || !f[0].StartsWith("tcp", StringComparison.Ordinal) || f[^1] != "LISTEN")
                continue;
            var dot = f[3].LastIndexOf('.');
            if (dot >= 0 && int.TryParse(f[3][(dot + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port))
                ports.Add(port);
        }
        return ports;
    }
}

/// <summary>Parser of <c>lsof -nP -iTCP -sTCP:LISTEN -F pcn</c> output: a "p&lt;pid&gt;" line starts a process, "c&lt;command&gt;" names it and each "n&lt;address&gt;" is one of its sockets.</summary>
internal static class LsofListeners
{
    /// <summary>Every port with a listener in <c>lsof -F n</c> output ("n127.0.0.1:3307", "n*:8085", "n[::1]:1025").</summary>
    public static IEnumerable<int> Ports(string output)
    {
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 2 || line[0] != 'n' || line.Contains("->", StringComparison.Ordinal))
                continue;
            var colon = line.LastIndexOf(':');
            if (colon >= 0 && int.TryParse(line[(colon + 1)..].Split(' ')[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port))
                yield return port;
        }
    }

    /// <summary>The processes with a listener on <paramref name="port"/>, once each, in the order lsof lists them.</summary>
    public static IEnumerable<(int Pid, string? Command)> Parse(string output, int port)
    {
        int pid = 0;
        string? command = null;
        var seen = new HashSet<int>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length < 2)
                continue;
            var value = line[1..];
            switch (line[0])
            {
                case 'p':
                    pid = int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 0;
                    command = null;
                    break;
                case 'c':
                    command = value;
                    break;
                case 'n' when pid > 0 && ListensOn(value, port) && seen.Add(pid):
                    yield return (pid, command);
                    break;
            }
        }
    }

    /// <summary>"*:8085", "127.0.0.1:8085" or "[::1]:8085", possibly followed by "(LISTEN)"; "a:1-&gt;b:2" is a connection, not a listener.</summary>
    private static bool ListensOn(string address, int port)
    {
        var space = address.IndexOf(' ');
        if (space >= 0)
            address = address[..space];
        if (address.Contains("->", StringComparison.Ordinal))
            return false;
        var colon = address.LastIndexOf(':');
        return colon >= 0
            && int.TryParse(address[(colon + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var listening)
            && listening == port;
    }
}

/// <summary>Linux: listening sockets from /proc/net/tcp*, owner from the socket inode found in /proc/&lt;pid&gt;/fd.</summary>
public sealed class LinuxPortInspector : IPortInspector
{
    public bool IsListening(int port) => ProcNetTcp.ListeningInodes(ReadTables(), port).Any();

    public PortStatus Inspect(int port)
    {
        var inodes = ProcNetTcp.ListeningInodes(ReadTables(), port).ToHashSet();
        if (inodes.Count == 0)
            return PortStatus.Free;
        foreach (var pid in Game.LinuxProcessTree.AllPids())
            if (HoldsSocket(pid, inodes))
                return new PortStatus(PortState.Busy, pid, ProcessName(pid));
        return new PortStatus(PortState.Busy);
    }

    private static IEnumerable<string> ReadTables()
    {
        foreach (var table in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(table);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var line in lines)
                yield return line;
        }
    }

    private static bool HoldsSocket(int pid, HashSet<string> inodes)
    {
        try
        {
            foreach (var fd in Directory.EnumerateFileSystemEntries($"/proc/{pid}/fd"))
                if (new FileInfo(fd).LinkTarget is { } target && target.StartsWith("socket:[", StringComparison.Ordinal)
                    && inodes.Contains(target[8..^1]))
                    return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return false;
    }

    private static string? ProcessName(int pid)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/comm").Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Parser of the /proc/net/tcp table format.</summary>
internal static class ProcNetTcp
{
    private const string Listen = "0A";

    /// <summary>Socket inodes of the LISTEN rows whose local port is <paramref name="port"/>.</summary>
    public static IEnumerable<string> ListeningInodes(IEnumerable<string> lines, int port)
    {
        foreach (var line in lines)
        {
            // "  sl local_address rem_address st tx:rx tr:tm retrnsmt uid timeout inode ..."
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 10 || f[3] != Listen)
                continue;
            var colon = f[1].LastIndexOf(':');
            if (colon > 0 && int.TryParse(f[1][(colon + 1)..], System.Globalization.NumberStyles.HexNumber, null, out var p) && p == port && f[9] != "0")
                yield return f[9];
        }
    }
}

/// <summary>
/// Windows: the ports from .NET's listener table, their owners from the IP Helper table (<see cref="WindowsTcpListeners"/>). A port nobody listens on that still cannot be bound
/// is one Windows keeps back (Hyper-V/WSL exclusion range).
/// </summary>
public sealed class WindowsPortInspector : IPortInspector
{
    // One status poll asks for three ports in a row (login, REST, world): the listener table is read once and kept for half a second.
    private readonly object _gate = new();
    private HashSet<int> _listening = [];
    private long _readAt;
    private bool _read;

    public bool IsListening(int port)
    {
        lock (_gate)
        {
            var now = Environment.TickCount64;
            if (!_read || now - _readAt > 500)
            {
                _listening = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port).ToHashSet();
                _readAt = now;
                _read = true;
            }
            return _listening.Contains(port);
        }
    }

    public PortStatus Inspect(int port)
    {
        if (IsListening(port))
            return WindowsTcpListeners.Pids(port) is [var pid, ..] ? new PortStatus(PortState.Busy, pid, NameOf(pid)) : new PortStatus(PortState.Busy);
        try
        {
            using var probe = new TcpListener(IPAddress.Any, port);
            probe.Start();
            probe.Stop();
            return PortStatus.Free;
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.AccessDenied)
        {
            return new PortStatus(PortState.Reserved);
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            return new PortStatus(PortState.Busy);
        }
    }

    /// <summary>Read fresh, not from the half-second copy of <see cref="IsListening"/>.</summary>
    public IReadOnlyList<int>? ListenerPids(int port) => WindowsTcpListeners.Pids(port);

    private static string? NameOf(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}

/// <summary>The listening rows of Windows' TCP tables with the process that owns each (GetExtendedTcpTable, as netstat -o shows them).</summary>
internal static partial class WindowsTcpListeners
{
    private const int AfInet = 2, AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;   // TCP_TABLE_OWNER_PID_LISTENER
    private const uint ErrorNotSupported = 50, ErrorInsufficientBuffer = 122, ErrorNoData = 232;

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable([Out] byte[]? table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int af, int tableClass, uint reserved);

    /// <summary>
    /// Every process that listens on the port, over IPv4 or IPv6 (two programs can share a port number on different addresses); null when a
    /// table cannot be read or a row names no process.
    /// </summary>
    public static IReadOnlyList<int>? Pids(int port)
    {
        if (Read(AfInet) is not { } v4 || Read(AfInet6) is not { } v6)
            return null;
        var pids = Rows(v4, ipv6: false).Concat(Rows(v6, ipv6: true)).Where(r => r.Port == port).Select(r => r.Pid).Distinct().ToList();
        return pids.Contains(0) ? null : pids;
    }

    /// <summary>
    /// Port and pid of each row. MIB_TCPROW_OWNER_PID: state, local address, local port (at 8), remote address, remote port, pid (at 20);
    /// MIB_TCP6ROW_OWNER_PID: local address (16 bytes), scope, local port (at 20), remote address, scope, remote port, state, pid (at 52).
    /// The port is in network byte order in the low 16 bits.
    /// </summary>
    internal static IEnumerable<(int Port, int Pid)> Rows(byte[] table, bool ipv6)
    {
        var (size, portAt, pidAt) = ipv6 ? (56, 20, 52) : (24, 8, 20);
        var count = table.Length < 4 ? 0 : BitConverter.ToInt32(table, 0);
        for (var i = 0; i < count && 4 + (i + 1) * size <= table.Length; i++)
        {
            var row = 4 + i * size;
            yield return ((table[row + portAt] << 8) | table[row + portAt + 1], BitConverter.ToInt32(table, row + pidAt));
        }
    }

    private static byte[]? Read(int af)
    {
        var size = 0;
        var result = GetExtendedTcpTable(null, ref size, false, af, TcpTableOwnerPidListener, 0);
        for (var attempt = 0; attempt < 5 && result == ErrorInsufficientBuffer; attempt++)
        {
            size += 4096;   // listeners opened between the two calls
            var table = new byte[size];
            result = GetExtendedTcpTable(table, ref size, false, af, TcpTableOwnerPidListener, 0);
            if (result == 0)
                return table;
        }
        // a PC with this IP version switched off has no such table, so nothing listens there
        return result is 0 or ErrorNotSupported or ErrorNoData ? [] : null;
    }
}
