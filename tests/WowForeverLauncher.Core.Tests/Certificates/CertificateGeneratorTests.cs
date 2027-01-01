using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Tests.Certificates;

public class CertificateGeneratorTests
{
    private static CertificateBundle Bundle => TestPki.Bundle;

    [Fact]
    public void CaIsRestrictedToOurDomain()
    {
        using var ca = X509Certificate2.CreateFromPem(Bundle.CaCertPem);
        Assert.Equal(3072, ca.GetRSAPublicKey()!.KeySize);
        var constraints = ca.Extensions.Single(e => e.Oid!.Value == "2.5.29.30");
        Assert.True(constraints.Critical);
        Assert.True(CertificateInspector.OnlyOurDomain(constraints.RawData));
        var basic = ca.Extensions.OfType<X509BasicConstraintsExtension>().Single();
        Assert.True(basic.CertificateAuthority);
        Assert.True(basic.Critical);
        var usage = ca.Extensions.OfType<X509KeyUsageExtension>().Single();
        Assert.Equal(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, usage.KeyUsages);
        Assert.True(usage.Critical);
        Assert.Single(ca.Extensions.OfType<X509SubjectKeyIdentifierExtension>());
        Assert.Null(CertificateInspector.CheckCa(ca));
    }

    [Fact]
    public void ServerCertificateNamesThePortal()
    {
        using var server = X509Certificate2.CreateFromPem(Bundle.ServerCertPem);
        Assert.Equal(2048, server.GetRSAPublicKey()!.KeySize);
        Assert.Equal("trinity.actual.battle.net", CertificateInspector.LeafName(server));
        var san = server.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Equal(["trinity.actual.battle.net"], san.EnumerateDnsNames());
        var eku = server.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single();
        Assert.Equal("1.3.6.1.5.5.7.3.1", eku.EnhancedKeyUsages.Cast<Oid>().Single().Value);
        Assert.Single(server.Extensions.OfType<X509AuthorityKeyIdentifierExtension>());
        Assert.False(server.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority);
        Assert.InRange((server.NotAfter - server.NotBefore).TotalDays, CertificateGenerator.ValidDays, CertificateGenerator.MaxServerDays);   // what clients accept
    }

    [Fact]
    public void ChainHoldsServerThenCaAndVerifiesAgainstTheCaOnly()
    {
        var chain = Bundle.ChainPem;
        Assert.Equal(2, chain.Split("BEGIN CERTIFICATE").Length - 1);
        Assert.True(chain.IndexOf("BEGIN CERTIFICATE") < chain.IndexOf(Bundle.CaCertPem.Trim()));
        using var server = X509Certificate2.CreateFromPem(Bundle.ServerCertPem);
        using var ca = X509Certificate2.CreateFromPem(Bundle.CaCertPem);
        using var other = X509Certificate2.CreateFromPem(TestPki.Other.CaCertPem);
        Assert.Equal(ChainVerdict.Trusted, CertificateInspector.VerifyAgainst(server, ca));
        Assert.Equal(ChainVerdict.Untrusted, CertificateInspector.VerifyAgainst(server, other));
        Assert.Equal(ChainVerdict.Expired, CertificateInspector.VerifyAgainst(server, ca, DateTimeOffset.UtcNow.AddDays(900)));
        Assert.True(CertificateInspector.SignedBy(server, ca));
        Assert.False(CertificateInspector.SignedBy(server, other));
    }

    [Fact]
    public void NameConstraintStopsACertificateForAnotherDomain()
    {
        var rogue = CertificateGenerator.IssueUnchecked(Bundle.CaCertPem, Bundle.CaKeyPem, "another.example.com", DateTimeOffset.UtcNow);
        using var leaf = X509Certificate2.CreateFromPem(rogue.CertPem);
        using var ca = X509Certificate2.CreateFromPem(Bundle.CaCertPem);
        Assert.Equal(ChainVerdict.Untrusted, CertificateInspector.VerifyAgainst(leaf, ca));
        Assert.Null(CertificateInspector.LeafName(leaf));
    }

