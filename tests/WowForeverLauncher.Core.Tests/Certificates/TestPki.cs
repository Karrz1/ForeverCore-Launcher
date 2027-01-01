using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Tests.Certificates;

internal static class TestPki
{
    /// <summary>
    /// RSA-3072 generation is slow; every test shares these. Each run's CAs get names of their own: a run's CA that ends up in a Windows
    /// store (the user's CA store, see FakeLoginServer) can then never be mixed up with another run's CA of the same name. 53 runs' "CN=Test CA"
    /// in the test PC's user CA store made Windows' chain building fail outright ("An unknown chain building error occurred").
    /// </summary>
    private static readonly string RunId = Guid.NewGuid().ToString("N")[..8];

    public static CertificateBundle Bundle { get; } = CertificateGenerator.Create(new CertificateOptions { CaName = $"Test CA {RunId}" }, DateTimeOffset.UtcNow);
    public static CertificateBundle Other { get; } = CertificateGenerator.Create(new CertificateOptions { CaName = $"Other CA {RunId}" }, DateTimeOffset.UtcNow);

    /// <summary>
    /// The server certificate with its key, usable by SslStream as a server. On Windows SChannel cannot sign with the ephemeral key
    /// CreateFromPem gives (the handshake just ends), so there it goes through a PKCS#12 export and import first.
    /// </summary>
    public static X509Certificate2 ServerCertificate(CertificateBundle bundle)
    {
        var pem = X509Certificate2.CreateFromPem(bundle.ServerCertPem, bundle.ServerKeyPem);
        if (!OperatingSystem.IsWindows())
            return pem;
        using (pem)
            return X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null);
    }

    /// <summary>A self-signed CA with the given extensions, for checks that must refuse it.</summary>
    public static string SelfSignedCa(string name, X509Extension? nameConstraints)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        if (nameConstraints is not null)
            request.CertificateExtensions.Add(nameConstraints);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return certificate.ExportCertificatePem() + "\n";
    }

    public static bool OpenSslExists { get; } = RunOpenSsl("version").ExitCode == 0;

    public static (int ExitCode, string Output) RunOpenSsl(params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo("openssl") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in args)
                info.ArgumentList.Add(argument);
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (-1, "openssl not found");
        }
    }
}

/// <summary>A test that needs the openssl program; it is skipped (reported as skipped) where there is none.</summary>
public sealed class OpenSslFactAttribute : FactAttribute
{
    public OpenSslFactAttribute()
    {
        if (!TestPki.OpenSslExists)
            Skip = "openssl is not installed";
    }
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("forever-tests-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            if (!OperatingSystem.IsWindows())
                // a symbolic link is skipped: setting its mode sets the target's, and StubSystem links the real /usr/bin tools here,
                // so a test run as root left cat, chmod, mkdir, mktemp and rm without their execute bit
                foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                    if (new FileInfo(file).LinkTarget is null)
                        System.IO.File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Directory.Delete(Path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

internal static class Unix
{
    public static void Mode(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, mode);
    }
}
