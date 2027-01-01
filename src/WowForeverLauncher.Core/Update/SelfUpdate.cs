using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using WowForeverLauncher.Core.News;

namespace WowForeverLauncher.Core.Update;

/// <summary>
/// Updates for the launcher alone (no server package next to it: the package's own update does not exist then), so the launcher replaces itself.
/// The original's rules, kept as they are:
/// <list type="number">
/// <item>the newest release carries the launcher program (<see cref="CurrentAssetName"/>) and its signature (<c>&lt;program&gt;.sig</c>);</item>
/// <item>the program is new when its SHA-256 (GitHub's asset digest, else a <c>&lt;program&gt;.sha256</c> asset) differs from this one's;</item>
/// <item>it is installed only when the RSA-SHA256 signature checks out with <see cref="ReleasePublicKey"/>, the release key the original launcher used;</item>
/// <item>a running program can be renamed but not overwritten: this program becomes <c>.old</c>, the new one takes its place and is started, this one closes.
/// The new one deletes the <c>.old</c> file (<see cref="DeleteLeftovers"/>).</item>
/// </list>
/// A release without the <c>.sig</c> is never installed. Nothing is signed here: only the verification half lives in the launcher.
/// All network access goes through the <see cref="HttpClient"/> given.
/// </summary>
public sealed class SelfUpdate
{
    /// <summary>The release key (RSA, XML form) that signs the launcher program; the same one the original launcher verified with.</summary>
    public const string ReleasePublicKey = "<RSAKeyValue><Modulus>6c444QSfzHlAX2gIlWxz3eRk0yG6m/ckt9+uN9CCZSFf68GJK/cKjusuOfovXcYN7lsnlK8gLpUtlMEtBpx6/x2CQQ9NUr1ATvz2vSuA1xVDVJAxPb+VY4PSimU6sKJiDv2YM2OLHURX0EnH2fDv5sVy1WE4Xp/2nNmjZRZHyLXd4ztQZnV/qjhyb9feK6NZsG7B2n+xHt+PDUGDuCxhJmmw0/8veT+1OmzlolUpUhTCMaermv7m5PXaHrd6SDTwMlm6BirHA3AbaN6Nm24lGtMTQlmApb/6LSgum8rLOXit02omFRzJugfiiBeOjoyyxjK8lQZoc1PI+xuUbltXOfO973j3ySX2R69R0PmjHyoW0DINzdnWJQU9hmzNxTAdiNR2YKbUDdr6ksOoYTZ6sjESQU42qD2MQvlpuwoegHCXkxTc9cnQ+tTfYsWNsczQ6tw+3iOnx5upQ76N/kgCX1gdE6C5xsDVorkRyUwIGoV2piHpOX3mqglqT2BCUfKh</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

    public const string SigSuffix = ".sig", ShaSuffix = ".sha256", OldSuffix = ".old", NewSuffix = ".new";

