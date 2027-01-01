using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.News;

/// <summary>What one successful look at the release page found.</summary>
/// <param name="News">The texts for the NEWS and PATCH NOTES tabs; null when the page held no release.</param>
/// <param name="LatestTag">The tag of the newest release that is neither a draft nor a pre-release, without a leading v ("" when there is none).</param>
/// <param name="NewerVersion">The version of a newer package than the installed one, else null (also null when no installed version is known).</param>
/// <param name="LatestBuilds">The client builds the newest release works with (client-builds.txt among its files), else empty.</param>
public sealed record ReleaseCheck(ReleaseNews? News, string LatestTag, string? NewerVersion, IReadOnlyList<string> LatestBuilds);

/// <summary>
/// Reads the GitHub releases of the project: the text for the NEWS and PATCH NOTES tabs, whether a newer package exists and which client
/// builds the newest one works with. The last page is cached on disk so the tabs show something offline. All network access goes through the
/// <see cref="HttpClient"/> given, so tests use a fake handler.
/// </summary>
public sealed class ReleaseFeedClient
{
    public const string DefaultRepository = "Karrz1/Karrz-playerbots-wow-forever";
    public const string UserAgent = "wow-forever-launcher";
    public const string CacheFileName = "releases-cache.json";
    public const string ReleaseSourceFileName = "release-source.txt";
    public const string LatestBuildsFileName = "client-builds-latest.txt";
    public const string BuildsAssetName = "client-builds.txt";

    private readonly HttpClient _http;
    private readonly string _configDir;
    private readonly string _repository;
    private readonly TimeSpan _timeout;

