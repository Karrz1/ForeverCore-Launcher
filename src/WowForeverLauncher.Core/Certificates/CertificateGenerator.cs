using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Certificates;

public sealed record CertificateOptions
{
    public string Portal { get; init; } = CertificateGenerator.DefaultPortal;
    public string CaName { get; init; } = CertificateGenerator.DefaultCaName();
    /// <summary>Days the server certificate lasts.</summary>
    public int ValidDays { get; init; } = CertificateGenerator.ValidDays;
    /// <summary>Days the CA lasts; it may outlive the server certificates it signs.</summary>
    public int CaValidDays { get; init; } = CertificateGenerator.CaValidDays;
}

/// <summary>PEM texts of a CA and of a server certificate signed by it. Keys are PKCS#8.</summary>
public sealed record CertificateBundle(string CaCertPem, string CaKeyPem, string ServerCertPem, string ServerKeyPem)
{
    /// <summary>The file bnetserver reads as CertificatesFile: server certificate first, then the CA.</summary>
    public string ChainPem => ServerCertPem + CaCertPem;
}

/// <summary>
/// Makes the certificates the game client accepts: its own CA that may only vouch for names under actual.battle.net, and a server
/// certificate for the portal name. No openssl involved.
/// </summary>
public static class CertificateGenerator
{
    public const string Domain = "actual.battle.net";
    public const string DefaultPortal = "trinity.actual.battle.net";
    /// <summary>
    /// The server certificate lasts 395 days: browsers and system TLS stacks (Apple's above all) refuse one valid for more than
    /// <see cref="MaxServerDays"/>, and the start is set two days back, so 395 + 2 stays under the limit.
    /// </summary>
    public const int ValidDays = 395;
    public const int CaValidDays = 825;
    /// <summary>The longest span (NotBefore to NotAfter) of a server certificate that clients accept.</summary>
    public const int MaxServerDays = 398;
    private const string NameConstraintsOid = "2.5.29.30";
    private static readonly Regex PortalPattern = new(@"^[a-z0-9-]+(\.[a-z0-9-]+)*\.actual\.battle\.net$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"WoW Forever Local CA &lt;machine&gt; &lt;date&gt;": every install makes its own CA, the tag keeps two of them apart on one PC.</summary>
    public static string DefaultCaName(DateTimeOffset? now = null)
    {
        var machine = new string(Environment.MachineName.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').ToArray());
        return $"WoW Forever Local CA {machine} {(now ?? DateTimeOffset.Now):yyyy-MM-dd}".Replace("  ", " ");
    }

    public static bool IsValidPortal(string portal) => PortalPattern.IsMatch(portal);

    public static CertificateBundle Create(CertificateOptions options, DateTimeOffset now)
    {
        RequirePortal(options.Portal);
        var notBefore = now.AddDays(-2);   // a PC whose clock is up to two days behind still takes it (assistof, GitHub #11: NotTimeValid on a LAN)
        var notAfter = now.AddDays(options.CaValidDays);

        using var caKey = RSA.Create(3072);
        var caRequest = new CertificateRequest(new X500DistinguishedName($"CN={Escape(options.CaName)}"), caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        caRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caRequest.PublicKey, false));
        caRequest.CertificateExtensions.Add(PermittedNamesExtension(Domain));
        using var ca = caRequest.CreateSelfSigned(notBefore, notAfter);

        var caCertPem = ca.ExportCertificatePem() + "\n";
        var caKeyPem = caKey.ExportPkcs8PrivateKeyPem() + "\n";
        var server = IssueServer(caCertPem, caKeyPem, options.Portal, now, options.ValidDays);
        return new CertificateBundle(caCertPem, caKeyPem, server.CertPem, server.KeyPem);
    }

    public sealed record ServerCertificate(string CertPem, string KeyPem);

    /// <summary>A new server certificate (and key) under an existing CA: friends who trust the CA keep trusting it.</summary>
    public static ServerCertificate IssueServer(string caCertPem, string caKeyPem, string portal, DateTimeOffset now, int validDays = ValidDays)
    {
        RequirePortal(portal);
        using var ca = X509Certificate2.CreateFromPem(caCertPem);
        using var caKey = RSA.Create();
        caKey.ImportFromPem(caKeyPem);
        if (!ca.GetRSAPublicKey()!.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(caKey.ExportSubjectPublicKeyInfo()))
            throw new CryptographicException("The CA key does not belong to the CA certificate.");

        var notBefore = now.AddDays(-2);   // a PC whose clock is up to two days behind still takes it (assistof, GitHub #11: NotTimeValid on a LAN)
        var notAfter = now.AddDays(validDays);
        if (new DateTimeOffset(ca.NotAfter) <= now)
            throw new CryptographicException("The CA certificate has expired: make a new CA.");
        if (notAfter > ca.NotAfter)
            notAfter = new DateTimeOffset(ca.NotAfter);

        using var serverKey = RSA.Create(2048);
        var request = new CertificateRequest(new X500DistinguishedName($"CN={portal}"), serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(portal);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));

        var serial = new byte[16];
        RandomNumberGenerator.Fill(serial);
        serial[0] &= 0x7F;
        serial[0] |= 0x01;
        using var signed = request.Create(ca.SubjectName, X509SignatureGenerator.CreateForRSA(caKey, RSASignaturePadding.Pkcs1), notBefore, notAfter, serial);
        return new ServerCertificate(signed.ExportCertificatePem() + "\n", serverKey.ExportPkcs8PrivateKeyPem() + "\n");
    }

    /// <summary>
    /// A server certificate for another name under the same domain, signed by <paramref name="caKeyPem"/>. Only the tests need it: the
    /// name constraint must stop such a certificate from verifying when its name lies outside the CA's domain.
    /// </summary>
    internal static ServerCertificate IssueUnchecked(string caCertPem, string caKeyPem, string dnsName, DateTimeOffset now)
    {
        using var ca = X509Certificate2.CreateFromPem(caCertPem);
        using var caKey = RSA.Create();
        caKey.ImportFromPem(caKeyPem);
        using var serverKey = RSA.Create(2048);
        var request = new CertificateRequest(new X500DistinguishedName($"CN={dnsName}"), serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(dnsName);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));
        var serial = new byte[16];
        RandomNumberGenerator.Fill(serial);
        serial[0] &= 0x7F;
        serial[0] |= 0x01;
        using var signed = request.Create(ca.SubjectName, X509SignatureGenerator.CreateForRSA(caKey, RSASignaturePadding.Pkcs1), now.AddDays(-1), now.AddDays(30), serial);
        return new ServerCertificate(signed.ExportCertificatePem() + "\n", serverKey.ExportPkcs8PrivateKeyPem() + "\n");
    }

    /// <summary>NameConstraints ::= SEQUENCE { permittedSubtrees [0] { GeneralSubtree { dNSName [2] domain } } }, marked critical.</summary>
    internal static X509Extension PermittedNamesExtension(string domain)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        using (writer.PushSequence())
            writer.WriteCharacterString(UniversalTagNumber.IA5String, domain, new Asn1Tag(TagClass.ContextSpecific, 2));
        return new X509Extension(new Oid(NameConstraintsOid), writer.Encode(), true);
    }

    private static void RequirePortal(string portal)
    {
        if (!IsValidPortal(portal))
            throw new ArgumentException($"The portal name must end in .{Domain}: {portal}", nameof(portal));
    }

    private static string Escape(string name) => Regex.Replace(name, @"([,+""\\<>;=#])", "\\$1");
}
