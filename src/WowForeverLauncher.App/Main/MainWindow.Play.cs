using Avalonia.Input.Platform;
using Avalonia.Controls;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.App.Hosting;
using WowForeverLauncher.App.Play;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.App.Tabs;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Client.Mac;
using WowForeverLauncher.Core.Game;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Keys;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Net;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.App.Main;

/// <summary>
/// The play button, step by step as the original's DoPlay: the game folder, a game that already runs, the login server's own hosts
/// problem, a server that is offline, a friend's server whose certificate this PC does not trust, the hosts line, the login self-test,
/// the tunnel, the game's config (portal, languages) and add-ons, the client build checks, then the game and the key patcher.
/// </summary>
public sealed partial class MainWindow
{
    private bool _playing;
    private string _untestedNote = "";
    // played through the relay on 127.0.0.2 beside this PC's own server: the far realm must hand out its own address (set by EnsureHostsAsync)
    private string _relayNote = "";
    private Task? _gameSearch;
    private bool _gameNotFound;   // the search ended without a game: the status line says how to choose it
    private ICertificateTrust? _trustStore;
    private IHostsFile? _hostsFile;

    // this PC's login server stopped because its login name does not resolve (Bnet.log): shown in the status line and once as a dialog
    private string? _hostsMissing;
    private bool _hostsMissingShown;
    private DateTime _hostsCheckAt = DateTime.MinValue;

    // the friend's tunnelled server the selected entry stands for (null for every other server)
    private JoinedServerInfo? _tunnelInfo;

    /// <summary>The certificate store the game reads (the system store on Linux, the machine store on Windows).</summary>
    private ICertificateTrust Trust => _trustStore ??= CertificateTrustFactory.CreateDefault();

    private IHostsFile Hosts => _hostsFile ??= HostsFileFactory.Create();

    /// <summary>The game started from here is running.</summary>
    public bool IsGameRunning => GameRunning;

    private ServerTab? ServerTabContent => GetTabContent(TabId.Server) as ServerTab;

    private static Localizer L => Localizer.Current;

    /// <summary>
    /// How long the play session waits for the key patcher to stop once the game has closed. The patcher only works on the game's memory,
    /// so after the game is gone it has no work left; its longest single step (a full scan of a closing process, whose reads fail at once)
    /// ends well within this. Without a limit a patcher that never returned kept the session open, and with it the window hidden in the tray.
    /// </summary>
    internal static readonly TimeSpan PatcherAfterGameLimit = TimeSpan.FromSeconds(20);

    /// <summary>True when <paramref name="task"/> ended within <paramref name="limit"/> (its errors are its own: they are observed, not thrown).</summary>
    internal static async Task<bool> FinishedWithinAsync(Task task, TimeSpan limit)
    {
        var done = await Task.WhenAny(task, Task.Delay(limit)).ConfigureAwait(true);
        if (done != task)
        {
            _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            return false;
        }
        await task.ConfigureAwait(true);
        return true;
    }

    // ---- small helpers --------------------------------------------------------------------------------------------------------

    private Task<bool> AskAsync(string text) => ConfirmWindow.Ask(this, L.T("app"), text, MainStrings.T("yes"), MainStrings.T("no"));

    private Task TellAsync(string text) => ConfirmWindow.Tell(this, L.T("app"), text, MainStrings.T("ok"));

    /// <summary>The tunnel of <paramref name="server"/> when it is a friend's tunnelled server, else null.</summary>
    private static JoinedServerInfo? TunnelOf(ServerEntry server) => JoinedServerStore.Load().Get(server.Name) is { IsTunnel: true } info ? info : null;

    /// <summary>The original's IsLocal: the server runs on this PC and is not reached through a tunnel.</summary>
    private bool IsLocalServer(ServerEntry server) => server.IsLocal && _tunnelInfo is null;

    /// <summary>This PC has a server of its own to read logs from and to start (the original's Setup.HasOwnServer).</summary>
    private static bool HasOwnServer => ServerSession.Settings.IsConfigured && Directory.Exists(ServerSession.Settings.ServerDir);

