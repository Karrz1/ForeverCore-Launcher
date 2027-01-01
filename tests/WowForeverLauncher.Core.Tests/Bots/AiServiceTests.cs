using System.Net;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

/// <summary>Who answers for the bots: another PC's Ollama, the player's own AI service, the player's own program (0.1.37).</summary>
public class AiServiceTests
{
    private const string RemoteUrl = "http://192.168.1.20:11434";
    private const string ApiUrl = "http://192.168.1.30:1234/v1";

    // ---- addresses -------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("192.168.1.20", "http://192.168.1.20:11434")]
    [InlineData("  192.168.1.20  ", "http://192.168.1.20:11434")]
    [InlineData("pc2:11434", "http://pc2:11434")]
    [InlineData("pc2:8080", "http://pc2:8080")]
    [InlineData("http://pc2", "http://pc2:11434")]
    [InlineData("http://pc2:11434/v1", "http://pc2:11434")]
    [InlineData("http://pc2:11434/v1/", "http://pc2:11434")]
    [InlineData("https://pc2.example.org", "https://pc2.example.org:11434")]
    [InlineData("https://pc2.example.org:443", "https://pc2.example.org:443")]
    [InlineData("[fe80::1]", "http://[fe80::1]:11434")]
    [InlineData("[fe80::1]:9000", "http://[fe80::1]:9000")]
    public void A_remote_address_is_normalized_with_ollamas_own_port_when_none_is_given(string typed, string expected)
        => Assert.Equal(expected, AiService.NormalizeRemote(typed));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://pc2")]
    [InlineData("http://pc2/api")]
    [InlineData("http://user:pass@pc2")]
    [InlineData("http://pc2?x=1")]
    [InlineData("pc 2")]
    [InlineData("pc2\"")]
    [InlineData("pc2#1")]
    public void Something_that_is_not_an_address_normalizes_to_nothing(string typed)
        => Assert.Equal("", AiService.NormalizeRemote(typed));

    [Fact]
    public void Remote_host_port_and_the_programs_openai_url_come_from_the_normalized_address()
    {
        Assert.Equal("192.168.1.20", AiService.RemoteHost(RemoteUrl));
        Assert.Equal(11434, AiService.RemotePort(RemoteUrl));
        Assert.Equal(9000, AiService.RemotePort("http://pc2:9000"));
        Assert.Equal("fe80::1", AiService.RemoteHost("http://[fe80::1]:11434"));
        Assert.Equal("", AiService.RemoteHost("not a url"));
        Assert.Equal("http://192.168.1.20:11434/v1", AiService.ApiBaseUrl(RemoteUrl));
    }

    [Fact]
    public void Own_service_address_model_and_key_are_checked_for_what_api_txt_cannot_hold()
    {
        Assert.True(AiService.ValidUrl("https://api.openai.com/v1"));
        Assert.True(AiService.ValidUrl(ApiUrl));
        Assert.False(AiService.ValidUrl("api.openai.com/v1"));
        Assert.False(AiService.ValidUrl("ftp://x/v1"));
        Assert.False(AiService.ValidUrl("http://x/v1 y"));
        Assert.False(AiService.ValidUrl("http://x/v1#c"));
        Assert.False(AiService.ValidUrl("http://x/\"v1\""));
        Assert.False(AiService.ValidUrl(new string('a', 301)));

        Assert.True(AiService.ValidApiModel("gpt-4o-mini"));
        Assert.True(AiService.ValidApiModel("meta-llama/llama-3.1-8b-instruct:free"));
        Assert.False(AiService.ValidApiModel(""));
        Assert.False(AiService.ValidApiModel("a b"));
        Assert.False(AiService.ValidApiModel("a#b"));

        Assert.True(AiService.ValidKey(""));
        Assert.True(AiService.ValidKey("sk-abc_123"));
        Assert.False(AiService.ValidKey("sk abc"));
        Assert.False(AiService.ValidKey("sk\"abc"));
        Assert.False(AiService.ValidKey("sk#abc"));
        Assert.False(AiService.ValidKey(new string('k', 401)));
    }

