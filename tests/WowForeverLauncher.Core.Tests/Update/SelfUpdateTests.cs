using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WowForeverLauncher.Core.Update;

namespace WowForeverLauncher.Core.Tests.Update;

public class SelfUpdateTests
{
    private const string Exe = "forever-launcher-linux-x64";

    private static readonly RSA Key = RSA.Create(2048);
    private static readonly string PublicXml = Key.ToXmlString(false);

    private static byte[] Sign(byte[] data) => Key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

    private static string Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static JsonElement Release(params (string Name, string Url, string? Digest)[] assets)
    {
        var list = assets.Select(a => a.Digest is null
            ? (object)new { name = a.Name, browser_download_url = a.Url }
            : new { name = a.Name, browser_download_url = a.Url, digest = a.Digest });
        return JsonSerializer.SerializeToElement(new { tag_name = "v0.2.0", assets = list });
    }

    private sealed class Handler(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Asked.Add(url);
            return Task.FromResult(files.TryGetValue(url, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static string TempFolder() => Directory.CreateTempSubdirectory("fl-selfupdate-").FullName;

    [Fact]
    public void AssetNamesFollowPlatformAndArchitecture()
    {
        Assert.Equal("forever-launcher-linux-x64", SelfUpdate.AssetNameFor("linux", Architecture.X64));
        Assert.Equal("forever-launcher-win-arm64.exe", SelfUpdate.AssetNameFor("win", Architecture.Arm64));
        Assert.StartsWith("forever-launcher-", SelfUpdate.CurrentAssetName);
    }

    [Fact]
    public void ReleaseNeedsTheProgramAndItsSignature()
    {
        var update = SelfUpdate.FromRelease(Release((Exe, "https://x/exe", "sha256:ABCD"), (Exe + ".sig", "https://x/sig", null), (Exe + ".sha256", "https://x/sha", null)), "0.2.0", Exe)!;
        Assert.Equal("https://x/exe", update.ExeUrl);
        Assert.Equal("https://x/sig", update.SigUrl);
        Assert.Equal("https://x/sha", update.ShaUrl);
        Assert.Equal("abcd", update.Sha256);

        Assert.Null(SelfUpdate.FromRelease(Release((Exe, "https://x/exe", null)), "0.2.0", Exe)); // unsigned: never installed
        Assert.Null(SelfUpdate.FromRelease(Release((Exe + ".sig", "https://x/sig", null)), "0.2.0", Exe));
        Assert.Null(SelfUpdate.FromRelease(Release(("forever-launcher-win-x64.exe", "https://x/w", null), ("forever-launcher-win-x64.exe.sig", "https://x/ws", null)), "0.2.0", Exe));
        Assert.Null(SelfUpdate.FromRelease(JsonSerializer.SerializeToElement(new { tag_name = "v1" }), "1", Exe));
    }

    [Fact]
    public void ReleaseListUsesTheNewestFinalRelease()
    {
        var json = JsonSerializer.Serialize(new object[]
        {
            new { tag_name = "v0.3.0-rc", prerelease = true, assets = new[] { new { name = Exe, browser_download_url = "https://x/rc" } } },
            new { tag_name = "v0.2.0", assets = new[] { new { name = Exe, browser_download_url = "https://x/exe" }, new { name = Exe + ".sig", browser_download_url = "https://x/sig" } } },
        });
        var update = SelfUpdate.FromReleases(json, Exe)!;
        Assert.Equal("0.2.0", update.Tag);
        Assert.Equal("https://x/exe", update.ExeUrl);
        Assert.Null(SelfUpdate.FromReleases("[]", Exe));
        Assert.Null(SelfUpdate.FromReleases("not json", Exe));
    }

    [Fact]
    public void VerifyAcceptsOnlyTheRightSignatureOnTheRightData()
    {
        var data = Encoding.ASCII.GetBytes("launcher");
        var signature = Sign(data);
        Assert.True(SelfUpdate.Verify(data, signature, PublicXml));
        Assert.False(SelfUpdate.Verify(Encoding.ASCII.GetBytes("launcheR"), signature, PublicXml));
        Assert.False(SelfUpdate.Verify(data, signature[..^1], PublicXml));
        Assert.False(SelfUpdate.Verify(data, signature, "<not a key/>"));
        Assert.False(SelfUpdate.Verify(data, signature, SelfUpdate.ReleasePublicKey)); // another key
    }

    [Fact]
    public void AnyTrustedKeyIsEnoughAndTheBuiltInOneIsAlwaysTrusted()
    {
        var data = Encoding.ASCII.GetBytes("launcher");
        var signature = Sign(data);
        Assert.True(SelfUpdate.VerifyAny(data, signature, [SelfUpdate.ReleasePublicKey, PublicXml]));
        Assert.False(SelfUpdate.VerifyAny(data, signature, [SelfUpdate.ReleasePublicKey]));
        Assert.Equal(SelfUpdate.ReleasePublicKey, SelfUpdate.ReleasePublicKeys[0]);
        Assert.All(SelfUpdate.ReleasePublicKeys, key => Assert.DoesNotContain("<D>", key));
    }

    [Fact]
    public void TheShippedReleaseKeyIsAValidRsaKey()
    {
        using var rsa = RSA.Create();
        rsa.FromXmlString(SelfUpdate.ReleasePublicKey);
        Assert.Equal(3072, rsa.KeySize);
    }

    [Fact]
    public async Task NewerNeedsAShaThatDiffersFromThisProgram()
    {
        var dir = TempFolder();
        try
        {
            var program = Path.Combine(dir, "launcher");
            File.WriteAllBytes(program, [1, 2, 3]);
            var same = Hex([1, 2, 3]);
            using var http = new HttpClient(new Handler(new() { ["https://x/sha"] = Encoding.ASCII.GetBytes(Hex([9, 9]) + "  launcher\n"), ["https://x/same"] = Encoding.ASCII.GetBytes(same) }));

            Assert.False(await new SelfUpdate("1", "https://x/e", "https://x/s", sha256: same).IsNewerAsync(http, program));
            Assert.True(await new SelfUpdate("1", "https://x/e", "https://x/s", sha256: Hex([4])).IsNewerAsync(http, program));
            Assert.True(await new SelfUpdate("1", "https://x/e", "https://x/s", shaUrl: "https://x/sha").IsNewerAsync(http, program)); // from the .sha256 asset
            Assert.False(await new SelfUpdate("1", "https://x/e", "https://x/s", shaUrl: "https://x/same").IsNewerAsync(http, program));
            Assert.False(await new SelfUpdate("1", "https://x/e", "https://x/s").IsNewerAsync(http, program)); // no SHA: nothing is offered
            Assert.False(await new SelfUpdate("1", "https://x/e", "https://x/s", shaUrl: "https://x/missing").IsNewerAsync(http, program)); // 404
            Assert.False(await new SelfUpdate("1", "https://x/e", "https://x/s", sha256: "abc").IsNewerAsync(http, program)); // not 64 characters
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task DownloadChecksTheSignatureBeforeAnythingIsWritten()
    {
        var program = Encoding.ASCII.GetBytes("new launcher");
        var files = new Dictionary<string, byte[]> { ["https://x/e"] = program, ["https://x/s"] = Sign(program) };
        using var http = new HttpClient(new Handler(files));

        Assert.Equal(program, await new SelfUpdate("2", "https://x/e", "https://x/s", publicKeyXml: PublicXml).DownloadAsync(http));
        Assert.Equal(program, await new SelfUpdate("2", "https://x/e", "https://x/s", sha256: Hex(program), publicKeyXml: PublicXml).DownloadAsync(http));

        files["https://x/e"] = Encoding.ASCII.GetBytes("tampered");
        var bad = await Assert.ThrowsAsync<InvalidDataException>(() => new SelfUpdate("2", "https://x/e", "https://x/s", publicKeyXml: PublicXml).DownloadAsync(http));
        Assert.Contains("signature", bad.Message);

        files["https://x/e"] = program;
        var wrongSha = await Assert.ThrowsAsync<InvalidDataException>(() => new SelfUpdate("2", "https://x/e", "https://x/s", sha256: Hex([1]), publicKeyXml: PublicXml).DownloadAsync(http));
        Assert.Contains("SHA-256", wrongSha.Message);

        await Assert.ThrowsAsync<HttpRequestException>(() => new SelfUpdate("2", "https://x/none", "https://x/s", publicKeyXml: PublicXml).DownloadAsync(http));
    }

    [Fact]
    public void ReplaceMovesTheRunningProgramAsideAndLeavesNoNewFile()
    {
        var dir = TempFolder();
        try
        {
            var program = Path.Combine(dir, "launcher");
            File.WriteAllBytes(program, [1]);
            File.WriteAllBytes(program + ".old", [0]); // left by an earlier update
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            SelfUpdate.Replace(program, [7, 7]);

            Assert.Equal([7, 7], File.ReadAllBytes(program));
            Assert.Equal([1], File.ReadAllBytes(program + ".old"));
            Assert.False(File.Exists(program + ".new"));
            if (!OperatingSystem.IsWindows())
                Assert.True(File.GetUnixFileMode(program).HasFlag(UnixFileMode.UserExecute));

            SelfUpdate.DeleteLeftovers(program);
            Assert.False(File.Exists(program + ".old"));
            Assert.True(File.Exists(program));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ReplaceFailureKeepsTheOldProgram()
    {
        var dir = TempFolder();
        try
        {
            Assert.ThrowsAny<IOException>(() => SelfUpdate.Replace(Path.Combine(dir, "missing"), [1]));
            Assert.Empty(Directory.GetFiles(dir)); // no half-written .new
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task CheckFindsTheReleaseAndStaysQuietOffline()
    {
        var dir = TempFolder();
        try
        {
            var program = Path.Combine(dir, "launcher");
            File.WriteAllBytes(program, [1, 2, 3]);
            var newSha = Hex([4, 5, 6]);
            var exe = SelfUpdate.CurrentAssetName;
            var json = JsonSerializer.Serialize(new object[]
            {
                new { tag_name = "v0.2.0", assets = new object[]
                {
                    new { name = exe, browser_download_url = "https://x/e", digest = "sha256:" + newSha },
                    new { name = exe + ".sig", browser_download_url = "https://x/s" },
                } },
            });
            var feed = WowForeverLauncher.Core.News.ReleaseFeedClient.FeedUrl("o/r");
            using var http = new HttpClient(new Handler(new() { [feed] = Encoding.UTF8.GetBytes(json) }));
            var update = await SelfUpdate.CheckAsync(http, "o/r", program);
            Assert.Equal("0.2.0", update?.Tag);

            File.WriteAllBytes(program, [4, 5, 6]); // already the release's program
            Assert.Null(await SelfUpdate.CheckAsync(http, "o/r", program));
            Assert.Null(await SelfUpdate.CheckAsync(http, "o/other", program)); // 404
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ThePackageLauncherIsTheOneNamedLikeItNextToVersionJson()
    {
        var dir = TempFolder();
        try
        {
            var real = Path.Combine(dir, "WoWForeverLauncher.exe");
            var copy = Path.Combine(dir, "WoWForeverLauncher_new.exe");
            File.WriteAllBytes(real, [1]);
            File.WriteAllBytes(copy, [1]);
            Assert.False(SelfUpdate.IsPackageProgram(real)); // no version.json: a friend download or a loose program
            File.WriteAllText(Path.Combine(dir, "version.json"), "{\"version\": \"0.1.41.2\"}");
            Assert.True(SelfUpdate.IsPackageProgram(real));
            Assert.True(SelfUpdate.IsPackageProgram(Path.Combine(dir, "wowforeverlauncher.EXE")));
            Assert.False(SelfUpdate.IsPackageProgram(copy)); // renamed: the package update does not replace it
            Assert.False(SelfUpdate.IsPackageProgram(Path.Combine(dir, "sub", "WoWForeverLauncher.exe")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ProgramFolderOfAMacAppIsTheFolderHoldingTheApp()
    {
        var root = Path.Combine(Path.GetTempPath(), "pkg");
        var program = Path.Combine(root, "WoW Forever Launcher.app", "Contents", "MacOS", "WowForeverLauncher");
        Assert.Equal(root, SelfUpdate.ProgramFolder(program));
        Assert.Equal(root, SelfUpdate.ProgramFolder(Path.Combine(root, "WowForeverLauncher")));
        var notAnApp = Path.Combine(root, "MacOS", "WowForeverLauncher");
        Assert.Equal(Path.Combine(root, "MacOS"), SelfUpdate.ProgramFolder(notAnApp));
    }

    [Fact]
    public void OtherPackageProgramFindsTheRealLauncherBesideARenamedCopy()
    {
        var dir = TempFolder();
        try
        {
            var real = Path.Combine(dir, "WoWForeverLauncher.exe");
            var copy = Path.Combine(dir, "WoWForeverLauncher_new.exe");
            File.WriteAllBytes(copy, [1, 2, 3]);
            Assert.Null(SelfUpdate.OtherPackageProgram(copy, [])); // nothing beside it
            File.WriteAllBytes(real, [1, 2, 3]);
            Assert.Null(SelfUpdate.OtherPackageProgram(copy, [])); // the same build under another name
            File.WriteAllBytes(real, [4, 5, 6]);
            Assert.Equal(Path.GetFullPath(real), SelfUpdate.OtherPackageProgram(copy, [])); // own folder: no version.json needed
            Assert.Null(SelfUpdate.OtherPackageProgram(real, [dir])); // the real one is not "other" to itself
            File.WriteAllBytes(Path.Combine(dir, "WoWForeverLauncher.exe.new"), [7]);
            File.Delete(real);
            Assert.Null(SelfUpdate.OtherPackageProgram(copy, [])); // the update's .new waits for update-launcher.ps1
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void OtherPackageProgramInAnotherFolderNeedsItsVersionJson()
    {
        var dir = TempFolder();
        try
        {
            var game = Directory.CreateDirectory(Path.Combine(dir, "game")).FullName;
            var package = Directory.CreateDirectory(Path.Combine(dir, "package")).FullName;
            var copy = Path.Combine(game, "WoWForeverLauncher_new.exe");
            File.WriteAllBytes(copy, [1]);
            File.WriteAllBytes(Path.Combine(package, "WoWForeverLauncher.exe"), [2]);
            Assert.Null(SelfUpdate.OtherPackageProgram(copy, [package, null, ""]));
            File.WriteAllText(Path.Combine(package, "version.json"), "{\"version\": \"0.1.41.2\"}");
            Assert.Equal(Path.Combine(package, "WoWForeverLauncher.exe"), SelfUpdate.OtherPackageProgram(copy, [package]));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ShortHashIsTheFirstTwelveHexDigits()
    {
        var dir = TempFolder();
        try
        {
            var file = Path.Combine(dir, "p");
            File.WriteAllBytes(file, [1, 2, 3]);
            Assert.Equal(Hex([1, 2, 3])[..12], SelfUpdate.ShortHash(file));
            Assert.Equal("?", SelfUpdate.ShortHash(Path.Combine(dir, "missing")));
            Assert.Equal("?", SelfUpdate.ShortHash(null));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
