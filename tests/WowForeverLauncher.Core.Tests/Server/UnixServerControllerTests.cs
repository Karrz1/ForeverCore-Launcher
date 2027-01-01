using System.Net;
using System.Net.Sockets;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
public class UnixServerControllerTests
{
    private static bool Alive(int? pid) => pid is { } p && WowForeverLauncher.Core.Game.UnixProcesses.IsAlive(p);

    [UnixFact]
    public async Task Start_launches_world_then_login_in_the_server_folder_with_a_private_stdin()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        var messages = new List<string>();
        controller.Message += messages.Add;

        await controller.StartAsync();

        var snap = controller.GetSnapshot();
        Assert.True(snap.World.Running && snap.Login.Running);
        Assert.True(snap.Online);
        Assert.False(snap.World.Adopted);
        Assert.Equal(fake.WorldPort, snap.World.Port);
        Assert.Equal(fake.LoginPort, snap.Login.Port);
        Assert.True(snap.RestListening);
        Assert.NotEqual(snap.World.Pid, snap.Login.Pid);
        Assert.True(messages.FindIndex(m => m.StartsWith("worldserver started")) < messages.FindIndex(m => m.StartsWith("bnetserver started")));

        await FakeServer.Eventually(() => File.Exists(Path.Combine(fake.Dir, "worldserver.info")) && File.ReadAllLines(Path.Combine(fake.Dir, "worldserver.info")).Length >= 2);
        var world = fake.Info("worldserver");
        // the process reports its folder with symlinks resolved (/private/var for a macOS temp folder)
        Assert.Equal(ProcessScan.Canonical(fake.Dir), ProcessScan.Canonical(world[0]));
        Assert.Equal($"-c {Path.Combine(fake.Dir, "worldserver.conf")}", world[1]);
        Assert.Equal("open", await fake.StdinState("worldserver"));
    }

    [UnixFact]
    public async Task The_start_preparation_runs_before_a_server_starts_and_not_when_both_already_run()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        var prepared = 0;
        controller.PrepareOverride = _ =>
        {
            Assert.False(controller.GetSnapshot().AnyRunning);
            prepared++;
            return Task.CompletedTask;
        };

        await controller.StartAsync();
        await controller.StartAsync();

        Assert.Equal(1, prepared);
    }

    [UnixFact]
    public async Task A_start_the_preparation_refuses_starts_nothing()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        controller.PrepareOverride = _ => throw new ServerException("Port 8085 is already used by another program.");

        var e = await Assert.ThrowsAsync<ServerException>(() => controller.StartAsync());

        Assert.Contains("8085", e.Message);
        Assert.False(controller.GetSnapshot().AnyRunning);
    }

    [UnixFact]
    public async Task Start_leaves_servers_alone_that_already_run()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.StartAsync();
        var before = controller.GetSnapshot();
        var messages = new List<string>();
        controller.Message += messages.Add;

        await controller.StartAsync();

        var after = controller.GetSnapshot();
        Assert.Equal(before.World.Pid, after.World.Pid);
        Assert.Equal(before.Login.Pid, after.Login.Pid);
        Assert.Equal(2, messages.Count(m => m.Contains("already running")));
    }

    [UnixFact]
    public async Task Stop_ends_both_servers_world_first_and_frees_the_ports()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.StartAsync();
        var snap = controller.GetSnapshot();
        var messages = new List<string>();
        controller.Message += messages.Add;

        await controller.StopAsync();

        var after = controller.GetSnapshot();
        Assert.False(after.World.Running || after.Login.Running);
        Assert.False(after.World.Listening || after.Login.Listening || after.RestListening);
        Assert.False(Alive(snap.World.Pid) || Alive(snap.Login.Pid));
        Assert.True(messages.FindIndex(m => m.Contains("worldserver stopped")) < messages.FindIndex(m => m.Contains("bnetserver stopped")));
        // SIGTERM was delivered (the fake logs what a real server logs on a clean shutdown)
        Assert.Contains("Halting process...", File.ReadAllText(Path.Combine(fake.LogsDir, "Server.log")));
    }

    [UnixFact]
    public async Task Stop_kills_a_server_that_ignores_sigterm_after_the_timeout()
    {
        using var fake = new FakeServer();
        fake.AppendConf("worldserver.conf", "IgnoreTerm = 1");
        using var controller = fake.Controller(s => s.WorldStopTimeoutSeconds = 1);
        await controller.StartAsync();
        var pid = controller.GetSnapshot().World.Pid;
        var messages = new List<string>();
        controller.Message += messages.Add;

        await controller.StopAsync();

        Assert.False(Alive(pid));
        Assert.Contains(messages, m => m.StartsWith("worldserver did not stop in time and was killed"));
    }

    [UnixFact]
    public async Task Restart_replaces_both_processes()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.StartAsync();
        var before = controller.GetSnapshot();

        await controller.RestartAsync();

        var after = controller.GetSnapshot();
        Assert.True(after.Online);
        Assert.NotEqual(before.World.Pid, after.World.Pid);
        Assert.NotEqual(before.Login.Pid, after.Login.Pid);
        Assert.False(Alive(before.World.Pid) || Alive(before.Login.Pid));
    }

    [UnixFact]
    public async Task Servers_started_by_hand_are_adopted_and_can_be_stopped()
    {
        using var fake = new FakeServer();
        using var world = fake.StartByHand("worldserver", relative: true);
        using var login = fake.StartByHand("bnetserver", relative: false);
        using var controller = fake.Controller();
        await FakeServer.Eventually(() => controller.GetSnapshot().Online);

        var snap = controller.GetSnapshot();
        Assert.Equal(world.Id, snap.World.Pid);
        Assert.Equal(login.Id, snap.Login.Pid);
        Assert.True(snap.World.Adopted && snap.Login.Adopted);

        await controller.StartAsync();
        Assert.Equal(world.Id, controller.GetSnapshot().World.Pid);

        await controller.StopAsync();
        Assert.False(Alive(world.Id) || Alive(login.Id));
    }

    [UnixFact]
    public async Task A_copy_of_the_binary_in_another_folder_is_not_ours()
    {
        using var ours = new FakeServer();
        using var other = new FakeServer();
        using var foreign = other.StartByHand("worldserver", relative: false);
        using var controller = ours.Controller();
        await FakeServer.Eventually(() => other.Controller().GetSnapshot().World.Running);

        var snap = controller.GetSnapshot();

        Assert.False(snap.World.Running);
        Assert.False(snap.AnyRunning);
        await controller.StopAsync();
        Assert.True(Alive(foreign.Id));
    }

    [UnixFact]
    public async Task Start_throws_PortBusyException_naming_the_owner_and_starts_nothing()
    {
        using var fake = new FakeServer();
        using var squatter = new TcpListener(IPAddress.Loopback, fake.WorldPort);
        squatter.Start();
        using var controller = fake.Controller();

        var e = await Assert.ThrowsAsync<PortBusyException>(() => controller.StartAsync());

        Assert.Equal(fake.WorldPort, e.Port);
        Assert.Equal(Environment.ProcessId, e.OwnerPid);
        Assert.False(string.IsNullOrEmpty(e.OwnerName));
        Assert.Contains(fake.WorldPort.ToString(), e.Message);
        Assert.False(controller.GetSnapshot().AnyRunning);
    }

    [UnixFact]
    public async Task Start_checks_the_login_and_rest_ports_before_launching_the_world_server()
    {
        using var fake = new FakeServer();
        using var squatter = new TcpListener(IPAddress.Loopback, fake.RestPort);
        squatter.Start();
        using var controller = fake.Controller();

        var e = await Assert.ThrowsAsync<PortBusyException>(() => controller.StartAsync());

        Assert.Equal(fake.RestPort, e.Port);
        Assert.False(controller.GetSnapshot().World.Running);
    }

    [UnixFact]
    public async Task Start_reports_a_server_that_exits_at_once_with_its_output()
    {
        using var fake = new FakeServer();
        fake.AppendConf("worldserver.conf", "ExitCode = 3");
        using var controller = fake.Controller();

        var e = await Assert.ThrowsAsync<ServerException>(() => controller.StartAsync());

        Assert.Contains("exited with code 3", e.Message);
        Assert.Contains("boom: cannot start", e.Message);
        Assert.False(controller.GetSnapshot().Login.Running);
    }

    [UnixFact]
    public async Task Start_without_a_valid_server_folder_explains_what_is_missing()
    {
        using var fake = new FakeServer();
        File.Delete(Path.Combine(fake.Dir, "bnetserver"));
        using var controller = fake.Controller();

        var e = await Assert.ThrowsAsync<ServerException>(() => controller.StartAsync());

        Assert.Contains("bnetserver was not found", e.Message);
    }

    [UnixFact]
    public async Task Start_refuses_a_binary_without_the_execute_bit()
    {
        using var fake = new FakeServer();
        File.SetUnixFileMode(Path.Combine(fake.Dir, "worldserver"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        using var controller = fake.Controller();

        var e = await Assert.ThrowsAsync<ServerException>(() => controller.StartAsync());

        Assert.Contains("not executable", e.Message);
    }

    [UnixFact]
    public async Task A_second_start_while_one_runs_is_refused()
    {
        using var fake = new FakeServer();
        fake.AppendConf("worldserver.conf", "StartDelay = 30");
        using var controller = fake.Controller();
        var first = controller.StartAsync();
        await FakeServer.Eventually(() => controller.GetSnapshot().World.Running);

        await Assert.ThrowsAsync<ServerException>(() => controller.StartAsync());
        Assert.Equal(ServerOperation.Starting, controller.GetSnapshot().Operation);

        await controller.StopAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
    }

    [UnixFact]
    public async Task Stop_cancels_a_start_that_is_still_waiting_for_the_world()
    {
        using var fake = new FakeServer();
        fake.AppendConf("worldserver.conf", "StartDelay = 30");
        using var controller = fake.Controller();
        var start = controller.StartAsync();
        await FakeServer.Eventually(() => controller.GetSnapshot().World.Running);
        var pid = controller.GetSnapshot().World.Pid;

        await controller.StopAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        Assert.False(Alive(pid));
        Assert.Equal(ServerOperation.Idle, controller.GetSnapshot().Operation);
    }

    [UnixFact]
    public async Task Disposing_the_controller_leaves_the_servers_running()
    {
        using var fake = new FakeServer();
        int? pid;
        using (var controller = fake.Controller())
        {
            await controller.StartAsync();
            pid = controller.GetSnapshot().World.Pid;
        }

        Assert.True(Alive(pid));
        using var next = fake.Controller();
        Assert.True(next.GetSnapshot().World.Adopted);
        await next.StopAsync();
    }

    [UnixFact]
    public async Task Ports_come_from_the_conf_files_including_the_conf_d_folder()
    {
        using var fake = new FakeServer();
        var other = FakeServer.FreePort();
        Directory.CreateDirectory(Path.Combine(fake.Dir, "worldserver.conf.d"));
        File.WriteAllText(Path.Combine(fake.Dir, "worldserver.conf.d", "zz-local.conf"), $"[worldserver]\nWorldServerPort = {other}\n");
        using var controller = fake.Controller();

        Assert.Equal(other, controller.GetSnapshot().World.Port);
        await Task.CompletedTask;
    }

    [UnixFact]
    public async Task The_conf_d_folder_is_passed_to_the_server_when_it_exists()
    {
        using var fake = new FakeServer();
        Directory.CreateDirectory(Path.Combine(fake.Dir, "worldserver.conf.d"));
        using var controller = fake.Controller();

        await controller.StartAsync();

        await FakeServer.Eventually(() => File.Exists(Path.Combine(fake.Dir, "worldserver.info")) && File.ReadAllLines(Path.Combine(fake.Dir, "worldserver.info")).Length >= 2);
        Assert.Equal($"-c {Path.Combine(fake.Dir, "worldserver.conf")} --config-dir {Path.Combine(fake.Dir, "worldserver.conf.d")}", fake.Info("worldserver")[1]);
        await FakeServer.Eventually(() => File.Exists(Path.Combine(fake.Dir, "bnetserver.info")) && File.ReadAllLines(Path.Combine(fake.Dir, "bnetserver.info")).Length >= 2);
        Assert.Equal($"-c {Path.Combine(fake.Dir, "bnetserver.conf")}", fake.Info("bnetserver")[1]);
    }
}