    [Fact]
    public void PortalIsParameterizable()
    {
        var bundle = CertificateGenerator.IssueServer(Bundle.CaCertPem, Bundle.CaKeyPem, "eu.actual.battle.net", DateTimeOffset.UtcNow);
        using var server = X509Certificate2.CreateFromPem(bundle.CertPem);
        using var ca = X509Certificate2.CreateFromPem(Bundle.CaCertPem);
        Assert.Equal("eu.actual.battle.net", CertificateInspector.LeafName(server));
        Assert.Equal(ChainVerdict.Trusted, CertificateInspector.VerifyAgainst(server, ca));
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("actual.battle.net")]
    [InlineData("evil.actual.battle.net.example.com")]
    [InlineData("a b.actual.battle.net")]
    public void RejectsPortalsOutsideTheDomain(string portal)
    {
        Assert.Throws<ArgumentException>(() => CertificateGenerator.IssueServer(Bundle.CaCertPem, Bundle.CaKeyPem, portal, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void RenewingKeepsTheCaAndRefusesAWrongKey()
    {
        var renewed = CertificateGenerator.IssueServer(Bundle.CaCertPem, Bundle.CaKeyPem, CertificateGenerator.DefaultPortal, DateTimeOffset.UtcNow);
        Assert.NotEqual(Bundle.ServerCertPem, renewed.CertPem);
        using var server = X509Certificate2.CreateFromPem(renewed.CertPem);
        using var ca = X509Certificate2.CreateFromPem(Bundle.CaCertPem);
        Assert.Equal(ChainVerdict.Trusted, CertificateInspector.VerifyAgainst(server, ca));
        Assert.Throws<CryptographicException>(() => CertificateGenerator.IssueServer(Bundle.CaCertPem, TestPki.Other.CaKeyPem, CertificateGenerator.DefaultPortal, DateTimeOffset.UtcNow));
        Assert.Throws<CryptographicException>(() => CertificateGenerator.IssueServer(Bundle.CaCertPem, Bundle.CaKeyPem, CertificateGenerator.DefaultPortal, DateTimeOffset.UtcNow.AddDays(2000)));
    }

    [Fact]
    public void CheckCaRefusesUnrestrictedAuthorities()
    {
        Assert.NotNull(CertificateInspector.CheckCa(X509Certificate2.CreateFromPem(TestPki.SelfSignedCa("Open CA", null))));
        var other = new X509Extension(new Oid("2.5.29.30"), CertificateGenerator.PermittedNamesExtension("example.com").RawData, true);
        Assert.NotNull(CertificateInspector.CheckCa(X509Certificate2.CreateFromPem(TestPki.SelfSignedCa("Example CA", other))));
        var notCritical = new X509Extension(new Oid("2.5.29.30"), CertificateGenerator.PermittedNamesExtension("actual.battle.net").RawData, false);
        Assert.NotNull(CertificateInspector.CheckCa(X509Certificate2.CreateFromPem(TestPki.SelfSignedCa("Lax CA", notCritical))));
        Assert.NotNull(CertificateInspector.CheckCa(X509Certificate2.CreateFromPem(Bundle.ServerCertPem)));
        Assert.NotNull(CertificateInspector.CheckCa([1, 2, 3]));
    }

    [Fact]
    public void FilesRoundTrip()
    {
        using var dir = new TempDir();
        var files = new CertificateFiles(Path.Combine(dir.Path, "certs"));
        Assert.False(files.Exists);
        files.Write(Bundle);
        Assert.True(files.Exists);
        Assert.Equal(Bundle.ChainPem, File.ReadAllText(files.ChainPath));
        Assert.Equal(Bundle.CaKeyPem, File.ReadAllText(files.CaKeyPath));
        Assert.Equal(CertificateInspector.Sha256Hex(CertificateInspector.DerFromPem(Bundle.CaCertPem)), files.ReadCaSha256());
        Assert.Equal("trinity.actual.battle.net", CertificateInspector.LeafName(files.ReadServerCertificate()));

        using var key = RSA.Create();
        key.ImportFromPem(File.ReadAllText(files.ServerKeyPath));
        using var leaf = files.ReadServerCertificate();
        Assert.Equal(leaf.GetRSAPublicKey()!.ExportSubjectPublicKeyInfo(), key.ExportSubjectPublicKeyInfo());
        Assert.StartsWith("-----BEGIN PRIVATE KEY-----", File.ReadAllText(files.ServerKeyPath));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(files.CaKeyPath));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(files.ServerKeyPath));
        }
    }

