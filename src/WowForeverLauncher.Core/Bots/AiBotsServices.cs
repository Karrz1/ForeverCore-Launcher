using System.Runtime.InteropServices;
using System.Text.Json;

namespace WowForeverLauncher.Core.Bots;

/// <summary>What the panel looked up about another PC's Ollama (the choice "Another PC with Ollama").</summary>
/// <param name="Url">The address looked at, as typed in the tab (so a stale answer for another address can be told apart).</param>
/// <param name="Version">Ollama's version; null when it does not answer.</param>
/// <param name="ModelCount">How many models that PC has.</param>
/// <param name="Loaded">The models it runs now, with the bytes of them in its graphics card's memory and in all.</param>
public sealed record AiRemote(string Url, string? Version, int ModelCount, OllamaLoaded Loaded)
{
    public bool Down => Version is null;
}

/// <summary>What the panel looked up about the AI bots on this PC.</summary>
/// <param name="RealmOn">The server's conf has the bridge on.</param>
/// <param name="OldChatOn">The older bot chat is on instead of the bridge.</param>
/// <param name="HaveModel">The Ollama in question answers, has the selected model, and the bridge's Python is there: turning on needs no download.</param>
/// <param name="OnPc">The models Ollama has (this PC's, or the other PC's when one was looked at); null while it does not answer.</param>
/// <param name="Remote">The other PC's Ollama, when one was looked at.</param>
public sealed record AiSnapshot(bool RealmOn, bool OldChatOn, string OldChatModel, bool BridgeRunning, AiOther? Other, bool HaveModel,
    IReadOnlyList<string>? OnPc = null, AiRemote? Remote = null);

/// <summary>Everything the AI bots feature needs, wired for this OS. Tests build the pieces by hand with fakes instead.</summary>
public sealed class AiBotsServices
{
    private static readonly TimeSpan RemoteLook = TimeSpan.FromSeconds(3);

    public BotPaths Paths { get; }
    public IHardwareProbe Hardware { get; }
    public IConfEditor Conf { get; }
    public AiBotsConf AiConf { get; }
    public OllamaClient Client { get; }
    public OllamaService Ollama { get; }
    public IPythonProvisioner Python { get; }
    public AiBridge Bridge { get; }
    public IBotServerState Server { get; }
    public AiBridgeSupervisor Supervisor { get; }
    /// <summary>api.txt, the player's own AI service for the bridge program (and the only place its key is kept).</summary>
    public AiApiFile ApiFile { get; }

    private readonly IOllamaInstaller _installer;
    private readonly Func<string, OllamaClient> _remoteClients;
    private readonly AiServiceCheck _serviceCheck;
    private readonly Dictionary<string, OllamaClient> _remotes = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="remoteClients">Makes the client for another PC's Ollama by its address (a fake handler in tests).</param>
    /// <param name="serviceCheck">Asks the player's own AI service for its model list.</param>
    public AiBotsServices(BotPaths paths, IHardwareProbe hardware, IConfEditor conf, OllamaClient client, OllamaService ollama,
        IOllamaInstaller installer, IPythonProvisioner python, AiBridge bridge, IBotServerState server,
        Func<string, OllamaClient>? remoteClients = null, AiServiceCheck? serviceCheck = null)
    {
        Paths = paths;
        Hardware = hardware;
        Conf = conf;
        AiConf = new AiBotsConf(conf);
        Client = client;
        Ollama = ollama;
        _installer = installer;
        Python = python;
        Bridge = bridge;
        Server = server;
        Supervisor = new AiBridgeSupervisor(bridge, ollama, client, server);
        ApiFile = new AiApiFile(paths);
        _remoteClients = remoteClients ?? (url => OllamaClient.Create(address: url));
        _serviceCheck = serviceCheck ?? AiServiceCheck.Create();
    }

