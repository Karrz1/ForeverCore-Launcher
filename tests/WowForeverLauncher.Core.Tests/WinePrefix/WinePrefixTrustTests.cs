using System.Text;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Tests.Certificates;
using WowForeverLauncher.Trust.WinePrefix;

namespace WowForeverLauncher.Core.Tests.WinePrefix;

public class WineFormatTests
{
    private static readonly string RealSection = RealWineSection.Text.Replace("\r\n", "\n") + "\n\n";

    [Fact]
    public void ReadsTheBlobWineWrote()
    {
        var blob = WineRegistryFile.Parse("WINE REGISTRY Version 2\n\n" + RealSection).FindBlob(RealWineSection.Thumbprint)!;
        Assert.NotNull(blob);
        var der = WineCertificateBlob.ReadCertificate(blob)!;
        Assert.Equal(RealWineSection.Thumbprint, CertificateInspector.Sha1Hex(der));
        Assert.Contains("Amazon Root CA 3", System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(der).Subject);
    }

    [Fact]
    public void BuildsTheSameBlobAsWine()
    {
        var wine = WineRegistryFile.Parse(RealSection).FindBlob(RealWineSection.Thumbprint)!;
        var der = WineCertificateBlob.ReadCertificate(wine)!;
        Assert.Equal(wine, WineCertificateBlob.Build(der));
    }

    [Fact]
    public void WritesTheSameTextAsWineExceptForTheTimestamps()
    {
        var registry = WineRegistryFile.Parse(RealSection);
        var der = WineCertificateBlob.ReadCertificate(registry.FindBlob(RealWineSection.Thumbprint)!)!;
        var fresh = WineRegistryFile.Parse("");
        fresh.Add(RealWineSection.Thumbprint, WineCertificateBlob.Build(der), DateTimeOffset.FromUnixTimeSeconds(1793301786));

        static string[] Body(string text) => text.Split('\n').Where(l => l.Length > 0 && !l.StartsWith('[') && !l.StartsWith("#time")).ToArray();
        Assert.Equal(Body(registry.Text), Body(fresh.Text));
        Assert.Contains($@"[Software\\Microsoft\\SystemCertificates\\Root\\Certificates\\{RealWineSection.Thumbprint}] 1793301786", fresh.Text);
    }

    [Fact]
    public void MalformedBlobsHaveNoCertificate()
    {
        Assert.Null(WineCertificateBlob.ReadCertificate([]));
        Assert.Null(WineCertificateBlob.ReadCertificate([0x20, 0, 0, 0, 1, 0, 0, 0, 0xFF, 0xFF, 0, 0]));
        Assert.Null(WineCertificateBlob.ReadCertificate([3, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0]));
    }
}

public class WineRegistryFileTests
{
    private const string Head = "WINE REGISTRY Version 2\n;; All keys relative to REGISTRY\\\\Machine\n\n#arch=win64\n\n";
    private const string Other = "[Software\\\\Borland\\\\Database Engine\\\\Settings\\\\SYSTEM\\\\INIT] 1793301782\n#time=1dd67daeaa95dba\n\"SHAREDMEMLOCATION\"=\"9000\"\n\n";
    private const string Crls = "[Software\\\\Microsoft\\\\SystemCertificates\\\\Root\\\\CRLs] 1793301786\n#time=1dd67daec8d4560\n\n";
    private static readonly string Existing = RealWineSection.Text.Replace("\r\n", "\n") + "\n\n";

