using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using WowForeverLauncher.Core.Hosting;

namespace WowForeverLauncher.Core.Certificates;

/// <summary>
/// macOS: the System keychain with an administrator trust setting for the CA, which every program that uses the system's trust sees: the native
/// macOS client (assumed to validate through the system's trust, not verified against a real login) and a Wine build that reads the Keychain. Changing it needs root: one <c>osascript ... with administrator privileges</c> command, so there is one
/// password dialog. The CA goes in with <c>security add-trusted-cert -d -r trustRoot -k /Library/Keychains/System.keychain</c> and comes out with
/// <c>security remove-trusted-cert -d</c> and <c>security delete-certificate -Z</c>. The CA file the elevated command reads is checked against its
/// SHA-256 first (<see cref="MacAdministrator.VerifiedCopy"/>), so only the certificate this class checked can be trusted.
/// </summary>
public sealed class MacKeychainTrust(ICommandRunner runner, string keychain = MacKeychainTrust.SystemKeychain, string? tempFolder = null) : ICertificateTrust
{
    public const string SystemKeychain = "/Library/Keychains/System.keychain";
    private const string Security = "/usr/bin/security";

    // Arguments after the verified copy: $3 keychain, $4 SHA-1 of the certificate (what delete-certificate -Z takes).
    private const string AddScript = MacAdministrator.VerifiedCopy + "/usr/bin/security add-trusted-cert -d -r trustRoot -k \"$3\" \"$d/in\"";
    private const string RemoveScript = MacAdministrator.VerifiedCopy +
        "/usr/bin/security remove-trusted-cert -d \"$d/in\" || true; /usr/bin/security delete-certificate -Z \"$4\" \"$3\"";

    public string Description => "the macOS System keychain of this Mac";

    public bool IsTrusted(string caPem)
    {
        byte[] der;
        try
        {
            der = CertificateInspector.DerFromPem(caPem);
        }
        catch (CryptographicException)
        {
            return false;
        }
        // Task.Run: the caller may be on a UI thread that the runner's continuations would need.
        return Task.Run(() => IsTrustedAsync(der)).GetAwaiter().GetResult();
    }

    private async Task<bool> IsTrustedAsync(byte[] der)
    {
        if (!await InKeychainAsync(der))
            return false;
        // In the keychain is not enough: the administrator trust setting is what makes the system accept it.
        var file = StageFile(der);
        try
        {
            return (await runner.RunAsync([Security, "verify-cert", "-c", file.Path], null)).ExitCode == 0;
        }
        finally
        {
            File.Delete(file.Path);
        }
    }

    /// <summary>True when the PEM blocks in the output of <c>security find-certificate -a -p</c> include this certificate.</summary>
    internal static bool ContainsCertificate(string findOutput, byte[] der)
    {
        var rest = findOutput.AsSpan();
        while (PemEncoding.TryFind(rest, out var fields))
        {
            if (rest[fields.Label].SequenceEqual("CERTIFICATE"))
            {
                try
                {
                    if (Convert.FromBase64String(rest[fields.Base64Data].ToString()).AsSpan().SequenceEqual(der))
                        return true;
                }
                catch (FormatException)
                {
                }
            }
            rest = rest[fields.Location.End..];
        }
        return false;
    }

    public Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default) => EditAsync(caPem, add: true, cancel);

    public Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default) => EditAsync(caPem, add: false, cancel);

    private async Task<TrustResult> EditAsync(string caPem, bool add, CancellationToken cancel)
    {
        byte[] der;
        try
        {
            using var certificate = X509Certificate2.CreateFromPem(caPem);
            der = certificate.RawData;
            if (CertificateInspector.CheckCa(certificate) is { } problem)
                return new TrustResult(TrustOutcome.Rejected, problem);
        }
        catch (CryptographicException)
        {
            return new TrustResult(TrustOutcome.Rejected, "This is not a certificate.");
        }
        if (!add && !await InKeychainAsync(der))
            return TrustResult.Ok("The certificate was not trusted.");

        var file = StageFile(der);
        try
        {
            var run = await MacAdministrator.RunAsync(runner,
                ["/bin/sh", "-c", add ? AddScript : RemoveScript, "sh", file.Path, file.Sha256, keychain, CertificateInspector.Sha1Hex(der)], cancel);
            return run.Outcome switch
            {
                MacRunOutcome.Ok => TrustResult.Ok(add ? "The certificate is trusted by this Mac." : "The certificate was removed from the System keychain."),
                MacRunOutcome.Cancelled => new TrustResult(TrustOutcome.NeedsElevation, "The administrator password was cancelled or refused. The System keychain was not changed."),
                _ when run.ExitCode == 127 => new TrustResult(TrustOutcome.NeedsElevation, $"{MacAdministrator.Osascript} could not be started, so the launcher cannot ask for the administrator password. Add the certificate to the System keychain by hand (Keychain Access, then set it to Always Trust)."),
                _ when run.ExitCode == MacAdministrator.ExitFileChanged => new TrustResult(TrustOutcome.Failed, "The certificate file changed while the password was asked for, so nothing was trusted. Try again."),
                _ => new TrustResult(TrustOutcome.Failed, $"The security tool failed (exit {run.ExitCode}): {run.Message}"),
            };
        }
        finally
        {
            File.Delete(file.Path);
        }
    }

    private async Task<bool> InKeychainAsync(byte[] der)
    {
        var listing = await runner.RunAsync([Security, "find-certificate", "-a", "-Z", "-p", keychain], null);
        return listing.ExitCode == 0 && ContainsCertificate(listing.Output, der);
    }

    /// <summary>Writes the certificate as a PEM file in the user's own temporary folder; the SHA-256 is that of exactly these bytes.</summary>
    private (string Path, string Sha256) StageFile(byte[] der)
    {
        var bytes = Encoding.ASCII.GetBytes(CertificateInspector.PemFromDer(der));
        var path = Path.Combine(tempFolder ?? Path.GetTempPath(), $"wow-forever-{CertificateInspector.Sha256Hex(der)[..16].ToLowerInvariant()}.pem");
        File.WriteAllBytes(path, bytes);
        return (path, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }
}
