using System.Net;
using System.Text;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fl-bots-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string Write(string relative, string text)
    {
        var full = Combine(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    public BotPaths BotPaths() => new(Combine("home"), Combine("server"), Combine("tools"));

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>Records every call; the script decides what a run returns.</summary>
internal sealed class FakeRunner : IProcessRunner
{
    public List<ProcessSpec> Ran { get; } = [];
    public List<ProcessSpec> Started { get; } = [];
    public List<(int Pid, bool Tree)> Killed { get; } = [];
    public Func<ProcessSpec, ProcessResult> OnRun { get; set; } = _ => new ProcessResult(0, "", "");
    public Action<ProcessSpec>? OnStart { get; set; }

    public Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        Ran.Add(spec);
        return Task.FromResult(OnRun(spec));
    }

    public StartedProcess StartDetached(ProcessSpec spec)
    {
        Started.Add(spec);
        OnStart?.Invoke(spec);
        return new StartedProcess(1000 + Started.Count);
    }

    public bool Kill(int pid, bool tree = false)
    {
        Killed.Add((pid, tree));
        return true;
    }
}

internal sealed class FakeLister(params ProcessEntry[] entries) : IProcessLister
{
    public List<ProcessEntry> Entries { get; } = [.. entries];

    public Task<IReadOnlyList<ProcessEntry>> ListAsync(IReadOnlyCollection<string> namePrefixes, CancellationToken cancel)
        => Task.FromResult<IReadOnlyList<ProcessEntry>>(Entries.Where(e => namePrefixes.Any(p => e.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList());
}

internal sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];
    /// <summary>Request bodies as sent (the content is disposed once the call returns).</summary>
    public List<string> Bodies { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        Bodies.Add(request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult() ?? "");
        return Task.FromResult(respond(request));
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Bytes(byte[] data, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new ByteArrayContent(data) };
}

internal sealed class FakeServer(bool worldRunning = false, bool busy = false) : IBotServerState
{
    public bool WorldRunning { get; set; } = worldRunning;
    public bool IsBusy { get; set; } = busy;
    public Task<bool> IsWorldRunningAsync(CancellationToken cancel) => Task.FromResult(WorldRunning);
}

internal sealed class FakeHardware(HardwareInfo info) : IHardwareProbe
{
    public Task<HardwareInfo> DetectAsync(CancellationToken cancel) => Task.FromResult(info);
}

/// <summary>Conf in memory: remembers the last written block and serves canned reads.</summary>
internal sealed class FakeConf : IConfEditor
{
    public string LocalConfPath => "/nowhere/zz-9-local.conf";
    public List<ConfBlock> Blocks { get; } = [];
    public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConfReadResult Read(IReadOnlyList<string> keys) => new(keys.Select(k => Values.GetValueOrDefault(k)).ToArray(), null);
    public ConfWriteResult Write(ConfBlock block)
    {
        Blocks.Add(block);
        for (var i = 0; i < block.Keys.Count; i++)
            Values[block.Keys[i]] = block.Values[i].Trim('"');
        return new ConfWriteResult(0, ["other.conf"]);
    }
    public ConfWriteResult SetInPlace(string mark, IReadOnlyList<string> keys, IReadOnlyList<string> values) => throw new NotSupportedException();
    public string? RemoveBlock(string mark, IReadOnlyList<string> keys) => throw new NotSupportedException();
    public IReadOnlyList<string> OwnLines(string mark, IReadOnlyList<string> keys) => throw new NotSupportedException();
    public IReadOnlyList<string> ReadLocalLines() => [];
}
