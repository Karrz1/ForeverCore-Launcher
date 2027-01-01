using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.News;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.Core.Bots;

/// <summary>A TortoiseBots beta package on the release page: its tag, the zip and the zip's .sha256.</summary>
public sealed record TortoiseBetaRelease(string Tag, Uri Zip, Uri Sha256, long Size);

/// <summary>
/// The TortoiseBots beta: a second, complete server package whose world server is built with the TortoiseBots module (made by the
/// TortoiseBots team) in place of our bots. It lives in a folder of its own beside the player's package, with its own MySQL data and
/// characters, so trying it never touches the player's realm, and going back is only a switch of the server folder.
/// <list type="bullet">
/// <item>The release: a release of <see cref="Repository"/> whose tag starts with <see cref="TagPrefix"/> (published as a pre-release) and
/// that carries a zip ending in <see cref="ZipSuffix"/> plus the same name with <c>.sha256</c>.</item>
/// <item>The package: the normal package layout (repack, server, mysql) plus <see cref="MarkerFile"/> in its root, which says it is the beta.</item>
/// <item>The folder: <c>&lt;package folder&gt;-TortoiseBots-beta</c> beside the player's package.</item>
/// <item>Updates: <see cref="TortoiseBetaUpdate"/> puts a newer release over an installed beta and keeps its characters and settings.</item>
/// </list>
/// The only network access is through the <see cref="HttpClient"/> given, so tests use a fake handler.
/// </summary>
public static class TortoiseBeta
{
    public const string Repository = ReleaseFeedClient.DefaultRepository;
    public const string TagPrefix = "tortoisebots-";
    public const string ZipSuffix = "-tortoisebots-beta-win64.zip";
    public const string MarkerFile = "tortoisebots-beta.txt";
    /// <summary>No spaces: the package's install refuses a path with a space on Windows (<see cref="PackageCheck.PathUsable"/>).</summary>
    public const string FolderSuffix = "-TortoiseBots-beta";

    /// <summary>The name 0.1.43 first used. It has spaces, so the install refused it (a player, 17 Dec 2026); <see cref="Folder"/> moves it.</summary>
    public const string LegacyFolderSuffix = " - TortoiseBots beta";

    public static string FeedUrl => $"https://api.github.com/repos/{Repository}/releases?per_page=30";

    /// <summary>True when the package at <paramref name="root"/> is the TortoiseBots beta.</summary>
    public static bool IsBeta(string? root) => root is { Length: > 0 } && File.Exists(Path.Combine(root, MarkerFile));

    /// <summary>The beta's folder for the player's package at <paramref name="mainRoot"/>: beside it, with <see cref="FolderSuffix"/>.</summary>
    public static string BetaRoot(string mainRoot)
    {
        var trimmed = mainRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parent = Path.GetDirectoryName(trimmed) ?? trimmed;
        return Path.Combine(parent, Path.GetFileName(trimmed) + FolderSuffix);
    }

    /// <summary>
    /// The beta's folder for the player's package at <paramref name="mainRoot"/>, taking over one made under <see cref="LegacyFolderSuffix"/>:
    /// a legacy folder whose install never finished is moved to <see cref="BetaRoot"/> (nothing in it points to its own path yet); one that
    /// was installed by hand (install.cmd) is kept where it is, because its MySQL and settings already name that path.
    /// </summary>
    public static string Folder(string mainRoot)
    {
        var root = BetaRoot(mainRoot);
        var trimmed = mainRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var legacy = Path.Combine(Path.GetDirectoryName(trimmed) ?? trimmed, Path.GetFileName(trimmed) + LegacyFolderSuffix);
        if (!Directory.Exists(legacy) || Directory.Exists(root))
            return root;
        if (Installed(legacy))
            return legacy;
        try
        {
            Directory.Move(legacy, root);
            return root;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return legacy;
        }
    }

