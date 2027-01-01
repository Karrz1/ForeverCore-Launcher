using System.ComponentModel;
using System.IO.Compression;
using System.Text.Json;

namespace WowForeverLauncher.Core.Bots;

/// <summary>Makes a Python the bridge program can run in under <see cref="BotPaths.PythonDir"/>.</summary>
public interface IPythonProvisioner
{
    string PythonExe { get; }
    bool IsReady { get; }

    /// <exception cref="AiBotsException">No suitable Python could be set up.</exception>
    Task EnsureAsync(AiJobStatus status, CancellationToken cancel);

    void Remove();
}

/// <summary>
/// Linux and macOS: a virtual environment made from the system python3 (the bridge program uses the standard library only, so nothing is installed
/// into it). Needs python3 with the venv module; Debian-family systems package that as python3-venv. On macOS the Python is looked for where Homebrew
/// and the command line tools put it (see <see cref="MacCandidates"/>), because /usr/bin/python3 may only be a stub that opens an install dialog.
/// </summary>
public sealed class VenvPythonProvisioner(BotPaths paths, IProcessRunner runner, Func<string, string?>? which = null) : IPythonProvisioner
{
    public const int MinMinor = 8;

    private readonly Func<string, string?> _which = which ?? (name => FindOnPath(name));

    // A caller that supplies its own lookup (tests) decides where python3 is; otherwise macOS searches its usual places.
    private readonly bool _searchMac = which is null && OperatingSystem.IsMacOS();

    public string PythonExe => Path.Combine(paths.PythonDir, "bin", "python");
    public bool IsReady => File.Exists(PythonExe);

    public async Task EnsureAsync(AiJobStatus status, CancellationToken cancel)
    {
        status.Set("Setting up Python for the chat program...");
        var system = _searchMac ? await FindMacPythonAsync(cancel)
            : _which("python3")
            ?? throw new AiBotsException("Python 3 is not installed. Install it with your package manager (on Debian or Ubuntu: sudo apt install python3 python3-venv), then press the button again.");
        if (!_searchMac)
            await CheckVersionAsync(system, cancel);

        var staging = paths.PythonDir + ".new";
        Provisioning.TryDeleteDirectory(staging);
        ProcessResult result;
        try
        {
            result = await runner.RunAsync(new ProcessSpec(system, ["-m", "venv", staging]), cancel);
        }
        catch (Win32Exception e)
        {
            throw new AiBotsException($"Python could not be started ({e.Message}).");
        }
        if (result.ExitCode != 0 || !File.Exists(Path.Combine(staging, "bin", "python")))
        {
            Provisioning.TryDeleteDirectory(staging);
            throw new AiBotsException($"Python could not be set up ({Provisioning.FirstLine(result.Error)}). {(_searchMac ? "Run brew install python" : "On Debian or Ubuntu install python3-venv")}, then press the button again.");
        }
        Provisioning.Swap(staging, paths.PythonDir);
    }

    public void Remove() => Provisioning.TryDeleteDirectory(paths.PythonDir);

    private async Task CheckVersionAsync(string python, CancellationToken cancel)
    {
        var (ok, found) = await ReadVersionAsync(python, cancel);
        if (!ok)
            throw new AiBotsException($"Python 3.{MinMinor} or newer is needed for the chat program (found {found}). Install a newer python3 and press the button again.");
    }

    private async Task<(bool Ok, string Found)> ReadVersionAsync(string python, CancellationToken cancel)
    {
        var result = await runner.RunAsync(new ProcessSpec(python, ["-c", "import sys; print('%d.%d' % sys.version_info[:2])"]), cancel);
        var parts = result.Output.Trim().Split('.');
        var ok = result.ExitCode == 0 && parts.Length == 2 && int.TryParse(parts[0], out var major) && int.TryParse(parts[1], out var minor)
                 && (major > 3 || (major == 3 && minor >= MinMinor));
        return (ok, result.ExitCode == 0 ? result.Output.Trim() : "none");
    }

