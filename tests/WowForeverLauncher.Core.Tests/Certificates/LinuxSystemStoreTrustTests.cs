using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Tests.Certificates;

public class LinuxSystemStoreTrustTests
{
    private sealed class FakeRunner(params string[] programs) : ICommandRunner
    {
        public List<(IReadOnlyList<string> Argv, string? Stdin)> Calls { get; } = [];
        public int ExitCode { get; set; }

        public bool Exists(string program) => programs.Contains(program);

        public Task<CommandResult> RunAsync(IReadOnlyList<string> argv, string? stdin, CancellationToken cancel = default)
        {
            Calls.Add((argv, stdin));
            return Task.FromResult(new CommandResult(ExitCode, "tool output"));
        }
    }

    private static string CaPem => TestPki.Bundle.CaCertPem;

    private static LinuxStorePaths NoBundles => new() { Bundles = [] };

    [Fact]
    public async Task DebianUsesUpdateCaCertificatesThroughPkexec()
    {
        var runner = new FakeRunner("pkexec", "update-ca-certificates", "trust", "update-ca-trust");
        var result = await new LinuxSystemStoreTrust(runner, paths: NoBundles).TrustAsync(CaPem);

        Assert.True(result.IsOk, result.Message);
        var (argv, stdin) = Assert.Single(runner.Calls);
        Assert.Equal(["pkexec", "/bin/sh", "-c"], argv.Take(3));
        Assert.Contains("update-ca-certificates", argv[3]);
        Assert.DoesNotContain("--fresh", argv[3]);
        Assert.Equal("/usr/local/share/ca-certificates", argv[5]);
        Assert.Matches(@"^wow-forever-[0-9a-f]{16}\.crt$", argv[6]);
        Assert.Equal(CaPem, stdin);
    }

    [Fact]
    public async Task P11KitUsesTrustAnchor()
    {
        var runner = new FakeRunner("pkexec", "trust", "update-ca-trust");
        Assert.True((await new LinuxSystemStoreTrust(runner, paths: NoBundles).TrustAsync(CaPem)).IsOk);
        Assert.Contains("trust anchor --store", runner.Calls.Single().Argv[3]);
        Assert.Equal(CaPem, runner.Calls.Single().Stdin);
    }

