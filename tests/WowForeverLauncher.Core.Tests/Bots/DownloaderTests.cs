using System.Net;
using System.Net.Http.Headers;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class DownloaderTests
{
    private static readonly byte[] Payload = Enumerable.Range(0, 300_000).Select(i => (byte)(i % 251)).ToArray();

    private static ResumableDownloader Downloader(FakeHandler handler, List<TimeSpan>? pauses = null)
        => new(new HttpClient(handler), (d, _) => { pauses?.Add(d); return Task.CompletedTask; });

    private static HttpResponseMessage Full(HttpRequestMessage _)
    {
        var response = FakeHandler.Bytes(Payload);
        response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
        return response;
    }

    [Fact]
    public async Task Downloads_to_the_file_and_cleans_up_the_part_files()
    {
        using var dir = new TempDir();
        var file = dir.Combine("out", "a.bin");
        var progress = new List<DownloadProgress>();

        await Downloader(new FakeHandler(Full)).DownloadAsync(new Uri("https://example.test/a.bin"), file, progress.Add, default);

        Assert.Equal(Payload, File.ReadAllBytes(file));
        Assert.False(File.Exists(file + ".part"));
        Assert.False(File.Exists(file + ".part.id"));
        Assert.Equal(Payload.Length, progress[^1].Completed);
        Assert.Equal(Payload.Length, progress[^1].Total);
    }

    [Fact]
    public async Task Resumes_from_the_part_file_with_range_and_if_range()
    {
        using var dir = new TempDir();
        var file = dir.Combine("a.bin");
        File.WriteAllBytes(file + ".part", Payload[..100_000]);
        File.WriteAllText(file + ".part.id", $"\"v1\"\n{Payload.Length}\n");
        var handler = new FakeHandler(request =>
        {
            Assert.Equal(100_000, request.Headers.Range!.Ranges.Single().From);
            Assert.Equal("\"v1\"", request.Headers.GetValues("If-Range").Single());
            return FakeHandler.Bytes(Payload[100_000..], HttpStatusCode.PartialContent);
        });

        await Downloader(handler).DownloadAsync(new Uri("https://example.test/a.bin"), file, _ => { }, default);

        Assert.Equal(Payload, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task Starts_over_when_the_part_file_has_no_validator()
    {
        using var dir = new TempDir();
        var file = dir.Combine("a.bin");
        File.WriteAllBytes(file + ".part", [1, 2, 3]);
        var handler = new FakeHandler(request =>
        {
            Assert.Null(request.Headers.Range);
            return Full(request);
        });
        await Downloader(handler).DownloadAsync(new Uri("https://example.test/a.bin"), file, _ => { }, default);
        Assert.Equal(Payload, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task Server_errors_are_retried_with_growing_pauses_then_succeed()
    {
        using var dir = new TempDir();
        var calls = 0;
        var pauses = new List<TimeSpan>();
        var notes = new List<string>();
        var handler = new FakeHandler(r => ++calls < 3 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Full(r));

        await Downloader(handler, pauses).DownloadAsync(new Uri("https://example.test/a.bin"), dir.Combine("a.bin"),
            p => { if (p.RetryNote is { } note) notes.Add(note); }, default);

        Assert.Equal(3, calls);
        Assert.Equal(2 + 4, pauses.Count); // 2 s after the first failure, 4 s after the second, one report per second
        Assert.Equal("Download stopped (HTTP 503): trying again (2 of 8) in 2 s...", notes[0]);
    }

    [Fact]
    public async Task A_404_fails_at_once()
    {
        using var dir = new TempDir();
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => Downloader(handler).DownloadAsync(new Uri("https://example.test/x"), dir.Combine("x"), _ => { }, default));
        Assert.Equal(HttpStatusCode.NotFound, e.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Gives_up_after_the_last_attempt()
    {
        using var dir = new TempDir();
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        var e = await Assert.ThrowsAsync<IOException>(() => Downloader(handler).DownloadAsync(new Uri("https://example.test/x"), dir.Combine("x"), _ => { }, default));
        Assert.Equal("HTTP 502", e.Message);
        Assert.Equal(ResumableDownloader.MaxAttempts, handler.Requests.Count);
    }

    [Fact]
    public async Task A_cancelled_download_throws_and_keeps_nothing_final()
    {
        using var dir = new TempDir();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Downloader(new FakeHandler(Full)).DownloadAsync(new Uri("https://example.test/x"), dir.Combine("x"), _ => { }, cts.Token));
        Assert.False(File.Exists(dir.Combine("x")));
    }
}
