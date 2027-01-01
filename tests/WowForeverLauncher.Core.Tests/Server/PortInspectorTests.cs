using System.Net;
using System.Net.Sockets;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

public class PortInspectorTests
{
    private const string Header = "  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode";

    [Fact]
    public void ProcNetTcp_selects_listening_rows_of_the_port()
    {
        // 0x045F = 1119, 0x1F95 = 8085
        string[] lines =
        [
            Header,
            "   0: 00000000:045F 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 11111 1 0000000000000000 100 0 0 10 0",
            "   1: 0100007F:1F95 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 22222 1 0000000000000000 100 0 0 10 0",
            "   2: 0100007F:1F95 0100007F:C000 01 00000000:00000000 00:00000000 00000000  1000        0 33333 1 0000000000000000 100 0 0 10 0",
            "   3: 00000000000000000000000001000000:1F95 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000  0 0 44444 1",
        ];

        Assert.Equal(["11111"], ProcNetTcp.ListeningInodes(lines, 1119));
        Assert.Equal(["22222", "44444"], ProcNetTcp.ListeningInodes(lines, 8085));
        Assert.Empty(ProcNetTcp.ListeningInodes(lines, 9999));
    }

    [Fact]
    public void Windows_inspector_sees_a_listening_port_on_the_first_ask_and_a_closed_one_after_the_cache()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var inspector = new WindowsPortInspector();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Assert.True(inspector.IsListening(port));

        listener.Stop();
        Thread.Sleep(700);
        Assert.False(inspector.IsListening(port));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void Windows_inspector_names_this_process_as_the_owner_of_a_listening_port(string address)
    {
        if (!OperatingSystem.IsWindows())
            return;
        if (address == "::1" && !Socket.OSSupportsIPv6)
            return;
        using var listener = new TcpListener(IPAddress.Parse(address), 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        IPortInspector inspector = new WindowsPortInspector();

        Assert.Equal([Environment.ProcessId], inspector.ListenerPids(port));
        var status = inspector.Inspect(port);
        Assert.Equal(PortState.Busy, status.State);
        Assert.Equal(Environment.ProcessId, status.OwnerPid);
        Assert.False(string.IsNullOrEmpty(status.OwnerName));

        listener.Stop();
        Assert.Empty(inspector.ListenerPids(port)!);
    }

    [Fact]
    public void Windows_tcp_table_rows_give_port_and_process()
    {
        static byte[] Table(int rowSize, int portAt, int pidAt, params (int Port, int Pid)[] rows)
        {
            var table = new byte[4 + rows.Length * rowSize + 4096];   // Windows' buffer is larger than its rows
            BitConverter.GetBytes(rows.Length).CopyTo(table, 0);
            for (var i = 0; i < rows.Length; i++)
            {
                var row = 4 + i * rowSize;
                table[row + portAt] = (byte)(rows[i].Port >> 8);
                table[row + portAt + 1] = (byte)rows[i].Port;
                BitConverter.GetBytes(rows[i].Pid).CopyTo(table, row + pidAt);
            }
            return table;
        }

        Assert.Equal([(3307, 1740), (8085, 21464)], WindowsTcpListeners.Rows(Table(24, 8, 20, (3307, 1740), (8085, 21464)), ipv6: false));
        Assert.Equal([(3317, 4808), (33060, 70000)], WindowsTcpListeners.Rows(Table(56, 20, 52, (3317, 4808), (33060, 70000)), ipv6: true));
        Assert.Empty(WindowsTcpListeners.Rows([], ipv6: false));
    }

    [LinuxFact]
    public void Linux_inspector_names_this_process_as_the_owner_of_a_listening_port()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var inspector = new LinuxPortInspector();

        Assert.True(inspector.IsListening(port));
        var status = inspector.Inspect(port);

        Assert.Equal(PortState.Busy, status.State);
        Assert.Equal(Environment.ProcessId, status.OwnerPid);
        Assert.False(string.IsNullOrEmpty(status.OwnerName));

        listener.Stop();
        Assert.False(inspector.IsListening(port));
        Assert.True(inspector.Inspect(port).IsFree);
    }

