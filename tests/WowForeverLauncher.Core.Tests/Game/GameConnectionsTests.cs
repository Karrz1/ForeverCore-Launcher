using System.Net;
using System.Net.Sockets;
using WowForeverLauncher.Core.Game;

namespace WowForeverLauncher.Core.Tests.Game;

/// <summary>The game's connections, read without starting a process or reading its memory: what opens the key patcher's full scans.</summary>
public sealed class GameConnectionsTests
{
    [Fact]
    public void ProcTableRowsGiveTheLocalPortsOfTheProcessSocketsButNotItsListeners()
    {
        string[] lines =
        [
            "  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode",
            "   0: 0100007F:1F95 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 111 1 0000000000000000 100 0 0 10 0",
            "   1: 0100007F:C350 0100007F:1F95 01 00000000:00000000 00:00000000 00000000  1000        0 222 1 0000000000000000 20 4 30 10 -1",
            "   2: 0100007F:C351 0100007F:1F95 01 00000000:00000000 00:00000000 00000000  1000        0 999 1 0000000000000000 20 4 30 10 -1",
            "   3: broken",
        ];
        string[] v6 =
        [
            "  sl  local_address                         remote_address                        st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode",
            "   0: 00000000000000000000000001000000:D431 00000000000000000000000001000000:1F95 01 00000000:00000000 00:00000000 00000000  1000        0 333 1 0000000000000000 20 4 30 10 -1",
        ];
        var inodes = new HashSet<string> { "111", "222", "333" };
        var ports = new HashSet<int>();

        GameConnections.AddPorts(lines, inodes, ports);
        GameConnections.AddPorts(v6, inodes, ports);

        Assert.Equal(new HashSet<int> { 0xC350, 0xD431 }, ports);   // 111 is listening, 999 is another process' socket
    }

    // a player, GitHub #48 (0.1.41.1): every new connection of the game opened the fast full scans, so one it kept retrying elsewhere kept
    // them going all session. Only connections to the server's login and world ports count now.
    [Fact]
    public void WithServerPortsOnlyConnectionsToThemCount()
    {
        string[] lines =
        [
            "  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode",
            "   1: 0100007F:C350 0100007F:1F95 01 00000000:00000000 00:00000000 00000000  1000        0 222 1 0000000000000000 20 4 30 10 -1",
            "   2: 0A00000F:C352 5DB8D822:01BB 02 00000000:00000000 00:00000000 00000000  1000        0 444 1 0000000000000000 20 4 30 10 -1",
            "   3: 0100007F:C353 0100007F:045F 01 00000000:00000000 00:00000000 00000000  1000        0 555 1 0000000000000000 20 4 30 10 -1",
            "   4: 0100007F:CCDB 0100007F:CCDC 01 00000000:00000000 00:00000000 00000000  1000        0 666 1 0000000000000000 20 4 30 10 -1",
            "   5: 0100007F:CCDC 0100007F:CCDB 01 00000000:00000000 00:00000000 00000000  1000        0 777 1 0000000000000000 20 4 30 10 -1",
            "   6: 00000000:E9A7 00000000:0000 07 00000000:00000000 00:00000000 00000000  1000        0 888 1 0000000000000000 20 4 30 10 -1",
        ];   // to 8085 (world), to 443 elsewhere (a retry), to 1119 (login); then what the PC saw the game open by itself while playing
             // (6 Dec): a loopback pair 52443 <-> 52444 between its own sockets, and a bound port 59815 with no other side
        var inodes = new HashSet<string> { "222", "444", "555", "666", "777", "888" };
        var ports = new HashSet<int>();

        GameConnections.AddPorts(lines, inodes, ports, new HashSet<int> { 1119, 8085 });

        Assert.Equal(new HashSet<int> { 0xC350, 0xC353 }, ports);
    }

    [Fact]
    public void AProcessThatCannotBeReadGivesNoList()
    {
        var root = Directory.CreateTempSubdirectory("procroot").FullName;
        try
        {
            Assert.Null(GameConnections.Linux(4242, root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void TheLinuxListIsReadFromTheSocketLinksAndTheNetTables()
    {
        if (!OperatingSystem.IsLinux())
            return;   // symbolic links to "socket:[n]" need Linux
        var root = Directory.CreateTempSubdirectory("procroot").FullName;
        try
        {
            var fd = Directory.CreateDirectory(Path.Combine(root, "77", "fd")).FullName;
            File.CreateSymbolicLink(Path.Combine(fd, "3"), "socket:[222]");
            File.CreateSymbolicLink(Path.Combine(fd, "4"), "/dev/null");
            Directory.CreateDirectory(Path.Combine(root, "77", "net"));
            File.WriteAllLines(Path.Combine(root, "77", "net", "tcp"),
            [
                "  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode",
                "   1: 0100007F:C350 0100007F:1F95 01 00000000:00000000 00:00000000 00000000  1000        0 222 1 0000000000000000 20 4 30 10 -1",
            ]);   // no tcp6 table: IPv6 off

            Assert.Equal(new HashSet<int> { 0xC350 }, GameConnections.Linux(77, root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // the real table of this test process: on Windows this checks the IP Helper row layout, on Linux the real /proc
    [Fact]
    public async Task AConnectionThisProcessOpensIsInItsOwnList()
    {
        var read = GameConnections.For(Environment.ProcessId);
        if (read is null)
            return;   // macOS: no reader, the scans keep their clock
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var listenPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, listenPort);
        using var accepted = await listener.AcceptTcpClientAsync();
        var clientPort = ((IPEndPoint)client.Client.LocalEndPoint!).Port;

        var ports = read();

        Assert.NotNull(ports);
        Assert.Contains(clientPort, ports);
        Assert.Contains(listenPort, ports);   // the accepted side of the same connection

        // filtered by the other side's port: the client side's other side is the listener, the accepted side's is the client's port
        var toListener = GameConnections.For(Environment.ProcessId, new HashSet<int> { listenPort })!();
        Assert.NotNull(toListener);
        Assert.Contains(clientPort, toListener);
        Assert.DoesNotContain(listenPort, toListener);
    }
}
