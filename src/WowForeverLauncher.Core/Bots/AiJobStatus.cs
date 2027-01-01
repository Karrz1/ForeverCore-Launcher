namespace WowForeverLauncher.Core.Bots;

/// <summary>A problem the player can act on (missing python, bad checksum, ...). The message is shown as is.</summary>
public sealed class AiBotsException(string message) : Exception(message);

/// <summary>What a running turn-on / turn-off / remove job is doing, for the panel to show. Safe to update from the worker thread.</summary>
public sealed class AiJobStatus
{
    private readonly object _lock = new();
    private string _step = "", _detail = "", _error = "";
    private double? _progress;

    public event Action? Changed;

    public string Step { get { lock (_lock) return _step; } }
    public string Detail { get { lock (_lock) return _detail; } }
    /// <summary>0..1; null when the job cannot say how far it is.</summary>
    public double? Progress { get { lock (_lock) return _progress; } }
    public string Error { get { lock (_lock) return _error; } }

    public void Set(string step, double? progress = null, string detail = "")
    {
        lock (_lock)
            (_step, _progress, _detail) = (step, progress, detail);
        Changed?.Invoke();
    }

    public void SetDetail(string detail, double? progress)
    {
        lock (_lock)
            (_detail, _progress) = (detail, progress);
        Changed?.Invoke();
    }

    public void Fail(string error)
    {
        lock (_lock)
            _error = error;
        Changed?.Invoke();
    }

    public static string Megabytes(long done, long total) => total > 0 ? $"{done >> 20} of {total >> 20} MB" : $"{done >> 20} of ? MB";

    /// <summary>Shows a download's bytes and retry note on the status.</summary>
    public void ShowDownload(DownloadProgress p)
        => SetDetail(p.RetryNote ?? Megabytes(p.Completed, p.Total), p.Total > 0 ? (double)p.Completed / p.Total : null);
}
