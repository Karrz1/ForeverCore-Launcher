using System.ComponentModel;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace WowForeverLauncher.Core.Bots;

public interface IOllamaInstaller
{
    /// <summary>Installs Ollama and leaves it findable by <see cref="OllamaService.FindExecutable"/>.</summary>
    /// <exception cref="AiBotsException">Something the player can fix or retry went wrong.</exception>
    Task InstallAsync(AiJobStatus status, CancellationToken cancel);
}

/// <summary>
/// Linux: unpacks the official release archive (ollama-linux-{amd64,arm64}.tar.zst from github.com/ollama/ollama, plus the ROCm add-on for
/// AMD cards) into a folder of the launcher, so no root rights are needed. The archive is checked against the SHA-256 GitHub lists for it.
/// Unpacking runs the system <c>tar</c>, which needs <c>zstd</c> for .tar.zst.
/// </summary>
public sealed class LinuxOllamaInstaller(
    BotPaths paths,
    HttpClient http,
    ResumableDownloader downloader,
    IProcessRunner runner,
    IHardwareProbe hardware,
    Architecture architecture,
    string releaseApi = OllamaRelease.LatestApi) : IOllamaInstaller
{
    /// <summary>Names of the archives to fetch for this CPU, base archive first. Null when Ollama has no build for it.</summary>
    public static IReadOnlyList<string>? AssetNames(Architecture architecture, bool amdGpu, string extension = ".tar.zst")
    {
        var arch = architecture switch { Architecture.X64 => "amd64", Architecture.Arm64 => "arm64", _ => null };
        if (arch is null)
            return null;
        var names = new List<string> { $"ollama-linux-{arch}{extension}" };
        if (amdGpu && arch == "amd64")
            names.Add($"ollama-linux-amd64-rocm{extension}");
        return names;
    }

    public async Task InstallAsync(AiJobStatus status, CancellationToken cancel)
    {
        status.Set("Looking up the latest Ollama...");
        var hasAmd = (await hardware.DetectAsync(cancel)).AmdGpu;
        var assets = await ResolveAssetsAsync(hasAmd, cancel);

        Directory.CreateDirectory(paths.DownloadsDir);
        var staging = paths.OllamaDir + ".new";
        Provisioning.TryDeleteDirectory(staging);
        Directory.CreateDirectory(staging);
        var archives = new List<string>();
        foreach (var asset in assets)
        {
            var archive = Path.Combine(paths.DownloadsDir, asset.Name);
            archives.Add(archive);
            status.Set("Downloading Ollama...", 0);
            try
            {
                await downloader.DownloadAsync(asset.Url, archive, status.ShowDownload, cancel);
            }
            catch (Exception e) when (e is HttpRequestException or IOException)
            {
                throw new AiBotsException($"Ollama could not be downloaded ({e.Message}). Check the internet connection and press the button again, or install Ollama yourself (ollama.com).");
            }

            status.Set("Checking the download...");
            if (!string.Equals(await Provisioning.Sha256HexAsync(archive, cancel), asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Provisioning.TryDelete(archive);
                throw new AiBotsException("The downloaded Ollama archive does not match its SHA-256, so it was not unpacked and was deleted. Press the button again.");
            }

            status.Set("Unpacking Ollama (a minute or two)...");
            await ExtractAsync(archive, staging, cancel);
        }

        if (!File.Exists(Path.Combine(staging, "bin", "ollama")))
            throw new AiBotsException("The Ollama archive did not contain bin/ollama.");
        Provisioning.Swap(staging, paths.OllamaDir);
        foreach (var archive in archives)
            Provisioning.TryDelete(archive);
    }

    private async Task ExtractAsync(string archive, string target, CancellationToken cancel)
    {
        var flag = archive.EndsWith(".tar.zst", StringComparison.Ordinal) ? "--zstd" : "-z";
        ProcessResult result;
        try
        {
            result = await runner.RunAsync(new ProcessSpec("tar", [flag, "-xf", archive, "-C", target]), cancel);
        }
        catch (Win32Exception)
        {
            throw new AiBotsException("The tar program is missing, so Ollama could not be unpacked. Install tar and zstd with your package manager and press the button again.");
        }
        if (result.ExitCode != 0)
            throw new AiBotsException($"Ollama could not be unpacked ({Provisioning.FirstLine(result.Error)}). Install zstd with your package manager if it is missing, then press the button again.");
    }

    /// <summary>Picks the archives out of the latest release's asset list, with the SHA-256 of each.</summary>
    public Task<IReadOnlyList<OllamaAsset>> ResolveAssetsAsync(bool amdGpu, CancellationToken cancel)
    {
        var wanted = AssetNames(architecture, amdGpu)
            ?? throw new AiBotsException($"Ollama has no Linux build for this processor ({architecture}). Install it yourself from ollama.com.");
        return OllamaRelease.ResolveAsync(http, releaseApi, wanted, cancel);
    }
}

/// <summary>
/// macOS: unpacks the official release archive (ollama-darwin.tgz from github.com/ollama/ollama: the <c>ollama</c> program with its Metal and
/// ggml libraries side by side) into the <c>bin</c> folder of a folder of the launcher, so no admin rights and no Ollama.app are needed. The archive is checked against the
/// SHA-256 GitHub lists for it. Unpacking runs the system <c>tar</c>; files written by it carry no quarantine mark, so Gatekeeper stays quiet.
/// </summary>
public sealed class MacOllamaInstaller(
    BotPaths paths,
    HttpClient http,
    ResumableDownloader downloader,
    IProcessRunner runner,
    string releaseApi = OllamaRelease.LatestApi) : IOllamaInstaller
{
    public const string AssetName = "ollama-darwin.tgz";

    public async Task InstallAsync(AiJobStatus status, CancellationToken cancel)
    {
        status.Set("Looking up the latest Ollama...");
        var asset = (await OllamaRelease.ResolveAsync(http, releaseApi, [AssetName], cancel)).Single();

        Directory.CreateDirectory(paths.DownloadsDir);
        var archive = Path.Combine(paths.DownloadsDir, asset.Name);
        status.Set("Downloading Ollama...", 0);
        try
        {
            await downloader.DownloadAsync(asset.Url, archive, status.ShowDownload, cancel);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new AiBotsException($"Ollama could not be downloaded ({e.Message}). Check the internet connection and press the button again, or install Ollama yourself (ollama.com, or brew install ollama).");
        }

        status.Set("Checking the download...");
        if (!string.Equals(await Provisioning.Sha256HexAsync(archive, cancel), asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            Provisioning.TryDelete(archive);
            throw new AiBotsException("The downloaded Ollama archive does not match its SHA-256, so it was not unpacked and was deleted. Press the button again.");
        }

        status.Set("Unpacking Ollama (a minute or two)...");
        var staging = paths.OllamaDir + ".new";
        // the archive is flat (the program with its libraries beside it); it goes into bin, where the Linux layout keeps the program
        var bin = Path.Combine(staging, "bin");
        Provisioning.TryDeleteDirectory(staging);
        Directory.CreateDirectory(bin);
        ProcessResult result;
        try
        {
            result = await runner.RunAsync(new ProcessSpec("tar", ["-xzf", archive, "-C", bin]), cancel);
        }
        catch (Win32Exception)
        {
            throw new AiBotsException("The tar program is missing, so Ollama could not be unpacked. Install the Xcode command line tools (xcode-select --install) and press the button again.");
        }
        if (result.ExitCode != 0)
        {
            Provisioning.TryDeleteDirectory(staging);
            throw new AiBotsException($"Ollama could not be unpacked ({Provisioning.FirstLine(result.Error)}). Press the button again.");
        }

        if (!File.Exists(Path.Combine(bin, "ollama")))
        {
            Provisioning.TryDeleteDirectory(staging);
            throw new AiBotsException("The Ollama archive did not contain the ollama program.");
        }
        Provisioning.Swap(staging, paths.OllamaDir);
        Provisioning.TryDelete(archive);
    }
}

/// <summary>Who signed an installer; null when it is not validly signed.</summary>
public interface ISignatureReader
{
    string? Signer(string path);
}

/// <summary>Windows: downloads Ollama's own installer, checks its Authenticode signature is Ollama Inc.'s and runs it silently.</summary>
public sealed class WindowsOllamaInstaller(BotPaths paths, ResumableDownloader downloader, IProcessRunner runner, ISignatureReader signatures, OllamaService ollama) : IOllamaInstaller
{
    public const string SetupUrl = "https://ollama.com/download/OllamaSetup.exe";
    public const string Signer = "Ollama Inc.";

    public async Task InstallAsync(AiJobStatus status, CancellationToken cancel)
    {
        Directory.CreateDirectory(paths.DownloadsDir);
        var setup = Path.Combine(paths.DownloadsDir, "OllamaSetup.exe");
        for (var attempt = 1; ; attempt++)
        {
            status.Set("Downloading Ollama...", 0);
            try
            {
                await downloader.DownloadAsync(new Uri(SetupUrl), setup, status.ShowDownload, cancel);
            }
            catch (Exception e) when (e is HttpRequestException or IOException)
            {
                throw new AiBotsException($"Ollama could not be downloaded ({e.Message}). Check the internet connection and press the button again.");
            }

            status.Set("Checking the download...");
            var signer = signatures.Signer(setup);
            if (signer == Signer)
                break;
            Provisioning.TryDelete(setup);
            if (attempt == 2)
                throw new AiBotsException($"The downloaded Ollama installer is not signed by Ollama ({signer ?? "no valid signature"}), so it was not run and was deleted. Press the button again, or install Ollama yourself from ollama.com.");
        }

        status.Set("Installing Ollama (a minute or two)...");
        var result = await runner.RunAsync(new ProcessSpec(setup, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-"]), cancel);
        if (result.ExitCode != 0)
            throw new AiBotsException($"Ollama's installer did not finish (code {result.ExitCode}). You can install it from ollama.com yourself, then press the button again.");
        Provisioning.TryDelete(setup);
        if (ollama.FindExecutable() is null)
            throw new AiBotsException("Ollama's installer did not finish (code -). You can install it from ollama.com yourself, then press the button again.");
    }
}

/// <summary>WinVerifyTrust on the file, then the subject name of the signing certificate.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAuthenticode : ISignatureReader
{
    private const uint UiNone = 2, ChoiceFile = 1, CacheOnlyUrlRetrieval = 64;
    private static Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential)]
    private struct FileData
    {
        public uint Size;
        public nint FilePath, File, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint PolicyCallbackData, SipClientData;
        public uint UiChoice, RevocationChecks, UnionChoice;
        public nint File;
        public uint StateAction;
        public nint StateData, UrlReference;
        public uint ProvFlags, UiContext;
        public nint SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid action, ref TrustData data);

    public string? Signer(string path)
    {
        var filePath = Marshal.StringToHGlobalUni(path);
        var fileData = Marshal.AllocHGlobal(Marshal.SizeOf<FileData>());
        try
        {
            Marshal.StructureToPtr(new FileData { Size = (uint)Marshal.SizeOf<FileData>(), FilePath = filePath }, fileData, false);
            var trust = new TrustData
            {
                Size = (uint)Marshal.SizeOf<TrustData>(),
                UiChoice = UiNone,
                UnionChoice = ChoiceFile,
                File = fileData,
                ProvFlags = CacheOnlyUrlRetrieval,
            };
            if (WinVerifyTrust(0, ref GenericVerifyV2, ref trust) != 0)
                return null;
#pragma warning disable SYSLIB0057 // X509CertificateLoader cannot read the signer out of a signed .exe; this is the only API that can
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return certificate.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(fileData);
            Marshal.FreeHGlobal(filePath);
        }
    }
}

/// <summary>An archive of an Ollama release and the SHA-256 GitHub lists for it.</summary>
public sealed record OllamaAsset(string Name, Uri Url, string Sha256);

/// <summary>Looks up the latest Ollama release on GitHub and returns the wanted archives with their checksums (shared by the Linux and macOS installers).</summary>
internal static class OllamaRelease
{
    public const string LatestApi = "https://api.github.com/repos/ollama/ollama/releases/latest";

    public static async Task<IReadOnlyList<OllamaAsset>> ResolveAsync(HttpClient http, string releaseApi, IReadOnlyList<string> wanted, CancellationToken cancel)
    {
        JsonDocument release;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, releaseApi);
            request.Headers.UserAgent.ParseAdd("wow-forever-launcher");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await http.SendAsync(request, cancel);
            response.EnsureSuccessStatusCode();
            release = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancel), cancellationToken: cancel);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw new AiBotsException($"The latest Ollama release could not be looked up ({e.Message}). Check the internet connection and press the button again.");
        }

        using (release)
        {
            var assets = release.RootElement.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToList() : [];
            string? Field(JsonElement asset, string name) => asset.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            JsonElement? Find(string name) => assets.Cast<JsonElement?>().FirstOrDefault(a => Field(a!.Value, "name") == name);

            Dictionary<string, string>? sums = null;
            var result = new List<OllamaAsset>();
            foreach (var name in wanted)
            {
                if (Find(name) is not { } asset || Field(asset, "browser_download_url") is not { } url)
                    throw new AiBotsException($"The latest Ollama release has no {name}. Install Ollama yourself from ollama.com.");
                var digest = Field(asset, "digest");
                string? sha = digest is not null && digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest[7..] : null;
                if (sha is null)
                {
                    sums ??= await ReadSumsAsync(http, Find("sha256sum.txt") is { } sumAsset ? Field(sumAsset, "browser_download_url") : null, cancel);
                    sums.TryGetValue(name, out sha);
                }
                if (sha is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                    throw new AiBotsException($"No checksum is published for {name}, so it was not downloaded. Install Ollama yourself from ollama.com.");
                result.Add(new OllamaAsset(name, uri, sha));
            }
            return result;
        }
    }

    private static async Task<Dictionary<string, string>> ReadSumsAsync(HttpClient http, string? url, CancellationToken cancel)
    {
        var sums = new Dictionary<string, string>();
        if (url is null)
            return sums;
        try
        {
            foreach (var line in (await http.GetStringAsync(url, cancel)).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length == 2)
                    sums[parts[1].TrimStart('*')] = parts[0];
            }
        }
        catch (HttpRequestException)
        {
        }
        return sums;
    }
}
