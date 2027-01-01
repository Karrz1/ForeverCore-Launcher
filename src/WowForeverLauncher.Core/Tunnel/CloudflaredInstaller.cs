using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>Downloads and verifies the cloudflared binary into <c>{root}/tunnel</c>.</summary>
public sealed class CloudflaredInstaller
{
    private static readonly TimeSpan IoTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReachTimeout = TimeSpan.FromSeconds(10);
    private static readonly string[] ReachHosts = ["https://api.trycloudflare.com/", "https://github.com/"];
    private const string UserAgent = "wow-forever-launcher";

    private readonly CloudflaredAsset asset;
    private readonly HttpMessageHandler? handler;

    public CloudflaredInstaller(string root, CloudflaredAsset? asset = null, HttpMessageHandler? handler = null)
    {
        this.asset = asset ?? CloudflaredAsset.Current;
        this.handler = handler;
        Folder = Path.Combine(root, "tunnel");
    }

    public string Folder { get; }
    public string ExePath => Path.Combine(Folder, asset.LocalFileName);

    public bool IsReady()
    {
        try
        {
            var file = new FileInfo(ExePath);
            return file.Exists && file.Length == asset.InstalledSize && FileSha256(file.FullName) == asset.InstalledSha256;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>False when neither Cloudflare nor GitHub can be reached (offline or blocked); any HTTP answer counts as reachable.</summary>
    public async Task<bool> IsReachableAsync(CancellationToken cancel = default)
    {
        using var http = NewClient(ReachTimeout, followRedirects: false);
        foreach (var url in ReachHosts)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, url);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            }
            catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.ProxyTunnelError)
            {
                return false;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return false;
            }
            catch (HttpRequestException)
            {
            }
        }
        return true;
    }

    /// <summary>Makes <see cref="ExePath"/> a verified binary, downloading it when missing or wrong. Progress is 0-100.</summary>
    public async Task EnsureAsync(IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        if (IsReady())
            return;

        Directory.CreateDirectory(Folder);
        foreach (var stale in Directory.GetFiles(Folder, "cloudflared*"))
        {
            try
            {
                File.Delete(stale);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        var part = ExePath + ".part";
        try
        {
            string hash;
            using (var http = NewClient(IoTimeout))
            {
                HttpResponseMessage response;
                try
                {
                    response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
                }
                catch (HttpRequestException e)
                {
                    throw new IOException(DownloadError(e.Message), e);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    throw new IOException(DownloadError("timed out"));
                }
                using var _ = response;
                if (!response.IsSuccessStatusCode)
                    throw new IOException(DownloadError($"HTTP {(int)response.StatusCode}"));
                await using var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                hash = await CopyVerifiedAsync(source, part, progress, cancel).ConfigureAwait(false);
            }
            if (hash != asset.Sha256)
                throw new IOException(DownloadError("checksum"));
            if (asset.IsArchive)
            {
                ExtractBinary(part);
                File.Delete(part);
            }
            else
                File.Move(part, ExePath, overwrite: true);
        }
        catch
        {
            File.Delete(part);
            throw;
        }

        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(ExePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    /// <summary>
    /// Writes the archive's <c>cloudflared</c> entry to <see cref="ExePath"/> after checking it against the pinned binary hash.
    /// Only that one entry is read, and it is written to a fixed path, so entry names in the archive cannot place files elsewhere.
    /// </summary>
    private void ExtractBinary(string archivePath)
    {
        var binary = ExePath + ".bin";
        try
        {
            using (var archive = File.OpenRead(archivePath))
            using (var gzip = new GZipStream(archive, CompressionMode.Decompress))
            using (var tar = new TarReader(gzip))
            {
                TarEntry? entry;
                while ((entry = tar.GetNextEntry(copyData: false)) != null
                       && !(entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile && IsBinaryName(entry.Name)))
                {
                }
                if (entry?.DataStream is not { } data)
                    throw new IOException(DownloadError("archive"));
                if (entry.Length != asset.InstalledSize)
                    throw new IOException(DownloadError("checksum"));
                using var output = File.Create(binary);
                data.CopyTo(output);
            }
            if (FileSha256(binary) != asset.InstalledSha256)
                throw new IOException(DownloadError("checksum"));
            File.Move(binary, ExePath, overwrite: true);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            throw new IOException(DownloadError("archive"), e);
        }
        finally
        {
            File.Delete(binary);
        }
    }

    private static bool IsBinaryName(string name) => name is "cloudflared" or "./cloudflared";

    private async Task<string> CopyVerifiedAsync(Stream source, string path, IProgress<int>? progress, CancellationToken cancel)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        await using var file = File.Create(path);
        var buffer = new byte[65536];
        long total = 0;
        var lastPercent = -1;
        while (true)
        {
            stalled.CancelAfter(IoTimeout);
            int read;
            try
            {
                read = await source.ReadAsync(buffer, stalled.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new IOException(DownloadError("timed out"));
            }
            if (read == 0)
                break;
            total += read;
            if (total > asset.Size)
                throw new IOException(DownloadError("too large"));
            sha.AppendData(buffer, 0, read);
            await file.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);

            var percent = (int)(total * 100 / asset.Size);
            if (percent != lastPercent)
            {
                lastPercent = percent;
                progress?.Report(percent);
            }
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    // The reachability check wants the first answer only (an error page or a redirect counts), so it never follows a redirect.
    private HttpClient NewClient(TimeSpan timeout, bool followRedirects = true)
    {
        var http = handler != null ? new HttpClient(handler, disposeHandler: false)
            : followRedirects ? new HttpClient()
            : new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        http.Timeout = timeout;
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return http;
    }

    private static string DownloadError(string reason) => Localizer.Current.T("tunnel.err.download", reason);

    private static string FileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
