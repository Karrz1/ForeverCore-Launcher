using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace WowForeverLauncher.Core.Certificates;

public enum ChainVerdict
{
    /// <summary>The certificate chains to the CA and its name is allowed by the CA's constraints.</summary>
    Trusted,
    Expired,
    Untrusted,
}

/// <summary>Reads and checks certificates. Most checks exist so the launcher never trusts a CA that could vouch for other websites.</summary>
public static class CertificateInspector
{
    private const string BasicConstraintsOid = "2.5.29.19";
    private const string NameConstraintsOid = "2.5.29.30";

    public static string Sha256Hex(ReadOnlySpan<byte> der) => Convert.ToHexString(SHA256.HashData(der));

    /// <summary>The SHA-1 "thumbprint" Windows files a certificate under.</summary>
    public static string Sha1Hex(ReadOnlySpan<byte> der) => Convert.ToHexString(SHA1.HashData(der));

    /// <summary>"AB:CD:..." in groups of two, for showing a fingerprint to a person.</summary>
    public static string Colons(string hex) => string.Join(':', Enumerable.Range(0, hex.Length / 2).Select(i => hex.Substring(i * 2, 2)));

    public static X509Certificate2 FromPem(string pem) => X509Certificate2.CreateFromPem(pem);

    public static byte[] DerFromPem(string pem)
    {
        using var certificate = FromPem(pem);
        return certificate.RawData;
    }

    public static string PemFromDer(byte[] der) => PemEncoding.WriteString("CERTIFICATE", der) + "\n";

    /// <summary>Null when the certificate is a CA limited (critical name constraint) to actual.battle.net; else why it must not be trusted.</summary>
    public static string? CheckCa(X509Certificate2 certificate)
    {
        var isCa = false;
        var limited = false;
        foreach (var extension in certificate.Extensions)
        {
            if (extension.Oid?.Value == BasicConstraintsOid)
                isCa = new X509BasicConstraintsExtension(extension, extension.Critical).CertificateAuthority;
            else if (extension.Oid?.Value == NameConstraintsOid)
                limited = extension.Critical && OnlyOurDomain(extension.RawData);
        }
        if (!isCa)
            return "This certificate is not a certificate authority.";
        if (!limited)
            return $"This certificate authority is not limited to names under {CertificateGenerator.Domain}, so it could vouch for any website. It is refused.";
        return null;
    }

    public static string? CheckCa(byte[] der)
    {
        try
        {
            using var certificate = X509CertificateLoader.LoadCertificate(der);
            return CheckCa(certificate);
        }
        catch (CryptographicException)
        {
            return "This is not a certificate.";
        }
    }

    /// <summary>True when the name constraints permit only actual.battle.net or names under it and exclude nothing relevant.</summary>
    public static bool OnlyOurDomain(byte[] nameConstraints)
    {
        try
        {
            var reader = new AsnReader(nameConstraints, AsnEncodingRules.DER);
            var constraints = reader.ReadSequence();
            reader.ThrowIfNotEmpty();
            var permittedTag = new Asn1Tag(TagClass.ContextSpecific, 0);
            var excludedTag = new Asn1Tag(TagClass.ContextSpecific, 1);
            var dnsTag = new Asn1Tag(TagClass.ContextSpecific, 2);
            var permitted = false;
            while (constraints.HasData)
            {
                if (constraints.PeekTag().HasSameClassAndValue(excludedTag))
                {
                    constraints.ReadSequence(excludedTag);
                    continue;
                }
                var subtrees = constraints.ReadSequence(permittedTag);
                permitted = true;
                var count = 0;
                while (subtrees.HasData)
                {
                    var subtree = subtrees.ReadSequence();
                    var name = subtree.ReadCharacterString(UniversalTagNumber.IA5String, dnsTag).ToLowerInvariant().TrimStart('.');
                    if (name != CertificateGenerator.Domain && !name.EndsWith("." + CertificateGenerator.Domain, StringComparison.Ordinal))
                        return false;
                    count++;
                }
                if (count == 0)
                    return false;
            }
            return permitted;
        }
        catch (Exception e) when (e is AsnContentException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The server name of a leaf certificate (SAN, else common name) when it lies under actual.battle.net.</summary>
    public static string? LeafName(X509Certificate2 leaf)
    {
        var name = leaf.GetNameInfo(X509NameType.DnsName, false);
        if (string.IsNullOrEmpty(name))
            name = leaf.GetNameInfo(X509NameType.SimpleName, false);
        name = (name ?? "").ToLowerInvariant();
        return CertificateGenerator.IsValidPortal(name) ? name : null;
    }

    /// <summary>
    /// Builds the chain of <paramref name="leaf"/> with only <paramref name="ca"/> as trusted root (the operating system's roots are
    /// not consulted), so signature, validity dates and the CA's name constraints are all checked.
    /// </summary>
    public static ChainVerdict VerifyAgainst(X509Certificate2 leaf, X509Certificate2 ca, DateTimeOffset? at = null)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        if (at is { } time)
            chain.ChainPolicy.VerificationTime = time.UtcDateTime;
        if (chain.Build(leaf))
            return ChainVerdict.Trusted;
        var onlyTime = chain.ChainStatus.Length > 0 && chain.ChainStatus.All(s => s.Status is X509ChainStatusFlags.NotTimeValid or X509ChainStatusFlags.NotTimeNested);
        return onlyTime ? ChainVerdict.Expired : ChainVerdict.Untrusted;
    }

    public static bool SignedBy(X509Certificate2 leaf, X509Certificate2 ca)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreNotTimeValid | X509VerificationFlags.IgnoreNotTimeNested;
        return chain.Build(leaf) && chain.ChainElements.Count >= 2 && chain.ChainElements[^1].Certificate.RawData.AsSpan().SequenceEqual(ca.RawData);
    }

    public static string Describe(X509Certificate2 certificate)
    {
        var text = new StringBuilder();
        text.Append(certificate.GetNameInfo(X509NameType.SimpleName, false)).Append(", SHA-256 ").Append(Colons(Sha256Hex(certificate.RawData)));
        return text.ToString();
    }
}
