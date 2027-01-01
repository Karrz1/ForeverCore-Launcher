using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

public class MySqlControllerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("forever-mysql-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private MySqlLayout MakeLayout(string iniText = "[mysqld]\nport=3307\n")
    {
        var exe = OperatingSystem.IsWindows() ? ".exe" : "";
        Directory.CreateDirectory(Path.Combine(_root, "mysql", "bin"));
        Directory.CreateDirectory(Path.Combine(_root, "config"));
        File.WriteAllText(Path.Combine(_root, "mysql", "bin", "mysqld" + exe), "");
        File.WriteAllText(Path.Combine(_root, "config", "my.ini"), iniText);
        return MySqlLayout.FromRoot(_root)!;
    }

    /// <summary>One mysqld that starts listening after a while, with the knobs the tests need.</summary>
    private sealed class Fake : IPortInspector, IMySqlProcesses
    {
        public int? Pid;
        public bool Listens;
        public bool OtherOwnsPort;
        public bool StartWorks = true;
        public bool ShutdownWorks = true;
        public bool IgnoresShutdown;
        public bool OwnerHidden;
        public bool CanTerminate { get; init; } = true;
        public int Starts, Shutdowns, Terminations;
        public readonly List<string> Calls = [];

        public bool IsListening(int port) => Listens || OtherOwnsPort;

        public PortStatus Inspect(int port) => OwnerHidden ? new PortStatus(PortState.Busy) : OtherOwnsPort ? new PortStatus(PortState.Busy, 4321, "mariadbd") : Listens ? new PortStatus(PortState.Busy, Pid) : PortStatus.Free;

        public IReadOnlyList<int> FindPids(string mysqldPath) => Pid is { } p ? [p] : [];

        public bool IsAlive(int pid) => Pid == pid;

        public int Start(MySqlLayout layout)
        {
            Starts++;
            Calls.Add("start");
            if (StartWorks)
            {
                Pid = 777;
                Listens = true;
            }
            else
            {
                File.WriteAllText(layout.ErrorLog, "2026-11-15T08:00:00Z 0 [System] [MY-010116] starting\n2026-11-15T08:00:01Z 0 [ERROR] [MY-010273] Could not open the data folder\n");
                Pid = 777;   // alive for one poll, then gone
                var fake = this;
                _ = Task.Run(async () => { await Task.Delay(30); fake.Pid = null; });
            }
            return 777;
        }

        public Task ShutdownAsync(MySqlLayout layout, CancellationToken cancel)
        {
            Shutdowns++;
            Calls.Add("shutdown");
            if (!ShutdownWorks)
                throw new ServerException("mysqladmin: connect failed");
            if (!IgnoresShutdown)
            {
                Pid = null;
                Listens = false;
            }
            return Task.CompletedTask;
        }

        public void Terminate(int pid)
        {
            Terminations++;
            Calls.Add("terminate");
            Pid = null;
            Listens = false;
        }
    }

    private MySqlController Controller(Fake fake, MySqlLayout? layout = null) =>
        new(layout ?? MakeLayout(), fake, fake) { PollInterval = TimeSpan.FromMilliseconds(5), StopTimeout = TimeSpan.FromMilliseconds(300) };

    [Fact]
    public void LayoutNeedsMysqldAndTheIniAndReadsPortAndLog()
    {
        Assert.Null(MySqlLayout.FromRoot(_root));
        var layout = MakeLayout("[mysqld]\nbasedir=/x\nport = 3399\nlog_error=/somewhere/e.log\n[client]\nport=3399\n");
        Assert.Equal(3399, layout.Port);
        Assert.Equal("/somewhere/e.log", layout.ErrorLog);
        Assert.Equal(Path.Combine(_root, "mysql-data"), layout.DataDir);
        Assert.Equal(layout, MySqlLayout.FromServerDir(Path.Combine(_root, "server")));
        Assert.Equal(layout, MySqlLayout.FromServerDir(Path.Combine(_root, "server") + Path.DirectorySeparatorChar));
        Assert.Null(MySqlLayout.FromServerDir(""));
    }

    [Fact]
    public void LayoutUsesTheDefaultPortAndLogWhenTheIniNamesNone()
    {
        var layout = MakeLayout("[mysqld]\nbasedir=/x\n");
        Assert.Equal(MySqlLayout.DefaultPort, layout.Port);
        Assert.Equal(Path.Combine(_root, "mysql-data", "mysql-error.log"), layout.ErrorLog);
    }

    [Fact]
    public async Task StartStartsMysqldAndWaitsUntilItListens()
    {
        var fake = new Fake();
        var controller = Controller(fake);
        var messages = new List<string>();
        controller.Message += messages.Add;

        await controller.StartAsync();

        Assert.Equal(1, fake.Starts);
        Assert.True(controller.GetSnapshot().Ready);
        Assert.Contains(messages, m => m.StartsWith("MySQL started (pid 777", StringComparison.Ordinal));
        Assert.True(Directory.Exists(controller.Layout.DataDir));
    }

    [Fact]
    public async Task StartWhenAlreadyRunningDoesNothing()
    {
        var fake = new Fake { Pid = 55, Listens = true };
        await Controller(fake).StartAsync();
        Assert.Equal(0, fake.Starts);
    }

    [Fact]
    public async Task StartRefusesAnotherProgramOnThePortAndNamesIt()
    {
        var fake = new Fake { OtherOwnsPort = true };
        var e = await Assert.ThrowsAsync<ServerException>(() => Controller(fake).StartAsync());
        Assert.Contains("3307", e.Message);
        Assert.Contains("mariadbd", e.Message);
        Assert.Equal(0, fake.Starts);
        Assert.True(Controller(fake).GetSnapshot().PortTaken);
    }

    [Fact]
    public async Task StartReportsMysqlsOwnLastErrorWhenItEndsEarly()
    {
        var fake = new Fake { StartWorks = false };
        var controller = Controller(fake);
        Directory.CreateDirectory(controller.Layout.DataDir);
        var e = await Assert.ThrowsAsync<ServerException>(() => controller.StartAsync());
        Assert.Contains("did not start on port 3307", e.Message);
        Assert.Contains("Could not open the data folder", e.Message);
        Assert.DoesNotContain("starting", e.Message.Split("MySQL said:")[1]);
    }

    [Fact]
    public async Task StopShutsDownThroughMysqladminAndWaitsForTheProcessToEnd()
    {
        var fake = new Fake { Pid = 55, Listens = true };
        await Controller(fake).StopAsync();
        Assert.Equal(["shutdown"], fake.Calls);
        Assert.Null(fake.Pid);
    }

    [Fact]
    public async Task StopWhenNotRunningSaysSo()
    {
        var fake = new Fake();
        var controller = Controller(fake);
        var messages = new List<string>();
        controller.Message += messages.Add;
        await controller.StopAsync();
        Assert.Empty(fake.Calls);
        Assert.Contains("MySQL is not running.", messages);
    }

    [Fact]
    public async Task StopFallsBackToATerminationSignalWhenMysqladminFails()
    {
        var fake = new Fake { Pid = 55, Listens = false, ShutdownWorks = false };
        await Controller(fake).StopAsync();
        Assert.Equal(["shutdown", "terminate"], fake.Calls);
        Assert.Null(fake.Pid);
    }

    [Fact]
    public async Task StopFailsWhenMysqldIgnoresTheShutdown()
    {
        var fake = new Fake { Pid = 55, Listens = true, IgnoresShutdown = true };
        var e = await Assert.ThrowsAsync<ServerException>(() => Controller(fake).StopAsync());
        Assert.Contains("still running", e.Message);
    }

    /// <summary>mysqladmin goes by port: another MySQL that answers there (the TortoiseBots beta's, a second folder's) must not get our shutdown.</summary>
    [Fact]
    public async Task StopNeverSendsTheShutdownToAnotherMysqlOnThePort()
    {
        var fake = new Fake { Pid = 55, Listens = false, OtherOwnsPort = true };
        await Controller(fake).StopAsync();
        Assert.Equal(["terminate"], fake.Calls);
    }

    /// <summary>Windows has no signal for our own process: the stop ends with the reason at once instead of waiting for the time limit.</summary>
    [Theory]
    [InlineData(false, "belongs to another program")]
    [InlineData(true, "could not tell which program")]
    public async Task StopWithoutASignalRefusesAtOnceWhenThePortIsNotKnownToBeOurs(bool hidden, string reason)
    {
        var fake = new Fake { Pid = 55, Listens = hidden, OtherOwnsPort = !hidden, OwnerHidden = hidden, CanTerminate = false };
        var e = await Assert.ThrowsAsync<ServerException>(() => Controller(fake).StopAsync());
        Assert.Contains(reason, e.Message);
        Assert.DoesNotContain("still running", e.Message);
        Assert.Empty(fake.Calls);
        Assert.Equal(55, fake.Pid);
    }

    /// <summary>
    /// The PC's 25 Dec test, with this system's real port inspector: the port is held by a program that is not our mysqld (here the test itself).
    /// </summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task StopWithTheRealPortInspectorLeavesAForeignListenerAlone(string address)
    {
        if (address == "::1" && !System.Net.Sockets.Socket.OSSupportsIPv6)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Parse(address), 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var fake = new Fake { Pid = int.MaxValue, CanTerminate = false };
        var controller = new MySqlController(MakeLayout($"[mysqld]\nport={port}\n"), PortInspectors.Create(), fake);
        var e = await Assert.ThrowsAsync<ServerException>(() => controller.StopAsync());
        Assert.Contains("belongs to another program", e.Message);
        Assert.Empty(fake.Calls);
    }

    /// <summary>The other side of the same check: a listener that is ours is still shut down through mysqladmin.</summary>
    [Fact]
    public async Task StopWithTheRealPortInspectorShutsOurOwnDown()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var fake = new Fake { Pid = Environment.ProcessId, CanTerminate = false };
        await new MySqlController(MakeLayout($"[mysqld]\nport={port}\n"), PortInspectors.Create(), fake).StopAsync();
        Assert.Equal(["shutdown"], fake.Calls);
    }

    [Fact]
    public async Task RestartStopsThenStarts()
    {
        var fake = new Fake { Pid = 55, Listens = true };
        await Controller(fake).RestartAsync();
        Assert.Equal(["shutdown", "start"], fake.Calls);
        Assert.Equal(777, fake.Pid);
    }

    [Fact]
    public async Task OnlyOneOperationRunsAtATime()
    {
        var fake = new Fake { Pid = 55, Listens = true, IgnoresShutdown = true };
        var controller = Controller(fake);
        var first = controller.StopAsync();
        var e = await Assert.ThrowsAsync<ServerException>(() => controller.StartAsync());
        Assert.Contains("Another MySQL operation", e.Message);
        await Assert.ThrowsAsync<ServerException>(() => first);
    }

    // issue #39: phpStudy's mysqld.exe (a service on 3306) was taken for ours by its name, and ours on 3307 never started
    [Fact]
    public void Only_a_mysqld_of_this_folder_is_ours_not_one_of_the_same_name_elsewhere()
    {
        var self = Environment.ProcessPath!;
        var processes = new SystemMySqlProcesses();

        Assert.Contains(Environment.ProcessId, processes.FindPids(self));
        Assert.DoesNotContain(Environment.ProcessId, processes.FindPids(Path.Combine(_root, Path.GetFileName(self))));
    }
}
