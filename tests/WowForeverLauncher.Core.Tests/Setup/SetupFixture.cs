using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Client;

namespace WowForeverLauncher.Core.Tests.Setup;

internal sealed class FakeLocator(IReadOnlyList<string>? productPaths = null, IReadOnlyList<SearchRoot>? roots = null) : IClientLocator
{
    public IReadOnlyList<string> BattleNetProductPaths() => productPaths ?? [];
    public IReadOnlyList<string> InstalledPaths() => [];
    public IReadOnlyList<SearchRoot> SearchRoots() => roots ?? [];
    public IReadOnlySet<string> SkippedFolders { get; } = new HashSet<string>();
}

internal sealed class FakeTrust(TrustOutcome outcome = TrustOutcome.Ok, bool alreadyTrusted = false) : ICertificateTrust
{
    public string Description => "the fake store";
    public List<string> Trusted { get; } = [];
    public TrustOutcome Outcome { get; set; } = outcome;
    public bool IsTrusted(string caPem) => alreadyTrusted || Trusted.Contains(caPem);

    public Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default)
    {
        if (Outcome == TrustOutcome.Ok)
            Trusted.Add(caPem);
        return Task.FromResult(new TrustResult(Outcome, Outcome == TrustOutcome.Ok ? "trusted" : "The store said no."));
    }

    public Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default) => throw new NotSupportedException();
}

internal sealed class RefusingWriter(HostsOutcome outcome) : IHostsWriter
{
    public int Calls { get; private set; }

    public Task<HostsWrite> WriteAsync(string path, string content, CancellationToken cancel)
    {
        Calls++;
        return Task.FromResult(new HostsWrite(outcome));
    }
}

/// <summary>A controller that runs nothing: a world server whose state the test sets, and a console that writes answers into the console log.</summary>
internal sealed class FakeController(ServerSettings settings) : IServerController
{
    public bool WorldRunning { get; set; } = true;
    public bool WorldListening { get; set; } = true;
    public bool LoginListening { get; set; } = true;
    public Func<string, string?>? Answer { get; set; }
    public Exception? SendFails { get; set; }
    public List<string> Sent { get; } = [];
    public int Starts { get; private set; }
    public bool Disposed { get; private set; }

    public event Action<string>? Message;

    public ServerSnapshot GetSnapshot() => new(
        new ServerProcessInfo(ServerRole.Login, WorldRunning ? 11 : null, false, 1119, LoginListening),
        new ServerProcessInfo(ServerRole.World, WorldRunning ? 12 : null, false, 8085, WorldListening),
        8081, true, false, ServerOperation.Idle);

    public Task StartAsync(CancellationToken cancel = default)
    {
        Starts++;
        Message?.Invoke("worldserver started (pid 12).");
        WorldRunning = WorldListening = LoginListening = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancel = default) => Task.CompletedTask;
    public Task RestartAsync(CancellationToken cancel = default) => Task.CompletedTask;
    public bool AutoRestart => false;
    public Task SetAutoRestartAsync(bool enabled, CancellationToken cancel = default) => Task.CompletedTask;

    public Task SendConsoleCommandAsync(ServerRole role, string text, CancellationToken cancel = default)
    {
        if (SendFails is not null)
            throw SendFails;
        Sent.Add(text);
        if (Answer?.Invoke(text) is { } reply)
        {
            var log = settings.ConsoleLogPath(role);
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, reply + "\n");
        }
        return Task.CompletedTask;
    }

    public void Dispose() => Disposed = true;
}

/// <summary>Temporary folders and fakes for the setup steps. Nothing here touches the real hosts file, certificate store, settings or servers.</summary>
internal sealed class SetupFixture : IDisposable
{
    public TempDir Dir { get; } = new();
    public string Config => Dir.Combine("config");
    public string HostsPath => Dir.Combine("hosts");
    public BuildCatalog Catalog { get; }
    public FakeTrust Trust { get; } = new();
    public RefusingWriter? Refuse { get; private set; }
    public List<FakeController> Controllers { get; } = [];
    public Action<FakeController>? ControllerSetup { get; set; }
    public string? PathVariable { get; set; }
    public string ServerDir => Dir.Combine("server");
    public string CertsDir => Path.Combine(ServerDir, "certs");

    private readonly FakeLocator _locator;
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public SetupFixture(FakeLocator? locator = null)
    {
        Catalog = ClientFixture.Catalog(Config, "70888", "70862");
        _locator = locator ?? new FakeLocator();
        File.WriteAllText(HostsPath, "127.0.0.1 localhost\n");
    }

    public DateTimeOffset Now
    {
        get => _now;
        set => _now = value;
    }

    public void RefuseHosts(HostsOutcome outcome) => Refuse = new RefusingWriter(outcome);

    public SetupEngine Engine() => new(Services());

    public SetupServices Services() => new()
    {
        ConfigDir = Config,
        Catalog = Catalog,
        Finder = new GameDirectoryFinder(Catalog, _locator, Config),
        Trust = Trust,
        Hosts = new HostsFile(HostsPath, Refuse ?? (IHostsWriter)new DirectHostsWriter()),
        Conf = new SimpleConfEditor(),
        Controllers = s =>
        {
            var c = new FakeController(s);
            ControllerSetup?.Invoke(c);
            Controllers.Add(c);
            return c;
        },
        SettingsPath = Dir.Combine("out", "settings.json"),
        ServerSettingsPath = Dir.Combine("out", "server-settings.json"),
        HostingStatePath = Dir.Combine("out", "hosting.json"),
        PathVariable = PathVariable ?? Dir.Combine("bin"),
        Now = () => _now,
        GameSearchBudget = TimeSpan.FromSeconds(5),
        WorldReadyTimeout = TimeSpan.FromMilliseconds(150),
        ConsoleAnswerTimeout = TimeSpan.FromMilliseconds(300),
        PollInterval = TimeSpan.FromMilliseconds(10),
    };

    /// <summary>What the server programs end in on this platform (".exe" on Windows, as <see cref="ServerSettings"/> expects).</summary>
    public static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    /// <summary>A server folder with both programs (runnable) and both conf files.</summary>
    public string MakeServer(bool runnable = true, string? loginConfExtra = null)
    {
        Directory.CreateDirectory(ServerDir);
        foreach (var name in new[] { "bnetserver", "worldserver" })
        {
            var path = Path.Combine(ServerDir, name + Exe);
            File.WriteAllText(path, "#!/bin/sh\n");
            MakeExecutable(path, runnable);
        }
        File.WriteAllText(Path.Combine(ServerDir, "bnetserver.conf"), "[bnetserver]\nBattlenetPort = 1119\nLoginREST.Port = 8081\nCertificatesFile = \"./BNetServer.cert.pem\"\n" + loginConfExtra);
        File.WriteAllText(Path.Combine(ServerDir, "worldserver.conf"), "[worldserver]\nWorldServerPort = 8085\n");
        return ServerDir;
    }

    public static void MakeExecutable(string path, bool runnable = true)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, runnable ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public SetupState StateWithServer()
    {
        MakeServer();
        return new SetupState { Server = new ServerSettings { ServerDir = ServerDir } };
    }

    public void Dispose() => Dir.Dispose();
}