    /// <summary>The release asset that holds the launcher program of this platform, like <c>forever-launcher-linux-x64</c> or <c>forever-launcher-win-x64.exe</c>.</summary>
    public static string CurrentAssetName =>
        AssetNameFor(OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux", RuntimeInformation.ProcessArchitecture);

    public static string AssetNameFor(string os, Architecture architecture) =>
        $"forever-launcher-{os}-{architecture.ToString().ToLowerInvariant()}" + (os == "win" ? ".exe" : "");

    public SelfUpdate(string tag, string exeUrl, string sigUrl, string? shaUrl = null, string? sha256 = null, string? publicKeyXml = null)
    {
        Tag = tag;
        ExeUrl = exeUrl;
        SigUrl = sigUrl;
        ShaUrl = shaUrl;
        Sha256 = sha256;
        PublicKeyXml = publicKeyXml ?? ReleasePublicKey;
        PublicKeys = publicKeyXml is null ? ReleasePublicKeys : [publicKeyXml];
    }

    public string Tag { get; }
    public string ExeUrl { get; }
    public string SigUrl { get; }
    public string? ShaUrl { get; }

    /// <summary>The SHA-256 of the release's program (lower-case hex) when the release page gave it as the asset digest.</summary>
    public string? Sha256 { get; }

    public string PublicKeyXml { get; }

    /// <summary>Every key a downloaded program may be signed with (the given one, else <see cref="ReleasePublicKeys"/>).</summary>
    public IReadOnlyList<string> PublicKeys { get; }

    /// <summary>
    /// The release keys this program trusts: <see cref="ReleasePublicKey"/> plus each public key (RSA, XML form) placed in
    /// src/WowForeverLauncher.Core/Update/ReleaseKeys/ when the program was built. A new signing key is added there, so launchers
    /// already out keep updating while releases move to it. A file holding a private part is refused by the build and skipped here.
    /// </summary>
    public static IReadOnlyList<string> ReleasePublicKeys { get; } = LoadReleaseKeys();

    private static List<string> LoadReleaseKeys()
    {
        var keys = new List<string> { ReleasePublicKey };
        var assembly = typeof(SelfUpdate).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("ReleaseKeys.", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            try
            {
                using var stream = assembly.GetManifestResourceStream(name);
                if (stream is null)
                    continue;
                using var reader = new StreamReader(stream);
                var xml = reader.ReadToEnd().Trim();
                if (xml.Contains("<D>", StringComparison.Ordinal) || xml.Contains("<P>", StringComparison.Ordinal) || !xml.Contains("<Modulus>", StringComparison.Ordinal))
                    continue;
                if (!keys.Contains(xml))
                    keys.Add(xml);
            }
            catch (IOException)
            {
            }
        }
        return keys;
    }

    /// <summary>True when <paramref name="signature"/> checks out with any of <paramref name="publicKeys"/>.</summary>
    public static bool VerifyAny(byte[] data, byte[] signature, IEnumerable<string> publicKeys) => publicKeys.Any(key => Verify(data, signature, key));

    /// <summary>
    /// The update of one release of the GitHub releases list, or null when the release has no signed program for <paramref name="exeAsset"/>
    /// (default: this platform's).
    /// </summary>
    public static SelfUpdate? FromRelease(JsonElement release, string tag, string? exeAsset = null, string? publicKeyXml = null)
    {
        exeAsset ??= CurrentAssetName;
        if (release.ValueKind != JsonValueKind.Object || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;
        string? exe = null, sig = null, shaUrl = null, digest = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
                continue;
            var name = ReleaseFeed.Str(asset, "name", "");
            var url = ReleaseFeed.Str(asset, "browser_download_url", "");
            if (url.Length == 0)
                continue;
            if (name == exeAsset)
            {
                exe = url;
                var d = ReleaseFeed.Str(asset, "digest", "");
                if (d.StartsWith("sha256:", StringComparison.Ordinal))
                    digest = d["sha256:".Length..].ToLowerInvariant();
            }
            else if (name == exeAsset + SigSuffix)
                sig = url;
            else if (name == exeAsset + ShaSuffix)
                shaUrl = url;
        }
        return exe is not null && sig is not null ? new SelfUpdate(tag, exe, sig, shaUrl, digest, publicKeyXml) : null;
    }

    /// <summary>The update in the release list <paramref name="releasesJson"/> (the newest release that is neither a draft nor a pre-release), or null.</summary>
    public static SelfUpdate? FromReleases(string releasesJson, string? exeAsset = null)
    {
        var (tag, release) = ReleaseFeedClient.NewestRelease(releasesJson);
        return release is { } r ? FromRelease(r, tag, exeAsset) : null;
    }

    /// <summary>
    /// True when <paramref name="programPath"/> is the launcher program of an installed package: it has the package's own name
    /// (<see cref="Setup.PackageCheck.LauncherPrograms"/>) and the package's <c>version.json</c> sits next to it. The package update keeps that
    /// program new. Any other copy (renamed, like <c>WoWForeverLauncher_new.exe</c>, or kept in another folder) is not, so it is compared with
    /// the release's program as a launcher without a package is (a player 12-08 ran an 11-29 copy that was told it was the newest version).
    /// </summary>
    public static bool IsPackageProgram(string programPath)
    {
        var name = Path.GetFileName(programPath);
        if (!Setup.PackageCheck.LauncherPrograms.Contains(name, StringComparer.OrdinalIgnoreCase))
            return false;
        return ProgramFolder(programPath) is { Length: > 0 } dir && File.Exists(Path.Combine(dir, PackageVersion.FileName));
    }

    /// <summary>
    /// The folder the launcher sits in, as a player sees it: the program's folder, or for a macOS app
    /// (<c>WoW Forever Launcher.app/Contents/MacOS/WowForeverLauncher</c>) the folder that holds the <c>.app</c>.
    /// </summary>
    public static string? ProgramFolder(string programPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(programPath));
        if (dir is null || !Path.GetFileName(dir).Equals("MacOS", StringComparison.Ordinal))
            return dir;
        var contents = Path.GetDirectoryName(dir);
        var bundle = contents is not null && Path.GetFileName(contents).Equals("Contents", StringComparison.Ordinal) ? Path.GetDirectoryName(contents) : null;
        return bundle is not null && bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(bundle) : dir;
    }