    /// <param name="http">Used for the release page and the builds file. Nothing else is read from the network.</param>
    /// <param name="configDir">Holds releases-cache.json and client-builds-latest.txt (the folder <see cref="WowForeverLauncher.Core.Client.BuildCatalog"/> reads).</param>
    /// <param name="repository">owner/name on GitHub; default: the first line of <c>release-source.txt</c> in <paramref name="configDir"/>, else <see cref="DefaultRepository"/>.</param>
    /// <param name="timeout">Per request; the original waited 10 seconds.</param>
    public ReleaseFeedClient(HttpClient http, string configDir, string? repository = null, TimeSpan? timeout = null)
    {
        _http = http;
        _configDir = configDir;
        _repository = repository ?? ReadRepository(Path.Combine(configDir, ReleaseSourceFileName));
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public string Repository => _repository;

    public string CachePath => Path.Combine(_configDir, CacheFileName);

    public static string FeedUrl(string repository) => $"https://api.github.com/repos/{repository}/releases?per_page={ReleaseFeed.MaxReleases}";

    /// <summary>The first line of <paramref name="file"/> when it has text, else <see cref="DefaultRepository"/>.</summary>
    public static string ReadRepository(string file)
    {
        try
        {
            if (File.Exists(file) && File.ReadLines(file).FirstOrDefault()?.Trim() is { Length: > 0 } line)
                return line;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return DefaultRepository;
    }

    /// <summary>The news of the last successful fetch, or null when there is none (or it is unreadable).</summary>
    public ReleaseNews? LoadCache()
    {
        try
        {
            return File.Exists(CachePath) ? ReleaseFeed.Parse(File.ReadAllText(CachePath)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fetches the release page, caches it, works out the newest release and fetches its builds file. Null when the page cannot be read
    /// (offline, timeout, HTTP error): the caller keeps the cached news. Cancelling throws <see cref="OperationCanceledException"/>.
    /// </summary>
    /// <param name="installedVersion">The installed package version; null disables the "newer version" answer.</param>
    public async Task<ReleaseCheck?> CheckAsync(string? installedVersion, CancellationToken cancel = default)
    {
        string json;
        try
        {
            json = await GetStringAsync(FeedUrl(_repository), cancel);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }

        WriteQuietly(CachePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var news = ReleaseFeed.Parse(json);
        var (tag, release) = NewestRelease(json);
        var builds = release is { } r ? await FetchLatestBuildsAsync(r, tag, cancel) : [];
        // Linux and macOS install only a release that carries their own package: a Windows-only hotfix (0.1.43.1, 0.1.43.2) is not
        // announced there, and the release after it that has the package is (a player 12-17)
        var installable = PackagePlatform is { } platform ? NewestReleaseWithPackage(json, platform) : tag;
        return new ReleaseCheck(news, tag, installedVersion is null ? null : NewerVersion(installable, installedVersion), builds);
    }

    /// <summary>The package name part of this platform ("linux-x64", "osx-arm64"), or null on Windows (every release has a Windows package).</summary>
    public static string? PackagePlatform =>
        OperatingSystem.IsWindows() ? null : OperatingSystem.IsMacOS() ? "osx-arm64" : "linux-x64";

    /// <summary>
    /// The tag (without v) of the newest release, by version, that is neither a draft nor a pre-release and carries
    /// <c>WoW-Forever-Bots-*-&lt;platform&gt;.zip</c> (or an older release's <c>.tar.zst</c>); "" when there is none.
    /// </summary>
    public static string NewestReleaseWithPackage(string json, string platform)
    {
        string best = "";
        Version? bestVersion = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return "";
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || Flag(item, "draft") || Flag(item, "prerelease") || !HasPackage(item, platform))
                    continue;
                var tag = ReleaseFeed.Str(item, "tag_name", "").TrimStart('v', 'V');
                var m = Regex.Match(tag, @"\d+(\.\d+){1,3}");
                var version = m.Success && Version.TryParse(m.Value, out var v) ? v : null;
                if (best.Length == 0 || (version is not null && (bestVersion is null || version > bestVersion)))
                    (best, bestVersion) = (tag, version);
            }
        }
        catch (JsonException)
        {
        }
        return best;
    }

    private static bool HasPackage(JsonElement release, string platform)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = ReleaseFeed.Str(asset, "name", "");
            if (name.StartsWith("WoW-Forever-Bots-", StringComparison.Ordinal)
                && (name.EndsWith($"-{platform}.zip", StringComparison.Ordinal) || name.EndsWith($"-{platform}.tar.zst", StringComparison.Ordinal)))
                return true;
        }
        return false;
    }

    /// <summary>The tag (without v) and the object of the first release that is neither a draft nor a pre-release.</summary>
    internal static (string Tag, JsonElement? Release) NewestRelease(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return ("", null);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || Flag(item, "draft") || Flag(item, "prerelease"))
                    continue;
                return (ReleaseFeed.Str(item, "tag_name", "").TrimStart('v', 'V'), item.Clone());
            }
        }
        catch (JsonException)
        {
        }
        return ("", null);
    }

    private static bool Flag(JsonElement obj, string key) => obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>
    /// The version of <paramref name="latestTag"/> when it is newer than <paramref name="installed"/>, else null. Versions are the first
    /// dotted number in each; when either has none, any different non-empty tag counts as newer.
    /// </summary>
    public static string? NewerVersion(string latestTag, string installed)
    {
        var latest = Regex.Match(latestTag, @"\d+(\.\d+){1,3}");
        var current = Regex.Match(installed, @"\d+(\.\d+){1,3}");
        if (latest.Success && current.Success && Version.TryParse(latest.Value, out var a) && Version.TryParse(current.Value, out var b))
            return a > b ? latest.Value : null;
        return latestTag.Length > 0 && latestTag != installed ? latestTag : null;
    }

    /// <summary>
    /// Reads client-builds.txt of the release (one build number per line) and, when it holds at least one, writes
    /// client-builds-latest.txt: <c># tag</c> then the builds. Returns the builds; empty when the release has no such file or it cannot be read.
    /// </summary>
    private async Task<IReadOnlyList<string>> FetchLatestBuildsAsync(JsonElement release, string tag, CancellationToken cancel)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return [];
        foreach (var asset in assets.EnumerateArray())
        {
            if (ReleaseFeed.Str(asset, "name", "") != BuildsAssetName)
                continue;
            try
            {
                var text = await GetStringAsync(ReleaseFeed.Str(asset, "browser_download_url", ""), cancel);
                var builds = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l.All(char.IsAsciiDigit)).ToList();
                if (builds.Count >= 1)
                {
                    WriteQuietly(Path.Combine(_configDir, LatestBuildsFileName), string.Join('\n', [$"# {tag}", .. builds]) + "\n", Encoding.ASCII);
                    return builds;
                }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UriFormatException or InvalidOperationException or OperationCanceledException && !cancel.IsCancellationRequested)
            {
            }
            break;
        }
        return [];
    }

    private async Task<string> GetStringAsync(string url, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(_timeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        using var response = await _http.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(timeout.Token);
    }

    private void WriteQuietly(string path, string text, Encoding encoding)
    {
        try
        {
            Directory.CreateDirectory(_configDir);
            File.WriteAllText(path, text, encoding);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