    /// <summary>The real wiring: system processes, real HTTP, per-OS installers.</summary>
    /// <param name="serviceHandler">Handler for the other PC's Ollama and the player's own AI service (tests).</param>
    public static AiBotsServices Create(BotPaths paths, IBotServerState server, IConfEditor? conf = null, HttpMessageHandler? downloadHandler = null,
        HttpMessageHandler? serviceHandler = null)
    {
        var runner = new SystemProcessRunner();
        IProcessLister lister = OperatingSystem.IsWindows() ? new WindowsProcessLister()
            : OperatingSystem.IsMacOS() ? new MacProcessLister(runner)
            : new LinuxProcessLister();
        var hardware = HardwareProbe.Create(runner);
        var client = OllamaClient.Create();
        var ollama = new OllamaService(paths, runner, lister, client, OllamaService.DefaultSearchDirs(paths));
        var handler = downloadHandler ?? new SocketsHttpHandler { AllowAutoRedirect = true };
        var http = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(60) };
        var downloadHttp = new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        var downloader = new ResumableDownloader(downloadHttp);
        IOllamaInstaller installer;
        IPythonProvisioner python;
        if (OperatingSystem.IsWindows())
        {
            installer = new WindowsOllamaInstaller(paths, downloader, runner, new WindowsAuthenticode(), ollama);
            python = new EmbeddedPythonProvisioner(paths, http, downloader);
        }
        else if (OperatingSystem.IsMacOS())
        {
            installer = new MacOllamaInstaller(paths, http, downloader, runner);
            python = new VenvPythonProvisioner(paths, runner);
        }
        else
        {
            installer = new LinuxOllamaInstaller(paths, http, downloader, runner, hardware, RuntimeInformation.OSArchitecture);
            python = new VenvPythonProvisioner(paths, runner);
        }
        var bridge = new AiBridge(paths, python, runner, lister);
        Func<string, OllamaClient>? remoteClients = null;
        AiServiceCheck? serviceCheck = null;
        if (serviceHandler is not null)
        {
            remoteClients = url => OllamaClient.Create(serviceHandler, url);
            serviceCheck = AiServiceCheck.Create(serviceHandler);
        }
        return new AiBotsServices(paths, hardware, conf ?? new LocalConfEditor(paths.ServerDir), client, ollama, installer, python, bridge, server,
            remoteClients, serviceCheck);
    }

    /// <summary>The client for another PC's Ollama; one per address, kept.</summary>
    public OllamaClient RemoteClient(string url)
    {
        lock (_remotes)
        {
            if (!_remotes.TryGetValue(url, out var client))
                _remotes[url] = client = _remoteClients(url);
            return client;
        }
    }

    /// <summary>
    /// When the launcher closes: the Ollama it is responsible for stops unless bot chat is on and the realm runs (the bridge program keeps
    /// using it then). Without this a server the launcher started stayed in memory after the launcher was gone.
    /// </summary>
    public async Task StopOllamaOnExitAsync(CancellationToken cancel)
    {
        if (!Ollama.OwnsServe())
            return;
        if (AiChoiceStore.Load(Paths).On && await Server.IsWorldRunningAsync(cancel))
            return;
        await Ollama.StopOursAsync(cancel);
    }

    public AiBotsJob NewJob(Func<TimeSpan, CancellationToken, Task>? delay = null)
        => new(Paths, Ollama, Client, _installer, Python, Bridge, AiConf, Server, delay, RemoteClient, ApiFile, _serviceCheck);

    /// <param name="model">The model picked in the tab.</param>
    /// <param name="remoteUrl">Another PC's Ollama to look at instead of this PC's (its models fill <see cref="AiSnapshot.OnPc"/>); empty: this PC's.</param>
    public async Task<AiSnapshot> LookAsync(string model, CancellationToken cancel, string? remoteUrl = null)
    {
        var (realmOn, _) = AiConf.ReadRealm();
        var (oldOn, oldModel) = AiConf.ReadOldChat();
        var running = await Bridge.IsRunningAsync(cancel);
        var other = await Bridge.FindOtherAsync(cancel);
        var haveModel = false;
        IReadOnlyList<string>? onPc = null;
        AiRemote? remote = null;
        if (remoteUrl is { Length: > 0 })
        {
            var look = await LookRemoteAsync(remoteUrl, cancel);
            remote = look.Info;
            if (look.Models is { } theirs)
            {
                onPc = theirs;
                haveModel = OllamaClient.Has(theirs, model) && Python.IsReady;
            }
        }
        else if (await Ollama.IsAnsweringAsync(cancel))
        {
            try
            {
                onPc = await Client.ModelsAsync(cancel);
                haveModel = OllamaClient.Has(onPc, model) && Python.IsReady;
            }
            catch (Exception e) when (IsTransient(e, cancel))
            {
            }
        }
        return new AiSnapshot(realmOn, oldOn && !realmOn, oldModel, running, other, haveModel, onPc, remote);
    }

    /// <summary>Another PC's Ollama: does it answer, which models does it have, what is it running now.</summary>
    private async Task<(AiRemote Info, IReadOnlyList<string>? Models)> LookRemoteAsync(string url, CancellationToken cancel)
    {
        var remote = RemoteClient(url);
        var version = await remote.VersionAsync(RemoteLook, cancel);
        IReadOnlyList<string>? models = null;
        var loaded = new OllamaLoaded([], 0, 0);
        if (version is not null)
        {
            try
            {
                models = await remote.ModelsAsync(cancel);
            }
            catch (Exception e) when (IsTransient(e, cancel))
            {
            }
            try
            {
                loaded = await remote.LoadedAsync(cancel);
            }
            catch (Exception e) when (IsTransient(e, cancel))
            {
            }
        }
        return (new AiRemote(url, version, models?.Count ?? 0, loaded), models);
    }

    private static bool IsTransient(Exception e, CancellationToken cancel)
        => e is HttpRequestException or JsonException or OperationCanceledException && !cancel.IsCancellationRequested;
}
