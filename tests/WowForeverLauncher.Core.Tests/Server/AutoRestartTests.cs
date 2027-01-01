using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
public class AutoRestartTests
{
    private static void Kill(int pid) => System.Diagnostics.Process.GetProcessById(pid).Kill();

    [UnixFact]
    public async Task Enabling_starts_a_stopped_server_and_a_killed_world_server_comes_back()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();

        await controller.SetAutoRestartAsync(true);
        Assert.True(controller.AutoRestart);
        Assert.True(controller.GetSnapshot().Online);

        var crashed = controller.GetSnapshot().World.Pid!.Value;
        Kill(crashed);
        await FakeServer.Eventually(() => controller.GetSnapshot() is { World: { Running: true, Listening: true } } s && s.World.Pid != crashed && s.Operation == ServerOperation.Idle);

        Assert.True(controller.AutoRestart);
        await controller.StopAsync();
    }

    [UnixFact]
    public async Task A_clean_shutdown_ends_auto_restart()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.SetAutoRestartAsync(true);
        var pid = controller.GetSnapshot().World.Pid!.Value;

        System.Diagnostics.Process.Start("kill", ["-TERM", pid.ToString()])!.WaitForExit();

        await FakeServer.Eventually(() => !controller.AutoRestart);
        Assert.False(controller.GetSnapshot().World.Running);
        await controller.StopAsync();
    }

    [UnixFact]
    public async Task Five_crashes_within_ten_minutes_end_auto_restart()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.SetAutoRestartAsync(true);

        for (int crash = 1; crash <= 5; crash++)
        {
            var pid = controller.GetSnapshot().World.Pid!.Value;
            Kill(pid);
            if (crash < 5)
                await FakeServer.Eventually(() => controller.GetSnapshot() is { World: { Running: true, Listening: true } } s && s.World.Pid != pid && s.Operation == ServerOperation.Idle);
        }

        await FakeServer.Eventually(() => !controller.AutoRestart);
        Assert.False(controller.GetSnapshot().World.Running);
        await controller.StopAsync();
    }

    [UnixFact]
    public async Task A_world_server_that_cannot_start_fails_the_enable_and_leaves_it_off()
    {
        using var fake = new FakeServer();
        fake.AppendConf("worldserver.conf", "ExitCode = 1");
        using var controller = fake.Controller();

        await Assert.ThrowsAsync<ServerException>(() => controller.SetAutoRestartAsync(true));

        Assert.False(controller.AutoRestart);
    }

    [UnixFact]
    public async Task Stop_turns_auto_restart_off_and_nothing_comes_back()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.SetAutoRestartAsync(true);

        await controller.StopAsync();
        await Task.Delay(600);

        Assert.False(controller.AutoRestart);
        Assert.False(controller.GetSnapshot().AnyRunning);
    }

    [UnixFact]
    public async Task Restart_keeps_auto_restart_on()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.SetAutoRestartAsync(true);

        await controller.RestartAsync();
        await Task.Delay(400);

        Assert.True(controller.AutoRestart);
        Assert.True(controller.GetSnapshot().Online);
        await controller.StopAsync();
    }

    [UnixFact]
    public async Task A_missing_login_server_is_started_while_the_world_server_runs()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.SetAutoRestartAsync(true);
        var login = controller.GetSnapshot().Login.Pid!.Value;

        Kill(login);

        await FakeServer.Eventually(() => controller.GetSnapshot() is { Login: { Running: true, Listening: true } } s && s.Login.Pid != login && s.Operation == ServerOperation.Idle);
        await controller.StopAsync();
    }
}
