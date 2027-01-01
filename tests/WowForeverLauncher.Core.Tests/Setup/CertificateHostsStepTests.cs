using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Certificates;

namespace WowForeverLauncher.Core.Tests.Setup;

public class CertificateStepTests
{
    private static string BnetConf(SetupFixture f) => Path.Combine(f.ServerDir, "bnetserver.conf");

    [Fact]
    public async Task Without_certificates_a_ca_and_server_certificate_are_made_the_conf_pointed_and_the_ca_trusted()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.True(result.Value!.Generated);
        Assert.True(result.Value.ConfChanged);
        Assert.True(result.Value.Trusted);
        var files = new CertificateFiles(f.CertsDir);
        Assert.True(files.Exists);
        Assert.Equal([files.ReadCaPem()], f.Trust.Trusted);
        Assert.Equal(files.ReadCaSha256(), result.Value.CaSha256);
        using var leaf = files.ReadServerCertificate();
        Assert.Equal(CertificateGenerator.DefaultPortal, CertificateInspector.LeafName(leaf));
        var conf = File.ReadAllText(BnetConf(f));
        Assert.Contains($"CertificatesFile = \"{files.ChainPath}\"", conf);
        Assert.Contains($"PrivateKeyFile = \"{files.ServerKeyPath}\"", conf);
        Assert.Contains("Restart the login server", result.Advice);
        Assert.Same(result, state.Results[SetupStep.Certificates]);
    }

    [Fact]
    public async Task The_packages_own_certificate_beside_the_server_folder_is_used_and_no_second_one_is_made()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        Directory.CreateDirectory(f.Dir.Combine("repack"));
        var package = new CertificateFiles(f.Dir.Combine("certs"));
        package.Write(CertificateGenerator.Create(new CertificateOptions { Portal = CertificateGenerator.DefaultPortal }, DateTimeOffset.UtcNow));

        Assert.Equal(package.Directory, state.EffectiveCertsDir);
        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.False(result.Value!.Generated);
        Assert.True(result.Value.Reused);
        Assert.Equal(package.ReadCaSha256(), result.Value.CaSha256);
        Assert.False(Directory.Exists(f.CertsDir));
        Assert.Contains($"CertificatesFile = \"{package.ChainPath}\"", File.ReadAllText(BnetConf(f)));
    }

    [Fact]
    public async Task A_package_whose_conf_an_older_setup_pointed_at_a_second_certificate_is_pointed_back()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        Directory.CreateDirectory(f.Dir.Combine("repack"));
        var package = new CertificateFiles(f.Dir.Combine("certs"));
        package.Write(CertificateGenerator.Create(new CertificateOptions { Portal = CertificateGenerator.DefaultPortal }, DateTimeOffset.UtcNow));
        var second = new CertificateFiles(f.CertsDir);
        second.Write(CertificateGenerator.Create(new CertificateOptions { Portal = CertificateGenerator.DefaultPortal }, DateTimeOffset.UtcNow));
        File.AppendAllText(BnetConf(f), $"CertificatesFile = \"{second.ChainPath}\"\n");

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.Equal(package.ReadCaSha256(), result.Value!.CaSha256);
        Assert.Equal(Path.GetFullPath(package.ChainPath), WowForeverLauncher.Core.Server.ServerConfFile.Load(BnetConf(f)).Get("CertificatesFile"));
    }

    [Fact]
    public async Task Running_the_step_again_reuses_everything_and_changes_no_file()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        var engine = f.Engine();
        await engine.EnsureCertificatesAsync(state);
        var files = new CertificateFiles(f.CertsDir);
        var before = new[] { files.ChainPath, files.ServerKeyPath, files.CaCertPath, files.CaKeyPath, BnetConf(f) }
            .ToDictionary(p => p, p => (File.ReadAllBytes(p), File.GetLastWriteTimeUtc(p)));

        var again = await engine.EnsureCertificatesAsync(state);

        Assert.Equal(SetupStatus.Ok, again.Status);
        Assert.True(again.Value!.Reused);
        Assert.False(again.Value.Generated || again.Value.Renewed || again.Value.ConfChanged);
        Assert.True(again.Value.Trusted);
        Assert.Null(again.Advice);
        foreach (var (path, (bytes, time)) in before)
        {
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal(time, File.GetLastWriteTimeUtc(path));
        }
        Assert.Single(f.Trust.Trusted); // already trusted the second time: no second prompt
    }

    [Fact]
    public async Task Valid_files_from_the_host_window_are_reused_without_making_new_ones()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        new CertificateFiles(f.CertsDir).Write(TestPki.Bundle);
        var capBefore = File.ReadAllText(Path.Combine(f.CertsDir, "ca.pem"));

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.True(result.Value!.Reused);
        Assert.Equal(capBefore, File.ReadAllText(Path.Combine(f.CertsDir, "ca.pem")));
        Assert.Equal([TestPki.Bundle.CaCertPem], f.Trust.Trusted);
    }

    [Fact]
    public async Task A_stale_server_certificate_is_renewed_under_the_same_ca()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        var files = new CertificateFiles(f.CertsDir);
        files.Write(TestPki.Bundle);
        state.Portal = "other.actual.battle.net";

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.True(result.Value!.Renewed);
        Assert.False(result.Value.Generated);
        Assert.Equal(TestPki.Bundle.CaCertPem, files.ReadCaPem());
        using var leaf = files.ReadServerCertificate();
        Assert.Equal("other.actual.battle.net", CertificateInspector.LeafName(leaf));
    }

    [Fact]
    public async Task A_server_certificate_close_to_its_end_is_renewed()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        new CertificateFiles(f.CertsDir).Write(TestPki.Bundle);
        f.Now = DateTimeOffset.UtcNow.AddDays(CertificateGenerator.ValidDays - 10); // the CA lasts longer, but 10 days is cutting it close

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.True(result.Value!.Renewed);
    }

    [Fact]
    public async Task A_server_certificate_that_lasts_longer_than_clients_accept_is_renewed_under_the_same_ca()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        var longLived = CertificateGenerator.Create(new CertificateOptions { ValidDays = 825 }, DateTimeOffset.UtcNow);
        var files = new CertificateFiles(f.CertsDir);
        files.Write(longLived);

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.True(result.Value!.Renewed);
        Assert.Equal(longLived.CaCertPem, files.ReadCaPem());
        using var leaf = files.ReadServerCertificate();
        Assert.True(leaf.NotAfter - leaf.NotBefore <= TimeSpan.FromDays(CertificateGenerator.MaxServerDays));
    }

    [Fact]
    public async Task Unusable_files_are_replaced_only_after_the_player_agreed()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        var files = new CertificateFiles(f.CertsDir);
        files.Write(TestPki.Bundle);
        File.WriteAllText(files.CaCertPath, TestPki.SelfSignedCa("Any CA", nameConstraints: null)); // not limited to actual.battle.net
        var bytes = File.ReadAllBytes(files.CaCertPath);
        var engine = f.Engine();

        var asked = await engine.EnsureCertificatesAsync(state);

        Assert.Equal(SetupStatus.NeedsConfirmation, asked.Status);
        Assert.Contains("not limited", asked.Message);
        Assert.Contains("old files are replaced", asked.Advice);
        Assert.Equal(bytes, File.ReadAllBytes(files.CaCertPath));
        Assert.Empty(f.Trust.Trusted);
        Assert.DoesNotContain("chain.pem", File.ReadAllText(BnetConf(f)));

        var replaced = await engine.EnsureCertificatesAsync(state, replaceUnusable: true);

        Assert.Equal(SetupStatus.Ok, replaced.Status);
        Assert.True(replaced.Value!.Generated);
        Assert.Null(CertificateInspector.CheckCa(files.ReadCaDer()));
        Assert.Equal([files.ReadCaPem()], f.Trust.Trusted);
    }

    [Fact]
    public async Task Files_that_are_only_partly_there_count_as_unusable_not_as_missing()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        Directory.CreateDirectory(f.CertsDir);
        File.WriteAllText(Path.Combine(f.CertsDir, "ca.key"), "my precious key");

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.Equal(SetupStatus.NeedsConfirmation, result.Status);
        Assert.Equal("my precious key", File.ReadAllText(Path.Combine(f.CertsDir, "ca.key")));
    }

    [Theory]
    [InlineData(TrustOutcome.NeedsElevation)]
    [InlineData(TrustOutcome.Unavailable)]
    [InlineData(TrustOutcome.Busy)]
    public async Task A_store_that_refuses_fails_the_step_but_keeps_the_files_for_the_next_try(TrustOutcome outcome)
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        new CertificateFiles(f.CertsDir).Write(TestPki.Bundle);
        f.Trust.Outcome = outcome;
        var engine = f.Engine();

        var failed = await engine.EnsureCertificatesAsync(state);

        Assert.Equal(SetupStatus.Failed, failed.Status);
        Assert.False(failed.CanContinue);
        Assert.False(failed.Value!.Trusted);
        Assert.Equal("The store said no.", failed.Advice);
        Assert.Contains("refuse the server's certificate", failed.Message);
        Assert.Contains("chain.pem", File.ReadAllText(BnetConf(f))); // everything else is done

        f.Trust.Outcome = TrustOutcome.Ok;
        var retry = await engine.EnsureCertificatesAsync(state);
        Assert.Equal(SetupStatus.Ok, retry.Status);
        Assert.True(retry.Value!.Reused);
    }

    [Fact]
    public async Task A_missing_bnetserver_conf_fails_with_the_lines_to_add_by_hand()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        File.Delete(BnetConf(f));

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Contains("was not found", result.Message);
        Assert.Contains("CertificatesFile =", result.Advice);
    }

    [Fact]
    public async Task A_later_conf_file_that_overrides_the_certificate_gives_a_warning()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        Directory.CreateDirectory(BnetConf(f) + ".d");
        File.WriteAllText(Path.Combine(BnetConf(f) + ".d", "zz-local.conf"), "CertificatesFile = \"/somewhere/else.pem\"\n");

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.Equal(SetupStatus.Warning, result.Status);
        Assert.Contains("bnetserver.conf.d", result.Advice);
    }

    [Fact]
    public async Task Another_certificate_folder_in_the_state_is_used()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        state.CertsDir = f.Dir.Combine("my-certs");
        new CertificateFiles(state.CertsDir).Write(TestPki.Bundle);

        var result = await f.Engine().EnsureCertificatesAsync(state);

        Assert.True(result.Value!.Reused);
        Assert.Equal(state.CertsDir, result.Value.Dir);
        Assert.False(Directory.Exists(f.CertsDir));
    }

    [Fact]
    public async Task Without_a_server_or_with_a_bad_portal_nothing_is_made()
    {
        using var f = new SetupFixture();
        var engine = f.Engine();
        var none = await engine.EnsureCertificatesAsync(new SetupState { SkipServer = true });
        Assert.Equal(SetupStatus.Skipped, none.Status);
        Assert.Contains("friend", none.Advice);

        var state = f.StateWithServer();
        state.Portal = "example.com";
        var bad = await engine.EnsureCertificatesAsync(state);
        Assert.Equal(SetupStatus.Failed, bad.Status);
        Assert.False(Directory.Exists(f.CertsDir));
        Assert.Empty(f.Trust.Trusted);
    }
}

