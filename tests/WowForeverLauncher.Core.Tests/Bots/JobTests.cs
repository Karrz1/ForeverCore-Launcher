using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

internal sealed class FakeInstaller(Action<AiJobStatus>? onInstall = null) : IOllamaInstaller
{
    public int Installed { get; private set; }

    public Task InstallAsync(AiJobStatus status, CancellationToken cancel)
    {
        Installed++;
        onInstall?.Invoke(status);
        return Task.CompletedTask;
    }
}

public class JobTests
{
    /// <summary>Everything faked: Ollama answers once "serve" was started; models come from <see cref="Models"/>.</summary>
    private sealed class World : IDisposable
    {
        public TempDir Dir { get; } = new();
        public BotPaths Paths { get; }
        public FakeRunner Runner { get; } = new();
        public FakeLister Lister { get; } = new();
        public FakeServer Server { get; } = new();
        public FakeConf Conf { get; } = new();
        public FakePython Python { get; }
        public FakeInstaller Installer { get; }
        public List<string> Models { get; } = [];
        public List<string> Pulls { get; } = [];
        public List<string> Deletes { get; } = [];
        public Func<string, string>? PullStream { get; set; }
        public bool OllamaPresent { get; set; } = true;
        public bool OllamaAnswers { get; set; }
        public bool ServeMakesItAnswer { get; set; } = true;
        public List<TimeSpan> Pauses { get; } = [];
        public string OllamaExe => Path.Combine("/opt/ollama", OllamaService.ExecutableName);

        public World()
        {
            Paths = Dir.BotPaths();
            Directory.CreateDirectory(Paths.ToolsDir);
            File.WriteAllText(Paths.BridgeScript, "# bridge");
            Python = new FakePython(Path.Combine(Paths.PythonDir, "bin", "python"), ready: false);
            Installer = new FakeInstaller(_ => OllamaPresent = true);
            Runner.OnStart = spec =>
            {
                if (spec.Arguments is ["serve"] && ServeMakesItAnswer)
                    OllamaAnswers = true;
            };
        }

        public AiBotsJob NewJob()
        {
            var handler = new FakeHandler(r =>
            {
                var path = r.RequestUri!.AbsolutePath;
                if (!OllamaAnswers && path != "/api/delete")
                    throw new HttpRequestException("refused");
                switch (path)
                {
                    case "/api/version": return FakeHandler.Json("{}");
                    case "/api/tags": return FakeHandler.Json("{\"models\":[" + string.Join(',', Models.Select(m => $"{{\"name\":\"{m}\"}}")) + "]}");
                    case "/api/pull":
                        var body = r.Content!.ReadAsStringAsync().Result;
                        var model = System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("model").GetString()!;
                        Pulls.Add(model);
                        return FakeHandler.Json(PullStream?.Invoke(model) ?? "{\"status\":\"pulling a\",\"digest\":\"a\",\"total\":2097152,\"completed\":1048576}\n{\"status\":\"success\"}");
                    case "/api/delete":
                        Deletes.Add(System.Text.Json.JsonDocument.Parse(r.Content!.ReadAsStringAsync().Result).RootElement.GetProperty("model").GetString()!);
                        return FakeHandler.Json("{}");
                    default: throw new InvalidOperationException(path);
                }
            });
            var client = OllamaClient.Create(handler);
            var ollama = new OllamaService(Paths, Runner, Lister, client, ["/opt/ollama"], p => OllamaPresent && p == OllamaExe);
            var bridge = new AiBridge(Paths, Python, Runner, Lister);
            return new AiBotsJob(Paths, ollama, client, Installer, Python, bridge, new AiBotsConf(Conf), Server,
                (d, _) => { Pauses.Add(d); return Task.CompletedTask; });
        }

        public void Dispose() => Dir.Dispose();
    }

    private static AiChoice Choice() => new() { Tier = "low", Model = "lfm3:1.7b", Workers = 2 };