    /// <summary>
    /// The package's own launcher program that this one is not: the first <see cref="Setup.PackageCheck.LauncherPrograms"/> file (the update's
    /// <c>.exe.new</c> aside) in this program's own folder (the friend download has no <c>version.json</c>) or in a folder of
    /// <paramref name="folders"/> that holds a <c>version.json</c>, when it is another file than <paramref name="programPath"/> with other
    /// contents. Null when this program is that file, a byte-for-byte copy of it, or there is none. A renamed copy
    /// (<c>WoWForeverLauncher_new.exe</c>) keeps its old build while an update replaces the real one.
    /// </summary>
    public static string? OtherPackageProgram(string programPath, IEnumerable<string?> folders)
    {
        var self = Path.GetFullPath(programPath);
        var own = ProgramFolder(self);
        string? selfHash = null;
        foreach (var folder in new[] { own }.Concat(folders))
        {
            if (string.IsNullOrWhiteSpace(folder) || (folder != own && !File.Exists(Path.Combine(folder, PackageVersion.FileName))))
                continue;
            foreach (var name in Setup.PackageCheck.LauncherPrograms)
            {
                if (name.EndsWith(NewSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                var candidate = Path.GetFullPath(Path.Combine(folder, name));
                if (!File.Exists(candidate) || string.Equals(candidate, self, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
                    continue;
                selfHash ??= FullHash(self);
                var otherHash = FullHash(candidate);
                if (selfHash is null || otherHash is null || selfHash != otherHash)
                    return candidate;
            }
        }
        return null;
    }

    private static string? FullHash(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The first 12 hex digits of the SHA-256 of <paramref name="programPath"/> (lower case), for launcher.log: the release's
    /// <c>.sha256</c> tells from it which program a player runs. "?" when the file cannot be read.
    /// </summary>
    public static string ShortHash(string? programPath) =>
        !string.IsNullOrEmpty(programPath) && FullHash(programPath) is { } hash ? hash[..12].ToLowerInvariant() : "?";

    /// <summary>
    /// The program file that can replace itself: this one, when it runs as a single-file program that is not the <c>dotnet</c> host
    /// (a build run from source cannot be replaced). Null otherwise. On macOS the process path of an app is the Mach-O program inside
    /// <c>WowForeverLauncher.app/Contents/MacOS/</c>, not the bundle folder, which is the file to replace.
    /// </summary>
    public static string? CurrentProgramPath()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path) || Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            return null;
#pragma warning disable IL3000 // an empty Location is exactly how a single-file program is recognised
        return string.IsNullOrEmpty(System.Reflection.Assembly.GetEntryAssembly()?.Location) ? Path.GetFullPath(path) : null;
#pragma warning restore IL3000
    }

    /// <summary>
    /// Looks at the newest release of <paramref name="repository"/> (owner/name): the update when it has a signed program that is not
    /// <paramref name="programPath"/>, else null (also when offline or when nothing can be compared).
    /// </summary>
    public static async Task<SelfUpdate?> CheckAsync(HttpClient http, string repository, string programPath, CancellationToken cancel = default)
    {
        try
        {
            var json = await GetStringAsync(http, ReleaseFeedClient.FeedUrl(repository), cancel);
            var update = FromReleases(json);
            return update is not null && await update.IsNewerAsync(http, programPath, cancel) ? update : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or UriFormatException || IsTimeout(e, cancel))
        {
            return null;
        }
    }

    /// <summary>
    /// True when the release's program is not <paramref name="programPath"/>. Needs the release's SHA-256 (the digest, else the <c>.sha256</c>
    /// asset): without one nothing is offered.
    /// </summary>
    public async Task<bool> IsNewerAsync(HttpClient http, string programPath, CancellationToken cancel = default)
    {
        try
        {
            var want = Sha256;
            if (want is null && ShaUrl is not null)
            {
                var text = (await GetStringAsync(http, ShaUrl, cancel)).Trim();
                want = text.Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
            }
            if (want is not { Length: 64 })
                return false;
            await using var file = File.OpenRead(programPath);
            var have = Convert.ToHexString(await SHA256.HashDataAsync(file, cancel));
            // macOS: the installed program was signed after the download, so its hash is not the release's; the marker maps it back.
            if (OperatingSystem.IsMacOS() && File.Exists(MacProgramSigning.MarkerPath))
                have = MacProgramSigning.EffectiveHash(have, await File.ReadAllTextAsync(MacProgramSigning.MarkerPath, cancel));
            return !string.Equals(have, want, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or UriFormatException || IsTimeout(e, cancel))
        {
            return false;
        }
    }

    /// <summary>RSA PKCS#1 v1.5 with SHA-256 over <paramref name="data"/>, as the release is signed. False for a bad signature or an unusable key.</summary>
    public static bool Verify(byte[] data, byte[] signature, string publicKeyXml)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.FromXmlString(publicKeyXml);
            return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Downloads the program and its signature and checks them: the signature with the key, and the program against the release's SHA-256 when
    /// that is known. Throws <see cref="InvalidDataException"/> with the reason when either fails; nothing is written.
    /// </summary>
    public async Task<byte[]> DownloadAsync(HttpClient http, CancellationToken cancel = default)
    {
        var signature = await GetBytesAsync(http, SigUrl, cancel);
        var program = await GetBytesAsync(http, ExeUrl, cancel);
        if (!VerifyAny(program, signature, PublicKeys))
            throw new InvalidDataException("the signature of the downloaded launcher does not check out");
        if (Sha256 is { } want && !string.Equals(Convert.ToHexString(SHA256.HashData(program)), want, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("the downloaded launcher is not the one the release lists (its SHA-256 differs)");
        return program;
    }

    /// <summary>
    /// Puts <paramref name="program"/> in the place of <paramref name="programPath"/>: the running program is renamed to <c>.old</c>, the new one
    /// is written beside it as <c>.new</c> and renamed into place. A failure puts the old program back. On Unix the new file keeps the old one's mode.
    /// <paramref name="prepare"/> works on the <c>.new</c> file before the old program is touched (macOS signs it there); when it throws, nothing is replaced.
    /// </summary>
    public static void Replace(string programPath, byte[] program, Action<string>? prepare = null)
    {
        var fresh = programPath + NewSuffix;
        var old = programPath + OldSuffix;
        try
        {
            File.WriteAllBytes(fresh, program);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(fresh, File.GetUnixFileMode(programPath) | UnixFileMode.UserExecute);
            prepare?.Invoke(fresh);
            TryDelete(old);
            File.Move(programPath, old);
        }
        catch
        {
            TryDelete(fresh);
            throw;
        }
        try
        {
            File.Move(fresh, programPath);
        }
        catch
        {
            File.Move(old, programPath);
            TryDelete(fresh);
            throw;
        }
    }

    /// <summary>
    /// Downloads, checks, swaps the program and starts the new one; the caller closes the launcher afterwards. Throws with a reason
    /// (<see cref="InvalidDataException"/>, <see cref="HttpRequestException"/>, <see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>).
    /// On macOS the new program is signed ad hoc first (see <see cref="MacProgramSigning"/>) and the release it came from is remembered, because
    /// signing changes its hash.
    /// </summary>
    public async Task InstallAsync(HttpClient http, string programPath, CancellationToken cancel = default)
    {
        var program = await DownloadAsync(http, cancel);
        Replace(programPath, program, OperatingSystem.IsMacOS() ? file => MacProgramSigning.Prepare(file, programPath) : null);
        if (OperatingSystem.IsMacOS())
            MacProgramSigning.WriteInstalled(MacProgramSigning.MarkerPath, Convert.ToHexString(SHA256.HashData(program)), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(programPath))));
        Process.Start(new ProcessStartInfo(programPath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(programPath)! })?.Dispose();
    }

    /// <summary>The new program deletes what an update left of the old one (and of a failed swap).</summary>
    public static void DeleteLeftovers(string programPath)
    {
        TryDelete(programPath + OldSuffix);
        TryDelete(programPath + NewSuffix);
    }

    /// <summary>A request that ran out of time (an <see cref="OperationCanceledException"/> the caller did not ask for).</summary>
    private static bool IsTimeout(Exception e, CancellationToken cancel) => e is OperationCanceledException && !cancel.IsCancellationRequested;

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file))
                File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static async Task<string> GetStringAsync(HttpClient http, string url, CancellationToken cancel)
    {
        using var response = await SendAsync(http, url, cancel);
        return await response.Content.ReadAsStringAsync(cancel);
    }

    private static async Task<byte[]> GetBytesAsync(HttpClient http, string url, CancellationToken cancel)
    {
        using var response = await SendAsync(http, url, cancel);
        return await response.Content.ReadAsByteArrayAsync(cancel);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, string url, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(ReleaseFeedClient.UserAgent);
        var response = await http.SendAsync(request, cancel);
        try
        {
            return response.EnsureSuccessStatusCode();
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}