    [Fact]
    public void ServerOnlyWriteKeepsTheCa()
    {
        using var dir = new TempDir();
        var files = new CertificateFiles(dir.Path);
        files.Write(Bundle);
        var renewed = CertificateGenerator.IssueServer(files.ReadCaPem(), File.ReadAllText(files.CaKeyPath), CertificateGenerator.DefaultPortal, DateTimeOffset.UtcNow);
        files.WriteServer(renewed);
        Assert.Equal(renewed.CertPem + Bundle.CaCertPem, File.ReadAllText(files.ChainPath));
        Assert.Equal(Bundle.CaCertPem, File.ReadAllText(files.CaCertPath));
    }

    [Fact]
    public void UnfinishedWriteIsNotComplete()
    {
        using var dir = new TempDir();
        var files = new CertificateFiles(dir.Path);
        files.Write(Bundle);
        File.Delete(files.ChainPath);
        Assert.False(files.Exists);
    }

    [OpenSslFact]
    public void OpenSslVerifiesTheServerCertificate()
    {
        using var dir = new TempDir();
        var files = new CertificateFiles(dir.Path);
        files.Write(Bundle);
        var server = dir.File("server.pem");
        File.WriteAllText(server, Bundle.ServerCertPem);

        var (code, output) = TestPki.RunOpenSsl("verify", "-CAfile", files.CaCertPath, "-purpose", "sslserver", "-verify_hostname", "trinity.actual.battle.net", server);
        Assert.True(code == 0, output);
        Assert.Contains("OK", output);

        // the chain file the servers read is accepted as well, with the CA taken from it
        var (chainCode, chainOutput) = TestPki.RunOpenSsl("verify", "-CAfile", files.CaCertPath, "-untrusted", files.ChainPath, "-purpose", "sslserver", server);
        Assert.True(chainCode == 0, chainOutput);
    }

    [OpenSslFact]
    public void OpenSslRefusesACertificateForAnotherName()
    {
        using var dir = new TempDir();
        var files = new CertificateFiles(dir.Path);
        files.Write(Bundle);
        var rogue = CertificateGenerator.IssueUnchecked(Bundle.CaCertPem, Bundle.CaKeyPem, "another.example.com", DateTimeOffset.UtcNow);
        var path = dir.File("rogue.pem");
        File.WriteAllText(path, rogue.CertPem);

        var (code, output) = TestPki.RunOpenSsl("verify", "-CAfile", files.CaCertPath, "-purpose", "sslserver", path);
        Assert.NotEqual(0, code);
        Assert.Contains("permitted subtree violation", output);
    }

    [OpenSslFact]
    public void OpenSslReadsTheFilesAndExtensions()
    {
        using var dir = new TempDir();
        var files = new CertificateFiles(dir.Path);
        files.Write(Bundle);

        var (_, ca) = TestPki.RunOpenSsl("x509", "-in", files.CaCertPath, "-noout", "-text");
        Assert.Contains("CA:TRUE", ca);
        Assert.Contains("Basic Constraints: critical", ca);
        Assert.Contains("Name Constraints: critical", ca);
        Assert.Contains("DNS:actual.battle.net", ca);
        Assert.Contains("Certificate Sign, CRL Sign", ca);
        Assert.Contains("Public-Key: (3072 bit)", ca);

        var (_, server) = TestPki.RunOpenSsl("x509", "-in", files.ChainPath, "-noout", "-text");
        Assert.Contains("DNS:trinity.actual.battle.net", server);
        Assert.Contains("TLS Web Server Authentication", server);
        Assert.Contains("Authority Key Identifier", server);
        Assert.Contains("Public-Key: (2048 bit)", server);

        // the private key is readable and belongs to the certificate
        var (keyCode, keyText) = TestPki.RunOpenSsl("pkey", "-in", files.ServerKeyPath, "-pubout");
        Assert.True(keyCode == 0, keyText);
        var (_, certKey) = TestPki.RunOpenSsl("x509", "-in", files.ChainPath, "-noout", "-pubkey");
        Assert.Equal(certKey.Trim(), keyText.Trim());
        var (caKeyCode, _) = TestPki.RunOpenSsl("pkey", "-in", files.CaKeyPath, "-noout");
        Assert.Equal(0, caKeyCode);
    }
}