    [Fact]
    public async Task Turn_on_from_nothing_installs_starts_pulls_sets_up_python_and_saves()
    {
        using var w = new World { OllamaPresent = false };
        w.Server.WorldRunning = true;
        var job = w.NewJob();

        var result = await job.TurnOnAsync(Choice(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(1, w.Installer.Installed);
        Assert.Equal(["lfm3:1.7b"], w.Pulls);
        Assert.Equal(1, w.Python.Ensured);
        Assert.True(File.Exists(w.Paths.ManagedFile)); // the launcher installed Ollama, so it owns it
        Assert.True(AiChoiceStore.Load(w.Paths).On);
        var block = w.Conf.Blocks.Single();
        Assert.Equal(AiBotsConf.Mark, block.Mark);
        Assert.Equal(["1", "1", "0", "1", "\"lfm3:1.7b\"", "\"127.0.0.1\"", "11434"], block.Values);
        Assert.Equal(["other.conf"], result.LaterOff);
        // world is up: the managed Ollama is restarted with the tier's workers and the bridge starts
        Assert.Equal(2, w.Runner.Started.Count(s => s.Arguments is ["serve"]));
        Assert.Contains(w.Runner.Started, s => s.FileName == w.Python.PythonExe);
    }

    [Fact]
    public async Task Turn_on_with_everything_present_only_saves()
    {
        using var w = new World { OllamaAnswers = true };
        w.Models.Add("lfm3:1.7b");
        w.Python.IsReady = true;

        var result = await w.NewJob().TurnOnAsync(Choice(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(0, w.Installer.Installed);
        Assert.Empty(w.Pulls);
        Assert.Empty(w.Runner.Started); // server is down: the bridge starts with the server
        Assert.True(AiChoiceStore.Load(w.Paths).On);
    }

    [Fact]
    public async Task Turn_on_is_blocked_by_a_bridge_started_by_hand()
    {
        using var w = new World { OllamaAnswers = true };
        w.Lister.Entries.Add(new ProcessEntry(7, "python3", "/usr/bin/python3", "/usr/bin/python3 /x/bot_bridge_ollama.py --model m"));

        var result = await w.NewJob().TurnOnAsync(Choice(), default);

        Assert.False(result.Ok);
        Assert.Equal(AiBotsJob.OtherProgramMessage, result.Error);
        Assert.Empty(w.Conf.Blocks);
        Assert.False(AiChoiceStore.Exists(w.Paths));
    }

    [Fact]
    public async Task An_ollama_that_never_answers_is_an_error()
    {
        using var w = new World { ServeMakesItAnswer = false };
        var result = await w.NewJob().TurnOnAsync(Choice(), default);
        Assert.False(result.Ok);
        Assert.Equal(AiBotsJob.NoServeMessage, result.Error);
        Assert.Single(w.Runner.Started);
        Assert.Empty(w.Conf.Blocks);
    }

    [Fact]
    public async Task A_missing_python_stops_before_anything_is_saved()
    {
        using var w = new World { OllamaAnswers = true };
        w.Models.Add("lfm3:1.7b");
        w.Python.Fail = new AiBotsException("Python 3 is not installed.");
        var result = await w.NewJob().TurnOnAsync(Choice(), default);
        Assert.Equal("Python 3 is not installed.", result.Error);
        Assert.Empty(w.Conf.Blocks);
    }

    [Fact]
    public async Task A_model_pull_that_breaks_is_retried_with_pauses()
    {
        using var w = new World { OllamaAnswers = true };
        w.Python.IsReady = true;
        var attempts = 0;
        w.PullStream = _ => ++attempts < 3 ? "{\"error\":\"connection reset\"}" : "{\"status\":\"success\"}";

        var result = await w.NewJob().TurnOnAsync(Choice(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(3, w.Pulls.Count);
        Assert.Equal(5 + 10, w.Pauses.Count(p => p == TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task A_model_the_registry_does_not_know_fails_without_retrying()
    {
        using var w = new World { OllamaAnswers = true };
        w.PullStream = _ => "{\"error\":\"pull model manifest: file does not exist\"}";
        var result = await w.NewJob().TurnOnAsync(Choice(), default);
        Assert.False(result.Ok);
        Assert.Single(w.Pulls);
        Assert.Equal("The model lfm3:1.7b could not be downloaded: pull model manifest: file does not exist. A newer Ollama may be needed (ollama.com).", result.Error);
    }

    [Fact]
    public async Task Cancel_before_the_work_is_reported_as_stopped()
    {
        using var w = new World { OllamaAnswers = true };
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var result = await w.NewJob().TurnOnAsync(Choice(), cts.Token);
        Assert.True(result.Cancelled);
        Assert.False(result.Ok);
        Assert.Contains("Stopped", result.Error);
    }

    [Fact]
    public async Task Turn_off_saves_off_writes_the_conf_and_stops_the_bridge()
    {
        using var w = new World { OllamaAnswers = true };
        w.Python.IsReady = true;
        w.Lister.Entries.Add(new ProcessEntry(1, "python", w.Python.PythonExe, $"{w.Python.PythonExe} {w.Paths.BridgeScript}"));
        var choice = Choice();
        choice.On = true;

        var result = await w.NewJob().TurnOffAsync(choice, default);

        Assert.True(result.Ok, result.Error);
        Assert.False(AiChoiceStore.Load(w.Paths).On);
        Assert.Equal(["0", "0", "0", "0", "\"lfm3:1.7b\"", "\"127.0.0.1\"", "11434"], w.Conf.Blocks.Single().Values);
        Assert.Equal([(1, false)], w.Runner.Killed);
    }

    [Fact]
    public async Task Turn_off_with_no_model_keeps_the_fallback_model_name()
    {
        using var w = new World();
        await w.NewJob().TurnOffAsync(new AiChoice(), default);
        Assert.Equal("\"llama3.2:3b\"", w.Conf.Blocks.Single().Values[4]);
    }

    [Fact]
    public async Task Managed_ollama_is_stopped_after_turn_off_with_the_server_down_or_up()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var w = new World { OllamaAnswers = true };
        Directory.CreateDirectory(w.Paths.HomeDir);
        File.WriteAllText(w.Paths.ManagedFile, "managed=1\n");
        w.Lister.Entries.Add(new ProcessEntry(30, "ollama", w.OllamaExe, w.OllamaExe + " serve"));

        await w.NewJob().TurnOffAsync(Choice(), default);
        Assert.Equal([(30, true)], w.Runner.Killed);

        // bot chat off with the realm still up: nothing uses Ollama any more, so its model must leave the graphics memory too
        w.Runner.Killed.Clear();
        w.Server.WorldRunning = true;
        await w.NewJob().TurnOffAsync(Choice(), default);
        Assert.Equal([(30, true)], w.Runner.Killed);
    }

    [Fact]
    public async Task Turn_off_stops_the_serve_the_launcher_started_in_the_players_own_ollama()
    {
        using var w = new World();
        w.Server.WorldRunning = true;
        var job = w.NewJob();
        var on = await job.TurnOnAsync(Choice(), default);
        Assert.True(on.Ok, on.Error);
        var serve = w.Runner.Started.Count(s => s.Arguments is ["serve"]);
        Assert.True(serve > 0);
        var pid = int.Parse(File.ReadAllText(w.Paths.ServeFile).Trim());
        w.Lister.Entries.Add(new ProcessEntry(pid, "ollama", w.OllamaExe, w.OllamaExe + " serve"));
        w.Runner.Killed.Clear();

        var off = await w.NewJob().TurnOffAsync(Choice(), default);
        Assert.True(off.Ok, off.Error);
        Assert.Contains((pid, true), w.Runner.Killed);
        Assert.False(File.Exists(w.Paths.ServeFile));
    }

    [Fact]
    public async Task Remove_all_turns_off_deletes_the_tier_models_and_the_python()
    {
        using var w = new World { OllamaAnswers = true };
        w.Models.AddRange(["lfm3:1.7b", "llama3.2:1b", "something-else:1b"]);
        w.Python.IsReady = true;

        var result = await w.NewJob().RemoveAllAsync(new AiChoice { On = true, Model = "lfm3:1.7b" }, AiTiers.Defaults, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["llama3.2:1b", "lfm3:1.7b"], w.Deletes);
        Assert.DoesNotContain("something-else:1b", w.Deletes);
        Assert.True(w.Python.Removed);
        Assert.False(AiChoiceStore.Load(w.Paths).On);
    }

    [Fact]
    public async Task Status_reports_steps_and_download_progress()
    {
        using var w = new World { OllamaAnswers = true };
        w.Python.IsReady = true;
        var job = w.NewJob();
        var steps = new List<string>();
        var details = new List<string>();
        job.Status.Changed += () => { steps.Add(job.Status.Step); details.Add(job.Status.Detail); };

        await job.TurnOnAsync(Choice(), default);

        Assert.Contains("Downloading the model lfm3:1.7b...", steps);
        Assert.Contains("1 of 2 MB", details);
        Assert.Equal("Saving the server setting...", job.Status.Step);
    }

    [Fact]
    public async Task Supervisor_starts_the_bridge_with_the_server_and_stops_it_after_two_minutes_without()
    {
        using var w = new World { OllamaAnswers = true };
        w.Python.IsReady = true;
        var client = OllamaClient.Create(new FakeHandler(_ => FakeHandler.Json("{}")));
        var ollama = new OllamaService(w.Paths, w.Runner, w.Lister, client, [], _ => false);
        var bridge = new AiBridge(w.Paths, w.Python, w.Runner, w.Lister);
        var supervisor = new AiBridgeSupervisor(bridge, ollama, client, w.Server);
        var choice = new AiChoice { On = true, Model = "m", Workers = 1 };
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        await supervisor.TickAsync(choice, null, t0, default);
        Assert.Empty(w.Runner.Started); // server down

        w.Server.WorldRunning = true;
        await supervisor.TickAsync(choice, null, t0 + TimeSpan.FromMinutes(5), default);
        Assert.Single(w.Runner.Started);
        await supervisor.TickAsync(choice, null, t0 + TimeSpan.FromMinutes(5.5), default); // throttled
        Assert.Single(w.Runner.Started);

        w.Lister.Entries.Add(new ProcessEntry(77, "python", w.Python.PythonExe, $"{w.Python.PythonExe} {w.Paths.BridgeScript}"));
        w.Server.WorldRunning = false;
        await supervisor.TickAsync(choice, null, t0 + TimeSpan.FromMinutes(10), default);
        Assert.Empty(w.Runner.Killed);
        await supervisor.TickAsync(choice, null, t0 + TimeSpan.FromMinutes(12.5), default);
        Assert.Equal([(77, false)], w.Runner.Killed);
    }

    [Fact]
    public async Task Supervisor_leaves_a_hand_started_bridge_and_an_off_choice_alone()
    {
        using var w = new World { OllamaAnswers = true };
        w.Python.IsReady = true;
        w.Server.WorldRunning = true;
        var client = OllamaClient.Create(new FakeHandler(_ => FakeHandler.Json("{}")));
        var ollama = new OllamaService(w.Paths, w.Runner, w.Lister, client, [], _ => false);
        var supervisor = new AiBridgeSupervisor(new AiBridge(w.Paths, w.Python, w.Runner, w.Lister), ollama, client, w.Server);
        var now = DateTimeOffset.UtcNow;

        await supervisor.TickAsync(new AiChoice { On = true, Model = "m" }, new AiOther(5, "m", 1), now, default);
        await supervisor.TickAsync(new AiChoice { On = false, Model = "m" }, null, now, default);
        Assert.Empty(w.Runner.Started);
    }

    // a player, 21 Nov 2026: the program ran (the realm's start script starts it too) and Ollama did not, so nothing started Ollama
    // and every bot gave its fixed line until Ollama was started by hand
    [Fact]
    public async Task Supervisor_starts_ollama_again_while_the_program_runs_without_it()
    {
        using var w = new World { ServeMakesItAnswer = false };
        w.Python.IsReady = true;
        w.Server.WorldRunning = true;
        var client = OllamaClient.Create(new FakeHandler(_ => w.OllamaAnswers ? FakeHandler.Json("{}") : throw new HttpRequestException("refused")));
        var ollama = new OllamaService(w.Paths, w.Runner, w.Lister, client, ["/opt/ollama"], p => p == w.OllamaExe);
        var supervisor = new AiBridgeSupervisor(new AiBridge(w.Paths, w.Python, w.Runner, w.Lister), ollama, client, w.Server);
        var choice = new AiChoice { On = true, Model = "m", Workers = 2 };
        w.Lister.Entries.Add(new ProcessEntry(77, "python", w.Python.PythonExe, $"{w.Python.PythonExe} {w.Paths.BridgeScript}"));
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        int Serves() => w.Runner.Started.Count(s => s.Arguments is ["serve"]);

        await supervisor.TickAsync(choice, null, t0, default);
        Assert.Equal(1, Serves());
        var serve = w.Runner.Started.Single(s => s.Arguments is ["serve"]);
        Assert.Equal("2", serve.Environment!["OLLAMA_NUM_PARALLEL"]);
        Assert.DoesNotContain(w.Runner.Started, s => s.FileName == w.Python.PythonExe); // the program runs already

        await supervisor.TickAsync(choice, null, t0 + TimeSpan.FromSeconds(30), default); // given a minute to come up
        Assert.Equal(1, Serves());
        await supervisor.TickAsync(choice, null, t0 + TimeSpan.FromMinutes(2), default); // still not answering, no Ollama process: again
        Assert.Equal(2, Serves());

        w.OllamaAnswers = true;
        await supervisor.TickAsync(choice, null, t0 + TimeSpan.FromMinutes(5), default);
        Assert.Equal(2, Serves());
    }

    [Fact]
    public async Task Supervisor_starts_no_second_ollama_beside_one_that_is_still_starting()
    {
        using var w = new World();
        w.Python.IsReady = true;
        w.Server.WorldRunning = true;
        var client = OllamaClient.Create(new FakeHandler(_ => throw new HttpRequestException("refused")));
        var ollama = new OllamaService(w.Paths, w.Runner, w.Lister, client, ["/opt/ollama"], p => p == w.OllamaExe);
        var supervisor = new AiBridgeSupervisor(new AiBridge(w.Paths, w.Python, w.Runner, w.Lister), ollama, client, w.Server);
        w.Lister.Entries.Add(new ProcessEntry(77, "python", w.Python.PythonExe, $"{w.Python.PythonExe} {w.Paths.BridgeScript}"));
        w.Lister.Entries.Add(new ProcessEntry(40, "ollama", w.OllamaExe, w.OllamaExe + " serve"));

        await supervisor.TickAsync(new AiChoice { On = true, Model = "m" }, null, DateTimeOffset.UtcNow, default);
        Assert.Empty(w.Runner.Started);

        // the tray app alone answers nothing: Ollama is started
        w.Lister.Entries.RemoveAll(e => e.Pid == 40);
        w.Lister.Entries.Add(new ProcessEntry(41, "ollama app", "/opt/ollama/ollama app", "ollama app"));
        await supervisor.TickAsync(new AiChoice { On = true, Model = "m" }, null, DateTimeOffset.UtcNow + TimeSpan.FromMinutes(2), default);
        Assert.Single(w.Runner.Started, s => s.Arguments is ["serve"]);
    }
}

public sealed class PullFailureTests
{
    [Theory]
    [InlineData("pull model manifest: Get \"https://registry.ollama.ai/v2/library/llama3.2/manifests/1b\": dial tcp: i/o timeout")]
    [InlineData("An existing connection was forcibly closed by the remote host")]
    [InlineData("The response ended prematurely.")]
    public void ANetworkBreakSaysTheDownloadSiteIsBlockedNotOllama(string reason)
    {
        var message = AiBotsJob.PullFailure("llama3.2:1b", reason).Message;
        Assert.Contains("registry.ollama.ai", message);
        Assert.Contains("VPN", message);
        Assert.DoesNotContain("newer Ollama", message);
    }

    [Fact]
    public void AModelOllamaDoesNotKnowStillAsksForANewerOllama()
        => Assert.Contains("newer Ollama", AiBotsJob.PullFailure("x:1b", "pull model manifest: file does not exist").Message);
}
