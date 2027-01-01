using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class TortoiseBetaTests
{
    private const string Zip = "https://github.com/x/y/releases/download/tortoisebots-0.0.1-beta/WoWForever-0.1.42-tortoisebots-beta-win64.zip";

    private static string Feed(string tag, bool withSha = true, bool draft = false, string zipUrl = Zip) => $$"""
        [
          { "tag_name": "v0.1.42", "prerelease": false, "assets": [ { "name": "WoWForever-0.1.42-win64.zip", "browser_download_url": "https://e.test/a.zip" } ] },
          { "tag_name": "{{tag}}", "prerelease": true, "draft": {{(draft ? "true" : "false")}}, "assets": [
              { "name": "WoWForever-0.1.42-tortoisebots-beta-win64.zip", "size": 1234, "browser_download_url": "{{zipUrl}}" }
              {{(withSha ? $", {{ \"name\": \"WoWForever-0.1.42-tortoisebots-beta-win64.zip.sha256\", \"browser_download_url\": \"{zipUrl}.sha256\" }}" : "")}}
          ] }
        ]
        """;

    [Fact]
    public void Picks_the_beta_release_and_skips_the_normal_one()
    {
        var release = TortoiseBeta.Pick(Feed("tortoisebots-0.0.1-beta"));
        Assert.NotNull(release);
        Assert.Equal("tortoisebots-0.0.1-beta", release.Tag);
        Assert.Equal(Zip, release.Zip.ToString());
        Assert.Equal(Zip + ".sha256", release.Sha256.ToString());
        Assert.Equal(1234, release.Size);
    }

    [Theory]
    [InlineData("v0.1.42-beta", true, false, Zip)]                         // not a beta tag
    [InlineData("tortoisebots-0.0.1-beta", false, false, Zip)]             // no checksum
    [InlineData("tortoisebots-0.0.1-beta", true, true, Zip)]               // a draft
    [InlineData("tortoisebots-0.0.1-beta", true, false, "http://e.test/WoWForever-tortoisebots-beta-win64.zip")]   // not https
    public void Finds_no_beta(string tag, bool withSha, bool draft, string zipUrl)
        => Assert.Null(TortoiseBeta.Pick(Feed(tag, withSha, draft, zipUrl)));

    [Fact]
    public void Bad_json_is_no_beta() => Assert.Null(TortoiseBeta.Pick("{ not json"));

    [Fact]
    public void The_beta_folder_sits_beside_the_package()
    {
        var main = Path.Combine(Path.GetTempPath(), "WoW Forever");
        Assert.Equal(Path.Combine(Path.GetTempPath(), "WoW Forever-TortoiseBots-beta"), TortoiseBeta.BetaRoot(main + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void The_beta_folder_name_adds_no_space()
    {
        var main = Path.Combine(Path.GetTempPath(), "WoWForever");
        Assert.True(WowForeverLauncher.Core.Setup.PackageCheck.PathUsable(TortoiseBeta.BetaRoot(main)) || !WowForeverLauncher.Core.Setup.PackageCheck.PathUsable(main));
        Assert.DoesNotContain(' ', TortoiseBeta.FolderSuffix);
    }

    [Fact]
    public void A_legacy_folder_never_installed_moves_to_the_new_name_and_an_installed_one_stays()
    {
        var dir = Directory.CreateTempSubdirectory("tbleg").FullName;
        try
        {
            var main = Path.Combine(dir, "WoWForever");
            Directory.CreateDirectory(main);
            var legacy = main + TortoiseBeta.LegacyFolderSuffix;
            Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(legacy, TortoiseBeta.MarkerFile), "beta");
            Assert.Equal(TortoiseBeta.BetaRoot(main), TortoiseBeta.Folder(main));
            Assert.False(Directory.Exists(legacy));
            Assert.True(TortoiseBeta.IsBeta(TortoiseBeta.BetaRoot(main)));

            Directory.Delete(TortoiseBeta.BetaRoot(main), true);
            Assert.Equal(TortoiseBeta.BetaRoot(main), TortoiseBeta.Folder(main));   // nothing there: the new name
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789ABCDEF0123456789abcdef0123456789abcdef  x.zip\n", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("nothing here", null)]
    public void Reads_the_sha256_file(string text, string? expected) => Assert.Equal(expected, TortoiseBeta.ParseSha256(text));

    private static byte[] PackageZip(bool marker, bool inFolder)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var prefix = inFolder ? "WoWForever-0.1.42-tortoisebots-beta/" : "";
            void Add(string name, string text)
            {
                using var writer = new StreamWriter(archive.CreateEntry(prefix + name).Open());
                writer.Write(text);
            }
            Add("version.json", "{\"version\": \"0.1.42\"}");
            Add("repack/install.ps1", "# install");
            if (marker)
                Add(TortoiseBeta.MarkerFile, "TortoiseBots beta\n");
        }
        return memory.ToArray();
    }

    private static FakeHandler Serving(byte[] zip, string? sha = null)
    {
        var hash = sha ?? Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        return new FakeHandler(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256")
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(hash + "  x.zip\n", Encoding.ASCII) }
            : FakeHandler.Bytes(zip));
    }

    private static TortoiseBetaRelease Release => new("tortoisebots-0.0.1-beta", new Uri(Zip), new Uri(Zip + ".sha256"), -1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unpacks_a_checked_package_into_the_beta_folder(bool inFolder)
    {
        using var dir = new TempDir();
        var beta = dir.Combine("WoW Forever - TortoiseBots beta");

        await TortoiseBeta.UnpackAsync(new HttpClient(Serving(PackageZip(marker: true, inFolder))), Release, beta, _ => { }, default);

        Assert.True(TortoiseBeta.IsBeta(beta));
        Assert.True(File.Exists(Path.Combine(beta, "repack", "install.ps1")));
        Assert.False(Directory.Exists(beta + ".download"));
    }

    [Fact]
    public async Task A_damaged_download_writes_nothing()
    {
        using var dir = new TempDir();
        var beta = dir.Combine("beta");
        var bad = new string('0', 64);

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TortoiseBeta.UnpackAsync(new HttpClient(Serving(PackageZip(true, false), bad)), Release, beta, _ => { }, default));

        Assert.Contains("checksum", e.Message);
        Assert.False(Directory.Exists(beta));
    }

    [Fact]
    public async Task A_zip_without_the_marker_is_refused()
    {
        using var dir = new TempDir();
        var beta = dir.Combine("beta");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TortoiseBeta.UnpackAsync(new HttpClient(Serving(PackageZip(false, false))), Release, beta, _ => { }, default));

        Assert.False(Directory.Exists(beta));
    }

    [Fact]
    public async Task Never_writes_into_a_folder_that_has_files()
    {
        using var dir = new TempDir();
        var beta = dir.Combine("beta");
        dir.Write(Path.Combine("beta", "keep.txt"), "mine");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TortoiseBeta.UnpackAsync(new HttpClient(Serving(PackageZip(true, false))), Release, beta, _ => { }, default));

        Assert.Equal("mine", File.ReadAllText(Path.Combine(beta, "keep.txt")));
    }
}
