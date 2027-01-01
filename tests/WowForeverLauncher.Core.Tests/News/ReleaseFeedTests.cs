using System.Net;
using System.Text.Json;
using WowForeverLauncher.Core.News;
using WowForeverLauncher.Core.Tests.Bots;

namespace WowForeverLauncher.Core.Tests.News;

public class ReleaseFeedTests
{
    private const string Sample = """
        [
          {"tag_name":"v0.1.35","name":"WoW Forever Bots 0.1.35","draft":false,"prerelease":false,"published_at":"2026-11-12T00:23:08Z",
           "body":"WoW Forever Bots 0.1.35 (client builds 70888, 70862)\r\n\r\n**Client and login**\r\n- The game client can log in.\r\n\r\n\r\n\r\n> Raids\r\n- Zul'Gurub",
           "assets":[{"name":"WoWForeverLauncher.exe","browser_download_url":"https://example.invalid/launcher.exe"},
                     {"name":"client-builds.txt","browser_download_url":"https://example.invalid/client-builds.txt"}]},
          {"tag_name":"v0.1.34","name":"","draft":false,"prerelease":false,"published_at":"2026-11-09","body":"","assets":[]},
          {"tag_name":"v0.1.33-rc","name":"RC","draft":false,"prerelease":true,"published_at":"2026-11-08T10:00:00Z","body":"x","assets":[]}
        ]
        """;

    [Fact]
    public void CleanMarkdownDropsMarksAndSqueezesBlankLines()
    {
        Assert.Equal("Title\n\n- item\n\n last", ReleaseFeed.CleanMarkdown("## Title\r\n\r\n\r\n\r\n- item\r\n\n\n\n> `last`  \r\n"));
        Assert.Equal("", ReleaseFeed.CleanMarkdown(null));
        Assert.Equal("a\nb", ReleaseFeed.CleanMarkdown("a\rb"));
    }

    [Fact]
    public void ParseBuildsBothTexts()
    {
        var news = ReleaseFeed.Parse(Sample)!;
        Assert.Equal(3, news.Entries.Count);
        Assert.Equal("WoW Forever Bots 0.1.35", news.Entries[0].Title);
        Assert.Equal("2026-11-12", news.Entries[0].Date);
        Assert.Equal("WoW Forever Bots 0.1.35 (client builds 70888, 70862)", news.Entries[0].Summary);
        Assert.Contains("- The game client can log in.", news.Entries[0].Notes);
        Assert.DoesNotContain("**", news.Entries[0].Notes);
        Assert.DoesNotContain("\r", news.NewsText);

        // an empty name falls back to the tag, an empty body to "(no description)"
        Assert.Equal("v0.1.34", news.Entries[1].Title);
        Assert.Equal("2026-11-09", news.Entries[1].Date);
        Assert.Equal(ReleaseFeed.NoDescription, news.Entries[1].Summary);

        Assert.StartsWith("WoW Forever Bots 0.1.35   2026-11-12\nWoW Forever Bots 0.1.35 (client builds 70888, 70862)\n\nv0.1.34   2026-11-09\n(no description)\n\nRC", news.NewsText);
        Assert.StartsWith("WoW Forever Bots 0.1.35   2026-11-12\nWoW Forever Bots 0.1.35 (client builds 70888, 70862)\n\nClient and login\n- The game client can log in.", news.NotesText);
        Assert.False(news.NewsText.EndsWith('\n'));
    }

    [Fact]
    public void LongSummariesAreCutAt260Characters()
    {
        var json = JsonSerializer.Serialize(new[] { new { name = "R", published_at = "2026-01-01T00:00:00Z", body = new string('x', 400) } });
        var entry = ReleaseFeed.Parse(json)!.Entries[0];
        Assert.Equal(260, entry.Summary.Length);
        Assert.EndsWith("...", entry.Summary);
        Assert.Equal(400, entry.Notes.Length);
    }

