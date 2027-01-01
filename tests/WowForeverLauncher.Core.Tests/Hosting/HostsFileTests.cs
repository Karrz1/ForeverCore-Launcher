using System.Text;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Tests.Certificates;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class HostsTextTests
{
    private const string Portal = "trinity.actual.battle.net";

    [Fact]
    public void AppendsOurLineWithTheFilesLineEnding()
    {
        Assert.Equal("127.0.0.1 localhost\r\n10.0.0.5 trinity.actual.battle.net # wow-forever-join\r\n",
            HostsText.Ensure("127.0.0.1 localhost\r\n", Portal, "10.0.0.5", "\n"));
        Assert.Equal("127.0.0.1 localhost\n10.0.0.5 trinity.actual.battle.net # wow-forever-join\n",
            HostsText.Ensure("127.0.0.1 localhost\n", Portal, "10.0.0.5", "\r\n"));
    }

    [Fact]
    public void AddsTheMissingNewlineBeforeAppending()
    {
        Assert.Equal("a b\r\nc d\r\n10.0.0.5 trinity.actual.battle.net # wow-forever-join\r\n",
            HostsText.Ensure("a b\r\nc d", Portal, "10.0.0.5", "\n"));
    }

    [Fact]
    public void EmptyFileUsesTheDefaultEnding()
    {
        Assert.Equal("10.0.0.5 trinity.actual.battle.net # wow-forever-join\r\n", HostsText.Ensure("", Portal, "10.0.0.5", "\r\n"));
    }

    [Fact]
    public void IsIdempotent()
    {
        var once = HostsText.Ensure("127.0.0.1 localhost\n", Portal, "10.0.0.5", "\n");
        Assert.Same(once, HostsText.Ensure(once, Portal, "10.0.0.5", "\n"));
        Assert.Equal(once, HostsText.Ensure(once, Portal, "10.0.0.5", "\r\n"));
    }

    [Fact]
    public void LeavesOtherLinesAndMixedEndingsUntouched()
    {
        var original = "# my hosts\r\n127.0.0.1\tlocalhost  # loop\n::1 localhost\r\n\r\n   \n";
        var updated = HostsText.Ensure(original, Portal, "10.0.0.5", "\n");
        Assert.StartsWith(original, updated);
        Assert.Equal(original, HostsText.Remove(updated, Portal));
    }

    [Fact]
    public void ReplacesAnOldMappingOfThePortal()
    {
        var updated = HostsText.Ensure("1.2.3.4 trinity.actual.battle.net\n9.9.9.9 TRINITY.actual.battle.net # x\nkeep me\n", Portal, "10.0.0.5", "\n");
        Assert.Equal("keep me\n10.0.0.5 trinity.actual.battle.net # wow-forever-join\n", updated);
    }

    [Fact]
    public void KeepsOtherNamesOnTheSameLine()
    {
        var updated = HostsText.Ensure("1.2.3.4 other.example trinity.actual.battle.net # note\n", Portal, "10.0.0.5", "\n");
        Assert.Equal("1.2.3.4 other.example # note\n10.0.0.5 trinity.actual.battle.net # wow-forever-join\n", updated);
    }

    [Fact]
    public void CommentedOutLinesAreNotMappings()
    {
        var text = "# 1.2.3.4 trinity.actual.battle.net\n";
        Assert.False(HostsText.Has(text, Portal, null));
        Assert.Equal(text, HostsText.Remove(text, Portal));
    }

    [Fact]
    public void ReadsAddressesAndTellsWhenTheyDiffer()
    {
        var text = "10.0.0.5 trinity.actual.battle.net\n";
        Assert.Equal("10.0.0.5", HostsText.AddressOf(text, Portal));
        Assert.True(HostsText.Has(text, Portal, "10.0.0.5"));
        Assert.False(HostsText.Has(text, Portal, "10.0.0.6"));
        Assert.False(HostsText.Has(text, "other.actual.battle.net", null));
        Assert.True(HostsText.Has("::1 trinity.actual.battle.net\n", Portal, "0:0:0:0:0:0:0:1"));
    }

    [Theory]
    [InlineData("1", null)]
    [InlineData("example.com", null)]
    [InlineData("10.0.0.5", "10.0.0.5")]
    [InlineData("::1", "::1")]
    public void NormalizesOnlyRealAddresses(string input, string? expected) => Assert.Equal(expected, HostsText.NormalizeAddress(input));
}