    [Fact]
    public void PortBusyException_messages()
    {
        Assert.Equal("Port 8085 is already in use by worldserver (pid 42).", new PortBusyException(8085, "worldserver", 42, false).Message);
        Assert.Equal("Port 8085 is already in use by worldserver.", new PortBusyException(8085, "worldserver", null, false).Message);
        Assert.Equal("Port 8085 is already in use by another program.", new PortBusyException(8085, null, null, false).Message);
        Assert.Contains("reserved by Windows", new PortBusyException(8085, null, null, true).Message);
    }

    [Fact]
    public void ThrowIfBusy_throws_only_for_a_taken_port()
    {
        PortStatus.Free.ThrowIfBusy(1);
        var e = Assert.Throws<PortBusyException>(() => new PortStatus(PortState.Reserved).ThrowIfBusy(1119));
        Assert.True(e.Reserved);
        Assert.Equal(1119, e.Port);
    }

    [Fact]
    public void Lsof_output_gives_the_owner_of_the_listener_on_the_port()
    {
        const string output = "p101\ncmysqld\nn127.0.0.1:3307\nn[::1]:3307\np202\ncworldserver\nn*:8085\np303\ncControlCe\nn*:7000\n";

        Assert.Equal([(101, "mysqld")], LsofListeners.Parse(output, 3307));
        Assert.Equal([(202, "worldserver")], LsofListeners.Parse(output, 8085));
        Assert.Empty(LsofListeners.Parse(output, 80));
        Assert.Empty(LsofListeners.Parse("", 80));
    }

    [Fact]
    public void Netstat_output_gives_the_listening_ports_and_ignores_connections()
    {
        const string output = """
            Active Internet connections (including servers)
            Proto Recv-Q Send-Q  Local Address          Foreign Address        (state)
            tcp4       0      0  127.0.0.1.50123        127.0.0.1.3307         ESTABLISHED
            tcp4       0      0  127.0.0.1.3307         *.*                    LISTEN
            tcp6       0      0  *.5000                 *.*                    LISTEN
            tcp46      0      0  *.8085                 *.*                    LISTEN
            tcp4       0      0  127.0.0.1.8086         127.0.0.1.50123        TIME_WAIT
            tcp6       0      0  fe80::1%lo0.1119       *.*                    LISTEN
            """;

        Assert.Equal(new HashSet<int> { 3307, 5000, 8085, 1119 }, NetstatListeners.Parse(output));
        // a checkout with Windows line ends gives the same text with "\r\n"
        Assert.Equal(new HashSet<int> { 3307, 5000, 8085, 1119 }, NetstatListeners.Parse(output.ReplaceLineEndings("\n").Replace("\n", "\r\n")));
        Assert.Empty(NetstatListeners.Parse(""));
    }

    [Fact]
    public void Lsof_ports_lists_every_listener_and_skips_connections()
    {
        const string output = "p101\nn127.0.0.1:3307\nn[::1]:1025\np202\nn*:8085\nn127.0.0.1:50123->127.0.0.1:3307\n";

        Assert.Equal([3307, 1025, 8085], LsofListeners.Ports(output).ToArray());
    }

    [Fact]
    public void Lsof_parser_reads_field_output_with_file_descriptor_lines_and_ignores_connections()
    {
        const string output = "p42\r\ncbnetserver\nf12\nn*:1119\nf13\nn127.0.0.1:1119->127.0.0.1:50000\nf14\nn127.0.0.1:1119 (LISTEN)\n";

        // one entry per process, however many sockets it has on the port
        Assert.Equal([(42, "bnetserver")], LsofListeners.Parse(output, 1119));
        Assert.Empty(LsofListeners.Parse("p42\ncx\nn127.0.0.1:1119->127.0.0.1:1119\n", 1119));
        Assert.Empty(LsofListeners.Parse("pjunk\ncx\nn*:1119\n", 1119));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    public void Mac_inspector_names_this_process_as_the_owner_of_a_listening_port()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var inspector = new MacPortInspector();

        Assert.True(inspector.IsListening(port));
        var status = inspector.Inspect(port);

        Assert.Equal(PortState.Busy, status.State);
        Assert.Equal(Environment.ProcessId, status.OwnerPid);
        Assert.False(string.IsNullOrEmpty(status.OwnerName));

        listener.Stop();
        Assert.False(inspector.IsListening(port));
        Assert.True(inspector.Inspect(port).IsFree);
    }
}