    [Fact]
    public void OnlySixReleasesAreShown()
    {
        var json = JsonSerializer.Serialize(Enumerable.Range(1, 9).Select(i => new { name = "R" + i, published_at = "2026-01-0" + i, body = "b" }));
        var news = ReleaseFeed.Parse(json)!;
        Assert.Equal(6, news.Entries.Count);
        Assert.Equal("R6", news.Entries[^1].Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[1, \"x\", null]")]
    public void NothingToShowIsNull(string json) => Assert.Null(ReleaseFeed.Parse(json));

    [Theory]
    [InlineData("0.1.36", "0.1.35", "0.1.36")]
    [InlineData("0.1.35", "0.1.35", null)]
    [InlineData("0.1.34", "0.1.35", null)]
    [InlineData("0.2", "0.1.35", "0.2")]
    [InlineData("0.1.10", "0.1.9", "0.1.10")]
    [InlineData("nightly", "0.1.35", "nightly")]
    [InlineData("nightly", "nightly", null)]
    [InlineData("", "0.1.35", null)]
    public void NewerVersion(string tag, string installed, string? expected) => Assert.Equal(expected, ReleaseFeedClient.NewerVersion(tag, installed));
}

public sealed class ReleaseFeedClientTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fl-news-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private const string Feed = """
        [{"tag_name":"v0.1.36","name":"0.1.36","draft":true,"published_at":"2026-11-13T00:00:00Z","body":"draft","assets":[]},
         {"tag_name":"v0.1.35","name":"WoW Forever Bots 0.1.35","draft":false,"prerelease":false,"published_at":"2026-11-12T00:23:08Z","body":"First\n\nSecond",
          "assets":[{"name":"client-builds.txt","browser_download_url":"https://example.invalid/client-builds.txt"},
                    {"name":"WoW-Forever-Bots-0.1.35-linux-x64.zip"},{"name":"WoW-Forever-Bots-0.1.35-osx-arm64.zip"}]}]
        """;

    private static HttpResponseMessage Route(HttpRequestMessage r) => r.RequestUri!.AbsolutePath switch
    {
        "/repos/Karrz1/Karrz-playerbots-wow-forever/releases" => FakeHandler.Json(Feed),
        "/client-builds.txt" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("70888\r\n70862\r\n# comment\r\nx1\r\n\r\n70840\r\n") },
        _ => new HttpResponseMessage(HttpStatusCode.NotFound),
    };

    [Fact]
    public async Task CheckReadsTheFeedCachesItAndWritesTheLatestBuilds()
    {
        var handler = new FakeHandler(Route);
        var client = new ReleaseFeedClient(new HttpClient(handler), _dir);

        var check = await client.CheckAsync("0.1.34");

        Assert.NotNull(check);
        Assert.Equal("0.1.35", check.LatestTag); // the draft is skipped
        Assert.Equal("0.1.35", check.NewerVersion);
        Assert.Equal(["70888", "70862", "70840"], check.LatestBuilds);
        Assert.Equal(2, check.News!.Entries.Count);
        Assert.Equal("https://api.github.com/repos/Karrz1/Karrz-playerbots-wow-forever/releases?per_page=6", handler.Requests[0].RequestUri!.ToString());
        Assert.Equal("wow-forever-launcher", handler.Requests[0].Headers.UserAgent.ToString());
        Assert.True(File.Exists(client.CachePath));
        Assert.Equal(["# 0.1.35", "70888", "70862", "70840"], File.ReadAllLines(Path.Combine(_dir, ReleaseFeedClient.LatestBuildsFileName)));
        Assert.Equal(check.News.NewsText, client.LoadCache()!.NewsText);
    }

    [Fact]
    public async Task UpToDateAndUnknownInstalledVersionsReportNoNewerVersion()
    {
        var client = new ReleaseFeedClient(new HttpClient(new FakeHandler(Route)), _dir);
        Assert.Null((await client.CheckAsync("0.1.35"))!.NewerVersion);
        Assert.Null((await client.CheckAsync(null))!.NewerVersion);
    }

    [Fact]
    public async Task OfflineKeepsTheCachedNews()
    {
        var online = new ReleaseFeedClient(new HttpClient(new FakeHandler(Route)), _dir);
        await online.CheckAsync(null);

        var offline = new ReleaseFeedClient(new HttpClient(new FakeHandler(_ => throw new HttpRequestException("offline"))), _dir);
        Assert.Null(await offline.CheckAsync("0.1.34"));
        Assert.Equal(2, offline.LoadCache()!.Entries.Count);
    }

    [Fact]
    public async Task HttpErrorsAreNotCached()
    {
        var client = new ReleaseFeedClient(new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden))), _dir);
        Assert.Null(await client.CheckAsync("0.1.34"));
        Assert.False(File.Exists(client.CachePath));
        Assert.Null(client.LoadCache());
    }

    [Fact]
    public async Task AFailingBuildsFileLeavesTheNewsAlone()
    {
        var client = new ReleaseFeedClient(new HttpClient(new FakeHandler(r => r.RequestUri!.AbsolutePath.EndsWith("/releases") ? FakeHandler.Json(Feed) : throw new HttpRequestException("boom"))), _dir);
        var check = await client.CheckAsync("0.1.34");
        Assert.NotNull(check!.News);
        Assert.Empty(check.LatestBuilds);
        Assert.False(File.Exists(Path.Combine(_dir, ReleaseFeedClient.LatestBuildsFileName)));
    }

    [Fact]
    public async Task ACancelledCheckThrows()
    {
        var client = new ReleaseFeedClient(new HttpClient(new FakeHandler(Route)), _dir);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CheckAsync(null, cts.Token));
    }

    [Fact]
    public void RepositoryComesFromReleaseSourceTxtWhenItHasText()
    {
        Assert.Equal(ReleaseFeedClient.DefaultRepository, new ReleaseFeedClient(new HttpClient(new FakeHandler(Route)), _dir).Repository);
        File.WriteAllText(Path.Combine(_dir, ReleaseFeedClient.ReleaseSourceFileName), "  someone/fork \nignored\n");
        Assert.Equal("someone/fork", new ReleaseFeedClient(new HttpClient(new FakeHandler(Route)), _dir).Repository);
        File.WriteAllText(Path.Combine(_dir, ReleaseFeedClient.ReleaseSourceFileName), "   \n");
        Assert.Equal(ReleaseFeedClient.DefaultRepository, new ReleaseFeedClient(new HttpClient(new FakeHandler(Route)), _dir).Repository);
        Assert.Equal("https://api.github.com/repos/someone/fork/releases?per_page=6", ReleaseFeedClient.FeedUrl("someone/fork"));
    }

    [Fact]
    public void AMissingOrBrokenCacheIsNull()
    {
        var client = new ReleaseFeedClient(new HttpClient(new FakeHandler(Route)), _dir);
        Assert.Null(client.LoadCache());
        File.WriteAllText(client.CachePath, "<html>");
        Assert.Null(client.LoadCache());
    }
}