public class HostsFileTests
{
    private const string Portal = "trinity.actual.battle.net";

    private sealed class RecordingWriter(IHostsWriter inner) : IHostsWriter
    {
        public int Writes { get; private set; }

        public Task<HostsWrite> WriteAsync(string path, string content, CancellationToken cancel)
        {
            Writes++;
            return inner.WriteAsync(path, content, cancel);
        }
    }

    private sealed class FixedWriter(HostsWrite result) : IHostsWriter
    {
        public Task<HostsWrite> WriteAsync(string path, string content, CancellationToken cancel) => Task.FromResult(result);
    }

    private static readonly HostsFileOptions Fast = new() { RetryDelay = TimeSpan.Zero, DefaultEol = "\n" };

    [Fact]
    public async Task EnsureWritesOnceKeepsABackupAndPreservesCrlf()
    {
        using var dir = new TempDir();
        var path = dir.File("hosts");
        var original = "127.0.0.1 localhost\r\n::1 localhost\r\n";
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(original));
        var writer = new RecordingWriter(new DirectHostsWriter(Fast));
        var hosts = new HostsFile(path, writer, Fast);

        var first = await hosts.EnsureEntryAsync(Portal, "192.168.1.9");
        Assert.True(first.IsOk);
        Assert.Equal("192.168.1.9 trinity.actual.battle.net # wow-forever-join", first.Line);
        Assert.Equal(original + first.Line + "\r\n", File.ReadAllText(path));
        Assert.Equal(original, File.ReadAllText(path + ".wowforever.bak"));
        Assert.True(hosts.HasEntry(Portal, "192.168.1.9"));
        Assert.Equal("192.168.1.9", hosts.GetAddress(Portal));