public class HostsStepTests
{
    private const string Portal = CertificateGenerator.DefaultPortal;

    [Fact]
    public async Task The_portal_line_is_added_once()
    {
        using var f = new SetupFixture();
        var state = f.StateWithServer();
        var engine = f.Engine();

        var result = await engine.EnsureHostsAsync(state);

        Assert.Equal(SetupStatus.Ok, result.Status);
        Assert.Contains($"127.0.0.1 {Portal}", File.ReadAllText(f.HostsPath));
        Assert.Contains("127.0.0.1 localhost", File.ReadAllText(f.HostsPath));
        var written = File.ReadAllText(f.HostsPath);

        var again = await engine.EnsureHostsAsync(state);
        Assert.Equal(SetupStatus.Ok, again.Status);
        Assert.Contains("already", again.Message);
        Assert.Equal(written, File.ReadAllText(f.HostsPath));
    }

    [Fact]
    public async Task A_wrong_address_is_replaced()
    {
        using var f = new SetupFixture();
        File.AppendAllText(f.HostsPath, $"10.1.2.3 {Portal}\n");
        var state = f.StateWithServer();

        var result = await f.Engine().EnsureHostsAsync(state);

        Assert.Equal(SetupStatus.Ok, result.Status);
        var text = File.ReadAllText(f.HostsPath);
        Assert.DoesNotContain("10.1.2.3", text);
        Assert.Contains($"127.0.0.1 {Portal}", text);
    }

