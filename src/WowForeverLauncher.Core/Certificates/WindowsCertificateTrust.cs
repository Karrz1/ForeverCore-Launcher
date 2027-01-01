using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WowForeverLauncher.Core.Hosting;

namespace WowForeverLauncher.Core.Certificates;

/// <summary>
/// Windows: the machine's Trusted Root Certification Authorities store (LocalMachine\Root), which needs administrator rights. When the
/// launcher is not elevated, it starts itself again with the "runas" verb (one UAC prompt) and the arguments
/// <c>--trust-ca &lt;file&gt; &lt;sha256&gt;</c> / <c>--untrust-ca &lt;sha256&gt;</c>, handled by <see cref="ElevatedCommands"/>.
/// </summary>
public sealed class WindowsCertificateTrust(IElevatedRunner elevated) : ICertificateTrust
{
    public string Description => "the Windows Trusted Root Certification Authorities store (this PC)";

    public bool IsTrusted(string caPem) => IsInMachineRoot(CertificateInspector.Sha256Hex(CertificateInspector.DerFromPem(caPem)));

    public async Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default)
    {
        byte[] der;
        try
        {
            der = CertificateInspector.DerFromPem(caPem);
        }
        catch (CryptographicException)
        {
            return new TrustResult(TrustOutcome.Rejected, "This is not a certificate.");
        }
        if (CertificateInspector.CheckCa(der) is { } problem)
        {
            ElevationDiagnostics.Write($"Trust: certificate refused: {problem}");
            return new TrustResult(TrustOutcome.Rejected, problem);
        }
        var sha256 = CertificateInspector.Sha256Hex(der);
        ElevationDiagnostics.Write($"Trust: adding CA {sha256[..16]} to LocalMachine\\Root.");
        if (AddToMachineRoot(der) == ElevatedCommands.ExitOk)
        {
            ElevationDiagnostics.Write("Trust: added without asking (the launcher runs as administrator).");
            return TrustResult.Ok("The certificate is trusted on this PC.");
        }

        var file = Path.Combine(Path.GetTempPath(), $"wow-forever-{sha256[..16]}.cer");
        await File.WriteAllBytesAsync(file, der, cancel);
        try
        {
            var code = await elevated.RunAsync(["--trust-ca", file, sha256], cancel);
            if (code == ElevatedCommands.ExitDenied)
                return new TrustResult(TrustOutcome.NeedsElevation, "Windows asked for administrator rights and they were refused. The certificate was not trusted.");
            if (code != ElevatedCommands.ExitOk)
                ElevationDiagnostics.Write($"Trust: the administrator step ended with exit code {code} ({ElevatedCommands.Describe(code)}).");
        }
        finally
        {
            File.Delete(file);
        }
        var trusted = IsInMachineRoot(sha256);
        ElevationDiagnostics.Write(trusted ? "Trust: the CA is in LocalMachine\\Root." : "Trust: the CA is NOT in LocalMachine\\Root after the administrator step.");
        return trusted
            ? TrustResult.Ok("The certificate is trusted on this PC.")
            : new TrustResult(TrustOutcome.Failed, "The certificate could not be added to the Windows store.");
    }

    public async Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default)
    {
        var sha256 = CertificateInspector.Sha256Hex(CertificateInspector.DerFromPem(caPem));
        if (!IsInMachineRoot(sha256))
            return TrustResult.Ok("The certificate was not trusted.");
        if (RemoveFromMachineRoot(sha256) != ElevatedCommands.ExitOk)
        {
            var code = await elevated.RunAsync(["--untrust-ca", sha256], cancel);
            if (code == ElevatedCommands.ExitDenied)
                return new TrustResult(TrustOutcome.NeedsElevation, "Windows asked for administrator rights and they were refused. The certificate is still trusted.");
        }
        return IsInMachineRoot(sha256)
            ? new TrustResult(TrustOutcome.Failed, "The certificate could not be removed from the Windows store.")
            : TrustResult.Ok("The certificate was removed from the Windows store.");
    }

    public static bool IsInMachineRoot(string sha256)
    {
        try
        {
            using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            return store.Certificates.Any(c => CertificateInspector.Sha256Hex(c.RawData) == sha256.ToUpperInvariant());
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Adds the certificate to LocalMachine\Root; <see cref="ElevatedCommands.ExitOk"/> or <see cref="ElevatedCommands.ExitFailed"/>.</summary>
    public static int AddToMachineRoot(byte[] der)
    {
        try
        {
            using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);
            using var certificate = X509CertificateLoader.LoadCertificate(der);
            store.Add(certificate);
            return ElevatedCommands.ExitOk;
        }
        catch (Exception e) when (e is CryptographicException or UnauthorizedAccessException)
        {
            return ElevatedCommands.ExitFailed;
        }
    }

    /// <summary>Removes every certificate with this SHA-256 that is a CA limited to actual.battle.net.</summary>
    public static int RemoveFromMachineRoot(string sha256)
    {
        try
        {
            using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);
            var matches = store.Certificates.Where(c => CertificateInspector.Sha256Hex(c.RawData) == sha256.ToUpperInvariant() && CertificateInspector.CheckCa(c) is null).ToList();
            foreach (var certificate in matches)
                store.Remove(certificate);
            return ElevatedCommands.ExitOk;
        }
        catch (Exception e) when (e is CryptographicException or UnauthorizedAccessException)
        {
            return ElevatedCommands.ExitFailed;
        }
    }
}