    private static byte[] Blob(string thumbprint = "AAAA") => [3, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 0xAA, 0xAA, 0x20, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0x42];

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1793400000);

    [Fact]
    public void AddingAndRemovingRestoresTheExactText()
    {
        var original = Head + Other + Existing + Crls;
        var registry = WineRegistryFile.Parse(original);
        Assert.True(registry.Add("8888888888888888888888888888888888888888", Blob(), Now));
        Assert.NotEqual(original, registry.Text);
        Assert.Equal(Blob(), registry.FindBlob("8888888888888888888888888888888888888888"));
        Assert.True(registry.Remove("8888888888888888888888888888888888888888"));
        Assert.Equal(original, registry.Text);
        Assert.False(registry.Remove("8888888888888888888888888888888888888888"));
    }

    [Fact]
    public void InsertsInThumbprintOrderAmongTheRootCertificates()
    {
        var registry = WineRegistryFile.Parse(Head + Other + Existing + Crls);
        registry.Add("0000000000000000000000000000000000000001", Blob(), Now);
        registry.Add("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", Blob(), Now);
        var headers = registry.Text.Split('\n').Where(l => l.StartsWith("[Software\\\\Microsoft\\\\SystemCertificates\\\\Root\\\\")).Select(l => l[..l.IndexOf(']')][^40..]).ToList();
        Assert.Equal(["0000000000000000000000000000000000000001", RealWineSection.Thumbprint, "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"], headers[..3]);
        Assert.StartsWith("[Software\\\\Microsoft\\\\SystemCertificates\\\\Root\\\\CRLs]", registry.Text.Split('\n').Where(l => l.StartsWith('[')).Last());
    }

    [Fact]
    public void AddsBeforeTheCrlsKeyOrAtTheEnd()
    {
        var withCrls = WineRegistryFile.Parse(Head + Crls);
        withCrls.Add("8888888888888888888888888888888888888888", Blob(), Now);
        Assert.True(withCrls.Text.IndexOf("Certificates\\\\8888") < withCrls.Text.IndexOf("Root\\\\CRLs"));

        var bare = WineRegistryFile.Parse(Head + Other);
        bare.Add("8888888888888888888888888888888888888888", Blob(), Now);
        Assert.StartsWith(Head + Other, bare.Text);
        Assert.EndsWith("\n\n", bare.Text);
        Assert.Equal(Blob(), bare.FindBlob("8888888888888888888888888888888888888888"));
    }

    [Fact]
    public void AddingTwiceChangesNothing()
    {
        var registry = WineRegistryFile.Parse(Head + Existing);
        Assert.True(registry.Add("8888888888888888888888888888888888888888", Blob(), Now));
        var once = registry.Text;
        Assert.False(registry.Add("8888888888888888888888888888888888888888", Blob(), Now.AddDays(1)));
        Assert.Equal(once, registry.Text);
        Assert.True(registry.Add("8888888888888888888888888888888888888888", [1, 2], Now));
        Assert.Equal(2, registry.FindBlob("8888888888888888888888888888888888888888")!.Length);
    }

    [Fact]
    public void KeepsNonAsciiBytesExactly()
    {
        using var dir = new TempDir();
        var path = dir.File("system.reg");
        var original = Encoding.UTF8.GetBytes(Head + "[Software\\\\Voice] 1\n\"Name\"=\"Proton Voice - é–ü\"\n\n");
        File.WriteAllBytes(path, original);
        var registry = WineRegistryFile.Load(path);
        registry.Add("8888888888888888888888888888888888888888", Blob(), Now);
        registry.Remove("8888888888888888888888888888888888888888");
        registry.Save(path);
        Assert.Equal(original, File.ReadAllBytes(path));
    }
}

public class WineRegistryTrustTests
{
    private const string Header = "WINE REGISTRY Version 2\n;; All keys relative to REGISTRY\\\\Machine\n\n#arch=win64\n\n";
    private static string Initial => Header + RealWineSection.Text.Replace("\r\n", "\n") + "\n\n[Software\\\\Microsoft\\\\SystemCertificates\\\\Root\\\\CRLs] 1793301786\n#time=1dd67daec8d4560\n\n";

    private sealed class Probe(bool running) : IWineServerProbe
    {
        public bool Running { get; set; } = running;
        public bool IsRunning(string prefixDirectory) => Running;
    }

    private static (TempDir Dir, WineRegistryTrust Trust, Probe Probe) Prefix(bool running = false)
    {
        var dir = new TempDir();
        File.WriteAllText(dir.File("system.reg"), Initial);
        var probe = new Probe(running);
        return (dir, new WineRegistryTrust(dir.Path, probe, TimeSpan.Zero, () => DateTimeOffset.FromUnixTimeSeconds(1793400000)), probe);
    }

    private static string CaPem => TestPki.Bundle.CaCertPem;

    [Fact]
    public async Task TrustAddsTheCaAndUntrustRestoresThePrefixFile()
    {
        var (dir, trust, _) = Prefix();
        using (dir)
        {
            Assert.False(trust.IsTrusted(CaPem));
            var result = await trust.TrustAsync(CaPem);
            Assert.True(result.IsOk, result.Message);
            Assert.True(trust.IsTrusted(CaPem));
            Assert.False(trust.IsTrusted(TestPki.Other.CaCertPem));

            var thumbprint = CertificateInspector.Sha1Hex(CertificateInspector.DerFromPem(CaPem));
            Assert.Contains($@"Certificates\\{thumbprint}]", File.ReadAllText(dir.File("system.reg")));
            Assert.Equal(Initial, File.ReadAllText(dir.File("system.reg.forever.bak")));

            Assert.True((await trust.UntrustAsync(CaPem)).IsOk);
            Assert.False(trust.IsTrusted(CaPem));
            Assert.Equal(Initial, File.ReadAllText(dir.File("system.reg")));
        }
    }

