using System.Text;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>The tunnel host's log (<c>{root}/tunnel/cloudflared.log</c>): a new file at each start, one line per cloudflared line, stamped with the time. Never throws.</summary>
internal sealed class TunnelLog : IDisposable
{
    private readonly object gate = new();
    private StreamWriter? writer;

    private TunnelLog(StreamWriter? writer) => this.writer = writer;

    /// <summary>Starts a new log file; a folder or file that cannot be written gives a log that discards everything.</summary>
    public static TunnelLog Open(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new TunnelLog(new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new TunnelLog(null);
        }
    }

    public void Write(string line)
    {
        lock (gate)
        {
            try
            {
                writer?.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + line);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            writer?.Dispose();
            writer = null;
        }
    }
}
