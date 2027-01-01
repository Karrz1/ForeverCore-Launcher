using System.Runtime.CompilerServices;
using System.Text;

namespace WowForeverLauncher.Core.Server;

/// <summary>Reads the end of a log file the server is still writing, and follows it as it grows.</summary>
public static class LogTail
{
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>The last <paramref name="count"/> complete lines; empty when the file does not exist.</summary>
    public static IReadOnlyList<string> ReadLast(string path, int count)
    {
        try
        {
            using var stream = Open(path);
            return ReadLast(stream, count, out _);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static List<string> ReadLast(FileStream stream, int count, out long end)
    {
        end = stream.Length;
        // Walk back in chunks until count+1 newlines are seen (the +1 is the break before the first wanted line).
        var buffer = new byte[8192];
        var chunks = new List<byte[]>();
        long pos = end;
        int newlines = 0;
        while (pos > 0 && newlines <= count)
        {
            int take = (int)Math.Min(buffer.Length, pos);
            pos -= take;
            stream.Seek(pos, SeekOrigin.Begin);
            stream.ReadExactly(buffer, 0, take);
            chunks.Add(buffer[..take]);
            foreach (var b in buffer.AsSpan(0, take))
                if (b == (byte)'\n')
                    newlines++;
        }
        chunks.Reverse();
        var all = chunks.SelectMany(c => c).ToArray();
        var lines = SplitLines(Utf8.GetString(all), dropPartialHead: pos > 0);
        return lines.Count > count ? lines.GetRange(lines.Count - count, count) : lines;
    }

    private static List<string> SplitLines(string text, bool dropPartialHead)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (dropPartialHead && lines.Count > 0)
            lines.RemoveAt(0);
        if (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>
    /// Yields the last <paramref name="initialLines"/> lines, then every line appended later. Survives a file that does not exist yet,
    /// is truncated, or is replaced (rotation). Ends only when <paramref name="cancel"/> is cancelled.
    /// </summary>
    public static async IAsyncEnumerable<string> FollowAsync(string path, int initialLines, TimeSpan pollInterval,
        [EnumeratorCancellation] CancellationToken cancel = default)
    {
        long position = 0;
        bool opened = false;
        var pending = new List<byte>();
        using var timer = new PeriodicTimer(pollInterval);
        while (true)
        {
            var lines = new List<string>();
            try
            {
                using var stream = Open(path);
                if (!opened)
                {
                    lines.AddRange(ReadLast(stream, initialLines, out position));
                    opened = true;
                }
                else
                {
                    if (stream.Length < position)
                    {
                        position = 0;
                        pending.Clear();
                    }
                    if (stream.Length > position)
                    {
                        stream.Seek(position, SeekOrigin.Begin);
                        var chunk = new byte[stream.Length - position];
                        int read = await stream.ReadAsync(chunk, cancel);
                        position += read;
                        pending.AddRange(chunk.AsSpan(0, read).ToArray());
                        lines.AddRange(TakeCompleteLines(pending));
                    }
                }
            }
            catch (FileNotFoundException)
            {
                position = 0;
                pending.Clear();
            }
            catch (DirectoryNotFoundException)
            {
                position = 0;
                pending.Clear();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }

            foreach (var line in lines)
                yield return line;
            if (!await timer.WaitForNextTickAsync(cancel))
                yield break;
        }
    }

    private static IEnumerable<string> TakeCompleteLines(List<byte> pending)
    {
        int last = pending.FindLastIndex(b => b == (byte)'\n');
        if (last < 0)
            return [];
        var text = Utf8.GetString(pending.GetRange(0, last).ToArray());
        pending.RemoveRange(0, last + 1);
        return text.Split('\n').Select(l => l.TrimEnd('\r'));
    }
}