public sealed class PackageVersionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fl-pkg-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public void ReadsTheVersionNextToTheServerFolder()
    {
        Directory.CreateDirectory(Path.Combine(_root, "server"));
        File.WriteAllText(Path.Combine(_root, "version.json"), """{"version":"0.1.35","other":1}""");
        Assert.Equal("0.1.35", PackageVersion.Read(Path.Combine(_root, "server")));
        Assert.Equal("0.1.35", PackageVersion.Read(Path.Combine(_root, "server") + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void ReadsTheVersionInsideTheFolderToo()
    {
        File.WriteAllText(Path.Combine(_root, "version.json"), """{"version":"2.0"}""");
        Assert.Equal("2.0", PackageVersion.Read(_root));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"version":""}""")]
    [InlineData("[]")]
    public void NoUsableVersionIsNull(string content)
    {
        File.WriteAllText(Path.Combine(_root, "version.json"), content);
        Assert.Null(PackageVersion.Read(_root));
    }

    [Fact]
    public void NoFolderIsNull()
    {
        Assert.Null(PackageVersion.Read(null));
        Assert.Null(PackageVersion.Read(""));
        Assert.Null(PackageVersion.Read(Path.Combine(_root, "missing")));
    }

    [Fact]
    public void NewestReleaseWithPackageSkipsWindowsOnlyHotfixes()
    {
        static string Rel(string tag, bool unix, bool pre = false) =>
            $$"""{"tag_name":"v{{tag}}","draft":false,"prerelease":{{(pre ? "true" : "false")}},"assets":[{"name":"WoW-Forever-Bots-{{tag}}.zip"}"""
            + (unix ? $$""",{"name":"WoW-Forever-Bots-{{tag}}-linux-x64.zip"},{"name":"WoW-Forever-Bots-{{tag}}-osx-arm64.zip"}""" : "") + "]}";
        var json = $"[{Rel("0.1.45", true, pre: true)},{Rel("0.1.43.2", false)},{Rel("0.1.43.1", false)},{Rel("0.1.43", true)},{Rel("0.1.42", true)}]";
        Assert.Equal("0.1.43", ReleaseFeedClient.NewestReleaseWithPackage(json, "linux-x64"));
        Assert.Equal("0.1.43", ReleaseFeedClient.NewestReleaseWithPackage(json, "osx-arm64"));
        Assert.Null(ReleaseFeedClient.NewerVersion(ReleaseFeedClient.NewestReleaseWithPackage(json, "linux-x64"), "0.1.43"));
        Assert.Equal("", ReleaseFeedClient.NewestReleaseWithPackage($"[{Rel("0.1.44", false)}]", "linux-x64"));
        Assert.Equal("", ReleaseFeedClient.NewestReleaseWithPackage("{}", "linux-x64"));
        // an older release's .tar.zst counts too
        Assert.Equal("0.1.30", ReleaseFeedClient.NewestReleaseWithPackage(
            """[{"tag_name":"v0.1.30","assets":[{"name":"WoW-Forever-Bots-0.1.30-linux-x64.tar.zst"}]}]""", "linux-x64"));
    }
}