    // ---- the saved choice ------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_service_fields_round_trip_and_the_key_is_not_in_the_file()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        AiChoiceStore.Save(paths, new AiChoice
        {
            On = true, Tier = "med", Model = "qwen2.5:7b", Service = AiService.Api, ApiUrl = ApiUrl, ApiModel = "gpt-4o-mini",
            RemoteUrl = RemoteUrl, ApiKey = "sk-secret", PullAlso = ["a:1b"],
        });

        var text = File.ReadAllText(paths.ChoiceFile);
        Assert.DoesNotContain("sk-secret", text);
        Assert.DoesNotContain("a:1b", text);
        Assert.Contains("service=api", text);
        var back = AiChoiceStore.Load(paths);
        Assert.Equal((AiService.Api, ApiUrl, "gpt-4o-mini", RemoteUrl), (back.Service, back.ApiUrl, back.ApiModel, back.RemoteUrl));
        Assert.Equal("", back.ApiKey);
        Assert.Empty(back.PullAlso);
    }

    [Fact]
    public void A_choice_file_without_service_lines_is_this_pc_and_bad_values_are_ignored()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        Directory.CreateDirectory(Path.GetDirectoryName(paths.ChoiceFile)!);
        File.WriteAllText(paths.ChoiceFile, "on=1\ntier=low\nmodel=lfm3:1.7b\n");
        Assert.Equal((AiService.Ollama, "", "", ""), Service(AiChoiceStore.Load(paths)));

        File.WriteAllText(paths.ChoiceFile, "service=cloud\napiurl=ftp://x\napimodel=a b\nremoteurl=pc2\n");
        Assert.Equal((AiService.Ollama, "", "", ""), Service(AiChoiceStore.Load(paths)));

        File.WriteAllText(paths.ChoiceFile, "service=remote\nremoteurl=http://pc2:11434\n");
        var remote = AiChoiceStore.Load(paths);
        Assert.Equal((AiService.Remote, "http://pc2:11434"), (remote.Service, remote.RemoteUrl));

        static (string, string, string, string) Service(AiChoice c) => (c.Service, c.ApiUrl, c.ApiModel, c.RemoteUrl);
    }

    [Fact]
    public void Clone_keeps_the_service_fields_and_copies_the_lists()
    {
        var original = new AiChoice { Service = AiService.Remote, RemoteUrl = RemoteUrl, PullAlso = ["a:1b"], Pulled = ["b:2b"] };
        var copy = original.Clone();
        copy.PullAlso.Add("c:3b");
        copy.Pulled.Add("d:4b");
        Assert.Equal((AiService.Remote, RemoteUrl), (copy.Service, copy.RemoteUrl));
        Assert.Equal(["a:1b"], original.PullAlso);
        Assert.Equal(["b:2b"], original.Pulled);
    }

    // ---- api.txt ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Api_txt_is_written_in_the_bridge_folder_and_the_key_is_read_back()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        var file = new AiApiFile(paths);

        file.Write(ApiUrl, "gpt-4o-mini", "sk-secret");

        Assert.Equal(Path.Combine(paths.ServerDir, "BotBridge", "api.txt"), file.FilePath);
        Assert.Equal([AiApiFile.Mark, "url = " + ApiUrl, "model = gpt-4o-mini", "key = sk-secret"], File.ReadAllLines(file.FilePath));
        Assert.Equal("sk-secret", file.ReadKey());
        Assert.False(File.Exists(file.FilePath + ".tmp"));
        Assert.False(File.ReadAllBytes(file.FilePath).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file.FilePath));
    }

    [Fact]
    public void Api_txt_is_replaced_and_an_empty_key_is_an_empty_line()
    {
        using var dir = new TempDir();
        var file = new AiApiFile(dir.BotPaths());
        file.Write(ApiUrl, "m1", "old");
        file.Write("http://x/v1", "m2", "");

        Assert.Equal([AiApiFile.Mark, "url = http://x/v1", "model = m2", "key = "], File.ReadAllLines(file.FilePath));
        Assert.Equal("", file.ReadKey());
    }

    [Theory]
    [InlineData("key = abc", "abc")]
    [InlineData("KEY=abc # my key", "abc")]
    [InlineData("  key =  \"abc\"  ", "abc")]
    [InlineData("# key = nope", "")]
    [InlineData("url = x", "")]
    public void The_key_is_read_like_the_program_reads_it(string line, string expected)
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        dir.Write(Path.Combine("server", "BotBridge", "api.txt"), "url = http://x/v1\n" + line + "\n");
        Assert.Equal(expected, new AiApiFile(paths).ReadKey());
    }

    [Fact]
    public void A_missing_api_txt_has_no_key()
    {
        using var dir = new TempDir();
        Assert.Equal("", new AiApiFile(dir.BotPaths()).ReadKey());
    }

    [Fact]
    public void Clear_deletes_only_a_file_the_launcher_wrote()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        var file = new AiApiFile(paths);

        file.Write(ApiUrl, "m", "k");
        file.Clear();
        Assert.False(File.Exists(file.FilePath));

        File.WriteAllText(file.FilePath, "# mine\nurl = http://x/v1\nkey = k\n");
        file.Clear();
        Assert.True(File.Exists(file.FilePath));

        file.Clear(); // twice is fine
        File.Delete(file.FilePath);
        file.Clear(); // none is fine
    }

    // ---- GET /models -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("http://192.168.1.30:1234/v1", "http://192.168.1.30:1234/v1/models")]
    [InlineData("http://192.168.1.30:1234/v1/", "http://192.168.1.30:1234/v1/models")]
    [InlineData("https://api.openai.com/v1", "https://api.openai.com/v1/models")]
    public void The_models_address_is_the_service_address_and_models(string address, string expected)
        => Assert.Equal(expected, AiServiceCheck.ModelsUrl(address).ToString());

    [Fact]
    public async Task The_check_sends_one_get_with_the_key_as_a_bearer_token()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{\"data\":[]}"));

        var result = await AiServiceCheck.Create(handler).CheckAsync(ApiUrl, "sk-secret", default);

        Assert.Equal(new ServiceCheckResult(ServiceCheckStatus.Answers, 200), result);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(ApiUrl + "/models", request.RequestUri!.ToString());
        Assert.Equal("Bearer sk-secret", request.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task The_check_sends_no_authorization_when_the_service_has_no_key()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{}"));
        await AiServiceCheck.Create(handler).CheckAsync(ApiUrl, "", default);
        Assert.Null(handler.Requests[0].Headers.Authorization);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ServiceCheckStatus.KeyRefused)]
    [InlineData(HttpStatusCode.Forbidden, ServiceCheckStatus.KeyRefused)]
    [InlineData(HttpStatusCode.NotFound, ServiceCheckStatus.Answers)]
    [InlineData(HttpStatusCode.MethodNotAllowed, ServiceCheckStatus.Answers)]
    [InlineData(HttpStatusCode.InternalServerError, ServiceCheckStatus.Answers)]
    public async Task Only_a_refused_key_or_no_answer_stops_the_check(HttpStatusCode status, ServiceCheckStatus expected)
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{}", status));
        var result = await AiServiceCheck.Create(handler).CheckAsync(ApiUrl, "k", default);
        Assert.Equal(expected, result.Status);
        Assert.Equal((int)status, result.Code);
    }

    [Fact]
    public async Task A_service_that_does_not_answer_reports_why()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("Connection refused (192.168.1.30:1234)"));
        var result = await AiServiceCheck.Create(handler).CheckAsync(ApiUrl, "", default);
        Assert.Equal(new ServiceCheckResult(ServiceCheckStatus.NoAnswer, 0, "Connection refused (192.168.1.30:1234)"), result);
    }

    [Fact]
    public async Task A_stop_from_the_player_is_not_reported_as_no_answer()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => AiServiceCheck.Create(new FakeHandler(_ => FakeHandler.Json("{}"))).CheckAsync(ApiUrl, "", cts.Token));
    }

    // ---- Ollama on another PC --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Version_is_read_and_a_missing_answer_is_null()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{\"version\":\"0.12.3\"}"));
        var client = OllamaClient.Create(handler, RemoteUrl);

        Assert.Equal("0.12.3", await client.VersionAsync(TimeSpan.FromSeconds(3), default));
        Assert.Equal(RemoteUrl + "/api/version", handler.Requests[0].RequestUri!.ToString());
        Assert.Equal("?", await OllamaClient.Create(new FakeHandler(_ => FakeHandler.Json("{}")), RemoteUrl).VersionAsync(TimeSpan.FromSeconds(3), default));
        Assert.Equal("?", await OllamaClient.Create(new FakeHandler(_ => FakeHandler.Json("not json")), RemoteUrl).VersionAsync(TimeSpan.FromSeconds(3), default));
        Assert.Null(await OllamaClient.Create(new FakeHandler(_ => throw new HttpRequestException("refused")), RemoteUrl).VersionAsync(TimeSpan.FromSeconds(3), default));
        Assert.Null(await OllamaClient.Create(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)), RemoteUrl).VersionAsync(TimeSpan.FromSeconds(3), default));
    }

    [Fact]
    public async Task Models_of_the_other_pc_are_listed_from_its_address()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{\"models\":[{\"name\":\"qwen2.5:7b\"},{\"name\":\"lfm3:1.7b\"}]}"));
        var models = await OllamaClient.Create(handler, RemoteUrl).ModelsAsync();
        Assert.Equal(["qwen2.5:7b", "lfm3:1.7b"], models);
        Assert.Equal(RemoteUrl + "/api/tags", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task Loaded_models_sum_what_sits_on_the_card()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("""
            {"models":[{"name":"qwen2.5:7b","size":6000000000,"size_vram":4000000000},{"name":"lfm3:1.7b","size":1000000000,"size_vram":1000000000},{"name":"odd"}]}
            """));

        var loaded = await OllamaClient.Create(handler, RemoteUrl).LoadedAsync();

        Assert.Equal(["qwen2.5:7b", "lfm3:1.7b", "odd"], loaded.Names);
        Assert.Equal(5_000_000_000, loaded.OnCardBytes);
        Assert.Equal(7_000_000_000, loaded.TotalBytes);
        Assert.Equal(RemoteUrl + "/api/ps", handler.Requests[0].RequestUri!.ToString());
        Assert.Empty((await OllamaClient.Create(new FakeHandler(_ => FakeHandler.Json("{\"models\":[]}")), RemoteUrl).LoadedAsync()).Names);
    }

    [Fact]
    public async Task A_pull_goes_to_the_other_pcs_address_with_the_model_and_streaming()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{\"status\":\"success\"}"));
        await OllamaClient.Create(handler, RemoteUrl).PullAsync("qwen2.5:7b", _ => { }, default);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.Equal(RemoteUrl + "/api/pull", handler.Requests[0].RequestUri!.ToString());
        Assert.Equal("""{"model":"qwen2.5:7b","stream":true}""", handler.Bodies[0]);
    }

    // ---- the realm lines and the program's arguments ---------------------------------------------------------------------------

    private sealed class Rig : IDisposable
    {
        public TempDir Dir { get; } = new();
        public BotPaths Paths { get; }
        public FakeRunner Runner { get; } = new();
        public FakeLister Lister { get; } = new();
        public FakeServer Server { get; } = new();
        public FakeConf Conf { get; } = new();
        public FakePython Python { get; }
        public FakeInstaller Installer { get; } = new();
        public string OllamaExe => Path.Combine("/opt/ollama", OllamaService.ExecutableName);

        /// <summary>This PC's Ollama: no service but "this PC" may touch it.</summary>
        public FakeHandler Local { get; } = new(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        /// <summary>Another PC's Ollama.</summary>
        public bool RemoteAnswers { get; set; } = true;
        public List<string> RemoteModels { get; } = [];
        public List<string> RemotePulls { get; } = [];
        public string? RemotePullError { get; set; }
        public FakeHandler Remote { get; }

        /// <summary>The player's own AI service.</summary>
        public HttpStatusCode ServiceStatus { get; set; } = HttpStatusCode.OK;
        public Exception? ServiceFails { get; set; }
        public FakeHandler Service { get; }

        public Rig()
        {
            Paths = Dir.BotPaths();
            Directory.CreateDirectory(Paths.ToolsDir);
            File.WriteAllText(Paths.BridgeScript, "# bridge");
            Python = new FakePython(Path.Combine(Paths.PythonDir, "bin", "python"), ready: false);
            Remote = new FakeHandler(r =>
            {
                if (!RemoteAnswers)
                    throw new HttpRequestException("refused");
                switch (r.RequestUri!.AbsolutePath)
                {
                    case "/api/version": return FakeHandler.Json("{\"version\":\"0.12.3\"}");
                    case "/api/tags": return FakeHandler.Json("{\"models\":[" + string.Join(',', RemoteModels.Select(m => $"{{\"name\":\"{m}\"}}")) + "]}");
                    case "/api/ps": return FakeHandler.Json("{\"models\":[{\"name\":\"lfm3:1.7b\",\"size\":2000000000,\"size_vram\":1000000000}]}");
                    case "/api/pull":
                        var model = System.Text.Json.JsonDocument.Parse(r.Content!.ReadAsStringAsync().Result).RootElement.GetProperty("model").GetString()!;
                        RemotePulls.Add(model);
                        return FakeHandler.Json(RemotePullError is { } e && model.StartsWith("bad", StringComparison.Ordinal)
                            ? "{\"error\":\"" + e + "\"}"
                            : "{\"status\":\"pulling a\",\"digest\":\"a\",\"total\":2097152,\"completed\":1048576}\n{\"status\":\"success\"}");
                    default: throw new InvalidOperationException(r.RequestUri.ToString());
                }
            });
            Service = new FakeHandler(_ => ServiceFails is { } failure ? throw failure : FakeHandler.Json("{\"data\":[]}", ServiceStatus));
        }

        public OllamaService OllamaFor(OllamaClient local) => new(Paths, Runner, Lister, local, ["/opt/ollama"], p => p == OllamaExe);

        public AiBotsJob Job()
        {
            var local = OllamaClient.Create(Local);
            return new AiBotsJob(Paths, OllamaFor(local), local, Installer, Python, new AiBridge(Paths, Python, Runner, Lister), new AiBotsConf(Conf), Server,
                (_, _) => Task.CompletedTask, url => OllamaClient.Create(Remote, url), new AiApiFile(Paths), AiServiceCheck.Create(Service));
        }

        public AiBotsServices Services()
        {
            var local = OllamaClient.Create(Local);
            return new AiBotsServices(Paths, new FakeHardware(new HardwareInfo(0, 0)), Conf, local, OllamaFor(local), Installer, Python,
                new AiBridge(Paths, Python, Runner, Lister), Server, url => OllamaClient.Create(Remote, url), AiServiceCheck.Create(Service));
        }

        public void Dispose() => Dir.Dispose();
    }

    private static AiChoice RemoteChoice() => new() { Tier = "low", Model = "lfm3:1.7b", Workers = 2, Service = AiService.Remote, RemoteUrl = RemoteUrl };

    private static AiChoice ApiChoice(string key = "sk-secret") => new()
    {
        Tier = "low", Model = "lfm3:1.7b", Workers = 2, Service = AiService.Api, ApiUrl = ApiUrl, ApiModel = "gpt-4o-mini", ApiKey = key,
    };

    private static AiChoice ProgramChoice() => new() { Tier = "low", Model = "lfm3:1.7b", Workers = 2, Service = AiService.Program };

    [Fact]
    public async Task The_realm_lines_follow_the_service()
    {
        using var rig = new Rig();
        rig.Python.IsReady = true;
        rig.RemoteModels.Add("lfm3:1.7b");
        var job = rig.Job();

        await job.TurnOnAsync(RemoteChoice(), default);
        await job.TurnOnAsync(ApiChoice(), default);
        await job.TurnOnAsync(ProgramChoice(), default);
        // off, with the other PC still the service: its address is not given to the server any more
        await job.TurnOffAsync(RemoteChoice(), default);

        var values = rig.Conf.Blocks.Select(b => string.Join(' ', b.Values)).ToList();
        Assert.Equal(
        [
            "1 1 0 1 \"lfm3:1.7b\" \"192.168.1.20\" 11434",
            "1 1 0 0 \"lfm3:1.7b\" \"127.0.0.1\" 11434",
            "1 1 0 0 \"lfm3:1.7b\" \"127.0.0.1\" 11434",
        ], values.Take(3));
        Assert.Equal("0 0 0 0 \"lfm3:1.7b\" \"127.0.0.1\" 11434", values[^1]);
        Assert.Equal(
        [
            "Playerbot.Bridge.Enable", "Playerbot.Bridge.Actions.Enable", "Playerbot.Bridge.Swearing", "Playerbot.ChatModel.Enable",
            "Playerbot.ChatModel.Model", "Playerbot.ChatModel.Host", "Playerbot.ChatModel.Port",
        ], rig.Conf.Blocks[0].Keys);
    }

    [Fact]
    public async Task The_realm_note_names_who_answers()
    {
        using var rig = new Rig();
        rig.RemoteModels.Add("lfm3:1.7b");
        var job = rig.Job();
        await job.TurnOnAsync(RemoteChoice(), default);
        await job.TurnOnAsync(ApiChoice(), default);
        await job.TurnOnAsync(ProgramChoice(), default);

        Assert.Equal(
        [
            "on, lfm3:1.7b on " + RemoteUrl + " (set by the launcher's AI BOTS tab; change it there)",
            "on, your own AI service, gpt-4o-mini (set by the launcher's AI BOTS tab; change it there)",
            "on, your own program (set by the launcher's AI BOTS tab; change it there)",
        ], rig.Conf.Blocks.Select(b => b.Note));
    }

    [Fact]
    public void The_program_is_given_the_other_pcs_openai_address()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        var bridge = new AiBridge(paths, new FakePython("/py", true), new FakeRunner(), new FakeLister());

        var remote = bridge.Arguments(new AiChoice { On = true, Model = "m", Workers = 3, Service = AiService.Remote, RemoteUrl = RemoteUrl });
        Assert.Equal([paths.BridgeScript, paths.BridgeDir, "--model", "m", "--url", RemoteUrl + "/v1", "--workers", "3", "--no-swearing", "--log", paths.LogFile], remote);

        Assert.DoesNotContain("--url", bridge.Arguments(new AiChoice { On = true, Model = "m", Service = AiService.Ollama }));
        Assert.DoesNotContain("--url", bridge.Arguments(new AiChoice { On = true, Model = "m", Service = AiService.Api, ApiUrl = ApiUrl }));
    }

    [Fact]
    public async Task The_program_starts_for_this_pc_the_other_pc_and_an_own_service_but_never_for_an_own_program()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        Directory.CreateDirectory(paths.ToolsDir);
        File.WriteAllText(paths.BridgeScript, "# bridge");
        var runner = new FakeRunner();
        var bridge = new AiBridge(paths, new FakePython("/py", true), runner, new FakeLister());

        Assert.False(await bridge.StartAsync(new AiChoice { On = true, Model = "m", Service = AiService.Program }, default));
        Assert.Empty(runner.Started);
        Assert.False(await bridge.StartAsync(new AiChoice { On = true, Model = "", Service = AiService.Remote, RemoteUrl = RemoteUrl }, default));
        Assert.True(await bridge.StartAsync(new AiChoice { On = true, Model = "m", Service = AiService.Remote, RemoteUrl = RemoteUrl }, default));
        Assert.Single(runner.Started);
        // an own service names its own model, so ours may be empty
        runner.Started.Clear();
        Assert.True(await bridge.StartAsync(new AiChoice { On = true, Model = "", Service = AiService.Api, ApiUrl = ApiUrl, ApiModel = "g" }, default));
        Assert.Single(runner.Started);
    }

    // ---- turn on: another PC ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Turning_on_another_pcs_ollama_pulls_the_model_there_and_installs_nothing_here()
    {
        using var rig = new Rig();
        var result = await rig.Job().TurnOnAsync(RemoteChoice(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["lfm3:1.7b"], rig.RemotePulls);
        Assert.Empty(rig.Local.Requests);                  // this PC's Ollama is not asked
        Assert.Equal(0, rig.Installer.Installed);
        Assert.Empty(rig.Runner.Started);                  // nothing started: no Ollama, and the server is down
        Assert.Equal(1, rig.Python.Ensured);               // the program still needs Python
        var saved = AiChoiceStore.Load(rig.Paths);
        Assert.Equal((true, AiService.Remote, RemoteUrl), (saved.On, saved.Service, saved.RemoteUrl));
        Assert.Empty(saved.Pulled);                        // that PC's models are not this PC's to remove
        Assert.False(File.Exists(rig.Paths.ApiFile));
        Assert.Equal(["1", "1", "0", "1", "\"lfm3:1.7b\"", "\"192.168.1.20\"", "11434"], rig.Conf.Blocks.Single().Values);
    }

    [Fact]
    public async Task A_model_the_other_pc_has_is_not_pulled_again()
    {
        using var rig = new Rig();
        rig.RemoteModels.Add("LFM3:1.7B");
        rig.Python.IsReady = true;

        var result = await rig.Job().TurnOnAsync(RemoteChoice(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Empty(rig.RemotePulls);
        Assert.Equal(0, rig.Python.Ensured);
    }

    [Fact]
    public async Task Download_all_tier_models_there_pulls_the_missing_ones_once()
    {
        using var rig = new Rig();
        rig.RemoteModels.Add("llama3.2:1b");
        var choice = RemoteChoice();
        choice.PullAlso = [.. AiTiers.Defaults.Select(t => t.Model), "lfm3:1.7b"];

        var result = await rig.Job().TurnOnAsync(choice, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal("lfm3:1.7b", rig.RemotePulls[0]);      // the picked one first
        Assert.Equal(AiTiers.Defaults.Select(t => t.Model).Append("lfm3:1.7b").Where(m => m != "llama3.2:1b").Distinct().Order(), rig.RemotePulls.Order());
        Assert.Equal(rig.RemotePulls.Count, rig.RemotePulls.Distinct().Count());
        Assert.DoesNotContain("llama3.2:1b", rig.RemotePulls);
    }

    [Fact]
    public async Task An_other_pc_that_does_not_answer_says_how_to_make_it_listen_and_saves_nothing()
    {
        using var rig = new Rig { RemoteAnswers = false };

        var result = await rig.Job().TurnOnAsync(RemoteChoice(), default);

        Assert.False(result.Ok);
        Assert.Equal(AiBotsJob.RemoteNoAnswerMessage(RemoteUrl), result.Error);
        Assert.Contains("OLLAMA_HOST=0.0.0.0", result.Error);
        Assert.Contains(RemoteUrl, result.Error);
        Assert.False(AiChoiceStore.Exists(rig.Paths));
        Assert.Empty(rig.Conf.Blocks);
    }

    [Fact]
    public async Task A_model_the_other_pc_cannot_pull_is_an_error_without_saving()
    {
        using var rig = new Rig { RemotePullError = "pull model manifest: file does not exist" };
        var choice = RemoteChoice();
        choice.Model = "bad-model:1b";

        var result = await rig.Job().TurnOnAsync(choice, default);

        Assert.False(result.Ok);
        Assert.Contains("bad-model:1b could not be downloaded", result.Error);
        Assert.Single(rig.RemotePulls);
        Assert.Empty(rig.Conf.Blocks);
    }

    [Fact]
    public async Task With_the_server_running_the_program_starts_with_the_other_pcs_address_and_this_pcs_ollama_is_left_alone()
    {
        using var rig = new Rig();
        rig.Server.WorldRunning = true;
        rig.RemoteModels.Add("lfm3:1.7b");
        rig.Python.IsReady = true;

        var result = await rig.Job().TurnOnAsync(RemoteChoice(), default);

        Assert.True(result.Ok, result.Error);
        var spec = Assert.Single(rig.Runner.Started);
        Assert.Equal(rig.Python.PythonExe, spec.FileName);
        Assert.Equal(["--url", RemoteUrl + "/v1"], spec.Arguments!.SkipWhile(a => a != "--url").Take(2));
        Assert.Empty(rig.Local.Requests);
    }

    [Fact]
    public async Task Turning_on_another_pc_ends_an_ollama_this_launcher_installed()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var rig = new Rig();
        rig.RemoteModels.Add("lfm3:1.7b");
        Directory.CreateDirectory(rig.Paths.HomeDir);
        File.WriteAllText(rig.Paths.ManagedFile, "managed=1\n");
        rig.Lister.Entries.Add(new ProcessEntry(30, "ollama", rig.OllamaExe, rig.OllamaExe + " serve"));

        var result = await rig.Job().TurnOnAsync(RemoteChoice(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal([(30, true)], rig.Runner.Killed.Distinct());
    }

    // ---- turn on: the player's own service -------------------------------------------------------------------------------------

    [Fact]
    public async Task An_own_service_is_asked_once_then_api_txt_holds_the_key_and_only_python_is_set_up()
    {
        using var rig = new Rig();

        var result = await rig.Job().TurnOnAsync(ApiChoice(), default);

        Assert.True(result.Ok, result.Error);
        var asked = Assert.Single(rig.Service.Requests);
        Assert.Equal(ApiUrl + "/models", asked.RequestUri!.ToString());
        Assert.Equal("Bearer sk-secret", asked.Headers.Authorization!.ToString());
        Assert.Equal(1, rig.Python.Ensured);
        Assert.Empty(rig.Local.Requests);
        Assert.Empty(rig.RemotePulls);
        Assert.Equal(0, rig.Installer.Installed);

        Assert.Equal([AiApiFile.Mark, "url = " + ApiUrl, "model = gpt-4o-mini", "key = sk-secret"], File.ReadAllLines(rig.Paths.ApiFile));
        var choiceFile = File.ReadAllText(rig.Paths.ChoiceFile);
        Assert.DoesNotContain("sk-secret", choiceFile);
        var saved = AiChoiceStore.Load(rig.Paths);
        Assert.Equal((true, AiService.Api, ApiUrl, "gpt-4o-mini"), (saved.On, saved.Service, saved.ApiUrl, saved.ApiModel));
        // the server's own chat model asks Ollama on this PC only: off
        Assert.Equal(["1", "1", "0", "0", "\"lfm3:1.7b\"", "\"127.0.0.1\"", "11434"], rig.Conf.Blocks.Single().Values);
    }

    [Fact]
    public async Task A_refused_key_stops_with_the_status_and_changes_nothing()
    {
        using var rig = new Rig { ServiceStatus = HttpStatusCode.Unauthorized };

        var result = await rig.Job().TurnOnAsync(ApiChoice(), default);

        Assert.False(result.Ok);
        Assert.Equal(AiBotsJob.ApiKeyRefusedMessage(ApiUrl, 401), result.Error);
        Assert.Contains("HTTP 401", result.Error);
        Assert.False(File.Exists(rig.Paths.ApiFile));
        Assert.False(AiChoiceStore.Exists(rig.Paths));
        Assert.Empty(rig.Conf.Blocks);
        Assert.Equal(0, rig.Python.Ensured);
    }

    [Fact]
    public async Task A_service_that_does_not_answer_stops_with_the_reason()
    {
        using var rig = new Rig { ServiceFails = new HttpRequestException("Connection refused (192.168.1.30:1234)") };

        var result = await rig.Job().TurnOnAsync(ApiChoice(), default);

        Assert.False(result.Ok);
        Assert.Equal(AiBotsJob.ApiNoAnswerMessage(ApiUrl, "Connection refused (192.168.1.30:1234)"), result.Error);
        Assert.False(File.Exists(rig.Paths.ApiFile));
        Assert.Empty(rig.Conf.Blocks);
    }

    [Fact]
    public async Task A_service_without_a_model_list_still_counts_as_there()
    {
        using var rig = new Rig { ServiceStatus = HttpStatusCode.NotFound };
        var result = await rig.Job().TurnOnAsync(ApiChoice(""), default);
        Assert.True(result.Ok, result.Error);
        Assert.Null(rig.Service.Requests[0].Headers.Authorization);
        Assert.Equal("key = ", File.ReadAllLines(rig.Paths.ApiFile)[^1]);
    }

    [Fact]
    public async Task Another_choice_removes_the_api_txt_the_launcher_wrote_and_keeps_a_hand_written_one()
    {
        using var rig = new Rig();
        rig.RemoteModels.Add("lfm3:1.7b");
        var job = rig.Job();
        await job.TurnOnAsync(ApiChoice(), default);
        Assert.True(File.Exists(rig.Paths.ApiFile));

        await job.TurnOnAsync(ProgramChoice(), default);
        Assert.False(File.Exists(rig.Paths.ApiFile));

        await job.TurnOnAsync(ApiChoice(), default);
        await job.TurnOnAsync(RemoteChoice(), default);
        Assert.False(File.Exists(rig.Paths.ApiFile));

        File.WriteAllText(rig.Paths.ApiFile, "# mine\nurl = http://x/v1\nkey = k\n");
        await job.TurnOnAsync(ProgramChoice(), default);
        Assert.True(File.Exists(rig.Paths.ApiFile));
        Assert.Equal("k", new AiApiFile(rig.Paths).ReadKey());
    }

    // ---- turn on: the player's own program -------------------------------------------------------------------------------------

    [Fact]
    public async Task An_own_program_gets_the_bridge_and_actions_on_and_nothing_is_started_or_downloaded()
    {
        using var rig = new Rig();
        rig.Server.WorldRunning = true;
        var choice = ProgramChoice();
        choice.Swearing = true;

        var result = await rig.Job().TurnOnAsync(choice, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["1", "1", "1", "0", "\"lfm3:1.7b\"", "\"127.0.0.1\"", "11434"], rig.Conf.Blocks.Single().Values);
        Assert.Empty(rig.Runner.Started);
        Assert.Equal(0, rig.Python.Ensured);
        Assert.Empty(rig.Local.Requests);
        Assert.Empty(rig.Service.Requests);
        Assert.Empty(rig.Remote.Requests);
        Assert.True(Directory.Exists(rig.Paths.BridgeDir));
        var saved = AiChoiceStore.Load(rig.Paths);
        Assert.Equal((true, AiService.Program), (saved.On, saved.Service));
    }

    [Fact]
    public async Task An_own_program_is_not_blocked_by_a_bridge_started_by_hand_and_ours_is_stopped()
    {
        using var rig = new Rig();
        rig.Python.IsReady = true;
        rig.Lister.Entries.Add(new ProcessEntry(7, "python3", "/usr/bin/python3", "/usr/bin/python3 /their/bot_bridge_ollama.py --model m"));
        rig.Lister.Entries.Add(new ProcessEntry(8, "python", rig.Python.PythonExe, $"{rig.Python.PythonExe} {rig.Paths.BridgeScript} --model m"));

        var result = await rig.Job().TurnOnAsync(ProgramChoice(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal([(8, false)], rig.Runner.Killed);   // ours, never theirs
    }

    [Fact]
    public async Task An_own_program_ends_an_ollama_this_launcher_installed()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Paths.HomeDir);
        File.WriteAllText(rig.Paths.ManagedFile, "managed=1\n");
        rig.Lister.Entries.Add(new ProcessEntry(30, "ollama", rig.OllamaExe, rig.OllamaExe + " serve"));

        var result = await rig.Job().TurnOnAsync(ProgramChoice(), default);

        Assert.True(result.Ok, result.Error);
        Assert.Contains((30, true), rig.Runner.Killed);
    }

    [Fact]
    public async Task The_supervisor_starts_no_ollama_of_ours_for_another_pc()
    {
        using var rig = new Rig();
        rig.Python.IsReady = true;
        rig.Server.WorldRunning = true;
        var local = OllamaClient.Create(new FakeHandler(_ => throw new HttpRequestException("refused")));
        var supervisor = new AiBridgeSupervisor(new AiBridge(rig.Paths, rig.Python, rig.Runner, rig.Lister), rig.OllamaFor(local), local, rig.Server);
        var choice = RemoteChoice();
        choice.On = true;

        await supervisor.TickAsync(choice, null, DateTimeOffset.UtcNow, default);

        var spec = Assert.Single(rig.Runner.Started);
        Assert.Equal(rig.Python.PythonExe, spec.FileName);   // the program, no "ollama serve"

        rig.Runner.Started.Clear();
        choice.Service = AiService.Program;
        await supervisor.TickAsync(choice, null, DateTimeOffset.UtcNow + TimeSpan.FromMinutes(5), default);
        Assert.Empty(rig.Runner.Started);
    }

    // ---- watching the other PC -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Looking_at_the_other_pc_gives_its_version_models_and_what_it_runs()
    {
        using var rig = new Rig();
        rig.RemoteModels.AddRange(["qwen2.5:7b", "lfm3:1.7b"]);
        rig.Python.IsReady = true;

        var snapshot = await rig.Services().LookAsync("lfm3:1.7b", default, RemoteUrl);

        Assert.Equal(["qwen2.5:7b", "lfm3:1.7b"], snapshot.OnPc);
        Assert.True(snapshot.HaveModel);
        var remote = snapshot.Remote!;
        Assert.Equal((RemoteUrl, "0.12.3", 2, false), (remote.Url, remote.Version, remote.ModelCount, remote.Down));
        Assert.Equal(["lfm3:1.7b"], remote.Loaded.Names);
        Assert.Equal((1_000_000_000L, 2_000_000_000L), (remote.Loaded.OnCardBytes, remote.Loaded.TotalBytes));
        Assert.Empty(rig.Local.Requests);
    }

    [Fact]
    public async Task A_missing_model_or_python_on_the_other_pc_means_a_download_is_still_needed()
    {
        using var rig = new Rig();
        rig.RemoteModels.Add("qwen2.5:7b");
        rig.Python.IsReady = true;
        Assert.False((await rig.Services().LookAsync("lfm3:1.7b", default, RemoteUrl)).HaveModel);

        rig.RemoteModels.Add("lfm3:1.7b");
        rig.Python.IsReady = false;
        Assert.False((await rig.Services().LookAsync("lfm3:1.7b", default, RemoteUrl)).HaveModel);
    }

    [Fact]
    public async Task An_other_pc_that_stops_answering_shows_as_down_with_no_models()
    {
        using var rig = new Rig { RemoteAnswers = false };

        var snapshot = await rig.Services().LookAsync("lfm3:1.7b", default, RemoteUrl);

        Assert.True(snapshot.Remote!.Down);
        Assert.Null(snapshot.OnPc);
        Assert.False(snapshot.HaveModel);
        Assert.Equal(0, snapshot.Remote.ModelCount);
    }

    [Fact]
    public async Task Without_an_other_pc_the_look_is_about_this_pcs_ollama()
    {
        using var rig = new Rig();
        var snapshot = await rig.Services().LookAsync("lfm3:1.7b", default);
        Assert.Null(snapshot.Remote);
        Assert.Empty(rig.Remote.Requests);
    }

    // ---- the panel -------------------------------------------------------------------------------------------------------------

    private static readonly AiTier Low = AiTiers.Defaults[1];

    private static AiPanelView View(AiChoice saved, AiSnapshot snapshot, AiServicePick? pick = null, bool world = false, bool swearing = false, AiTier? selected = null)
        => AiPanelView.Compute(saved, snapshot, selected ?? Low, swearing, null, world, true, false, true, pick);

    private static AiSnapshot Snap(bool realmOn = true, bool running = false, AiOther? other = null, AiRemote? remote = null, IReadOnlyList<string>? onPc = null)
        => new(realmOn, false, "llama3.2:3b", running, other, false, onPc, remote);

    [Fact]
    public void The_button_text_follows_the_picked_service()
    {
        var off = new AiChoice { Model = Low.Model, Tier = "low" };
        Assert.Equal("ai.on.download", View(off, Snap(false)).OnKey);
        Assert.Equal("ai.on", View(off, Snap(false), new AiServicePick(AiService.Program)).OnKey);
        Assert.Equal("ai.on", View(off, Snap(false), new AiServicePick(AiService.Api, ApiUrl, "g")).OnKey);
        // another PC: download unless that PC has the model (its list is in OnPc) or the player asked for all of them
        var there = new AiServicePick(AiService.Remote, RemoteUrl: RemoteUrl);
        Assert.Equal("ai.on.download", View(off, Snap(false), there).OnKey);
        var has = Snap(false, onPc: [Low.Model]);
        Assert.Equal("ai.on", View(off, has, there).OnKey);
        Assert.Equal("ai.on.download", View(off, has, there with { PullAll = true }).OnKey);
    }

    [Fact]
    public void Turning_on_again_needs_the_same_service_address_and_nothing_new_to_do()
    {
        var saved = new AiChoice { On = true, Model = Low.Model, Tier = "low", Service = AiService.Api, ApiUrl = ApiUrl, ApiModel = "g" };
        var same = new AiServicePick(AiService.Api, ApiUrl, "g");
        Assert.Equal("ai.on.again", View(saved, Snap(), same).OnKey);
        Assert.Equal("ai.on.change", View(saved, Snap(), same with { KeyChanged = true }).OnKey);
        Assert.Equal("ai.on.change", View(saved, Snap(), same with { ApiModel = "h" }).OnKey);
        Assert.Equal("ai.on.change", View(saved, Snap(), new AiServicePick(AiService.Program)).OnKey);

        // an own service does not care which tier is picked, this PC and the other PC do
        Assert.Equal("ai.on.again", View(saved, Snap(), same, selected: AiTiers.Defaults[2]).OnKey);
        var remote = new AiChoice { On = true, Model = Low.Model, Tier = "low", Service = AiService.Remote, RemoteUrl = RemoteUrl };
        var remotePick = new AiServicePick(AiService.Remote, RemoteUrl: RemoteUrl);
        Assert.Equal("ai.on.again", View(remote, Snap(), remotePick).OnKey);
        Assert.Equal("ai.on.change", View(remote, Snap(), remotePick, selected: AiTiers.Defaults[2]).OnKey);
        Assert.Equal("ai.on.change", View(remote, Snap(), remotePick with { PullAll = true }).OnKey);
    }

    [Fact]
    public void Turn_on_needs_the_picked_service_to_be_filled_in()
    {
        var off = new AiChoice { Model = Low.Model, Tier = "low" };
        Assert.False(View(off, Snap(false), new AiServicePick(AiService.Api, "", "")).OnEnabled);
        Assert.False(View(off, Snap(false), new AiServicePick(AiService.Api, ApiUrl, "")).OnEnabled);
        Assert.True(View(off, Snap(false), new AiServicePick(AiService.Api, ApiUrl, "g")).OnEnabled);
        Assert.False(View(off, Snap(false), new AiServicePick(AiService.Remote)).OnEnabled);
        Assert.False(View(off, Snap(false), new AiServicePick(AiService.Remote, RemoteUrl: "pc2")).OnEnabled);   // not normalized
        Assert.True(View(off, Snap(false), new AiServicePick(AiService.Remote, RemoteUrl: RemoteUrl)).OnEnabled);
        Assert.True(View(off, Snap(false), new AiServicePick(AiService.Program)).OnEnabled);
        Assert.False(View(off, Snap(false), new AiServicePick(AiService.Ollama), selected: Low with { Model = "bad name" }).OnEnabled);
    }

    [Fact]
    public void A_program_started_by_hand_blocks_everything_but_an_own_program()
    {
        var off = new AiChoice { Model = Low.Model, Tier = "low" };
        var byHand = Snap(false, other: new AiOther(5, "m", 1));
        Assert.False(View(off, byHand).OnEnabled);
        Assert.False(View(off, byHand, new AiServicePick(AiService.Api, ApiUrl, "g")).OnEnabled);
        Assert.False(View(off, byHand, new AiServicePick(AiService.Remote, RemoteUrl: RemoteUrl)).OnEnabled);
        Assert.True(View(off, byHand, new AiServicePick(AiService.Program)).OnEnabled);
    }

    [Fact]
    public void The_state_and_lamp_follow_the_saved_service()
    {
        var program = new AiChoice { On = true, Service = AiService.Program, Model = Low.Model };
        var running = View(program, Snap(), world: true);
        Assert.Equal(("Bot chat is on: your own program", Lamp.Green), (running.State, running.Lamp));
        Assert.Equal("Your program answers in the server's BotBridge folder.", running.Run);
        Assert.Equal(Lamp.Yellow, View(program, Snap(), world: false).Lamp);

        var api = new AiChoice { On = true, Service = AiService.Api, ApiModel = "gpt-4o-mini", Model = Low.Model };
        Assert.Equal("Bot chat is on: your own chat service (gpt-4o-mini)", View(api, Snap(running: true)).State);
        Assert.Equal(Lamp.Green, View(api, Snap(running: true)).Lamp);
        Assert.Equal(Lamp.Yellow, View(api, Snap(running: false)).Lamp);
    }

    [Fact]
    public void The_lamp_turns_red_when_the_other_pc_stops_answering()
    {
        var saved = new AiChoice { On = true, Tier = "low", Service = AiService.Remote, RemoteUrl = RemoteUrl, Model = Low.Model };
        var up = new AiRemote(RemoteUrl, "0.12.3", 2, new OllamaLoaded([], 0, 0));
        var down = new AiRemote(RemoteUrl, null, 0, new OllamaLoaded([], 0, 0));

        Assert.Equal(($"Bot chat is on: Low ({Low.Model}) on 192.168.1.20", Lamp.Green),
            (View(saved, Snap(running: true, remote: up)).State, View(saved, Snap(running: true, remote: up)).Lamp));
        Assert.Equal(Lamp.Red, View(saved, Snap(running: true, remote: down)).Lamp);
        Assert.Equal(Lamp.Yellow, View(saved, Snap(running: false, remote: up)).Lamp);
        // a look that was about another address says nothing about this one
        Assert.Equal(Lamp.Yellow, View(saved, Snap(running: false, remote: down with { Url = "http://other:11434" })).Lamp);
        // the lamp is about the saved choice: it stays green while a picked other PC is not saved yet
        Assert.Equal(Lamp.Green, View(new AiChoice { On = true, Tier = "low", Model = Low.Model }, Snap(running: true, remote: down)).Lamp);
    }
}
