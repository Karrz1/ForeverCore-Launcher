using System.Diagnostics;
using System.IO.Compression;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tests.Certificates;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class FriendKitTests
{
    private static FriendKitInfo Info(string address = "203.0.113.7", string? caPem = null) =>
        new("Pal's server", new ServerEntry { Name = "x", Address = address, RegionGroup = 8 }, caPem ?? TestPki.Bundle.CaCertPem);

    private static Dictionary<string, string> Unzip(FriendKitInfo info)
    {
        using var stream = new MemoryStream();
        FriendKit.Write(stream, info);
        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        return zip.Entries.ToDictionary(e => e.FullName, e => new StreamReader(e.Open()).ReadToEnd());
    }

    [Fact]
    public void HoldsTheCertificateReadmeAndScriptsButNeverAKey()
    {
        var files = Unzip(Info());
        Assert.Equal(["README.txt", "ca.pem", "join-server.bat", "join-server.ps1", "join-server.sh", "leave-server.bat", "leave-server.ps1", "leave-server.sh"],
            files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(TestPki.Bundle.CaCertPem, files["ca.pem"]);
        Assert.DoesNotContain(files.Values, t => t.Contains("PRIVATE KEY"));
        Assert.DoesNotContain(files.Keys, k => k.Contains(".key"));
    }

    [Fact]
    public void TextsCarryTheServerValues()
    {
        var files = Unzip(Info());
        var readme = files["README.txt"];
        Assert.Contains("203.0.113.7", readme);
        Assert.Contains("trinity.actual.battle.net", readme);
        Assert.Contains(ServerEntry.DefaultPublicKey, readme);
        Assert.Contains(CertificateInspector.Colons(CertificateInspector.Sha256Hex(CertificateInspector.DerFromPem(TestPki.Bundle.CaCertPem))), readme);
        Assert.Contains("1119", readme);
        Assert.Contains("8081", readme);
        Assert.Contains("8085", readme);
        Assert.Contains("\r\n", readme);

        var sha1 = CertificateInspector.Sha1Hex(CertificateInspector.DerFromPem(TestPki.Bundle.CaCertPem));
        Assert.Contains("'203.0.113.7'", files["join-server.ps1"]);
        Assert.Contains("'trinity.actual.battle.net'", files["join-server.ps1"]);
        Assert.Contains("certutil.exe -addstore -f Root", files["join-server.ps1"]);
        Assert.Contains($"certutil.exe -delstore Root {sha1}", files["leave-server.ps1"]);
        Assert.Contains("join-server.ps1", files["join-server.bat"]);
        Assert.Contains("ADDRESS='203.0.113.7'", files["join-server.sh"]);
        Assert.DoesNotContain("@@", string.Concat(files.Values));
        Assert.DoesNotMatch("(?i)wine|proton", string.Concat(files.Values));
    }

    [Fact]
    public void ShellScriptsAreValidAndExecutable()
    {
        var files = Unzip(Info("play.example.com"));
        using var dir = new TempDir();
        foreach (var name in new[] { "join-server.sh", "leave-server.sh" })
        {
            Assert.StartsWith("#!/bin/sh\n", files[name]);
            Assert.DoesNotContain("\r", files[name]);
            var path = dir.File(name);
            File.WriteAllText(path, files[name]);
            if (OperatingSystem.IsWindows())
                continue;
            using var process = Process.Start(new ProcessStartInfo("/bin/sh") { ArgumentList = { "-n", path }, RedirectStandardError = true, UseShellExecute = false })!;
            var errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, errors);
        }
        using var stream = new MemoryStream();
        FriendKit.Write(stream, Info());
        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        Assert.Equal(0x81ED, zip.GetEntry("join-server.sh")!.ExternalAttributes >>> 16);
    }

    [Fact]
    public void HostsEditingPartOfTheShellScriptKeepsOtherLines()
    {
        if (OperatingSystem.IsWindows())
            return;
        // run only the awk filter of the script on a sample file
        var script = Unzip(Info())["join-server.sh"];
        var start = script.IndexOf("hosts_without_portal()", StringComparison.Ordinal);
        var function = script[start..(script.IndexOf("\n}\n", start, StringComparison.Ordinal) + 3)].Replace("/etc/hosts", "\"$1\"");
        using var dir = new TempDir();
        var hosts = dir.File("hosts");
        File.WriteAllText(hosts, "127.0.0.1 localhost\n# 1.2.3.4 trinity.actual.battle.net\n5.6.7.8 Trinity.actual.battle.net # old\n9.9.9.9 other\n");
        var runner = dir.File("run.sh");
        File.WriteAllText(runner, "PORTAL=trinity.actual.battle.net\n" + function + "\nhosts_without_portal \"$1\"\n");
        using var process = Process.Start(new ProcessStartInfo("/bin/sh") { ArgumentList = { runner, hosts }, RedirectStandardOutput = true, UseShellExecute = false })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal("127.0.0.1 localhost\n# 1.2.3.4 trinity.actual.battle.net\n9.9.9.9 other\n", output);
    }

    [Fact]
    public void RefusesUnreachableAddressesAndUnsafeCertificates()
    {
        Assert.Throws<ArgumentException>(() => FriendKit.Write(new MemoryStream(), Info("127.0.0.1")));
        Assert.Throws<ArgumentException>(() => FriendKit.Write(new MemoryStream(), Info("localhost")));
        Assert.Throws<ArgumentException>(() => FriendKit.Write(new MemoryStream(), Info("a b'; rm -rf /")));
        Assert.Throws<ArgumentException>(() => FriendKit.Write(new MemoryStream(), Info(caPem: TestPki.SelfSignedCa("Open CA", null))));
        var bad = Info() with { Server = new ServerEntry { Address = "203.0.113.7", Portal = "example.com" } };
        Assert.Throws<ArgumentException>(() => FriendKit.Write(new MemoryStream(), bad));
    }

    [Fact]
    public void WritesAFile()
    {
        using var dir = new TempDir();
        var path = dir.File(FriendKit.FileName);
        FriendKit.WriteToFile(path, Info());
        using var zip = ZipFile.OpenRead(path);
        Assert.NotNull(zip.GetEntry("ca.pem"));
    }
}
