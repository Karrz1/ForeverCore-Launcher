using System.Diagnostics;
using System.IO.Compression;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tests.Certificates;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class MacFriendKitTests
{
    private static Dictionary<string, string> Kit()
    {
        var info = new FriendKitInfo("Pal's server", new ServerEntry { Name = "x", Address = "203.0.113.7", RegionGroup = 8 }, TestPki.Bundle.CaCertPem);
        using var stream = new MemoryStream();
        FriendKit.Write(stream, info);
        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        return zip.Entries.ToDictionary(e => e.FullName, e => new StreamReader(e.Open()).ReadToEnd());
    }

    [Fact]
    public void TheShellScriptsTrustTheCaInTheSystemKeychainOnMac()
    {
        var files = Kit();
        var sha1 = CertificateInspector.Sha1Hex(CertificateInspector.DerFromPem(TestPki.Bundle.CaCertPem));
        foreach (var name in new[] { "join-server.sh", "leave-server.sh" })
        {
            Assert.Contains("[ \"$(uname -s)\" = Darwin ]", files[name]);
            Assert.Contains("/usr/bin/security add-trusted-cert -d -r trustRoot -k /Library/Keychains/System.keychain \"$HERE/ca.pem\"", files[name]);
            Assert.Contains("/usr/bin/security remove-trusted-cert -d \"$HERE/ca.pem\"", files[name]);
            Assert.Contains($"/usr/bin/security delete-certificate -Z {sha1} /Library/Keychains/System.keychain", files[name]);
        }
    }

    [Fact]
    public void TheHostsStepClearsTheMacDnsCacheAndResolvesNamesWithoutGetent()
    {
        var files = Kit();
        Assert.Contains("dscacheutil -flushcache; $ASROOT killall -HUP mDNSResponder", files["join-server.sh"]);
        Assert.Contains("dscacheutil -q host -a name \"$ADDRESS\"", files["join-server.sh"]);
        Assert.Contains("command -v getent", files["join-server.sh"]);
    }

    [Fact]
    public void TheReadmeNamesMacOs()
    {
        var readme = Kit()["README.txt"];
        Assert.Contains("macOS:", readme);
        Assert.Contains("security add-trusted-cert", readme);
        Assert.Contains("/etc/hosts", readme);
        Assert.DoesNotMatch("(?i)wine|proton", readme);
    }

    [Fact]
    public void TheShellScriptsParseOnThisSystem()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var dir = new TempDir();
        foreach (var (name, text) in Kit().Where(f => f.Key.EndsWith(".sh")))
        {
            var path = dir.File(name);
            File.WriteAllText(path, text);
            var info = new ProcessStartInfo("/bin/sh") { ArgumentList = { "-n", path }, RedirectStandardError = true, UseShellExecute = false };
            using var process = Process.Start(info)!;
            var errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, errors);
        }
    }

    [Fact]
    public void TheDnsLookupBranchFindsAnAddressOnMac()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        // the branch of join-server.sh that turns a name into an address when there is no getent
        using var process = Process.Start(new ProcessStartInfo("/bin/sh")
        {
            ArgumentList = { "-c", "dscacheutil -q host -a name localhost | awk '/^ip_address:/ { print $2; exit }'" },
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Assert.Contains(output, new[] { "127.0.0.1", "::1" });
    }
}
