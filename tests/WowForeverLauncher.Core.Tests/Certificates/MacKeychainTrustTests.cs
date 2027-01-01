using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Tests.Hosting;

namespace WowForeverLauncher.Core.Tests.Certificates;

public class MacKeychainTrustTests
{
    private static string CaPem => TestPki.Bundle.CaCertPem;

    /// <summary>
    /// Answers like macOS: <c>security</c> calls from the scripted keychain, and the osascript call with <paramref name="elevated"/>, after
    /// recording the script and what the staged certificate file held at that moment.
    /// </summary>
    private sealed class FakeMac(string keychainListing = "", int verifyExit = 0, CommandResult? elevated = null) : ICommandRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public string? ElevatedCommand { get; private set; }
        public string? StagedFile { get; private set; }
        public string? StagedContent { get; private set; }

        public bool Exists(string program) => true;

        public Task<CommandResult> RunAsync(IReadOnlyList<string> argv, string? stdin, CancellationToken cancel = default)
        {
            Calls.Add(argv);
            if (argv[0] == MacAdministrator.Osascript)
            {
                ElevatedCommand = MacAdministratorTests.ShellCommandOf(argv[2]);
                if (Regex.Match(ElevatedCommand, @"'sh' '([^']+)' '[0-9a-f]{64}'") is { Success: true } m && File.Exists(m.Groups[1].Value))
                {
                    StagedFile = m.Groups[1].Value;
                    StagedContent = File.ReadAllText(StagedFile);
                }
                return Task.FromResult(elevated ?? new CommandResult(0, ""));
            }
            return Task.FromResult(argv[1] switch
            {
                "find-certificate" => new CommandResult(0, keychainListing),
                "verify-cert" => new CommandResult(verifyExit, ""),
                _ => new CommandResult(127, "unexpected"),
            });
        }
    }

    private static string Listing(params string[] pems) =>
        string.Concat(pems.Select((pem, i) => $"SHA-1 hash: {new string((char)('A' + i), 40)}\nkeychain: \"/Library/Keychains/System.keychain\"\nversion: 256\nclass: 0x80001000\nattributes:\n    \"labl\"<blob>=\"Some CA\"\n{pem.Trim()}\n"));

    [Fact]
    public async Task TrustRunsOneAdministratorCommandOnAVerifiedCopyOfTheCa()
    {
        using var temp = new TempDir();
        var mac = new FakeMac();
        var result = await new MacKeychainTrust(mac, tempFolder: temp.Path).TrustAsync(CaPem);

        Assert.True(result.IsOk, result.Message);
        var call = Assert.Single(mac.Calls);
        Assert.Equal(["/usr/bin/osascript", "-e"], call.Take(2));
        var command = mac.ElevatedCommand!;
        Assert.StartsWith("'/bin/sh' '-c' '", command);
        Assert.Contains("/usr/bin/security add-trusted-cert -d -r trustRoot -k \"$3\" \"$d/in\"", command);
        Assert.DoesNotContain("remove-trusted-cert", command);

        var arguments = Regex.Match(command, @"'sh' '([^']+)' '([0-9a-f]{64})' '([^']+)' '([0-9A-F]{40})'$");
        Assert.True(arguments.Success, command);
        Assert.Equal("/Library/Keychains/System.keychain", arguments.Groups[3].Value);
        Assert.Equal(CertificateInspector.Sha1Hex(CertificateInspector.DerFromPem(CaPem)), arguments.Groups[4].Value);
        // the hash the root script checks is the hash of exactly the file the launcher wrote, which is the certificate
        Assert.Equal(arguments.Groups[2].Value, Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(mac.StagedContent!))).ToLowerInvariant());
        Assert.Equal(CertificateInspector.DerFromPem(CaPem), CertificateInspector.DerFromPem(mac.StagedContent!));
        Assert.False(File.Exists(mac.StagedFile), "the staged file is removed afterwards");
    }

    [Fact]
    public async Task UntrustRemovesTheTrustSettingAndTheCertificateWhenItIsInTheKeychain()
    {
        using var temp = new TempDir();
        var mac = new FakeMac(Listing(CaPem));
        var result = await new MacKeychainTrust(mac, tempFolder: temp.Path).UntrustAsync(CaPem);

        Assert.True(result.IsOk, result.Message);
        Assert.Equal(2, mac.Calls.Count);
        Assert.Equal(["/usr/bin/security", "find-certificate", "-a", "-Z", "-p", "/Library/Keychains/System.keychain"], mac.Calls[0]);
        Assert.Contains("remove-trusted-cert -d \"$d/in\" || true; /usr/bin/security delete-certificate -Z \"$4\" \"$3\"", mac.ElevatedCommand);
    }

    [Fact]
    public async Task UntrustAsksForNothingWhenTheCertificateIsNotThere()
    {
        var mac = new FakeMac(Listing(TestPki.Other.CaCertPem));
        var result = await new MacKeychainTrust(mac).UntrustAsync(CaPem);
        Assert.True(result.IsOk);
        Assert.Single(mac.Calls);
    }

    [Fact]
    public async Task RefusedPasswordMissingOsascriptAndFailuresHaveTheirOwnOutcomes()
    {
        using var temp = new TempDir();
        async Task<TrustResult> Trust(CommandResult elevated) =>
            await new MacKeychainTrust(new FakeMac(elevated: elevated), tempFolder: temp.Path).TrustAsync(CaPem);

        var cancelled = await Trust(new CommandResult(1, "0:93: execution error: User canceled. (-128)"));
        Assert.Equal(TrustOutcome.NeedsElevation, cancelled.Outcome);
        Assert.Contains("cancelled", cancelled.Message);

        Assert.Equal(TrustOutcome.NeedsElevation, (await Trust(new CommandResult(127, "No such file or directory"))).Outcome);

        var changed = await Trust(new CommandResult(1, "execution error:  (4)"));
        Assert.Equal(TrustOutcome.Failed, changed.Outcome);
        Assert.Contains("changed", changed.Message);

        var failed = await Trust(new CommandResult(1, "0:93: execution error: security: no luck (1)"));
        Assert.Equal(TrustOutcome.Failed, failed.Outcome);
        Assert.Contains("security: no luck", failed.Message);
        Assert.Contains("exit 1", failed.Message);
    }

    [Fact]
    public async Task OnlyACaLimitedToActualBattleNetIsTrusted()
    {
        var mac = new FakeMac();
        var trust = new MacKeychainTrust(mac);
        Assert.Equal(TrustOutcome.Rejected, (await trust.TrustAsync(TestPki.SelfSignedCa("Open CA", null))).Outcome);
        Assert.Equal(TrustOutcome.Rejected, (await trust.TrustAsync("garbage")).Outcome);
        Assert.Equal(TrustOutcome.Rejected, (await trust.UntrustAsync(TestPki.SelfSignedCa("Open CA", null))).Outcome);
        Assert.Empty(mac.Calls);
    }

    [Fact]
    public void TrustedMeansInTheKeychainAndAcceptedByTheSystem()
    {
        using var temp = new TempDir();
        var inKeychain = Listing(TestPki.Other.CaCertPem, CaPem);

        var accepted = new FakeMac(inKeychain);
        Assert.True(new MacKeychainTrust(accepted, tempFolder: temp.Path).IsTrusted(CaPem));
        Assert.Equal("verify-cert", accepted.Calls[1][1]);
        Assert.Equal("-c", accepted.Calls[1][2]);
        Assert.Empty(Directory.GetFiles(temp.Path));

        Assert.False(new MacKeychainTrust(new FakeMac(inKeychain, verifyExit: 1), tempFolder: temp.Path).IsTrusted(CaPem));

        var absent = new FakeMac(Listing(TestPki.Other.CaCertPem));
        Assert.False(new MacKeychainTrust(absent, tempFolder: temp.Path).IsTrusted(CaPem));
        Assert.Single(absent.Calls);

        Assert.False(new MacKeychainTrust(new FakeMac(""), tempFolder: temp.Path).IsTrusted(CaPem));
        Assert.False(new MacKeychainTrust(new FakeMac(), tempFolder: temp.Path).IsTrusted("garbage"));
    }

    [Fact]
    public void KeychainListingIsReadByItsPemBlocks()
    {
        var der = CertificateInspector.DerFromPem(CaPem);
        Assert.True(MacKeychainTrust.ContainsCertificate(Listing(TestPki.Other.CaCertPem, CaPem), der));
        Assert.False(MacKeychainTrust.ContainsCertificate(Listing(TestPki.Other.CaCertPem), der));
        Assert.False(MacKeychainTrust.ContainsCertificate("", der));
        Assert.False(MacKeychainTrust.ContainsCertificate("security: SecKeychainSearchCopyNext: The specified item could not be found in the keychain.", der));
        Assert.False(MacKeychainTrust.ContainsCertificate("-----BEGIN CERTIFICATE-----\n!!!!\n-----END CERTIFICATE-----\n", der));
    }

    [Fact]
    public void CertificateTrustFactoryUsesTheKeychainOnMacAndAddsLayerProviders()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        var saved = CertificateTrustFactory.MacLayerProviders;
        try
        {
            CertificateTrustFactory.MacLayerProviders = null;
            Assert.IsType<MacKeychainTrust>(CertificateTrustFactory.CreateDefault());

            CertificateTrustFactory.MacLayerProviders = () => [];
            Assert.IsType<MacKeychainTrust>(CertificateTrustFactory.CreateDefault());

            CertificateTrustFactory.MacLayerProviders = () => [new CompositeCertificateTrustTests.Store("a prefix")];
            var composite = Assert.IsType<CompositeCertificateTrust>(CertificateTrustFactory.CreateDefault());
            Assert.StartsWith("the macOS System keychain of this Mac and a prefix", composite.Description);
        }
        finally
        {
            CertificateTrustFactory.MacLayerProviders = saved;
        }
    }
}