    [Fact]
    public async Task RedHatCopiesIntoTheAnchorsFolder()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("second"));
        var paths = NoBundles with { RedHatDirectories = [dir.File("first"), dir.File("second")] };
        var runner = new FakeRunner("pkexec", "update-ca-trust");
        Assert.True((await new LinuxSystemStoreTrust(runner, paths: paths).TrustAsync(CaPem)).IsOk);
        var argv = runner.Calls.Single().Argv;
        Assert.Contains("update-ca-trust", argv[3]);
        Assert.Equal(dir.File("second"), argv[5]);
    }

    [Fact]
    public async Task RemovalRunsOnlyWhenTheCaIsInTheBundle()
    {
        using var dir = new TempDir();
        var bundle = dir.File("bundle.crt");
        var paths = new LinuxStorePaths { Bundles = [dir.File("missing.crt"), bundle] };
        var runner = new FakeRunner("pkexec", "update-ca-certificates");
        var trust = new LinuxSystemStoreTrust(runner, paths: paths);

        File.WriteAllText(bundle, TestPki.Other.CaCertPem);
        Assert.False(trust.IsTrusted(CaPem));
        Assert.True((await trust.UntrustAsync(CaPem)).IsOk);
        Assert.Empty(runner.Calls);

        File.WriteAllText(bundle, TestPki.Other.CaCertPem + "# comment\n" + CaPem);
        Assert.True(trust.IsTrusted(CaPem));
        Assert.True((await trust.UntrustAsync(CaPem)).IsOk);
        Assert.Contains("--fresh", runner.Calls.Single().Argv[3]);
    }

    [Fact]
    public async Task RefusesAnUnrestrictedCaWithoutRunningAnything()
    {
        var runner = new FakeRunner("pkexec", "update-ca-certificates");
        var result = await new LinuxSystemStoreTrust(runner, paths: NoBundles).TrustAsync(TestPki.SelfSignedCa("Open CA", null));
        Assert.Equal(TrustOutcome.Rejected, result.Outcome);
        Assert.Empty(runner.Calls);
        Assert.Equal(TrustOutcome.Rejected, (await new LinuxSystemStoreTrust(runner, paths: NoBundles).TrustAsync(TestPki.Bundle.ServerCertPem)).Outcome);
    }

    [Fact]
    public async Task ReportsMissingToolsAndMissingPkexec()
    {
        var none = new FakeRunner("pkexec");
        Assert.Equal(TrustOutcome.Unavailable, (await new LinuxSystemStoreTrust(none, paths: NoBundles).TrustAsync(CaPem)).Outcome);
        var noPolkit = new FakeRunner("update-ca-certificates");
        Assert.Equal(TrustOutcome.NeedsElevation, (await new LinuxSystemStoreTrust(noPolkit, paths: NoBundles).TrustAsync(CaPem)).Outcome);
        Assert.Empty(noPolkit.Calls);
    }

    [Theory]
    [InlineData(126, TrustOutcome.NeedsElevation)]
    [InlineData(127, TrustOutcome.NeedsElevation)]
    [InlineData(1, TrustOutcome.Failed)]
    public async Task MapsExitCodes(int code, TrustOutcome expected)
    {
        var runner = new FakeRunner("pkexec", "update-ca-certificates") { ExitCode = code };
        var result = await new LinuxSystemStoreTrust(runner, paths: NoBundles).TrustAsync(CaPem);
        Assert.Equal(expected, result.Outcome);
    }

    /// <summary>The scripts really run here, with stub tools instead of the system's and folders in a temp dir.</summary>
    private sealed class StubSystem : IDisposable
    {
        private readonly TempDir _dir = new();

        public StubSystem(params string[] stubs)
        {
            Directory.CreateDirectory(Bin);
            foreach (var tool in new[] { "cat", "mkdir", "rm", "chmod", "mktemp" })
            {
                var real = new[] { "/usr/bin", "/bin" }.Select(d => Path.Combine(d, tool)).First(File.Exists);
                File.CreateSymbolicLink(Path.Combine(Bin, tool), real);
            }
            foreach (var stub in stubs)
            {
                var path = Path.Combine(Bin, stub);
                // logs its arguments; a certificate file named in them is logged too, as it exists only while the script runs
                File.WriteAllText(path, $"#!/bin/sh\necho \"{stub} $*\" >> '{Log}'\nfor a in \"$@\"; do [ -f \"$a\" ] && cat \"$a\" >> '{Log}'; done\nexit 0\n");
                Unix.Mode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        public string Bin => _dir.File("bin");
        public string Anchors => _dir.File("anchors");
        public string Log => _dir.File("log");
        public string LogText => File.Exists(Log) ? File.ReadAllText(Log) : "";
        public LinuxStorePaths Paths => new() { DebianDirectory = Anchors, RedHatDirectories = [Anchors], Bundles = [] };
        public LinuxSystemStoreTrust Trust => new(new ProcessCommandRunner(Bin), [], Paths);

        public void Dispose() => _dir.Dispose();
    }

    [Fact]
    public async Task DebianScriptWritesTheAnchorAndRunsTheUpdate()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var system = new StubSystem("update-ca-certificates");
        var result = await system.Trust.TrustAsync(CaPem);
        Assert.True(result.IsOk, result.Message);
        var file = Assert.Single(Directory.GetFiles(system.Anchors));
        Assert.Matches(@"wow-forever-[0-9a-f]{16}\.crt$", file);
        Assert.Equal(CaPem, File.ReadAllText(file));
        Assert.Contains("update-ca-certificates", system.LogText);
        Assert.DoesNotContain("--fresh", system.LogText);

        // a bundle that has the CA makes removal run the script (stub tools do not touch the bundle)
        using var bundle = new TempDir();
        File.WriteAllText(bundle.File("b.crt"), CaPem);
        var trust = new LinuxSystemStoreTrust(new ProcessCommandRunner(system.Bin), [], system.Paths with { Bundles = [bundle.File("b.crt")] });
        Assert.True((await trust.UntrustAsync(CaPem)).IsOk);
        Assert.Empty(Directory.GetFiles(system.Anchors));
        Assert.Contains("update-ca-certificates --fresh", system.LogText);
    }

    [Fact]
    public async Task P11KitScriptHandsTheCertificateToTrustAnchor()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var system = new StubSystem("trust");
        var result = await system.Trust.TrustAsync(CaPem);
        Assert.True(result.IsOk, result.Message);
        Assert.Contains("trust anchor --store", system.LogText);
        Assert.Contains(CaPem.Trim(), system.LogText);
    }

    [Fact]
    public async Task RedHatScriptCopiesIntoTheAnchorsFolder()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var system = new StubSystem("update-ca-trust");
        Directory.CreateDirectory(system.Anchors);
        Assert.True((await system.Trust.TrustAsync(CaPem)).IsOk);
        Assert.Equal(CaPem, File.ReadAllText(Assert.Single(Directory.GetFiles(system.Anchors))));
        Assert.Contains("update-ca-trust", system.LogText);
    }
}