    /// <summary>
    /// Python 3 locations to try on macOS, best first: Homebrew (Apple Silicon, then Intel), the real binary inside the command line tools, then
    /// python3 on the PATH. /usr/bin/python3 is left out: without the command line tools it is a stub that pops up an install dialog when run.
    /// </summary>
    public static IReadOnlyList<string> MacCandidates(string? path = null, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        var list = new List<string> { "/opt/homebrew/bin/python3", "/usr/local/bin/python3", "/Library/Developer/CommandLineTools/usr/bin/python3" };
        if (FindOnPath("python3", WithoutUsrBin(path ?? Environment.GetEnvironmentVariable("PATH") ?? ""), exists) is { } onPath)
            list.Add(onPath);
        return list.Distinct().Where(exists).ToList();
    }

    private static string WithoutUsrBin(string path)
        => string.Join(Path.PathSeparator, path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Where(d => d.TrimEnd('/') != "/usr/bin"));

    private async Task<string> FindMacPythonAsync(CancellationToken cancel)
    {
        var found = "none";
        foreach (var candidate in MacCandidates())
        {
            try
            {
                var (ok, version) = await ReadVersionAsync(candidate, cancel);
                if (ok)
                    return candidate;
                found = version;
            }
            catch (Win32Exception)
            {
            }
        }
        throw new AiBotsException($"Python 3.{MinMinor} or newer is needed for the chat program (found {found}). Install it with Homebrew (brew install python; get Homebrew from brew.sh), then press the button again.");
    }

    public static string? FindOnPath(string name, string? path = null, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        foreach (var dir in (path ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim().Trim('"'), name);
            if (exists(candidate))
                return candidate;
        }
        return null;
    }
}

/// <summary>Windows: the embeddable Python from python.org, found through python.org's release index and checked against its SHA-256.</summary>
public sealed class EmbeddedPythonProvisioner(BotPaths paths, HttpClient http, ResumableDownloader downloader) : IPythonProvisioner
{
    public const string IndexUrl = "https://www.python.org/ftp/python/3.12.10/windows-3.12.10.json";
    public const string PackageId = "pythonembed-3.12-64";

    public string PythonExe => Path.Combine(paths.PythonDir, "python.exe");
    public bool IsReady => File.Exists(PythonExe);

    public async Task EnsureAsync(AiJobStatus status, CancellationToken cancel)
    {
        status.Set("Downloading Python for the chat program...");
        var (url, sha256) = await ReadIndexAsync(cancel);
        var zip = Path.Combine(paths.DownloadsDir, "python-embed.zip");
        try
        {
            await downloader.DownloadAsync(url, zip, status.ShowDownload, cancel);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw PythonError(e.Message);
        }

        status.Set("Checking the download...");
        if (!string.Equals(await Provisioning.Sha256HexAsync(zip, cancel), sha256, StringComparison.OrdinalIgnoreCase))
        {
            Provisioning.TryDelete(zip);
            throw PythonError("SHA-256");
        }

        var staging = paths.PythonDir + ".new";
        Provisioning.TryDeleteDirectory(staging);
        ZipFile.ExtractToDirectory(zip, staging);
        if (!File.Exists(Path.Combine(staging, "python.exe")))
            throw PythonError("python.exe");
        Provisioning.Swap(staging, paths.PythonDir);
        Provisioning.TryDelete(zip);
    }

    public void Remove() => Provisioning.TryDeleteDirectory(paths.PythonDir);

    private async Task<(Uri Url, string Sha256)> ReadIndexAsync(CancellationToken cancel)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(IndexUrl, cancel));
            if (doc.RootElement.TryGetProperty("versions", out var versions) && versions.ValueKind == JsonValueKind.Array)
                foreach (var version in versions.EnumerateArray())
                {
                    if (!version.TryGetProperty("id", out var id) || id.GetString() != PackageId)
                        continue;
                    var url = version.TryGetProperty("url", out var u) ? u.GetString() : null;
                    string? hash = version.TryGetProperty("hash", out var h) && h.TryGetProperty("sha256", out var sha) ? sha.GetString() : null;
                    if (url is not null && hash is not null && url.StartsWith("https://www.python.org/", StringComparison.Ordinal))
                        return (new Uri(url), hash);
                }
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw PythonError(e.Message);
        }
        throw PythonError("index");
    }

    private static AiBotsException PythonError(string what)
        => new($"Python could not be set up ({what}). Check the internet connection and press the button again.");
}