public class CompositeCertificateTrustTests
{
    internal sealed class Store(string name, bool trusted = false, TrustOutcome outcome = TrustOutcome.Ok) : ICertificateTrust
    {
        public List<string> Calls { get; } = [];
        public string Description => name;
        public bool IsTrusted(string caPem) => trusted;

        public Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default)
        {
            Calls.Add("trust " + name);
            return Task.FromResult(new TrustResult(outcome, outcome == TrustOutcome.Ok ? "done" : "no way"));
        }

        public Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default)
        {
            Calls.Add("untrust " + name);
            return Task.FromResult(new TrustResult(outcome, outcome == TrustOutcome.Ok ? "done" : "no way"));
        }
    }

    [Fact]
    public async Task TrustedOnlyWhenEveryStoreIsAndOnlyTheMissingOnesAreAsked()
    {
        var first = new Store("keychain", trusted: true);
        var second = new Store("prefix");
        var composite = new CompositeCertificateTrust([first, second]);
        Assert.False(composite.IsTrusted("pem"));
        Assert.True(new CompositeCertificateTrust([first, new Store("other", trusted: true)]).IsTrusted("pem"));

        var result = await composite.TrustAsync("pem");
        Assert.True(result.IsOk);
        Assert.Empty(first.Calls);
        Assert.Equal(["trust prefix"], second.Calls);
        Assert.Equal("keychain and prefix", composite.Description);
    }

    [Fact]
    public async Task TheFirstStoreThatFailsStopsTheRunAndIsNamed()
    {
        var keychain = new Store("keychain", outcome: TrustOutcome.NeedsElevation);
        var prefix = new Store("prefix");
        var result = await new CompositeCertificateTrust([keychain, prefix]).TrustAsync("pem");
        Assert.Equal(TrustOutcome.NeedsElevation, result.Outcome);
        Assert.Equal("keychain: no way", result.Message);
        Assert.Empty(prefix.Calls);

        var busy = new Store("prefix", outcome: TrustOutcome.Busy);
        Assert.Equal(TrustOutcome.Busy, (await new CompositeCertificateTrust([new Store("keychain"), busy]).UntrustAsync("pem")).Outcome);
    }
}