        var second = await hosts.EnsureEntryAsync(Portal, "192.168.1.9");
        Assert.True(second.IsOk);
        Assert.Equal(1, writer.Writes);
    }

    [Fact]
    public async Task EnsureChangesTheAddressAndRemoveRestoresTheOriginal()
    {
        using var dir = new TempDir();
        var path = dir.File("hosts");
        File.WriteAllText(path, "127.0.0.1 localhost\n");
        var hosts = new HostsFile(path, new DirectHostsWriter(Fast), Fast);

        await hosts.EnsureEntryAsync(Portal, "10.0.0.1");
        await hosts.EnsureEntryAsync(Portal, "10.0.0.2");
        Assert.Equal("127.0.0.1 localhost\n10.0.0.2 trinity.actual.battle.net # wow-forever-join\n", File.ReadAllText(path));

        Assert.True((await hosts.RemoveEntryAsync(Portal)).IsOk);
        Assert.Equal("127.0.0.1 localhost\n", File.ReadAllText(path));
        Assert.False(hosts.HasEntry(Portal));
        Assert.True((await hosts.RemoveEntryAsync(Portal)).IsOk);
    }

    [Fact]
    public async Task CreatesAMissingFile()
    {
        using var dir = new TempDir();
        var path = dir.File("etc/hosts");
        var hosts = new HostsFile(path, new DirectHostsWriter(Fast), Fast);
        Assert.True((await hosts.EnsureEntryAsync(Portal, "10.0.0.1")).IsOk);
        Assert.Equal("10.0.0.1 trinity.actual.battle.net # wow-forever-join\n", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("example.com", "10.0.0.1")]
    [InlineData("trinity.actual.battle.net", "not-an-ip")]
    [InlineData("trinity.actual.battle.net", "1")]
    [InlineData("a b.actual.battle.net", "10.0.0.1")]
    public async Task RejectsBadArguments(string portal, string address)
    {
        using var dir = new TempDir();
        var path = dir.File("hosts");
        var result = await new HostsFile(path, new DirectHostsWriter(Fast), Fast).EnsureEntryAsync(portal, address);
        Assert.Equal(HostsOutcome.BadArgs, result.Outcome);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task ReportsDeniedForAReadOnlyFile()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return;
        using var dir = new TempDir();
        var path = dir.File("hosts");
        File.WriteAllText(path, "127.0.0.1 localhost\n");
        Unix.Mode(path, UnixFileMode.UserRead);
        Directory.CreateDirectory(dir.File("sub"));
        var hosts = new HostsFile(path, new DirectHostsWriter(Fast with { Attempts = 3 }), Fast);
        var result = await hosts.EnsureEntryAsync(Portal, "10.0.0.1");
        Assert.Equal(HostsOutcome.Denied, result.Outcome);
        Assert.Equal("127.0.0.1 localhost\n", File.ReadAllText(path));
    }

    [Fact]
    public async Task ReportsRevertedWhenTheFileGoesBack()
    {
        using var dir = new TempDir();
        var path = dir.File("hosts");
        File.WriteAllText(path, "127.0.0.1 localhost\n");
        var hosts = new HostsFile(path, new FixedWriter(new HostsWrite(HostsOutcome.Ok)), Fast);
        Assert.Equal(HostsOutcome.Reverted, (await hosts.EnsureEntryAsync(Portal, "10.0.0.1")).Outcome);
    }

    [Fact]
    public async Task PassesWriterFailuresThroughWithTheManualLine()
    {
        using var dir = new TempDir();
        var path = dir.File("hosts");
        File.WriteAllText(path, "127.0.0.1 localhost\n");
        var hosts = new HostsFile(path, new FixedWriter(new HostsWrite(HostsOutcome.ManualRequired, "no pkexec")), Fast);
        var result = await hosts.EnsureEntryAsync(Portal, "10.0.0.1");
        Assert.Equal(HostsOutcome.ManualRequired, result.Outcome);
        Assert.Equal("10.0.0.1 trinity.actual.battle.net # wow-forever-join", result.Line);
        Assert.Contains(result.Line, HostsAdvice.Explain(result, windows: false));
        Assert.Contains("sudo tee -a /etc/hosts", HostsAdvice.Explain(result, windows: false));
        Assert.Contains("HostsFileHijack", HostsAdvice.Explain(result with { Outcome = HostsOutcome.Reverted }, windows: true));
        Assert.Contains("administrator", HostsAdvice.Explain(result with { Outcome = HostsOutcome.Denied }, windows: true));
    }

    [Fact]
    public async Task DirectWriterFailsWithoutDamageWhenThePathIsADirectory()
    {
        using var dir = new TempDir();
        var blocked = dir.File("blocked");
        Directory.CreateDirectory(blocked);
        var result = await new DirectHostsWriter(Fast with { Attempts = 3 }).WriteAsync(blocked, "x", CancellationToken.None);
        Assert.NotEqual(HostsOutcome.Ok, result.Outcome);
    }

    [Fact]
    public async Task ElevatingFileAsksTheElevatedRunnerOnlyAfterDenied()
    {
        var direct = new FakeHosts(HostsOutcome.Denied);
        var runner = new FakeElevated(code: (int)HostsOutcome.Reverted);
        var hosts = new ElevatingHostsFile(direct, runner);
        var result = await hosts.EnsureEntryAsync(Portal, "10.0.0.1");
        Assert.Equal(HostsOutcome.Reverted, result.Outcome);
        Assert.Equal(["--apply-hosts", Portal, "10.0.0.1"], runner.Calls.Single());

        runner.Calls.Clear();
        runner.Code = ElevatedCommands.ExitDenied;
        Assert.Equal(HostsOutcome.Denied, (await hosts.RemoveEntryAsync(Portal)).Outcome);
        Assert.Equal(["--remove-hosts", Portal], runner.Calls.Single());

        runner.Calls.Clear();
        Assert.Equal(HostsOutcome.Ok, (await new ElevatingHostsFile(new FakeHosts(HostsOutcome.Ok), runner).EnsureEntryAsync(Portal, "10.0.0.1")).Outcome);
        Assert.Empty(runner.Calls);
    }

    private sealed class FakeHosts(HostsOutcome outcome) : IHostsFile
    {
        public string Path => "fake";
        public string? GetAddress(string portal) => null;
        public bool HasEntry(string portal, string? address = null) => false;
        public Task<HostsResult> EnsureEntryAsync(string portal, string address, CancellationToken cancel = default) => Task.FromResult(new HostsResult(outcome, "line"));
        public Task<HostsResult> RemoveEntryAsync(string portal, CancellationToken cancel = default) => Task.FromResult(new HostsResult(outcome, ""));
    }

    private sealed class FakeElevated(int code) : IElevatedRunner
    {
        public int Code { get; set; } = code;
        public List<string[]> Calls { get; } = [];

        public Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancel = default)
        {
            Calls.Add([.. arguments]);
            return Task.FromResult(Code);
        }
    }

    [Fact]
    public void ElevatedCommandsIgnoreOtherArguments()
    {
        Assert.False(ElevatedCommands.TryRun([], out _));
        Assert.False(ElevatedCommands.TryRun(["--autoplay"], out _));
        Assert.False(ElevatedCommands.TryRun(["--apply-hosts", "only-one"], out _));
    }

    [Fact]
    public void FirewallRuleArguments()
    {
        Assert.Equal(["advfirewall", "firewall", "add", "rule", "name=WoWForever-Friends", "dir=in", "action=allow", "protocol=TCP", "localport=1119,8081,8085", "profile=any"],
            FirewallRule.AddArguments([1119, 8081, 8085]));
        Assert.Equal(["advfirewall", "firewall", "delete", "rule", "name=WoWForever-Friends"], FirewallRule.DeleteArguments());
    }

    /// <summary>
    /// A stand-in for pkexec that, like root, may write the file: it makes the target writable and then runs the command it is given,
    /// so the real fixed script and the standard input path are exercised.
    /// </summary>
    private static string FakePkexec(TempDir dir)
    {
        var path = dir.File("pkexec");
        File.WriteAllText(path, "#!/bin/sh\nfor last; do :; done\nchmod u+w \"$last\"\nexec \"$@\"\n");
        Unix.Mode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [Fact]
    public async Task PkexecWriterSendsTheContentThroughTheFixedCommand()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return;
        using var dir = new TempDir();
        var path = dir.File("hosts");
        File.WriteAllText(path, "127.0.0.1 localhost\r\n");
        Unix.Mode(path, UnixFileMode.UserRead);
        var hosts = new HostsFile(path, new PkexecHostsWriter(FakePkexec(dir)), Fast);

        var result = await hosts.EnsureEntryAsync(Portal, "10.0.0.7");
        Assert.True(result.IsOk, result.Detail);
        Assert.Equal("127.0.0.1 localhost\r\n10.0.0.7 trinity.actual.battle.net # wow-forever-join\r\n", File.ReadAllText(path));
        Assert.Equal("127.0.0.1 localhost\r\n", File.ReadAllText(path + ".wowforever.bak"));
    }

    [Fact]
    public async Task PkexecWriterReportsRefusedAuthenticationAndMissingPkexec()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return;
        using var dir = new TempDir();
        var path = dir.File("hosts");
        File.WriteAllText(path, "127.0.0.1 localhost\n");
        Unix.Mode(path, UnixFileMode.UserRead);

        var refuse = dir.File("refuse");
        File.WriteAllText(refuse, "#!/bin/sh\nexit 126\n");
        Unix.Mode(refuse, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Assert.Equal(HostsOutcome.Denied, (await new HostsFile(path, new PkexecHostsWriter(refuse), Fast).EnsureEntryAsync(Portal, "10.0.0.7")).Outcome);

        var missing = await new HostsFile(path, new PkexecHostsWriter(dir.File("nope")), Fast).EnsureEntryAsync(Portal, "10.0.0.7");
        Assert.Equal(HostsOutcome.ManualRequired, missing.Outcome);
        Assert.Equal("127.0.0.1 localhost\n", File.ReadAllText(path));
    }
}