    [Theory]
    [InlineData(HostsOutcome.Denied, "cancelled or refused")]
    [InlineData(HostsOutcome.ManualRequired, "pkexec")]
    [InlineData(HostsOutcome.InUse, "locked")]
    public async Task A_refusal_fails_with_the_advice_and_the_line_to_add_by_hand(HostsOutcome outcome, string adviceHas)
    {
        using var f = new SetupFixture();
        f.RefuseHosts(outcome);
        var before = File.ReadAllText(f.HostsPath);
        var state = f.StateWithServer();

        var result = await f.Engine().EnsureHostsAsync(state);

        Assert.Equal(SetupStatus.Failed, result.Status);
        Assert.Equal(outcome, result.Value!.Outcome);
        Assert.Equal($"127.0.0.1 {Portal} # wow-forever-join", result.Value.Line);
        if (!OperatingSystem.IsWindows())
        {
            // macOS names its own tool where Linux names pkexec
            Assert.Contains(outcome == HostsOutcome.ManualRequired && OperatingSystem.IsMacOS() ? "osascript" : adviceHas, result.Advice);
            Assert.Contains(result.Value.Line, result.Advice);
        }
        Assert.Equal(before, File.ReadAllText(f.HostsPath));
    }

    [Fact]
    public async Task A_bad_address_and_no_server_are_reported_without_touching_the_file()
    {
        using var f = new SetupFixture();
        var before = File.ReadAllText(f.HostsPath);
        var state = f.StateWithServer();
        state.Address = "not-an-ip";
        var bad = await f.Engine().EnsureHostsAsync(state);
        Assert.Equal(SetupStatus.Failed, bad.Status);

        var none = await f.Engine().EnsureHostsAsync(new SetupState { SkipServer = true });
        Assert.Equal(SetupStatus.Skipped, none.Status);
        Assert.Equal(before, File.ReadAllText(f.HostsPath));
    }
}
