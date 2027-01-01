using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Hosting;

/// <param name="Server">What the friend's launcher needs: the address players reach this server at (not 127.0.0.1), portal, key, region group, ports.</param>
/// <param name="CaPem">The host's CA certificate. Never the key.</param>
public sealed record FriendKitInfo(string ServerName, ServerEntry Server, string CaPem);

/// <summary>
/// The zip a host hands to friends: the CA certificate, a README, and scripts that trust the certificate, point the portal name at the
/// host and check the ports (Windows: join-server.bat / leave-server.bat; Linux and macOS: join-server.sh / leave-server.sh, which use the
/// system certificate store, the System keychain on macOS).
/// </summary>
public static partial class FriendKit
{
    public const string FileName = "ForeverFriendKit.zip";

    [GeneratedRegex(@"^[A-Za-z0-9]([A-Za-z0-9.:-]{0,251}[A-Za-z0-9])?$")]
    private static partial Regex AddressPattern();

    public static void Write(Stream output, FriendKitInfo info)
    {
        var server = info.Server;
        if (server.IsLocal || !AddressPattern().IsMatch(server.Address))
            throw new ArgumentException($"Friends cannot reach this server at '{server.Address}'. Use a public, LAN or VPN address or name.", nameof(info));
        if (server.Validate() is { } problem)
            throw new ArgumentException(problem, nameof(info));
        using var ca = CertificateInspector.FromPem(info.CaPem);
        if (CertificateInspector.CheckCa(ca) is { } caProblem)
            throw new ArgumentException(caProblem, nameof(info));

        var values = new Dictionary<string, string>
        {
            ["ADDRESS"] = server.Address,
            ["PORTAL"] = server.Portal.ToLowerInvariant(),
            ["SHA1"] = CertificateInspector.Sha1Hex(ca.RawData),
            ["SHA16"] = CertificateInspector.Sha256Hex(ca.RawData)[..16].ToLowerInvariant(),
            ["SHA256"] = CertificateInspector.Colons(CertificateInspector.Sha256Hex(ca.RawData)),
            ["NAME"] = Regex.Replace(info.ServerName, @"[\r\n]+", " "),
            ["KEY"] = server.PublicKey.ToUpperInvariant(),
            ["GROUP"] = server.RegionGroup.ToString(),
            ["LOGIN"] = server.LoginPort.ToString(),
            ["REST"] = server.RestPort.ToString(),
            ["WORLD"] = server.WorldPort.ToString(),
            ["MARKER"] = HostsText.Marker,
        };

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        Add(zip, "ca.pem", info.CaPem.Replace("\r\n", "\n"));
        Add(zip, "README.txt", Fill(KitTexts.Readme, values), crlf: true);
        Add(zip, "join-server.ps1", Fill(KitTexts.JoinPowerShell, values), crlf: true);
        Add(zip, "leave-server.ps1", Fill(KitTexts.LeavePowerShell, values), crlf: true);
        Add(zip, "join-server.bat", Fill(KitTexts.JoinBatch, values), crlf: true);
        Add(zip, "leave-server.bat", Fill(KitTexts.LeaveBatch, values), crlf: true);
        Add(zip, "join-server.sh", Fill(KitTexts.JoinShell, values), executable: true);
        Add(zip, "leave-server.sh", Fill(KitTexts.LeaveShell, values), executable: true);
    }

    public static void WriteToFile(string path, FriendKitInfo info)
    {
        using var stream = new MemoryStream();
        Write(stream, info);
        File.WriteAllBytes(path, stream.ToArray());
    }

    private static string Fill(string template, Dictionary<string, string> values) =>
        Regex.Replace(template, "@@([A-Z0-9]+)@@", m => values[m.Groups[1].Value]);

    private static void Add(ZipArchive zip, string name, string text, bool crlf = false, bool executable = false)
    {
        // the texts are raw string literals: a Windows checkout (core.autocrlf) gives them \r\n, so the line ends are set here, not by git
        var lf = text.Replace("\r\n", "\n");
        var content = crlf ? lf.Replace("\n", "\r\n") : lf;
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = DateTimeOffset.Now;
        entry.ExternalAttributes = (executable ? 0x81ED : 0x81A4) << 16;
        using var stream = entry.Open();
        stream.Write(new UTF8Encoding(false).GetBytes(content));
    }
}
