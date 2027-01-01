using System.Net;
using System.Text;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class OllamaTests
{
    private static OllamaClient Client(FakeHandler handler) => OllamaClient.Create(handler);

    [Fact]
    public async Task Answering_is_true_on_200_and_false_when_the_connection_fails()
    {
        Assert.True(await Client(new FakeHandler(_ => FakeHandler.Json("{\"version\":\"0.1\"}"))).IsAnsweringAsync());
        Assert.False(await Client(new FakeHandler(_ => throw new HttpRequestException("refused"))).IsAnsweringAsync());
        Assert.False(await Client(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))).IsAnsweringAsync());
    }

    [Fact]
    public async Task Models_lists_names()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{\"models\":[{\"name\":\"llama3.2:1b\"},{\"name\":\"qwen2.5:14b\"},{}]}"));
        var models = await Client(handler).ModelsAsync();
        Assert.Equal(["llama3.2:1b", "qwen2.5:14b"], models);
        Assert.Equal("http://127.0.0.1:11434/api/tags", handler.Requests[0].RequestUri!.ToString());
        Assert.True(OllamaClient.Has(models, "LLAMA3.2:1B"));
        Assert.False(OllamaClient.Has(models, "llama3.2:3b"));
    }

    [Fact]
    public async Task Pull_sums_layers_and_reports_verifying()
    {
        const string stream = """
            {"status":"pulling manifest"}
            {"status":"pulling aaa","digest":"aaa","total":1000,"completed":250}
            {"status":"pulling bbb","digest":"bbb","total":3000,"completed":0}
            {"status":"pulling aaa","digest":"aaa","total":1000,"completed":1000}
            {"status":"verifying sha256 digest"}
            {"status":"success"}
            """;
        var handler = new FakeHandler(_ => FakeHandler.Json(stream));
        var seen = new List<PullProgress>();

        await Client(handler).PullAsync("llama3.2:1b", seen.Add, default);

        Assert.Equal(new PullProgress(250, 1000, 0.25, false), seen[0]);
        Assert.Equal(new PullProgress(250, 4000, 250 / 4000.0, false), seen[1]);
        Assert.Equal(new PullProgress(1000, 4000, 0.25, false), seen[2]);
        Assert.True(seen[^1].Verifying);
        Assert.Contains("\"model\":\"llama3.2:1b\"", handler.Bodies[0]);
        Assert.Contains("\"stream\":true", handler.Bodies[0]);
    }

    [Fact]
    public async Task Pull_throws_on_an_error_line_and_when_success_never_comes()
    {
        var failing = Client(new FakeHandler(_ => FakeHandler.Json("{\"error\":\"pull model manifest: file does not exist\"}")));
        var e = await Assert.ThrowsAsync<OllamaPullException>(() => failing.PullAsync("nope", _ => { }, default));
        Assert.Equal("pull model manifest: file does not exist", e.Reason);

        var silent = Client(new FakeHandler(_ => FakeHandler.Json("{\"status\":\"pulling manifest\"}")));
        var e2 = await Assert.ThrowsAsync<OllamaPullException>(() => silent.PullAsync("x", _ => { }, default));
        Assert.Equal("-", e2.Reason);
    }

    [Fact]
    public async Task Delete_sends_the_model_name()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        await Client(handler).DeleteAsync("llama3.2:1b", default);
        Assert.Equal(HttpMethod.Delete, handler.Requests[0].Method);
        Assert.Equal("/api/delete", handler.Requests[0].RequestUri!.AbsolutePath);
    }

    private static OllamaService Service(TempDir dir, FakeRunner runner, FakeLister lister, params string[] present)
    {
        var paths = dir.BotPaths();
        var client = Client(new FakeHandler(_ => FakeHandler.Json("{}")));
        return new OllamaService(paths, runner, lister, client, ["/opt/a", Path.Combine(paths.OllamaDir, "bin")], present.Contains);
    }

    [Fact]
    public void Finds_the_executable_in_the_first_folder_that_has_it()
    {
        using var dir = new TempDir();
        var own = Path.Combine(dir.BotPaths().OllamaDir, "bin", OllamaService.ExecutableName);
        var service = Service(dir, new FakeRunner(), new FakeLister(), own, Path.Combine("/opt/a", OllamaService.ExecutableName));
        Assert.Equal(Path.Combine("/opt/a", OllamaService.ExecutableName), service.FindExecutable());
        Assert.Null(Service(dir, new FakeRunner(), new FakeLister()).FindExecutable());
    }

    [Fact]
    public void Start_serve_passes_parallelism_and_keep_alive()
    {
        using var dir = new TempDir();
        var runner = new FakeRunner();
        var exe = Path.Combine("/opt/a", OllamaService.ExecutableName);
        var service = Service(dir, runner, new FakeLister(), exe);

        Assert.True(service.StartServe(4));
        var spec = runner.Started.Single();
        Assert.Equal(exe, spec.FileName);
        Assert.Equal(["serve"], spec.Arguments);
        Assert.Equal("4", spec.Environment!["OLLAMA_NUM_PARALLEL"]);
        Assert.Equal("30m", spec.Environment["OLLAMA_KEEP_ALIVE"]);
        Assert.Equal("4096", spec.Environment["OLLAMA_CONTEXT_LENGTH"]);   // not the player's own larger one

        Assert.True(service.StartServe(0));
        Assert.False(runner.Started[1].Environment!.ContainsKey("OLLAMA_NUM_PARALLEL"));
        Assert.False(Service(dir, new FakeRunner(), new FakeLister()).StartServe(1));
    }

    [Fact]
    public void Take_over_marks_the_install_as_managed()
    {
        using var dir = new TempDir();
        var service = Service(dir, new FakeRunner(), new FakeLister());
        Assert.False(service.IsManaged());
        service.TakeOver();
        Assert.True(service.IsManaged());
    }

    [Fact]
    public async Task Stop_kills_only_the_launchers_own_ollama_on_linux()
    {
        if (OperatingSystem.IsWindows())
            return; // Windows stops every ollama process by design
        using var dir = new TempDir();
        var runner = new FakeRunner();
        var exe = Path.Combine("/opt/a", OllamaService.ExecutableName);
        var lister = new FakeLister(
            new ProcessEntry(10, "ollama", exe, exe + " serve"),
            new ProcessEntry(11, "ollama", "/usr/bin/ollama", "/usr/bin/ollama serve"));
        await Service(dir, runner, lister, exe).StopAsync(default);
        Assert.Equal([(10, true)], runner.Killed);
    }

    [Fact]
    public async Task Stop_ours_ends_the_serve_the_launcher_started_in_the_players_own_ollama()
    {
        using var dir = new TempDir();
        var runner = new FakeRunner();
        var exe = Path.Combine("/opt/a", OllamaService.ExecutableName);
        var lister = new FakeLister();
        var service = Service(dir, runner, lister, exe);
        Assert.False(service.OwnsServe());

        Assert.True(service.StartServe(2));
        var pid = service.StartedServe();
        Assert.Equal(1001, pid);
        Assert.True(service.OwnsServe());
        Assert.False(service.IsManaged());
        // the player's own server (pid 50) stays; ours goes with its model runners
        lister.Entries.Add(new ProcessEntry(1001, "ollama", exe, exe + " serve"));
        lister.Entries.Add(new ProcessEntry(50, "ollama", exe, exe + " serve"));

        await service.StopOursAsync(default);
        Assert.Equal([(1001, true)], runner.Killed);
        Assert.Null(service.StartedServe());
        Assert.False(service.OwnsServe());

        await service.StopOursAsync(default);
        Assert.Single(runner.Killed);
    }

    [Fact]
    public async Task Stop_ours_leaves_a_recorded_id_that_is_no_longer_ollama()
    {
        using var dir = new TempDir();
        var runner = new FakeRunner();
        var exe = Path.Combine("/opt/a", OllamaService.ExecutableName);
        var service = Service(dir, runner, new FakeLister(new ProcessEntry(7, "ollama", exe, exe + " serve")), exe);
        service.StartServe(0);

        await service.StopOursAsync(default);
        Assert.Empty(runner.Killed);
        Assert.Null(service.StartedServe());
    }

    [Fact]
    public async Task Stop_ours_stops_a_managed_install_whole()
    {
        if (OperatingSystem.IsWindows())
            return; // Windows stops every ollama process by design
        using var dir = new TempDir();
        var runner = new FakeRunner();
        var exe = Path.Combine("/opt/a", OllamaService.ExecutableName);
        var lister = new FakeLister(new ProcessEntry(10, "ollama", exe, exe + " serve"));
        var service = Service(dir, runner, lister, exe);
        service.TakeOver();
        Assert.True(service.OwnsServe());

        await service.StopOursAsync(default);
        Assert.Equal([(10, true)], runner.Killed);
    }

    [Fact]
    public async Task Wait_answering_polls_until_it_answers_or_the_limit_passes()
    {
        using var dir = new TempDir();
        var calls = 0;
        var client = Client(new FakeHandler(_ => ++calls < 3 ? throw new HttpRequestException() : FakeHandler.Json("{}")));
        var service = new OllamaService(dir.BotPaths(), new FakeRunner(), new FakeLister(), client, [], _ => false);
        var pauses = 0;
        Assert.True(await service.WaitAnsweringAsync(TimeSpan.FromSeconds(30), default, (_, _) => { pauses++; return Task.CompletedTask; }));
        Assert.Equal(2, pauses);

        var never = new OllamaService(dir.BotPaths(), new FakeRunner(), new FakeLister(), Client(new FakeHandler(_ => throw new HttpRequestException())), [], _ => false);
        Assert.False(await never.WaitAnsweringAsync(TimeSpan.Zero, default));
    }
}
