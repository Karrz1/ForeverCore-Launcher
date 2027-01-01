using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

public class LogTailTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fl-log-").FullName;
    private string Path_(string name = "Server.log") => Path.Combine(_dir, name);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ReadLast_returns_the_last_lines_in_order()
    {
        File.WriteAllLines(Path_(), Enumerable.Range(1, 100).Select(i => $"line {i}"));

        Assert.Equal(["line 98", "line 99", "line 100"], LogTail.ReadLast(Path_(), 3));
        Assert.Equal(100, LogTail.ReadLast(Path_(), 500).Count);
    }

    [Fact]
    public void ReadLast_handles_crlf_a_missing_final_newline_and_empty_or_missing_files()
    {
        File.WriteAllText(Path_(), "a\r\nb\r\nc");
        Assert.Equal(["b", "c"], LogTail.ReadLast(Path_(), 2));
        File.WriteAllText(Path_("empty.log"), "");
        Assert.Empty(LogTail.ReadLast(Path_("empty.log"), 5));
        Assert.Empty(LogTail.ReadLast(Path_("nope.log"), 5));
    }

    [Fact]
    public void ReadLast_reads_across_many_chunks_and_multibyte_characters()
    {
        var lines = Enumerable.Range(1, 5000).Select(i => $"ligne {i} é€ " + new string('x', 40)).ToArray();
        File.WriteAllLines(Path_(), lines);

        Assert.Equal(lines[^1000..], LogTail.ReadLast(Path_(), 1000));
    }

    [Fact]
    public void ReadLast_works_on_a_file_that_another_process_keeps_open_for_writing()
    {
        using var writer = new FileStream(Path_(), FileMode.Create, FileAccess.Write, FileShare.Read);
        writer.Write("one\ntwo\n"u8);
        writer.Flush();

        Assert.Equal(["one", "two"], LogTail.ReadLast(Path_(), 5));
    }

    [Fact]
    public async Task Follow_yields_the_tail_then_new_lines_and_survives_truncation_and_a_late_file()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var seen = new List<string>();
        var follower = Task.Run(async () =>
        {
            await foreach (var line in LogTail.FollowAsync(Path_(), 2, TimeSpan.FromMilliseconds(20), cancel.Token))
                lock (seen)
                    seen.Add(line);
        });
        async Task Until(Func<bool> c) { while (true) { lock (seen) { if (c()) return; } await Task.Delay(20, cancel.Token); } }

        await Task.Delay(100);
        File.WriteAllText(Path_(), "a\nb\nc\n");
        await Until(() => seen.SequenceEqual(["b", "c"]));

        await using (var fs = new FileStream(Path_(), FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            await fs.WriteAsync("d\npart"u8.ToArray());
            await fs.FlushAsync();
            await Until(() => seen.Contains("d"));
            Assert.DoesNotContain("part", seen);
            await fs.WriteAsync("ial\n"u8.ToArray());
        }
        await Until(() => seen.Contains("partial"));

        File.WriteAllText(Path_(), "fresh\n");
        await Until(() => seen.Contains("fresh"));

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follower);
    }
}
