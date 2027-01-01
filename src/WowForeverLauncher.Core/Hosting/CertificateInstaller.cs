using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Hosting;

public static class CertificateInstaller
{
    /// <summary>Points bnetserver.conf at the generated files. Returns false when there is no bnetserver.conf in the server folder.</summary>
    public static bool PointServerAt(IConfEditor conf, string serverDir, CertificateFiles files)
    {
        var bnet = HostForOthers.BnetConf(serverDir);
        if (!File.Exists(bnet))
            return false;
        conf.Set(bnet, "CertificatesFile", $"\"{Path.GetFullPath(files.ChainPath)}\"");
        conf.Set(bnet, "PrivateKeyFile", $"\"{Path.GetFullPath(files.ServerKeyPath)}\"");
        return true;
    }
}
