using System.Diagnostics;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Tests.Certificates;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class OsascriptHostsWriterTests
{
    private const string Portal = "trinity.actual.battle.net";
    private static readonly HostsFileOptions Fast = new() { RetryDelay = TimeSpan.Zero };

    /// <summary>
    /// Stands in for osascript: unwraps the AppleScript like AppleScript would and runs the shell command it holds, as root would, so the real
    /// fixed script runs. <paramref name="beforeRun"/> may change the staged file first, as another program of the user could.
    /// </summary>
    private sealed class RootShell(Action<string>? beforeRun = null) : ICommandRunner
    {
        public string? Command { get; private set; }
        public string? Output { get; private set; }

        public bool Exists(string program) => true;

        public async Task<CommandResult> RunAsync(IReadOnlyList<string> argv, string? stdin, CancellationToken cancel = default)
        {
            Assert.Equal(MacAdministrator.Osascript, argv[0]);
            Command = MacAdministratorTests.ShellCommandOf(argv[2]);
            var arguments = Regex.Match(Command, @"'sh' '([^']+)' '[0-9a-f]{64}' '([^']+)'$");
            Assert.True(arguments.Success, Command);
            File.SetUnixFileMode(arguments.Groups[2].Value, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            beforeRun?.Invoke(arguments.Groups[1].Value);

            var info = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, ArgumentList = { "-c", Command } };
            using var process = Process.Start(info)!;
            var errors = process.StandardError.ReadToEndAsync(cancel);
            Output = await process.StandardOutput.ReadToEndAsync(cancel);
            await process.WaitForExitAsync(cancel);
            // osascript's report of a failed command
            return process.ExitCode == 0 ? new CommandResult(0, Output) : new CommandResult(1, $"0:1: execution error: {(await errors).Trim()} ({process.ExitCode})");
        }
    }

    private sealed class Scripted(CommandResult result) : ICommandRunner
    {
        public bool Exists(string program) => true;
        public Task<CommandResult> RunAsync(IReadOnlyList<string> argv, string? stdin, CancellationToken cancel = default) => Task.FromResult(result);
    }

    private static bool CannotRun => OperatingSystem.IsWindows() || Environment.UserName == "root" || !File.Exists("/usr/bin/shasum");

    private static string ReadOnlyHosts(TempDir dir, string content)
    {
        var path = dir.File("hosts");
        File.WriteAllText(path, content);
        Unix.Mode(path, UnixFileMode.UserRead);
        return path;
    }

    [Fact]
    public async Task WritesThroughTheFixedScriptKeepsTheOriginalOnceAndLeavesNoTemporaryFile()
    {
        if (CannotRun)
            return;
        using var dir = new TempDir();
        using var temp = new TempDir();
        var path = ReadOnlyHosts(dir, "127.0.0.1 localhost\n");
        var shell = new RootShell();
        var hosts = new HostsFile(path, new OsascriptHostsWriter(shell, temp.Path), Fast);

        var result = await hosts.EnsureEntryAsync(Portal, "10.0.0.7");
        Assert.True(result.IsOk, result.Detail + shell.Output);
        Assert.Equal("127.0.0.1 localhost\n10.0.0.7 trinity.actual.battle.net # wow-forever-join\n", File.ReadAllText(path));
        Assert.Equal("127.0.0.1 localhost\n", File.ReadAllText(path + ".wowforever.bak"));
        Assert.Empty(Directory.GetFiles(temp.Path));
        // one fixed script: the content travels in a file, never inside the command
        Assert.DoesNotContain("10.0.0.7", shell.Command);
        Assert.Contains("dscacheutil -flushcache", shell.Command);
        Assert.Contains("killall -HUP mDNSResponder", shell.Command);

        var removed = await hosts.RemoveEntryAsync(Portal);
        Assert.True(removed.IsOk, removed.Detail);
        Assert.Equal("127.0.0.1 localhost\n", File.ReadAllText(path));
        Assert.Equal("127.0.0.1 localhost\n", File.ReadAllText(path + ".wowforever.bak"));
    }

    [Fact]
    public async Task AFileSwappedAfterTheLauncherWroteItIsNeverWritten()
    {
        if (CannotRun)
            return;
        using var dir = new TempDir();
        using var temp = new TempDir();
        var path = ReadOnlyHosts(dir, "127.0.0.1 localhost\n");
        var shell = new RootShell(staged => File.WriteAllText(staged, "6.6.6.6 evil.example\n"));

        var result = await new HostsFile(path, new OsascriptHostsWriter(shell, temp.Path), Fast).EnsureEntryAsync(Portal, "10.0.0.7");

        Assert.Equal(HostsOutcome.Failed, result.Outcome);
        Assert.Equal("127.0.0.1 localhost\n", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public async Task ACancelledPasswordIsDeniedAndAMissingOsascriptNeedsAHand()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return;
        using var dir = new TempDir();
        using var temp = new TempDir();
        var path = ReadOnlyHosts(dir, "127.0.0.1 localhost\n");

        var cancelled = new HostsFile(path, new OsascriptHostsWriter(new Scripted(new CommandResult(1, "0:93: execution error: User canceled. (-128)")), temp.Path), Fast);
        Assert.Equal(HostsOutcome.Denied, (await cancelled.EnsureEntryAsync(Portal, "10.0.0.7")).Outcome);

        var missing = new HostsFile(path, new OsascriptHostsWriter(new Scripted(new CommandResult(127, "no such file")), temp.Path), Fast);
        Assert.Equal(HostsOutcome.ManualRequired, (await missing.EnsureEntryAsync(Portal, "10.0.0.7")).Outcome);

        var failed = new HostsFile(path, new OsascriptHostsWriter(new Scripted(new CommandResult(1, "0:1: execution error: cp: nope (1)")), temp.Path), Fast);
        var result = await failed.EnsureEntryAsync(Portal, "10.0.0.7");
        Assert.Equal(HostsOutcome.Failed, result.Outcome);

        Assert.Equal("127.0.0.1 localhost\n", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public async Task AWritableFileIsWrittenDirectlyWithoutAskingForAPassword()
    {
        using var dir = new TempDir();
        var path = dir.File("hosts");
        File.WriteAllText(path, "127.0.0.1 localhost\n");
        var result = await new HostsFile(path, new OsascriptHostsWriter(new Scripted(new CommandResult(1, "must not be asked")), dir.Path), Fast).EnsureEntryAsync(Portal, "10.0.0.7");
        Assert.True(result.IsOk, result.Detail);
        Assert.Contains("10.0.0.7 trinity.actual.battle.net", File.ReadAllText(path));
    }

    [Fact]
    public void MacAdviceNamesThePasswordTerminalAndTheDnsCache()
    {
        var line = "10.0.0.7 trinity.actual.battle.net # wow-forever-join";
        var denied = HostsAdvice.Explain(new HostsResult(HostsOutcome.Denied, line), windows: false, macOS: true);
        Assert.Contains("administrator password", denied);
        Assert.Contains(line, denied);
        Assert.Contains("sudo tee -a /etc/hosts", denied);
        Assert.Contains("killall -HUP mDNSResponder", denied);
        Assert.DoesNotContain("polkit", denied);

        var manual = HostsAdvice.Explain(new HostsResult(HostsOutcome.ManualRequired, line), windows: false, macOS: true);
        Assert.Contains("osascript", manual);
        Assert.DoesNotContain("pkexec", manual);

        var remove = HostsAdvice.Explain(new HostsResult(HostsOutcome.Failed, ""), windows: false, macOS: true);
        Assert.Contains("sudo nano /etc/hosts", remove);

        var linux = HostsAdvice.Explain(new HostsResult(HostsOutcome.ManualRequired, line), windows: false, macOS: false);
        Assert.Contains("pkexec / polkit", linux);
        Assert.DoesNotContain("mDNSResponder", linux);
        Assert.DoesNotContain("mDNSResponder", HostsAdvice.Explain(new HostsResult(HostsOutcome.Denied, line), windows: true, macOS: true));
    }
}