    [Fact]
    public async Task TrustingTwiceLeavesTheFileAlone()
    {
        var (dir, trust, _) = Prefix();
        using (dir)
        {
            await trust.TrustAsync(CaPem);
            var once = File.ReadAllBytes(dir.File("system.reg"));
            var time = File.GetLastWriteTimeUtc(dir.File("system.reg"));
            File.SetLastWriteTimeUtc(dir.File("system.reg"), time.AddHours(-1));
            Assert.True((await trust.TrustAsync(CaPem)).IsOk);
            Assert.Equal(once, File.ReadAllBytes(dir.File("system.reg")));
            Assert.Equal(time.AddHours(-1), File.GetLastWriteTimeUtc(dir.File("system.reg")));
        }
    }

    [Fact]
    public async Task UntrustingAnUnknownCaChangesNothing()
    {
        var (dir, trust, _) = Prefix();
        using (dir)
        {
            Assert.True((await trust.UntrustAsync(CaPem)).IsOk);
            Assert.Equal(Initial, File.ReadAllText(dir.File("system.reg")));
            Assert.False(File.Exists(dir.File("system.reg.forever.bak")));
        }
    }

    [Fact]
    public async Task RefusesWhileTheWineServerRuns()
    {
        var (dir, trust, probe) = Prefix(running: true);
        using (dir)
        {
            var result = await trust.TrustAsync(CaPem);
            Assert.Equal(TrustOutcome.Busy, result.Outcome);
            Assert.Equal(Initial, File.ReadAllText(dir.File("system.reg")));
            probe.Running = false;
            Assert.True((await trust.TrustAsync(CaPem)).IsOk);
        }
    }

    [Fact]
    public async Task WaitsForAWineServerThatIsLeaving()
    {
        var dir = new TempDir();
        using (dir)
        {
            File.WriteAllText(dir.File("system.reg"), Initial);
            var probe = new CountingProbe(2);
            var trust = new WineRegistryTrust(dir.Path, probe, TimeSpan.FromSeconds(5));
            Assert.True((await trust.TrustAsync(CaPem)).IsOk);
            Assert.True(probe.Calls >= 3);
        }
    }

    private sealed class CountingProbe(int busyCalls) : IWineServerProbe
    {
        public int Calls { get; private set; }
        public bool IsRunning(string prefixDirectory) => ++Calls <= busyCalls;
    }

    [Fact]
    public async Task RefusesUnrestrictedCasAndMissingPrefixes()
    {
        var (dir, trust, _) = Prefix();
        using (dir)
        {
            Assert.Equal(TrustOutcome.Rejected, (await trust.TrustAsync(TestPki.SelfSignedCa("Open CA", null))).Outcome);
            Assert.Equal(TrustOutcome.Rejected, (await trust.TrustAsync("garbage")).Outcome);
            Assert.Equal(Initial, File.ReadAllText(dir.File("system.reg")));
        }
        using var empty = new TempDir();
        var missing = new WineRegistryTrust(empty.Path, new Probe(false), TimeSpan.Zero);
        Assert.Equal(TrustOutcome.Unavailable, (await missing.TrustAsync(CaPem)).Outcome);
        Assert.False(missing.IsTrusted(CaPem));
    }

    [Fact]
    public void FindsThePrefixInACompatDataFolder()
    {
        using var dir = new TempDir();
        Assert.Null(WinePrefixLocator.Find(dir.Path));
        Assert.Null(WinePrefixLocator.Find(""));
        Directory.CreateDirectory(dir.File("pfx"));
        File.WriteAllText(dir.File("pfx/system.reg"), "");
        Assert.Equal(dir.File("pfx"), WinePrefixLocator.Find(dir.Path));
        Assert.Equal(dir.File("pfx"), WinePrefixLocator.Find(dir.File("pfx")));
    }

    [Fact]
    public void ProbeSeesNoWineServerForAnUnusedPrefix()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var dir = new TempDir();
        Assert.False(new ProcWineServerProbe().IsRunning(dir.Path));
    }
}
