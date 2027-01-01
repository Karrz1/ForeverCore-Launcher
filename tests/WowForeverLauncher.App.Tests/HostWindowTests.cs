using WowForeverLauncher.App.Hosting;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Tests;

/// <summary>
/// Host for friends, button by button, as a player presses them (0.1.37 shipped with Create failing on "a different thread owns it" and
/// Turn on failing on "'mysql' program was not found"). Each click must end without an exception; questions are answered Yes.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class HostWindowTests(UiFixture ui)
{
    private const string Portal = "trinity.actual.battle.net";

    private sealed class Harness : IDisposable
    {
        public FakePackage Package { get; }
        public FakeTrust Trust { get; } = new();
        public FakeHosts Hosts { get; } = new();
        public FakeElevated Elevated { get; } = new();
        public List<string> Asked { get; } = [];
        public List<string> MysqlLookups { get; } = [];
        public HostWindow Window { get; }

        public Harness(UiFixture ui, bool packageCertificates = false, string? savedServerDir = null)
        {
            // a fresh launcher settings folder for each test: hosting state from another test must not carry over
            foreach (var entry in Directory.EnumerateFileSystemEntries(ui.ConfigDir))
            {
                if (Directory.Exists(entry))
                    Directory.Delete(entry, true);
                else
                    File.Delete(entry);
            }
            Package = new FakePackage(packageCertificates);
            FriendMessage.TestAnswer = text =>
            {
                Asked.Add(text);
                return true;
            };
            HostWindow.Elevated = () => Elevated;
            HostWindow.MysqlProgram = dir =>
            {
                // the realm list must be changed with the package's own client, never one from PATH
                var found = MysqlCliRealmListEditor.ProgramFor(dir);
                MysqlLookups.Add(found);
                Assert.Equal(Package.PackageMysql, found);
                return Package.FakeMysql;
            };
            // the hosting page as a player opens it: its saved state names the package's server folder
            var statePath = HostingState.DefaultPath(LauncherSettings.DefaultPath);
            new HostingState { ServerDir = savedServerDir ?? Package.ServerDir, Portal = Portal }.Save(statePath);
            Window = new HostWindow(new LauncherSettings(), Trust, Hosts);
            if (savedServerDir is null)
                Assert.Equal(Package.ServerDir, Window.TestBox("ServerDir").Text);
            Window.Show();
        }

        public async Task Click(string button)
        {
            Window.TestButton(button).PerformClick();
            var until = DateTime.UtcNow.AddMinutes(2);
            while (!Window.IsIdle)
            {
                if (DateTime.UtcNow > until)
                    throw new TimeoutException($"{button} did not finish within 2 minutes. Log:\n{string.Join("\n", Window.LogLines)}");
                await Task.Delay(20);
            }
            AssertClean(button);
        }

        public void AssertClean(string after)
        {
            Assert.True(Window.Failures.Count == 0,
                $"{after} failed: {string.Join(" | ", Window.Failures.Select(e => e.GetType().Name + ": " + e.Message))}\nLog:\n{string.Join("\n", Window.LogLines)}");
            Assert.DoesNotContain(Window.LogLines, l => l.Contains("thread", StringComparison.OrdinalIgnoreCase));
        }

        public void Dispose()
        {
            Window.Close();
            FriendMessage.TestAnswer = null;
            HostWindow.Elevated = () => new WindowsElevatedRunner();
            HostWindow.MysqlProgram = MysqlCliRealmListEditor.ProgramFor;
            Package.Dispose();
        }
    }

    [Fact]
    public Task TheCertificateFolderIsThePackagesOwn() => ui.Run(async () =>
    {
        using var h = new Harness(ui, packageCertificates: true);
        Assert.Equal(h.Package.CertsDir, h.Window.TestBox("CertsDir").Text);
        await h.Click("Settings");
        await h.Click("TabCert");
        await h.Click("Trust");   // the package's certificate as it is: no Create needed
        Assert.Equal(["trust"], h.Trust.Calls);
    });

    [Fact]
    public Task CertificateAndHostsButtonsAllWork() => ui.Run(async () =>
    {
        using var h = new Harness(ui);
        await h.Click("Settings");
        await h.Click("TabCert");
        await h.Click("Generate");
        var files = new CertificateFiles(h.Window.TestBox("CertsDir").Text!);
        Assert.True(files.Exists, "Create made no certificate files");
        await h.Click("Generate");   // again: asks to replace (answered Yes)
        await h.Click("Renew");
        await h.Click("Trust");
        await h.Click("Untrust");
        Assert.Equal(["trust", "untrust"], h.Trust.Calls);
        await h.Click("HostsAdd");
        Assert.Equal("127.0.0.1", h.Hosts.GetAddress(Portal));
        await h.Click("HostsRemove");
        Assert.Null(h.Hosts.GetAddress(Portal));
        await h.Click("TabAddress");
        await h.Click("ModeLan");
        await h.Click("TabFolders");
        await h.Click("Back");
    });

    [Fact]
    public Task A_new_authority_takes_the_trust_of_the_old_one_back_first() => ui.Run(async () =>
    {
        using var h = new Harness(ui);
        await h.Click("Settings");
        await h.Click("TabCert");
        await h.Click("Generate");
        var files = new CertificateFiles(h.Window.TestBox("CertsDir").Text!);
        await h.Click("Trust");
        var first = files.ReadCaPem();
        Assert.True(h.Trust.IsTrusted(first));

        // refused (the password prompt closed): the old files stay, nothing new is made
        h.Trust.RefuseUntrust = new TrustResult(TrustOutcome.NeedsElevation, "refused (test)");
        await h.Click("Generate");
        Assert.Equal(first, files.ReadCaPem());
        Assert.True(h.Trust.IsTrusted(first));
        Assert.Contains(h.Window.LogLines, l => l.Contains("refused (test)", StringComparison.Ordinal));

        h.Trust.RefuseUntrust = null;
        await h.Click("Generate");
        Assert.NotEqual(first, files.ReadCaPem());
        Assert.False(h.Trust.IsTrusted(first));
        Assert.Equal(["trust", "untrust", "untrust"], h.Trust.Calls);
    });

    [Theory]
    [InlineData("PickDirect")]
    [InlineData("PickVpn")]
    public Task TurnOnAndOffWorkOnAPackage(string pick) => ui.Run(async () =>
    {
        // the direct ways need a home network card; a test machine without one cannot host at all
        if (HostNetwork.FindLan() is null)
            return;
        using var h = new Harness(ui);
        await h.Click("Settings");
        await h.Click("TabCert");
        await h.Click("Generate");
        await h.Click("TabAddress");
        await h.Click("ModeLan");   // no internet lookup, no router
        h.Window.TestBox("Vpn").Text = "26.1.2.3";   // used when no Radmin / ZeroTier is on
        await h.Click("Back");
        await h.Click(pick);

        await h.Click("TurnOn");
        Assert.True((h.Window.TestBox("Code").Text ?? "").Length > 0, "Turn on made no join code. Log:\n" + string.Join("\n", h.Window.LogLines));
        Assert.True(HostForOthers.IsBound(new SimpleConfEditor(), h.Package.ServerDir), "the servers do not listen for other PCs");
        Assert.True(h.Package.MysqlCallCount >= 1, "the realm list was not changed");
        Assert.NotEmpty(h.MysqlLookups);
        if (OperatingSystem.IsWindows())
            Assert.Contains(h.Elevated.Calls, c => c.StartsWith("--firewall-allow"));

        await h.Click("TurnOff");
        Assert.False(HostForOthers.IsBound(new SimpleConfEditor(), h.Package.ServerDir), "Turn off left the servers open");

        // after Turn off every way can be picked again (in a click test only the tunnel could)
        foreach (var other in new[] { "PickAuto", "PickTunnel", "PickDirect", "PickVpn" })
        {
            Assert.True(h.Window.TestButton(other).IsEnabled, other + " is grey after Turn off");
            await h.Click(other);
            Assert.True(h.Window.TestButton(other).IsSelected, other + " could not be picked after Turn off");
        }
    });

    [Fact]
    public Task AStaleSavedServerFolderGivesWayToTheLaunchersOwn() => ui.Run(async () =>
    {
        var before = ServerSession.Settings.ServerDir;
        try
        {
            using var package = new FakePackage();
            ServerSession.Settings.ServerDir = package.ServerDir;
            using var h = new Harness(ui, savedServerDir: Path.Combine(Path.GetTempPath(), "moved-away-" + Guid.NewGuid().ToString("N"), "server"));
            Assert.Equal(package.ServerDir, h.Window.TestBox("ServerDir").Text);
            foreach (var way in new[] { "PickAuto", "PickDirect", "PickVpn" })
                Assert.True(h.Window.TestButton(way).IsEnabled, way + " is grey with the launcher's own server folder known");
            await h.Click("PickVpn");
            Assert.True(h.Window.TestButton("PickVpn").IsSelected);
        }
        finally
        {
            ServerSession.Settings.ServerDir = before;
        }
    });

    [Fact]
    public Task WithoutAServerFolderOnlyTheTunnelIsOfferedAndThePageSaysWhy() => ui.Run(async () =>
    {
        var before = ServerSession.Settings.ServerDir;
        try
        {
            ServerSession.Settings.ServerDir = "";
            using var h = new Harness(ui, savedServerDir: "");
            Assert.False(h.Window.TestButton("PickVpn").IsEnabled);
            Assert.True(h.Window.TestButton("PickTunnel").IsEnabled);
            Assert.Contains(h.Window.TestNotes(), n => n.Contains("server folder", StringComparison.OrdinalIgnoreCase));
            await Task.CompletedTask;
        }
        finally
        {
            ServerSession.Settings.ServerDir = before;
        }
    });
}
