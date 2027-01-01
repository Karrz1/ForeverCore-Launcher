using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace WowForeverLauncher.Core.Bots;

/// <param name="Total">Bytes the whole file has; -1 when the server did not say.</param>
/// <param name="RetryNote">Set while waiting to try again after a broken download.</param>
public sealed record DownloadProgress(long Completed, long Total, string? RetryNote = null);

/// <summary>
/// Downloads a big file to <c>file.part</c> and resumes it after a break (Range + If-Range, with the validator kept in <c>file.part.id</c>),
/// trying again with growing pauses. Gives up at once on a client error such as 404.
/// </summary>
public sealed class ResumableDownloader(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    public const int MaxAttempts = 8;
    private const string UserAgent = "wow-forever-launcher";
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    /// <exception cref="HttpRequestException">The server refused the file (client error), or the last attempt failed.</exception>
    /// <exception cref="IOException">The connection kept breaking.</exception>
    public async Task DownloadAsync(Uri url, string file, Action<DownloadProgress> report, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var part = file + ".part";
        var idFile = part + ".id";
        report(new DownloadProgress(0, -1));
        for (var attempt = 1; ; attempt++)
        {
            cancel.ThrowIfCancellationRequested();
            var (tag, size) = ReadId(idFile);
            var have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (have > 0 && (tag is null || (size > 0 && have > size)))
            {
                DeletePart(part);
                (have, tag) = (0, null);
            }

            string reason;
            try
            {
                await DownloadOnceAsync(url, part, idFile, have, tag, report, cancel);
                break;
            }
            catch (HttpRequestException e) when (e.StatusCode is { } status)
            {
                if (status == HttpStatusCode.RequestedRangeNotSatisfiable && have > 0 && size > 0 && have == size)
                    break; // the file was already complete
                if (status == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    DeletePart(part);
                    reason = "HTTP 416";
                }
                else if ((int)status is >= 400 and < 500 && status is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests))
                {
                    throw;
                }
                else
                {
                    reason = $"HTTP {(int)status}";
                }
            }
            catch (Exception e) when (e is HttpRequestException or IOException && !cancel.IsCancellationRequested)
            {
                reason = e.Message;
            }
            if (attempt >= MaxAttempts)
                throw new IOException(reason);

            if (reason.Length > 90)
                reason = reason[..90] + "...";
            for (var seconds = Math.Min(30, 1 << attempt); seconds > 0; seconds--)
            {
                report(new DownloadProgress(have, size, $"Download stopped ({reason}): trying again ({attempt + 1} of {MaxAttempts}) in {seconds} s..."));
                await _delay(TimeSpan.FromSeconds(1), cancel);
            }
        }

        if (File.Exists(file))
            File.Delete(file);
        File.Move(part, file);
        TryDelete(idFile);
    }

    private async Task DownloadOnceAsync(Uri url, string part, string idFile, long have, string? tag, Action<DownloadProgress> report, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        if (have > 0)
        {
            request.Headers.Range = new RangeHeaderValue(have, null);
            request.Headers.TryAddWithoutValidation("If-Range", tag);
        }
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stall.CancelAfter(StallLimit);
        try
        {
            await DownloadStreamAsync(request, part, idFile, have, report, stall, cancel);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("the connection stalled");
        }
    }

    private async Task DownloadStreamAsync(HttpRequestMessage request, string part, string idFile, long have, Action<DownloadProgress> report, CancellationTokenSource stall, CancellationToken cancel)
    {
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        response.EnsureSuccessStatusCode();

        var resumed = have > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        if (!resumed)
            have = 0;
        var total = response.Content.Headers.ContentLength is { } length ? have + length : -1;
        if (!resumed)
            SaveId(idFile, response, total);

        var done = have;
        await using var body = await response.Content.ReadAsStreamAsync(stall.Token);
        await using (var output = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write))
        {
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = await body.ReadAsync(buffer, stall.Token)) > 0)
            {
                stall.CancelAfter(StallLimit);
                await output.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                report(new DownloadProgress(done, total));
            }
        }
        if (total > 0 && done < total)
            throw new IOException($"the connection closed at {done >> 20} of {total >> 20} MB");
    }

    private static void SaveId(string idFile, HttpResponseMessage response, long total)
    {
        var validator = response.Headers.ETag?.ToString() ?? response.Content.Headers.LastModified?.ToString("R");
        try
        {
            if (!string.IsNullOrEmpty(validator))
                File.WriteAllText(idFile, $"{validator}\n{total}\n", Encoding.ASCII);
            else
                TryDelete(idFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static (string? Tag, long Size) ReadId(string idFile)
    {
        try
        {
            if (File.Exists(idFile))
            {
                var lines = File.ReadAllLines(idFile);
                var tag = lines.Length > 0 && lines[0].Trim().Length > 0 ? lines[0].Trim() : null;
                var size = lines.Length > 1 && long.TryParse(lines[1].Trim(), out var s) ? s : -1;
                return (tag, size);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return (null, -1);
    }

    private static void DeletePart(string part)
    {
        TryDelete(part);
        TryDelete(part + ".id");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
