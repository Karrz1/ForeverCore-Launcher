using WowForeverLauncher.App.Server;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.App.Tests;

/// <summary>"Stop MySQL too when I stop the server": the order, and every case in which MySQL has to stay up.</summary>
[Collection(UiCollection.Name)]
public sealed class MySqlShutdownTests : IDisposable
{
    private readonly List<string> _calls = [];
    private readonly List<string> _said = [];

    public void Dispose() => MySqlShutdown.DatabaseBusy = false;

    private sealed class Servers(List<string> calls) : IServerController
    {
        public bool Up = true, StopFails, StaysUp;
        public ServerOperation Operation;

        public event Action<string>? Message { add { } remove { } }
        public bool AutoRestart => false;

        public ServerSnapshot GetSnapshot() => new(
            new ServerProcessInfo(ServerRole.Login, null, false, 1119, false),
            new ServerProcessInfo(ServerRole.World, Up ? 10 : null, false, 8085, Up), 8081, false, false, Operation);

        public async Task StopAsync(CancellationToken cancel = default)
        {
            calls.Add("server stop");
            await Task.Delay(30, cancel);   // the characters are saved here
            if (StopFails)
                throw new ServerException("no");
            Up = StaysUp;
            calls.Add("server gone");
        }

        public Task StartAsync(CancellationToken cancel = default) => throw new NotSupportedException();
        public Task RestartAsync(CancellationToken cancel = default) => throw new NotSupportedException();
        public Task SendConsoleCommandAsync(ServerRole role, string text, CancellationToken cancel = default) => throw new NotSupportedException();
        public Task SetAutoRestartAsync(bool enabled, CancellationToken cancel = default) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class MySql(List<string> calls) : IMySqlProcesses, IPortInspector
    {
        public bool Up = true;

        public IReadOnlyList<int> FindPids(string mysqldPath) => Up ? [55] : [];
        public bool IsAlive(int pid) => Up;
        public int Start(MySqlLayout layout) => throw new NotSupportedException();
        public Task ShutdownAsync(MySqlLayout layout, CancellationToken cancel)
        {
            calls.Add("mysql shutdown");
            Up = false;
            return Task.CompletedTask;
        }
        public void Terminate(int pid) => calls.Add("mysql terminate");
        public bool IsListening(int port) => Up;
        public PortStatus Inspect(int port) => Up ? new PortStatus(PortState.Busy, 55) : PortStatus.Free;
    }

    private static MySqlController Controller(MySql fake) => new(new MySqlLayout("", "", "", "", "", "", "", 3307), fake, fake);

    private Task Stop(Servers servers, MySql? mysql, bool withMySql = true) =>
        MySqlShutdown.StopAsync(servers, mysql is null ? null : Controller(mysql), withMySql, _said.Add);

    [Fact]
    public async Task MySql_stops_only_after_the_servers_are_gone()
    {
        await Stop(new Servers(_calls), new MySql(_calls));
        Assert.Equal(["server stop", "server gone", "mysql shutdown"], _calls);
        Assert.Contains("MySQL stopped.", _said);
    }

    [Fact]
    public async Task Off_leaves_MySql_running()
    {
        await Stop(new Servers(_calls), new MySql(_calls), withMySql: false);
        Assert.Equal(["server stop", "server gone"], _calls);
    }

    [Fact]
    public async Task A_database_of_the_players_own_is_never_touched()
    {
        await Stop(new Servers(_calls), null);
        Assert.Equal(["server stop", "server gone"], _calls);
    }

    [Fact]
    public async Task A_failed_stop_leaves_MySql_running()
    {
        await Assert.ThrowsAsync<ServerException>(() => Stop(new Servers(_calls) { StopFails = true }, new MySql(_calls)));
        Assert.DoesNotContain("mysql shutdown", _calls);
    }

    [Fact]
    public async Task A_server_that_is_still_there_keeps_MySql_running()
    {
        await Stop(new Servers(_calls) { StaysUp = true }, new MySql(_calls));
        Assert.DoesNotContain("mysql shutdown", _calls);
        Assert.Single(_said);
    }

    [Fact]
    public async Task A_start_that_already_began_again_keeps_MySql_running()
    {
        await Stop(new Servers(_calls) { Operation = ServerOperation.Starting }, new MySql(_calls));
        Assert.DoesNotContain("mysql shutdown", _calls);
    }

    [Fact]
    public async Task A_running_backup_keeps_MySql_running()
    {
        MySqlShutdown.DatabaseBusy = true;
        await Stop(new Servers(_calls), new MySql(_calls));
        Assert.DoesNotContain("mysql shutdown", _calls);
        Assert.Single(_said);
    }

    [Fact]
    public async Task MySql_that_is_already_down_is_no_error()
    {
        await Stop(new Servers(_calls), new MySql(_calls) { Up = false });
        Assert.Equal(["server stop", "server gone"], _calls);
        Assert.Empty(_said);
    }
}