    /// <summary>Opens a web page in the system's browser (the Discord card).</summary>
    private void OpenLink(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log($"Could not open {url}: {e.Message}");
        }
    }

    // ---- the game folder -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A launcher in a new folder has no saved game folder, and Battle.net does not always leave a registry entry: looks for the game the way the
    /// setup does (Battle.net's installs, then the usual places, at most 25 seconds) in the background, once per start. The find is saved like
    /// the setup's, so the game folder is known from then on.
    /// </summary>
    private void StartGameSearch()
    {
        var finder = GameFinders.Create(_settings);
        if (finder.FindGameDir() is not null)
            return;
        _gameSearch = SearchGameAsync(finder);
    }

    private async Task SearchGameAsync(GameDirectoryFinder finder)
    {
        var before = _settings.GameDir;
        var found = await finder.SearchAsync();
        if (found is null)
        {
            _gameNotFound = true;
            Recompute();
        }
        if (found is not null && _settings.GameDir == before && found != before)
        {
            _settings.GameDir = found;
            SaveSettings();
            SettingsChanged();
        }
    }

    /// <summary>The game folder, after the search at start has finished (Join a friend asks before it says "press PLAY"); null when there is none.</summary>
    public async Task<string?> WaitGameDirAsync()
    {
        if (_gameSearch is { } search)
            await Task.WhenAny(search, Task.Delay(TimeSpan.FromSeconds(30)));
        return GameFinders.Create(_settings).FindGameDir();
    }

    // ---- the play button ---------------------------------------------------------------------------------------------------------

    private async Task PlayAsync()
    {
        if (_session is not null || _playing)
        {
            Log(MainStrings.T("play.already"));
            return;
        }
        // the friend download before any friend's server was added: PLAY is Join a friend
        if (IsFriendMode && _settings.Current.IsLocal)
        {
            if (ServerTabContent is { } tab)
                await tab.JoinFromMenuAsync();
            return;
        }
        _playing = true;
        try
        {
            await PlayStepsAsync();
        }
        finally
        {
            _playing = false;
            Recompute();
        }
    }

    private async Task PlayStepsAsync()
    {
        var l = L;
        SaveSettings();
        _gameError = "";
        _patchLine = "";
        _patchKey = "";
        _untestedNote = "";
        _relayNote = "";
        _keyApplied = false;

        var server = _settings.Current;
        if (server.Validate() is { } invalid)
        {
            Fail(invalid);
            return;
        }
        _tunnelInfo = TunnelOf(server);
        var joined = _tunnelInfo;
        var local = IsLocalServer(server);

        // the game folder: the saved one, else the one the search found; not found at all: ask once, then remember
        var catalog = BuildCatalog.ForLauncher(_configDir);   // the lists of builds are read again, the files may have changed
        var finder = GameFinders.Create(_settings, catalog);
        var gameDir = finder.FindGameDir();
        // still looking: offer to choose the folder now instead of only "press PLAY again"
        if (gameDir is null && _gameSearch is { IsCompleted: false } && !await AskAsync(MainStrings.T("game.searching.ask")))
        {
            Fail(l.T("err.searching"));
            return;
        }
        gameDir ??= await GameFolderPicker.PickAsync(this, _settings, finder, catalog);
        if (gameDir is null)
        {
            Fail(l.T("err.nofolder"));
            return;
        }
        _gameNotFound = false;
        if (ClientBuildInfo.GameDirIn(gameDir, catalog) is not { } game)
        {
            Fail(MainStrings.T("play.nowowexe", gameDir));
            return;
        }
        if (game.Dir != _settings.GameDir)
        {
            _settings.GameDir = game.Dir;
            SaveSettings();
            ForEachTab(t => t.OnSettingsChanged());
        }
        if (await Task.Run(() => RunningGame.IsRunning()))
        {
            Fail(l.T("err.gamerunning"));
            return;
        }
        if (!await EnsureLaunchCommandAsync(game))
            return;
        // an install that also holds another WoW: a game folder without its own .flavor.info (a copy) loads that game's data and stops at once
        if (ClientFlavor.WrongData(game, out var otherProduct) is not null)
        {
            Fail(l.T("err.wrongflavor", game.Dir, otherProduct ?? "?"));
            return;
        }

        // this PC's server whose login server stopped at its start because its name does not resolve: say so, with the fix, instead of the
        // plain "server offline" question (the hosts file is never changed here)
        if (local && HasOwnServer && !await LoginPortProbe.IsOpenAsync(server.Address, server.LoginPort))
        {
            var unresolved = await Task.Run(() => LoginCheck.UnresolvedLoginName(ServerSession.Settings.LogFilePath(ServerRole.Login)));
            if (unresolved is not null)
            {
                _hostsMissing = unresolved;
                _hostsMissingShown = true;
                if (!await HostsMissingDialog.ShowAsync(this, unresolved, askPlay: true, _configDir))
                    return;
            }
        }

        var loginUp = joined is not null ? _loginMs >= 0 : await LoginPortProbe.IsOpenAsync(server.Address, server.LoginPort);
        if (!loginUp && !await AskAsync(l.T("ask.serveroffline")))
            return;

        // a server on another PC whose certificate this PC does not trust: the game would connect and then drop the login (BLZ51901016).
        // Players who typed the address in by hand (or edited hosts) never got the host's CA; Join a friend does.
        if (joined is null && !server.IsLocal && server.UsesBattleNetPortal
            && await HostCaCheck.IsTrustedAsync(Trust, server.Address, server.LoginPort, server.Portal, TimeSpan.FromSeconds(3)) == false
            && !await AskAsync(l.T("ask.untrustedhost")))
            return;

        // a server on another PC (or through a tunnel) with a tool running here that cuts up secure connections (zapret, GoodbyeDPI, ByeDPI):
        // say so before the game drops the login. This PC's own server is not affected (the loopback is left alone).
        if (!local && await Task.Run(() => DpiBypass.Detect()) is { Count: > 0 } dpiTools)
        {
            var tool = string.Join(", ", dpiTools);
            if (!await AskAsync(DpiStrings.PlayWarning(tool, server.Address) + "\n\n" + l.T("login.check.ask")))
            {
                Fail(MainStrings.T("dpi.short", tool));
                return;
            }
        }

        if (!await EnsureHostsAsync(server, joined))
            return;

        // the game's next step after the login port: its login page over HTTPS on the login web port. Checked here so a failure gets a cause
        // (port, certificate, proxy) instead of "Connecting" / ERROR_HTTP_FAILED. A friend's server whose certificate is not trusted was
        // already asked about above.
        if (joined is null && server.UsesBattleNetPortal && await LoginPortProbe.IsOpenAsync(server.Address, server.LoginPort))
        {
            var restPort = local && HasOwnServer ? ServerSession.Settings.ResolvePorts().Rest : server.RestPort;
            // a friend's server reached through the relay: the portal rightly points at this PC (127.0.0.1), not at the friend's address
            // (a player: a second warning that the name "resolves to 127.0.0.1 instead of" the server, on every Play)
            var why = await LoginCheck.RunAsync(server.Portal, server.Address, restPort, 2000, Trust, relayed: _relayTarget is not null);
            if (why is not null && !(why.Key == LoginCheck.Cert && !local))
            {
                var text = MainStrings.T(why.Key, why.Detail);
                if (!await AskAsync(text + "\n\n" + l.T("login.check.ask")))
                {
                    _gameError = text.Split('\n')[0];
                    return;
                }
            }
        }

        if (joined is not null)
        {
            PlaySession.Relay.Stop();
            if (!await StartTunnelAsync(server, joined))
                return;
        }
        else
        {
            PlaySession.Tunnel.Stop();
            // the relay to a friend's server was started with the hosts line (EnsureHostsAsync)
            if (_relayTarget is null)
                PlaySession.Relay.Stop();
        }

        // the native Mac client runs from an isolated workspace: the construction hook, the seeded account, the configured portal
        MacClientWorkspace.LaunchInfo? workspace = null;
        if (OperatingSystem.IsMacOS() && NativeMacClient(game))
        {
            _patchLine = MainStrings.T("play.prepare");
            Log(_patchLine);
            Recompute();
            try
            {
                workspace = await Task.Run(() => MacClientWorkspace.Prepare(game.Dir, game.Exe, server, _configDir, m => Log(m)));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _patchLine = "";
                Recompute();
                Fail(MainStrings.T("play.prepare.fail", e.Message));
                return;
            }
            _patchLine = "";
            Recompute();
        }
        var playDir = workspace?.GameDir ?? game.Dir;
        var exeName = workspace?.ExeName ?? game.Exe;

        string build;
        try
        {
            // the game in Russian only when the player picked Russian in the launcher and Battle.net has the Russian pack for it
            var locales = ClientLanguages.ForLauncherLanguage(playDir, l.Language, chosen: _settings.Language == Localizer.Russian);
            if (locales.RussianMissing)
                await TellAsync(l.T("ru.nopack"));
            var (text, audio) = ClientLanguages.ResolveLocales(playDir, locales.Text, locales.Audio);
            ClientConfig.Write(playDir, server.Portal, text, audio);
            InstallAddons(playDir);
            build = game.Version ?? "";

            // a build newer than this release knows (same 1.60.1 version): the player may play it at their own risk on this PC's server
            var untested = build.Length > 0 && catalog.Rank(build) < 0 && local && HasOwnServer ? catalog.UntestedCandidate(build) : -1;
            if (untested > 0)
            {
                if (!await AskUntestedAsync(catalog, game.Dir, untested))
                {
                    Fail(catalog.BuildAdvice(build));
                    return;
                }
                // bnetserver and worldserver read the builds they let in at startup: a running server is restarted, and PLAY goes on by
                // itself once it is up again (25 Nov 2026: the server restarted and the game never came, PLAY had to be pressed again)
                if (await ServerRunningAsync())
                {
                    if (ServerTabContent is { IsBusy: false } tab)
                        _ = tab.RestartAfterChangeAsync(ok =>
                        {
                            // posted, not awaited: the tab finishes its restart task first and PLAY then runs on its own
                            if (ok)
                                Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = PlayAsync());
                            return Task.CompletedTask;
                        });
                    ShowTabMessage(l.T("untested.restarting", untested), TabMessageKind.Warn);
                    return;
                }
            }
            if (build.Length > 0 && catalog.Rank(build) < 0
                && !await ConfirmWindow.Ask(this, l.T("app"), catalog.AskOtherBuild(game.Dir, build, l.T("build.ask.play")), MainStrings.T("yes"), MainStrings.T("no")))
            {
                // another build may reach Battle.net and show no realms; the player was told which one this server is set up for
                Fail(catalog.BuildAdvice(build));
                return;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Fail(MainStrings.T("play.startfail", e.Message));
            return;
        }
        await HealPrefixTrustAsync(server);

        _session = new CancellationTokenSource();
        var cancel = _session.Token;
        ElfClock.SetPaused(true);   // nothing moves behind the game
        Recompute();
        try
        {
            Log(MainStrings.T("play.starting"));
            IGameRunner runner = new CommandGameRunner(_settings.LaunchCommand, MergeLaunchEnv(workspace), _settings.GameProcessName);
            using var gameProcess = await runner.StartAsync(new GameLaunch(playDir, exeName), cancel);
            Log($"Game process {gameProcess.ProcessId}.");
            var playing = ClientBuildInfo.BuildNumber(build)?.ToString() ?? "";
            if (playing.Length > 0 && catalog.Rank(build) >= 0 && !catalog.KnownBuilds.Contains(playing))
            {
                _untestedNote = l.T("untested.playing", playing);
                Log(_untestedNote);
            }
            else if (catalog.NewerThan(build) is { } newest)
            {
                // an older build still let in: said while it plays, so a login that fails after a launcher update has its likely cause
                _untestedNote = l.T("build.olderplays", playing, newest);
                Log(_untestedNote);
            }
            Recompute();

            WowForeverLauncher.Core.Memory.IProcessMemory memory;
            try
            {
                memory = gameProcess.OpenMemory();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var text = MainStrings.T("play.memory", ex.Message)
                    + (OperatingSystem.IsLinux() ? MainStrings.T("play.ptrace")
                        : OperatingSystem.IsMacOS() ? MainStrings.T(NativeMacClient(game) ? "play.taskport" : "play.taskport.wine")
                        : "");
                _gameError = text;
                Log(text);
                await gameProcess.WaitForExitAsync(cancel);
                return;
            }

            // memory is disposed only once the patcher has let go of it (see PatcherAfterGameLimit), never under a running read
            var memoryHandedOff = false;
            try
            {
                var progress = new Progress<PatchStatus>(OnPatchStatus);
                using var patchCancel = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                var scan = new KeyScanWriter([Path.GetDirectoryName(LogFile)!, Path.GetTempPath()], memory, ScanHeader(game, build));
                var options = new KeyPatcherOptions
                {
                    AnchorsPath = Path.Combine(_configDir, "key-anchors.txt"),
                    AnchorFiles = [Path.Combine(AppContext.BaseDirectory, "key-anchors.txt")],
                    Report = scan.Write,
                    // only an access violation (0xC0000005), the crash a wrong key write causes, counts; a normal close does not
                    GameCrashed = OperatingSystem.IsWindows() ? () => gameProcess.ExitCode is { } code && unchecked((uint)code) == 0xC0000005u : null,
                    // the full memory scans follow the game's new connections instead of a clock (none on macOS: the clock stays)
                    Connections = GameConnections.For(gameProcess.ProcessId, KeyConnectionPorts(server)),
                };
                Log(RegionGroupLine(server.RegionGroup));
                var patcher = KeyPatcher.RunAsync(memory, server.RegionGroup, server.PublicKeyBytes(), progress, patchCancel.Token, options);
                await gameProcess.WaitForExitAsync(cancel);
                patchCancel.Cancel();
                if (!await FinishedWithinAsync(patcher, PatcherAfterGameLimit))
                {
                    // the game is gone, so the patcher has nothing left to patch: the window comes back from the tray anyway
                    Log($"The key patcher had not stopped {PatcherAfterGameLimit.TotalSeconds:0} s after the game closed; going on without it.");
                    memoryHandedOff = true;
                    var held = memory;
                    _ = patcher.ContinueWith(_ => held.Dispose(), TaskScheduler.Default);
                }
            }
            finally
            {
                if (!memoryHandedOff)
                    memory.Dispose();
            }
            Log(MainStrings.T("play.closed"));
        }
        catch (InvalidOperationException ex)
        {
            _gameError = MainStrings.T("play.startfail", ex.Message);
            Log(_gameError);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (workspace is not null)
            {
                try { MacClientWorkspace.RestorePortal(workspace.WorkspaceDir, server); } catch { }
                try { MacClientWorkspace.SaveSeed(workspace.WorkspaceDir, _configDir, m => Log(m)); } catch { }
            }
            _session?.Dispose();
            _session = null;
            _trayDone = false;
            ElfClock.SetPaused(false);
            // The relay to a server on another PC is for the game only. Left running, it held 1119, 8081 and 8085 on this PC after the
            // game closed: "This PC" then read as up through it, and its Stop could not end it (a player, Steam Deck, 3 Dec 2026). PLAY
            // starts it again with the hosts line.
            if (_relayTarget is not null)
            {
                PlaySession.Relay.Stop();
                _relayTarget = null;
            }
        }
    }

    /// <summary>
    /// The Windows game (Wow.exe) on Linux or macOS needs a start command (Proton, Wine...). The one-click install and a skipped first-run
    /// setup never chose one, so PLAY ran Wow.exe itself and failed with "Could not run .../Wow.exe" (players, Steam Deck,
    /// 3-4 Dec 2026). With no command set, the first ready-made one whose program is on this PC is taken, as the first-run setup takes it,
    /// and saved; the player can change it in Settings. With none on this PC, PLAY says what to install instead of failing on Wow.exe.
    /// </summary>
    private async Task<bool> EnsureLaunchCommandAsync(GameFolder game)
    {
        if (OperatingSystem.IsWindows() || _settings.LaunchCommand.Trim().Length > 0
            || !game.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return true;
        var engine = new WowForeverLauncher.Core.Setup.SetupEngine(WowForeverLauncher.Core.Setup.SetupServices.CreateDefault(_settings));
        if (await Task.Run(() => WowForeverLauncher.App.Settings.RunnerPreset.FirstReady(engine, game)) is not { } preset)
        {
            Fail(MainStrings.T("play.norunner", game.Exe));
            return false;
        }
        _settings.LaunchCommand = preset.Command;
        _settings.LaunchEnvironment = new Dictionary<string, string>(preset.Environment);
        SaveSettings();
        ForEachTab(t => t.OnSettingsChanged());
        Log(MainStrings.T("play.runnerchosen", preset.Name));
        return true;
    }

    /// <summary>
    /// The server ports the game connects to whose connections bring new key copies: login and world (a relay or a tunnel listens on the
    /// same ports on this PC). The REST port is plain web traffic and brings none.
    /// </summary>
    private static IReadOnlySet<int> KeyConnectionPorts(ServerEntry server) => new HashSet<int> { server.LoginPort, server.WorldPort };

    /// <summary>The game is the Mac program itself (an app's Mach-O): no launch command, and not a Windows program that needs Wine.</summary>
    private bool NativeMacClient(GameFolder game) =>
        _settings.LaunchCommand.Trim().Length == 0 && ClientLayout.IsMacProgram(game.Exe);

    /// <summary>The hook environment plus the player's own extra variables (the player wins on conflict).</summary>
    private IReadOnlyDictionary<string, string> MergeLaunchEnv(MacClientWorkspace.LaunchInfo? workspace)
    {
        if (workspace is null) return _settings.LaunchEnvironment;
        if (_settings.LaunchEnvironment.Count == 0) return workspace.Env;
        var merged = new Dictionary<string, string>(workspace.Env);
        foreach (var kvp in _settings.LaunchEnvironment) merged[kvp.Key] = kvp.Value;
        return merged;
    }

    /// <summary>
    /// The realm's region group for launcher.log. Older clients (key table, up to 71139) take the key only in the record of this group, so it
    /// has to be the server's Network.EnterEncryptedModeRegionGroup (8 in every server we ship since 0.1.41); a 2 comes from an old
    /// launcher's settings or a hand-made entry. Certificate key mode (71309 on) writes every key and does not depend on it.
    /// </summary>
    internal static string RegionGroupLine(int group) =>
        group == ServerEntry.DefaultRegionGroup
            ? $"Region group {group}."
            : $"Region group {group}, not {ServerEntry.DefaultRegionGroup} (the server default). If the login stops with WOW51900319 on a client up to 71139, "
              + "the realm's region group has to be the server's Network.EnterEncryptedModeRegionGroup: add the server again with that group "
              + "(Server tab, Add a server) or join with a new code.";

    /// <summary>The first lines of keyscan.txt: who wrote it and which game (no keys, names or addresses of the player).</summary>
    private string ScanHeader(GameFolder game, string build) =>
        $"Launcher: {_installedVersion ?? "launcher only"}, {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}" +
        $"\nGame: {Path.GetFileName(game.Dir)}/{game.Exe}, build {(build.Length > 0 ? build : "unknown")}" +
        $"\nProgram: {Path.GetFileName(Environment.ProcessPath)}, sha256 {WowForeverLauncher.Core.Update.SelfUpdate.ShortHash(Environment.ProcessPath)}";

    private async Task<bool> AskUntestedAsync(BuildCatalog catalog, string gameDir, int build)
    {
        if (!await ConfirmWindow.Ask(this, L.T("build.untested.title"), catalog.UntestedPrompt(gameDir, build), MainStrings.T("yes"), MainStrings.T("no")))
            return false;
        try
        {
            catalog.Allow(build);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await TellAsync(e.Message);
            return false;
        }
        return true;
    }

    private async Task<bool> ServerRunningAsync()
    {
        if (!HasOwnServer)
            return false;
        var snapshot = await Task.Run(ServerSession.Controller.GetSnapshot);
        return snapshot.AnyRunning || snapshot.Login.Listening || snapshot.World.Listening;
    }

    /// <summary>
    /// The addons of this install (an "addons" folder next to the launcher, in the config folder or next to the server folder) go into the
    /// game's Interface/AddOns: each old copy is replaced, never merged, so the game loads exactly these.
    /// </summary>
    private void InstallAddons(string gameDir)
    {
        var candidates = new List<string> { Path.Combine(AppContext.BaseDirectory, "addons"), Path.Combine(_configDir, "addons") };
        if (HasOwnServer && Path.GetDirectoryName(ServerSession.Settings.ServerDir.TrimEnd('/', '\\')) is { Length: > 0 } parent)
            candidates.Add(Path.Combine(parent, "addons"));
        var folder = candidates.FirstOrDefault(c => AddonInstaller.DefaultAddons.Any(a => Directory.Exists(Path.Combine(c, a))));
        if (folder is null)
            return;
        var result = AddonInstaller.Install(folder, gameDir);
        foreach (var (addon, error) in result.Failed)
            Log($"Could not install the add-on {addon}: {error}");
        foreach (var addon in result.Kept)
            Log($"Kept the add-on {addon} in the game: it is newer than the copy of this install.");
    }

    // ---- the hosts line --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Makes the portal name point at the chosen server; asks for the system's permission only when the hosts line has to change. A portal that
    /// is not a *.actual.battle.net name (servers moved over from ForeverLauncher) goes into the game's config as it is: no hosts line.
    /// </summary>
    private async Task<bool> EnsureHostsAsync(ServerEntry server, JoinedServerInfo? joined)
    {
        _relayTarget = null;
        if (joined is null && !server.UsesBattleNetPortal)
            return true;
        var ip = joined is not null ? "127.0.0.1" : await Task.Run(() => PortalHosts.ResolveIPv4(server.Address));   // a tunnel ends in this launcher, on this PC
        if (ip is null)
        {
            await TellAsync(MainStrings.T("hosts.noaddress", server.Address));
            return false;
        }
        // a friend's server on another PC (home network, VPN, internet): the portal points at this PC too, and the launcher relays the game
        // ports there (DirectRelay; assistof, GitHub #11: the 70938 client closes a portal that points at another PC at once). The relay is
        // started here, before the hosts line: it listens on 127.0.0.2 when this PC's own server holds the ports on 127.0.0.1, and the
        // portal must point where it listens (a player, 21 Nov 2026: a realm here and one on the home network, one launcher, nothing stopped)
        if (joined is null && !IsLocalServer(server) && !System.Net.IPAddress.IsLoopback(System.Net.IPAddress.Parse(ip)))
        {
            PlaySession.Tunnel.Stop();
            if (await StartRelayAsync(server, ip) is not { } listening)
                return false;
            _relayTarget = ip;
            ip = listening.ToString();
            // Only the login reaches the far server through 127.0.0.2; the game goes to the world address its realm list hands out. A realm
            // listed as 127.0.0.1 would send it to this PC's own worldserver, which holds 127.0.0.1 now (a host set up by Host for others
            // hands out its real address). Said while it plays, so a disconnect at the realm join has its cause.
            if (!listening.Equals(System.Net.IPAddress.Loopback))
            {
                _relayNote = L.T("relay.second", server.Name);
                Log(_relayNote);
            }
        }
        // already so: the file says it (any spelling of the address), or Windows already resolves the name there. Only the file's first line
        // was compared before; a player was asked again on every Play (a player, a friend's server set up by hand).
        if (Hosts.GetAddress(server.Portal) == ip || Hosts.HasEntry(server.Portal, ip)
            || await Task.Run(() => PortalHosts.ResolveIPv4(server.Portal)) == ip)
            return true;
        Log($"Hosts: {server.Portal} is {Hosts.GetAddress(server.Portal) ?? "not in the hosts file"}, {server.Name} needs {ip}");
        if (!await AskAsync(MainStrings.T("hosts.ask", server.Name, server.Portal, ip)))
            return false;
        HostsResult result;
        try
        {
            result = await Hosts.EnsureEntryAsync(server.Portal, ip);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await TellAsync(MainStrings.T("hosts.failed", e.Message));
            return false;
        }
        if (result.IsOk)
            return true;
        // the hosts change failed: say why, and give the line to add by hand (copied to the clipboard)
        if (result.Line.Length > 0 && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            try
            {
                await clipboard.SetTextAsync(result.Line);
            }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
            {
            }
        }
        await TellAsync(MainStrings.T("hosts.failed.help", HostsAdvice.Explain(result, OperatingSystem.IsWindows())));
        return false;
    }

    // ---- the friend's tunnel -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The friend's side of a tunnel: the game ports on 127.0.0.1 lead to the host. This PC's own server has the same ports, so it is stopped
    /// first (asked), and the game starts when that is done.
    /// </summary>
    private async Task<bool> StartTunnelAsync(ServerEntry server, JoinedServerInfo joined)
    {
        try
        {
            PlaySession.Tunnel.Start(joined.Endpoint, joined.Token);
            return true;
        }
        catch (WowForeverLauncher.Core.Tunnel.PortBusyException ex)
        {
            if (await ServerRunningAsync() && ServerTabContent is { } tab)
            {
                if (!await AskAsync(L.T("tunnel.ask.stopown", server.Name)))
                    return false;
                _ = tab.StopForTunnelAsync(PlayAsync);
                return false;
            }
            Fail(ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or System.Net.Sockets.SocketException)
        {
            Fail(ex.Message);
            return false;
        }
    }

    // the friend's server address the game ports are relayed to (set by EnsureHostsAsync), null when there is none
    private string? _relayTarget;

    /// <summary>
    /// A friend's server on another PC: the game ports on 127.0.0.1 lead to it, or on 127.0.0.2 while this PC's own server holds them on
    /// 127.0.0.1. Returns the address the relay listens on, or null. Only when both are taken (this PC's own server listening on every
    /// address, as when friends may join it) is this PC's own server stopped first (asked).
    /// </summary>
    private async Task<System.Net.IPAddress?> StartRelayAsync(ServerEntry server, string target)
    {
        try
        {
            return PlaySession.Relay.Start(target, [server.LoginPort, server.RestPort, server.WorldPort]);
        }
        catch (WowForeverLauncher.Core.Tunnel.PortBusyException ex)
        {
            if (await ServerRunningAsync() && ServerTabContent is { } tab)
            {
                if (!await AskAsync(L.T("tunnel.ask.stopown", server.Name)))
                    return null;
                _ = tab.StopForTunnelAsync(PlayAsync);
                return null;
            }
            Fail(ex.Message);
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or FormatException or System.Net.Sockets.SocketException)
        {
            Fail(ex.Message);
            return null;
        }
    }

    // ---- the login server's hosts problem ----------------------------------------------------------------------------------------

    /// <summary>
    /// Bnet.log watch (every 10 s, this PC's own server only, while Login is not up): the login server stopped because the name of its login
    /// page does not resolve here. The status line says it, and the dialog with the fix shows once per launcher start.
    /// </summary>
    private async Task WatchBnetLogAsync(bool local, bool login)
    {
        if (!local || !HasOwnServer)
            return;
        if (login)
        {
            _hostsMissing = null;
            return;
        }
        if ((DateTime.Now - _hostsCheckAt).TotalSeconds < 10)
            return;
        _hostsCheckAt = DateTime.Now;
        var tab = ServerTabContent;
        if (tab is { IsBusy: true })
            return;
        var worldRunning = await Task.Run(() => ServerSession.Controller.GetSnapshot().World.Running);
        if (!(worldRunning || tab is { StartedServer: true }))
            return;
        var name = await Task.Run(() => LoginCheck.UnresolvedLoginName(ServerSession.Settings.LogFilePath(ServerRole.Login)));
        _hostsMissing = name;
        if (name is not null && !_hostsMissingShown && !GameRunning)
        {
            _hostsMissingShown = true;
            _ = HostsMissingDialog.ShowAsync(this, name, askPlay: false, _configDir);
        }
    }

    private void OnPatchStatus(PatchStatus status)
    {
        _patchKey = status switch
        {
            PatchStatus.Waiting => "patch.waiting",
            PatchStatus.Applied => "patch.applied",
            PatchStatus.Reapplied => "patch.again",
            PatchStatus.Several => "patch.several",
            PatchStatus.Late => "patch.late",
            _ => "patch.retry",
        };
        _patchLine = L.T(_patchKey);
        if (status is PatchStatus.Applied or PatchStatus.Reapplied)
            _keyApplied = true;
        Log(_patchLine);
        Recompute();
    }
}
