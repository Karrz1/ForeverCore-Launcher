using System.Diagnostics;
using System.Text;
using WowForeverLauncher.Core.Bots;
using Xunit.Abstractions;

namespace WowForeverLauncher.Core.Tests.Bots;

/// <summary>Runs only with FOREVER_OLLAMA_LIVE=1 on a PC with Ollama installed and NOT running (close its tray app too).</summary>
public sealed class OllamaLiveFactAttribute : FactAttribute
{
    public OllamaLiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FOREVER_OLLAMA_LIVE") != "1")
            Skip = "set FOREVER_OLLAMA_LIVE=1 on a PC with Ollama installed and not running";
    }
}

/// <summary>
/// The real Ollama, started and stopped by the same code as the bot chat buttons and the launcher's exit (no window needed): a player, 20 Nov
/// 2026, turned bot chat off and "ollama serve" kept its model in the graphics memory until Task Manager. Each test starts the server the way
/// the launcher does, loads a model when Ollama has one, and checks that no Ollama process is left and the graphics memory went back down.
/// </summary>
public sealed class OllamaLiveTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static HashSet<int> OllamaPids() =>
        Process.GetProcesses().Where(p => p.ProcessName.StartsWith("ollama", StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).ToHashSet();

    /// <summary>Used graphics memory in MiB (nvidia-smi, first card), or null without an NVIDIA card.</summary>
    private static int? GpuMiB()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("nvidia-smi", "--query-gpu=memory.used --format=csv,noheader,nounits")
                { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
            if (p is null)
                return null;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return int.TryParse(text.Split('\n')[0].Trim(), out var mib) ? mib : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    private sealed class Run : IDisposable
    {
        public TempDir Dir { get; } = new();
        public FakeServer Server { get; } = new(worldRunning: true);
        public AiBotsServices Services { get; }
        public HashSet<int> Before { get; } = OllamaPids();

        public Run() => Services = AiBotsServices.Create(Dir.BotPaths(), Server, new FakeConf());

        public void Dispose()
        {
            // never leave a server of this test behind, whatever failed
            foreach (var pid in OllamaPids().Except(Before))
                try { Process.GetProcessById(pid).Kill(entireProcessTree: true); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
            Dir.Dispose();
        }
    }

    /// <summary>Starts ollama serve as the launcher does and loads a model into the graphics memory when there is one; returns the model.</summary>
    private async Task<string?> StartAndLoadAsync(Run run)
    {
        Assert.False(await run.Services.Client.IsAnsweringAsync(), "Ollama already runs: close it (and its tray app) before this test");
        Assert.NotNull(run.Services.Ollama.FindExecutable());
        Assert.True(run.Services.Ollama.StartServe(0));
        Assert.True(await run.Services.Ollama.WaitAnsweringAsync(Limit, default, Task.Delay), "ollama serve did not answer within 30 s");
        Assert.NotNull(run.Services.Ollama.StartedServe());
        var model = (await run.Services.Client.ModelsAsync(default)).FirstOrDefault();
        var gpuIdle = GpuMiB();
        if (model is not null)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            var body = new StringContent($"{{\"model\":\"{model}\",\"prompt\":\"hi\",\"stream\":false,\"keep_alive\":\"30m\"}}", Encoding.UTF8, "application/json");
            (await http.PostAsync("http://127.0.0.1:11434/api/generate", body)).EnsureSuccessStatusCode();
        }
        output.WriteLine($"model {model ?? "(none: Ollama has no model, only the process check runs)"}; graphics memory {gpuIdle} MiB before the model, "
            + $"{GpuMiB()} MiB with it; ollama processes now {string.Join(",", OllamaPids().Except(run.Before))}");
        return model;
    }

    private async Task AssertGoneAsync(Run run, int? gpuLoaded)
    {
        var until = DateTime.UtcNow + Limit;
        while (OllamaPids().Except(run.Before).Any() && DateTime.UtcNow < until)
            await Task.Delay(500);
        var left = OllamaPids().Except(run.Before).ToList();
        var gpuAfter = GpuMiB();
        output.WriteLine($"after: ollama processes left {(left.Count == 0 ? "none" : string.Join(",", left))}; graphics memory {gpuAfter} MiB (with the model {gpuLoaded} MiB)");
        Assert.Empty(left);
        Assert.False(await run.Services.Client.IsAnsweringAsync());
        Assert.Null(run.Services.Ollama.StartedServe());
        if (gpuLoaded is { } loaded && gpuAfter is { } after)
            Assert.True(after < loaded, $"graphics memory did not go down: {loaded} -> {after} MiB");
    }

    [OllamaLiveFact]
    public async Task Bot_chat_off_stops_the_server_with_the_realm_running()
    {
        using var run = new Run();
        var model = await StartAndLoadAsync(run);
        var loaded = GpuMiB();
        var result = await run.Services.NewJob().TurnOffAsync(new AiChoice { Service = AiService.Ollama, Model = model ?? "", On = true }, default);
        Assert.True(result.Ok, result.Error);
        await AssertGoneAsync(run, model is null ? null : loaded);
    }

    [OllamaLiveFact]
    public async Task Launcher_exit_with_bot_chat_off_stops_the_server()
    {
        using var run = new Run();
        var model = await StartAndLoadAsync(run);
        var loaded = GpuMiB();
        AiChoiceStore.Save(run.Services.Paths, new AiChoice { Service = AiService.Ollama, Model = model ?? "", On = false });
        await run.Services.StopOllamaOnExitAsync(default);
        await AssertGoneAsync(run, model is null ? null : loaded);
    }

    [OllamaLiveFact]
    public async Task Launcher_exit_with_bot_chat_on_and_the_realm_running_keeps_the_server()
    {
        using var run = new Run();
        await StartAndLoadAsync(run);
        AiChoiceStore.Save(run.Services.Paths, new AiChoice { Service = AiService.Ollama, On = true });
        await run.Services.StopOllamaOnExitAsync(default);
        await Task.Delay(2000);
        Assert.True(await run.Services.Client.IsAnsweringAsync(), "bot chat is on and the realm runs: Ollama must keep running");
        // the bot chat off button afterwards still stops it
        Assert.True((await run.Services.NewJob().TurnOffAsync(new AiChoice { Service = AiService.Ollama, On = true }, default)).Ok);
        await AssertGoneAsync(run, null);
    }
}
