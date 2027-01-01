using System.Diagnostics;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
public class ConsoleCommandTests
{
    [UnixFact]
    public async Task A_command_reaches_the_stdin_of_a_server_the_controller_started()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.StartAsync();
        await fake.StdinState("worldserver"); // the fake looks at its stdin once at startup; a byte sent before would be eaten

        await controller.SendConsoleCommandAsync(ServerRole.World, "bnetaccount create a@b.c secret1");
        await controller.SendConsoleCommandAsync(ServerRole.World, "server info");

        Assert.Equal(["bnetaccount create a@b.c secret1", "server info"], await fake.Commands("worldserver", 2));
        // the fake prints its answer to its console, which the controller sends to the console log
        var log = Path.Combine(fake.LogsDir, "worldserver.console.log");
        await FakeServer.Eventually(() => File.Exists(log) && File.ReadAllText(log).Contains("Account created: a@b.c"), 5000);
    }

    [UnixFact]
    public async Task A_command_reaches_a_server_an_earlier_controller_started()
    {
        using var fake = new FakeServer();
        using (var first = fake.Controller())
            await first.StartAsync();
        using var second = fake.Controller();
        await fake.StdinState("worldserver");

        await second.SendConsoleCommandAsync(ServerRole.World, "hello");

        Assert.Equal(["hello"], await fake.Commands("worldserver"));
    }

    [UnixFact]
    public async Task A_server_that_does_not_run_cannot_be_typed_into()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        var e = await Assert.ThrowsAsync<ServerException>(() => controller.SendConsoleCommandAsync(ServerRole.World, "hello"));
        Assert.Contains("not running", e.Message);
    }

    [UnixFact]
    public async Task Text_with_line_breaks_is_refused()
    {
        using var fake = new FakeServer();
        using var controller = fake.Controller();
        await controller.StartAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => controller.SendConsoleCommandAsync(ServerRole.World, "one\ntwo"));
        await Assert.ThrowsAsync<ArgumentException>(() => controller.SendConsoleCommandAsync(ServerRole.World, " "));
        Assert.False(File.Exists(Path.Combine(fake.Dir, "worldserver.commands")));
    }

    [UnixFact]
    public async Task A_server_whose_console_is_not_a_pipe_gives_advice_instead_of_being_typed_at()
    {
        using var fake = new FakeServer();
        var start = new ProcessStartInfo("/bin/sh") { WorkingDirectory = fake.Dir, UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add($"exec ./worldserver -c {Path.Combine(fake.Dir, "worldserver.conf")} </dev/null");
        using var process = Process.Start(start)!;
        using var controller = fake.Controller();
        await FakeServer.Eventually(() => controller.GetSnapshot().World.Listening);

        var e = await Assert.ThrowsAsync<ServerException>(() => controller.SendConsoleCommandAsync(ServerRole.World, "hello"));

        Assert.Contains("yourself", e.Message);
        Assert.False(File.Exists(Path.Combine(fake.Dir, "worldserver.commands")));
    }
}