    /// <summary>The package root of a server folder (the folder that holds server/), or null.</summary>
    public static string? RootOfServerDir(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir))
            return null;
        var trimmed = serverDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return PackageCheck.FindRoot(Path.GetDirectoryName(trimmed), trimmed);
    }

    /// <summary>True when the beta was unpacked and its install finished far enough to run a server.</summary>
    public static bool Installed(string betaRoot) => IsBeta(betaRoot) && PackageCheck.HasOwnServer(betaRoot);

    /// <summary>The newest beta on the release page JSON <paramref name="json"/>, or null when there is none.</summary>
    public static TortoiseBetaRelease? Pick(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.ValueKind != JsonValueKind.Object || Flag(release, "draft"))
                    continue;
                var tag = ReleaseFeed.Str(release, "tag_name", "");
                if (!tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase)
                    || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                    continue;
                JsonElement? zip = null, sha = null;
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = ReleaseFeed.Str(asset, "name", "");
                    if (name.EndsWith(ZipSuffix, StringComparison.OrdinalIgnoreCase))
                        zip = asset;
                    else if (name.EndsWith(ZipSuffix + ".sha256", StringComparison.OrdinalIgnoreCase))
                        sha = asset;
                }
                if (zip is not { } z || sha is not { } s)
                    continue;
                if (!Uri.TryCreate(ReleaseFeed.Str(z, "browser_download_url", ""), UriKind.Absolute, out var zipUrl)
                    || !Uri.TryCreate(ReleaseFeed.Str(s, "browser_download_url", ""), UriKind.Absolute, out var shaUrl)
                    || zipUrl.Scheme != Uri.UriSchemeHttps || shaUrl.Scheme != Uri.UriSchemeHttps)
                    continue;
                var size = z.TryGetProperty("size", out var v) && v.TryGetInt64(out var n) ? n : -1;
                return new TortoiseBetaRelease(tag, zipUrl, shaUrl, size);
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    private static bool Flag(JsonElement obj, string key) => obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>Reads the release page; null when there is no beta or the page cannot be read.</summary>
    public static async Task<TortoiseBetaRelease?> FindAsync(HttpClient http, CancellationToken cancel)
    {
        try
        {
            return Pick(await GetStringAsync(http, new Uri(FeedUrl), cancel));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>The 64 hex characters of a .sha256 file (the first word of its first line), lower case; null when it has none.</summary>
    public static string? ParseSha256(string text)
    {
        var match = Regex.Match(text, @"^\s*([0-9A-Fa-f]{64})\b");
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    public static string Sha256Of(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Downloads the beta's zip (resumed after a break), checks it against its .sha256 and unpacks it into <paramref name="betaRoot"/>.
    /// The zip may hold the package itself or one folder with it. Nothing is written into <paramref name="betaRoot"/> until the check passed,
    /// and a folder that already has files is never written into. The zip is deleted afterwards.
    /// </summary>
    /// <exception cref="InvalidOperationException">The folder is not empty, the checksum does not match, or the zip is not a beta package.</exception>
    public static async Task UnpackAsync(HttpClient http, TortoiseBetaRelease release, string betaRoot, Action<DownloadProgress> report,
        CancellationToken cancel)
    {
        if (Directory.Exists(betaRoot) && Directory.EnumerateFileSystemEntries(betaRoot).Any())
            throw new InvalidOperationException($"The folder \"{betaRoot}\" is not empty.");
        var work = WorkFolder(betaRoot);
        var root = await DownloadAsync(http, release, work, report, cancel);
        if (Directory.Exists(betaRoot))
            Directory.Delete(betaRoot);
        Directory.Move(root, betaRoot);
        WriteReleaseTag(betaRoot, release.Tag);
        TortoiseBetaUpdate.SaveShippedConf(betaRoot, betaRoot);
        DeleteWork(betaRoot);
    }

    /// <summary>Where a beta download and its unpacked files wait: beside the beta folder, never inside it.</summary>
    public static string WorkFolder(string betaRoot) => betaRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".download";

    /// <summary>Removes <see cref="WorkFolder"/>; a file still held open is left for the next time.</summary>
    public static void DeleteWork(string betaRoot)
    {
        try
        {
            var work = WorkFolder(betaRoot);
            if (Directory.Exists(work))
                Directory.Delete(work, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Downloads the release's zip into <paramref name="work"/> (resumed after a break), checks it against its .sha256 and unpacks it into
    /// <c>work/unpack</c>. Returns the folder of the package in it (the zip may hold the package itself or one folder with it). The zip is
    /// deleted once it is unpacked.
    /// </summary>
    /// <exception cref="InvalidOperationException">The checksum does not match, or the zip is not a beta package.</exception>
    internal static async Task<string> DownloadAsync(HttpClient http, TortoiseBetaRelease release, string work, Action<DownloadProgress> report,
        CancellationToken cancel)
    {
        Directory.CreateDirectory(work);
        var zip = Path.Combine(work, Path.GetFileName(release.Zip.AbsolutePath));
        var expected = ParseSha256(await GetStringAsync(http, release.Sha256, cancel))
            ?? throw new InvalidOperationException("The beta's .sha256 file holds no checksum.");
        await new ResumableDownloader(http).DownloadAsync(release.Zip, zip, report, cancel);
        var actual = await Task.Run(() => Sha256Of(zip), cancel);
        if (actual != expected)
        {
            File.Delete(zip);
            throw new InvalidOperationException("The download is damaged (its checksum does not match). Try again.");
        }

        var unpack = Path.Combine(work, "unpack");
        if (Directory.Exists(unpack))
            Directory.Delete(unpack, recursive: true);
        await Task.Run(() => ZipFile.ExtractToDirectory(zip, unpack), cancel);
        var root = IsBeta(unpack) ? unpack
            : Directory.GetDirectories(unpack) is [var only] && IsBeta(only) ? only
            : throw new InvalidOperationException("The download is not a TortoiseBots beta package.");
        try
        {
            File.Delete(zip);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return root;
    }

    /// <summary>The file in the beta's root that names the release it was installed or last updated from (a tag such as tortoisebots-v0.4.1-0.1.44).</summary>
    public const string ReleaseFile = "tortoisebots-beta-release.txt";

    /// <summary>The release tag the beta at <paramref name="betaRoot"/> came from; null when it does not say (a beta installed before 0.1.45, or by hand).</summary>
    public static string? InstalledTag(string betaRoot)
    {
        try
        {
            var path = Path.Combine(betaRoot, ReleaseFile);
            return File.Exists(path) && File.ReadLines(path).FirstOrDefault()?.Trim() is { Length: > 0 } tag ? tag : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static void WriteReleaseTag(string betaRoot, string tag)
    {
        try
        {
            File.WriteAllText(Path.Combine(betaRoot, ReleaseFile), tag + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static async Task<string> GetStringAsync(HttpClient http, Uri url, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(ReleaseFeedClient.UserAgent);
        using var response = await http.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(timeout.Token);
    }
}
