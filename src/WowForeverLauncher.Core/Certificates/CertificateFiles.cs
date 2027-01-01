using System.Security.Cryptography.X509Certificates;

namespace WowForeverLauncher.Core.Certificates;

/// <summary>The four files of a server's certificate folder, named as the servers expect them.</summary>
public sealed class CertificateFiles(string directory)
{
    public const string ChainName = "chain.pem";
    public const string ServerKeyName = "server.key";
    public const string CaCertName = "ca.pem";
    public const string CaKeyName = "ca.key";

    public string Directory { get; } = directory;
    public string ChainPath => Path.Combine(Directory, ChainName);
    public string ServerKeyPath => Path.Combine(Directory, ServerKeyName);
    public string CaCertPath => Path.Combine(Directory, CaCertName);
    public string CaKeyPath => Path.Combine(Directory, CaKeyName);

    /// <summary>All four files are there (chain.pem is written last, so a half-finished earlier try does not count).</summary>
    public bool Exists => File.Exists(ChainPath) && File.Exists(ServerKeyPath) && File.Exists(CaCertPath) && File.Exists(CaKeyPath);

    public string ReadCaPem() => File.ReadAllText(CaCertPath);

    public byte[] ReadCaDer() => CertificateInspector.DerFromPem(ReadCaPem());

    public string ReadCaSha256() => CertificateInspector.Sha256Hex(ReadCaDer());

    /// <summary>The leaf certificate in chain.pem (the first one).</summary>
    public X509Certificate2 ReadServerCertificate() => X509Certificate2.CreateFromPem(File.ReadAllText(ChainPath));

    /// <summary>Replaces the files. Keys are readable by the owner only; chain.pem goes last.</summary>
    public void Write(CertificateBundle bundle)
    {
        System.IO.Directory.CreateDirectory(Directory);
        foreach (var path in new[] { ChainPath, ServerKeyPath, CaCertPath, CaKeyPath })
            File.Delete(path);
        WriteFile(CaKeyPath, bundle.CaKeyPem, secret: true);
        WriteFile(CaCertPath, bundle.CaCertPem, secret: false);
        WriteFile(ServerKeyPath, bundle.ServerKeyPem, secret: true);
        WriteFile(ChainPath, bundle.ChainPem, secret: false);
    }

    /// <summary>Replaces only the server certificate and key (a renewal under the same CA).</summary>
    public void WriteServer(CertificateGenerator.ServerCertificate server)
    {
        WriteFile(ServerKeyPath, server.KeyPem, secret: true);
        WriteFile(ChainPath, server.CertPem + ReadCaPem(), secret: false);
    }

    private static void WriteFile(string path, string text, bool secret)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temp, secret ? UnixFileMode.UserRead | UnixFileMode.UserWrite : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        File.Move(temp, path, overwrite: true);
    }
}
