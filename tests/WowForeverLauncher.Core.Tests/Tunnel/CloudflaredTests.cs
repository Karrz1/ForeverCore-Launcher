using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("fl-tunnel-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public class CloudflaredTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private static CloudflaredAsset AssetFor(byte[] content, string fileName = "cloudflared-linux-amd64") =>
        new("1.2.3", fileName, Convert.ToHexString(SHA256.HashData(content)), content.Length);

    private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    [Fact]
    public void Windows_gets_the_exe_the_original_launcher_used()
    {
        var asset = CloudflaredAsset.For(OSPlatform.Windows, Architecture.X64);

        Assert.Equal("cloudflared-windows-amd64.exe", asset.FileName);
        Assert.Equal("https://github.com/cloudflare/cloudflared/releases/download/2026.10.3/cloudflared-windows-amd64.exe", asset.Url);
        Assert.Equal("76B2805253D0D6FFACB092A7ACFBEE99E7AF6917835C0C5410E23F3EF5052DA2", asset.Sha256);
        Assert.Equal(55329336, asset.Size);
        Assert.Equal("cloudflared-2026.10.3.exe", asset.LocalFileName);
    }

    [Theory]
    [InlineData(Architecture.X64, "cloudflared-linux-amd64")]
    [InlineData(Architecture.Arm64, "cloudflared-linux-arm64")]
    public void Linux_gets_a_binary_without_exe_suffix(Architecture architecture, string file)
    {
        var asset = CloudflaredAsset.For(OSPlatform.Linux, architecture);

        Assert.Equal(file, asset.FileName);
        Assert.EndsWith("/" + file, asset.Url);
        Assert.Equal("cloudflared-2026.10.3", asset.LocalFileName);
        Assert.Matches("^[0-9A-F]{64}$", asset.Sha256);
        Assert.True(asset.Size > 1_000_000);
    }

    [Theory]
    [InlineData(Architecture.Arm64, "cloudflared-darwin-arm64.tgz", "1165D14B6F6360A3B8C283D7D1100024D6EC7CD9BC9E32519E96150645F3EC55", 19841881, 39533376)]
    [InlineData(Architecture.X64, "cloudflared-darwin-amd64.tgz", "81B7B85F2376815C4F59B1AA323887B62E16CE8B67555C2E1577DC23F2A82000", 21823395, 42468448)]
    public void Mac_gets_a_tgz_holding_the_binary(Architecture architecture, string file, string sha, long size, long binarySize)
    {
        var asset = CloudflaredAsset.For(OSPlatform.OSX, architecture);

        Assert.Equal(file, asset.FileName);
        Assert.Equal("https://github.com/cloudflare/cloudflared/releases/download/2026.10.3/" + file, asset.Url);
        Assert.True(asset.IsArchive);
        Assert.Equal(sha, asset.Sha256);
        Assert.Equal(size, asset.Size);
        Assert.Equal(binarySize, asset.InstalledSize);
        Assert.Matches("^[0-9A-F]{64}$", asset.InstalledSha256);
        Assert.NotEqual(asset.Sha256, asset.InstalledSha256);
        Assert.Equal("cloudflared-2026.10.3", asset.LocalFileName);
    }

    [Theory]
    [InlineData(Architecture.X86)]
    [InlineData(Architecture.Arm64)]
    public void Unpinned_windows_cpus_are_refused(Architecture architecture) =>
        Assert.Throws<PlatformNotSupportedException>(() => CloudflaredAsset.For(OSPlatform.Windows, architecture));

    [Fact]
    public void Unknown_operating_systems_are_refused() =>
        Assert.Throws<PlatformNotSupportedException>(() => CloudflaredAsset.For(OSPlatform.FreeBSD, Architecture.X64));

    [Fact]
    public void Current_asset_matches_this_machine()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
            return;
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
            return;

        Assert.Equal(OperatingSystem.IsWindows(), CloudflaredAsset.Current.FileName.EndsWith(".exe", StringComparison.Ordinal));
        Assert.Equal(OperatingSystem.IsMacOS(), CloudflaredAsset.Current.IsArchive);
    }

    [Theory]
    [InlineData("2026-11-12T10:00:00Z INF |  https://quick-brown-fox-12.trycloudflare.com                                      |", "quick-brown-fox-12")]
    [InlineData("INF Requesting new quick Tunnel on trycloudflare.com... https://abc.trycloudflare.com", "abc")]
    [InlineData("Post \"https://api.trycloudflare.com/tunnel\": dial tcp: lookup failed", null)]
    [InlineData("INF Registered tunnel connection connIndex=0", null)]
    [InlineData("https://UPPER.trycloudflare.com", null)]
    [InlineData("http://plain.trycloudflare.com", null)]
    [InlineData("https://-bad.trycloudflare.com", null)]
    [InlineData("", null)]
    public void Tunnel_url_is_parsed_from_cloudflared_output(string line, string? label) =>
        Assert.Equal(label, CloudflaredOutput.TryGetLabel(line));

    [Fact]
    public void Registered_connection_line_is_recognised()
    {
        Assert.True(CloudflaredOutput.IsRegistered("2026-11-12T10:00:00Z INF Registered tunnel connection connIndex=0 location=cdg"));
        Assert.False(CloudflaredOutput.IsRegistered("INF Connection terminated"));
    }

    [Fact]
    public void TunnelState_goes_ready_only_after_a_label_and_a_registered_connection()
    {
        var state = new TunnelState();

        Assert.False(state.Apply("INF Registered tunnel connection connIndex=0"));
        Assert.False(state.Ready);
        Assert.True(state.Apply("https://fox.trycloudflare.com"));
        Assert.Equal("fox", state.Label);
        Assert.False(state.Ready);
        Assert.True(state.Apply("INF Registered tunnel connection connIndex=1"));
        Assert.True(state.Ready);
        Assert.False(state.Apply("INF Registered tunnel connection connIndex=2"));
        Assert.False(state.Apply("https://fox.trycloudflare.com"));
        Assert.True(state.Apply("https://cat.trycloudflare.com"));
        Assert.False(state.Ready);
    }

    [Fact]
    public async Task Missing_binary_is_not_ready_and_download_writes_a_verified_copy()
    {
        using var dir = new TempDir();
        var content = RandomNumberGenerator.GetBytes(200_000);
        var handler = new StubHandler(_ => Ok(content));
        var installer = new CloudflaredInstaller(dir.Path, AssetFor(content), handler);

        Assert.False(installer.IsReady());
        await installer.EnsureAsync();

        Assert.True(installer.IsReady());
        Assert.Equal(content, File.ReadAllBytes(installer.ExePath));
        Assert.Equal(Path.Combine(dir.Path, "tunnel", "cloudflared-1.2.3"), installer.ExePath);
        Assert.Equal("https://github.com/cloudflare/cloudflared/releases/download/1.2.3/cloudflared-linux-amd64", handler.Requests.Single().ToString());
        Assert.False(File.Exists(installer.ExePath + ".part"));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(installer.ExePath).HasFlag(UnixFileMode.UserExecute));
    }

    private static byte[] Tgz(params (string Name, byte[] Data)[] entries)
    {
        var tar = new MemoryStream();
        using (var writer = new TarWriter(tar, leaveOpen: true))
            foreach (var (name, data) in entries)
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(data) });
        var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(tar.ToArray());
        return packed.ToArray();
    }

    private static CloudflaredAsset ArchiveAssetFor(byte[] archive, byte[] binary) =>
        new("1.2.3", "cloudflared-darwin-arm64.tgz", Convert.ToHexString(SHA256.HashData(archive)), archive.Length,
            Convert.ToHexString(SHA256.HashData(binary)), binary.Length);

    [Fact]
    public async Task A_tgz_download_is_verified_and_its_binary_extracted()
    {
        using var dir = new TempDir();
        var binary = RandomNumberGenerator.GetBytes(50_000);
        var archive = Tgz(("cloudflared", binary));
        var handler = new StubHandler(_ => Ok(archive));
        var installer = new CloudflaredInstaller(dir.Path, ArchiveAssetFor(archive, binary), handler);

        Assert.False(installer.IsReady());
        await installer.EnsureAsync();

        Assert.True(installer.IsReady());
        Assert.Equal(binary, File.ReadAllBytes(installer.ExePath));
        Assert.Equal("https://github.com/cloudflare/cloudflared/releases/download/1.2.3/cloudflared-darwin-arm64.tgz", handler.Requests.Single().ToString());
        Assert.Equal([installer.ExePath], Directory.GetFiles(installer.Folder));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(installer.ExePath).HasFlag(UnixFileMode.UserExecute));

        handler.Requests.Clear();
        await installer.EnsureAsync();
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_tgz_with_a_tampered_checksum_is_rejected()
    {
        using var dir = new TempDir();
        var binary = RandomNumberGenerator.GetBytes(5_000);
        var archive = Tgz(("cloudflared", binary));
        var tampered = (byte[])archive.Clone();
        tampered[^20] ^= 1;
        var installer = new CloudflaredInstaller(dir.Path, ArchiveAssetFor(archive, binary), new StubHandler(_ => Ok(tampered)));

        var error = await Assert.ThrowsAsync<IOException>(() => installer.EnsureAsync());

        Assert.Contains("checksum", error.Message);
        Assert.Empty(Directory.GetFiles(installer.Folder));
    }

    [Fact]
    public async Task A_tgz_without_the_cloudflared_entry_is_rejected_and_other_entries_are_never_written()
    {
        using var dir = new TempDir();
        var binary = RandomNumberGenerator.GetBytes(5_000);
        var archive = Tgz(("../evil", [1, 2, 3]), ("sub/cloudflared", binary));
        var installer = new CloudflaredInstaller(dir.Path, ArchiveAssetFor(archive, binary), new StubHandler(_ => Ok(archive)));

        await Assert.ThrowsAsync<IOException>(() => installer.EnsureAsync());

        Assert.Empty(Directory.GetFiles(installer.Folder));
        Assert.False(File.Exists(Path.Combine(dir.Path, "evil")));
    }

    [Fact]
    public async Task A_tgz_whose_binary_differs_from_the_pinned_one_is_rejected()
    {
        using var dir = new TempDir();
        var binary = RandomNumberGenerator.GetBytes(5_000);
        var other = RandomNumberGenerator.GetBytes(5_000);
        var archive = Tgz(("cloudflared", other));
        var installer = new CloudflaredInstaller(dir.Path, ArchiveAssetFor(archive, binary), new StubHandler(_ => Ok(archive)));

        var error = await Assert.ThrowsAsync<IOException>(() => installer.EnsureAsync());

        Assert.Contains("checksum", error.Message);
        Assert.Empty(Directory.GetFiles(installer.Folder));
    }

    [Fact]
    public async Task Progress_reaches_100_percent()
    {
        using var dir = new TempDir();
        var content = RandomNumberGenerator.GetBytes(300_000);
        var installer = new CloudflaredInstaller(dir.Path, AssetFor(content), new StubHandler(_ => Ok(content)));
        var reports = new List<int>();

        await installer.EnsureAsync(new SyncProgress(reports.Add));

        Assert.Equal(100, reports[^1]);
        Assert.Equal(reports.Order().ToList(), reports);
    }

    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    [Fact]
    public async Task A_ready_binary_is_not_downloaded_again()
    {
        using var dir = new TempDir();
        var content = RandomNumberGenerator.GetBytes(10_000);
        var handler = new StubHandler(_ => Ok(content));
        var installer = new CloudflaredInstaller(dir.Path, AssetFor(content), handler);
        await installer.EnsureAsync();
        handler.Requests.Clear();

        await installer.EnsureAsync();

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_corrupt_copy_and_old_versions_are_replaced()
    {
        using var dir = new TempDir();
        var content = RandomNumberGenerator.GetBytes(10_000);
        var installer = new CloudflaredInstaller(dir.Path, AssetFor(content), new StubHandler(_ => Ok(content)));
        Directory.CreateDirectory(installer.Folder);
        var old = Path.Combine(installer.Folder, "cloudflared-0.9");
        File.WriteAllText(old, "old");
        File.WriteAllBytes(installer.ExePath, new byte[content.Length]);

        Assert.False(installer.IsReady());
        await installer.EnsureAsync();

        Assert.True(installer.IsReady());
        Assert.False(File.Exists(old));
    }

    [Fact]
    public async Task Wrong_checksum_is_rejected_and_leaves_nothing_behind()
    {
        using var dir = new TempDir();
        var content = RandomNumberGenerator.GetBytes(10_000);
        var tampered = (byte[])content.Clone();
        tampered[5] ^= 1;
        var installer = new CloudflaredInstaller(dir.Path, AssetFor(content), new StubHandler(_ => Ok(tampered)));

        var error = await Assert.ThrowsAsync<IOException>(() => installer.EnsureAsync());

        Assert.Contains("checksum", error.Message);
        Assert.Empty(Directory.GetFiles(installer.Folder));
    }

    [Fact]
    public async Task A_download_larger_than_expected_is_aborted()
    {
        using var dir = new TempDir();
        var content = RandomNumberGenerator.GetBytes(10_000);
        var installer = new CloudflaredInstaller(dir.Path, AssetFor(content), new StubHandler(_ => Ok(new byte[content.Length + 1])));

        var error = await Assert.ThrowsAsync<IOException>(() => installer.EnsureAsync());

        Assert.Contains("too large", error.Message);
        Assert.Empty(Directory.GetFiles(installer.Folder));
    }

    [Fact]
    public async Task A_truncated_download_fails_the_checksum()
    {
        using var dir = new TempDir();
        var content = RandomNumberGenerator.GetBytes(10_000);
        var installer = new CloudflaredInstaller(dir.Path, AssetFor(content), new StubHandler(_ => Ok(content[..9_000])));

        await Assert.ThrowsAsync<IOException>(() => installer.EnsureAsync());

        Assert.False(installer.IsReady());
    }

    [Fact]
    public async Task An_http_error_is_reported()
    {
        using var dir = new TempDir();
        var installer = new CloudflaredInstaller(dir.Path, AssetFor([1, 2, 3]), new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));

        var error = await Assert.ThrowsAsync<IOException>(() => installer.EnsureAsync());

        Assert.Contains("404", error.Message);
    }

    [Fact]
    public async Task Reachable_when_any_http_answer_comes_back()
    {
        using var dir = new TempDir();
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var installer = new CloudflaredInstaller(dir.Path, AssetFor([1]), handler);

        Assert.True(await installer.IsReachableAsync());
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Unreachable_when_the_name_cannot_be_resolved()
    {
        using var dir = new TempDir();
        var handler = new StubHandler(_ => throw new HttpRequestException(HttpRequestError.NameResolutionError));
        var installer = new CloudflaredInstaller(dir.Path, AssetFor([1]), handler);

        Assert.False(await installer.IsReachableAsync());
    }

    [Fact]
    public async Task Other_failures_do_not_count_as_blocked()
    {
        using var dir = new TempDir();
        var handler = new StubHandler(_ => throw new HttpRequestException(HttpRequestError.SecureConnectionError));
        var installer = new CloudflaredInstaller(dir.Path, AssetFor([1]), handler);

        Assert.True(await installer.IsReachableAsync());
    }
}
