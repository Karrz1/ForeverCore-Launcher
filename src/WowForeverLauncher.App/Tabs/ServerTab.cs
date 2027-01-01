using WowForeverLauncher.App.Main;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Hosting;
using WowForeverLauncher.App.Join;
using WowForeverLauncher.App.Play;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.News;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.App.Tabs;

/// <summary>How a message of the tab should be coloured in the main window's status line.</summary>
public enum TabMessageKind { Ok, Warn, Bad }

/// <summary>
/// The SERVER tab of the original (MainForm.BuildUi / RefreshStatus): the selected server's info text (or, once a task ran, its log), twelve
/// buttons (start, stop, restart, auto-restart, update, create account, bots / settings, console menu, join, add, remove, host) and the
/// auto-restart lamp. Designed for the 420 x 354 tab body; coordinates are the original's minus the body origin (190, 200).
/// </summary>
public sealed class ServerTab : Canvas, ITabContent
{
    private readonly MainWindow _window;
    private readonly TextBox _info = Box(), _log = Box(mono: true);
    private readonly FButton _start = Btn(6, 148), _stop = Btn(144, 148), _restart = Btn(282, 148), _auto = Btn(6, 184), _update = Btn(144, 184),
        _account = Btn(282, 184), _conf = Btn(6, 220), _console = Btn(144, 220), _join = Btn(282, 220),
        _add = Btn(6, 256), _remove = Btn(144, 256), _host = Btn(282, 256),
        _mysql = Btn(6, 292, 30, 264), _repair = Btn(282, 292);
    private readonly Lamp _lamp = new() { Radius = 4.5 };
    private readonly OutlineText _hint = new() { PointSize = 9, Color = SkinPalette.Txt2 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(2500) };

    private ServerSnapshot? _snapshot;
    private MySqlSnapshot? _mysqlSnapshot;
    private bool _busy, _started, _polling, _selected, _hostOn;

    /// <summary>A task of this tab (start, stop, restart...) is running (the original's ServerOps.Busy).</summary>
    public bool IsBusy => _busy;

    /// <summary>The text of the running task, "" when none (the original's taskText); the main window shows it in the status line.</summary>
    public string TaskText { get; private set; } = "";

    /// <summary>The server was started from here and has not answered yet (the original's startedServer): the status shows "Starting" meanwhile.</summary>
    public bool StartedServer => _started;

    /// <summary>Both game ports answer: the start is over.</summary>
    public void NotifyOnline() => _started = false;

    /// <summary>Start server / Stop server of the realm card on the main window: the same actions as the buttons of this tab.</summary>
    public Task StartFromCardAsync() => DoStart();

    public Task StopFromCardAsync() => DoStop();

    /// <summary>The Multiplayer page of the main window: the same windows as Join a friend / Host for friends of this tab.</summary>
    public Task JoinFromMenuAsync() => OpenJoin();

    public Task HostFromMenuAsync() => OpenHost();

    /// <summary>A message for the main window's status line (the original's msgText): the running task, auto-restart on/off.</summary>
    public event Action<string, TabMessageKind>? Message;

    public ServerTab(MainWindow window)
    {
        _window = window;
        Width = MainWindow.TabBodyWidth;
        Height = MainWindow.TabBodyHeight;
        Place(_info, 6, 6);
        Place(_log, 6, 6);
        _log.IsVisible = false;
        foreach (var b in new[] { _start, _stop, _restart, _auto, _update, _account, _conf, _console, _join, _add, _remove, _host, _mysql, _repair })
            Children.Add(b);
        Place(_lamp, 12 - _lamp.Offset, 335 - _lamp.Offset);
        _hint.Width = 386;
        Place(_hint, 22, 327);
        if (window.IsFriendMode)
        {
            // the friend download: Join a friend, Add and Remove move up to the first row, everything for a server of this PC's own goes
            foreach (var (b, x) in new[] { (_join, 6.0), (_add, 144.0), (_remove, 282.0) })
            {
                SetLeft(b, x);
                SetTop(b, 148);
            }
            // My account (the friend's own password) under Join a friend
            SetLeft(_account, 6);
            SetTop(_account, 184);
        }

        _start.Click += async (_, _) => await DoStart();
        _stop.Click += async (_, _) => await DoStop();
        _restart.Click += async (_, _) => await DoRestart(ask: true);
        _auto.Click += async (_, _) => await ToggleAutoRestart();
        _update.Click += async (_, _) => await DoUpdate();
        _account.Click += async (_, _) => await CreateAccount();
        _conf.Click += async (_, _) => await OpenBotCount();
        _console.Click += async (_, _) => await ServerWindow.Open(_window, _window.Settings);
        _join.Click += async (_, _) => await OpenJoin();
        _add.Click += async (_, _) => await AddServer();
        _remove.Click += async (_, _) => await RemoveServer();
        _host.Click += async (_, _) => await OpenHost();
        _mysql.Click += async (_, _) => await MySqlWindow.Open(_window, _window.Settings);
        _repair.Click += async (_, _) => await DoRepair();

        ServerSession.Controller.Message += OnControllerMessage;
        _timer.Tick += async (_, _) => await RefreshAsync();
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        OnLanguageChanged();
        ApplyState();
    }

    private static TextBox Box(bool mono = false) => new()
    {
        Width = 402,
        Height = 136,
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        BorderThickness = new Thickness(0),
        MinHeight = 0,
        Background = SkinPalette.Brush(SkinPalette.PanelMid),
        Foreground = SkinPalette.Brush(SkinPalette.Txt),
        FontFamily = mono ? SkinFonts.Mono : SkinFonts.Ui,
        FontSize = SkinFonts.Px(mono ? 8.5 : 9.5),
        Padding = new Thickness(3, 2),
        IsTabStop = false,
        [ScrollViewer.VerticalScrollBarVisibilityProperty] = ScrollBarVisibility.Visible,
    };

    private static FButton Btn(double x, double y, double h = 30, double w = 126)
    {
        var b = new FButton { Width = w, Height = h };
        SetLeft(b, x);
        SetTop(b, y);
        return b;
    }

    private void Place(Control c, double x, double y)
    {
        SetLeft(c, x);
        SetTop(c, y);
        Children.Add(c);
    }

    private static Localizer L => Localizer.Current;
    private ServerEntry Server => _window.Settings.Current;
    private bool IsOwn => Server.IsLocal;

    /// <summary>The account button is My account: the friend download, or a server of another PC is selected.</summary>
    private bool FriendAccount => _window.IsFriendMode || !IsOwn;

    // ---- ITabContent ----------------------------------------------------------------------------------------------------------

    public void OnTabSelected(bool selected)
    {
        _selected = selected;
        // its own controls are only seen while it is open; the main window's status has a poll of its own (NotifyOnline)
        _timer.Interval = TimeSpan.FromMilliseconds(selected ? 2500 : 15000);
        if (selected)
            _ = RefreshAsync();
    }

    public void OnLanguageChanged()
    {
        _start.Text = L.T("btn.start");
        _stop.Text = L.T("btn.stop");
        _restart.Text = L.T("btn.restart");
        _auto.Text = L.T("btn.autorestart");
        _update.Text = L.T("btn.update");
        _conf.Text = L.T("btn.settingsfile");
        _console.Text = L.T("btn.console");
        _join.Text = L.T("btn.join");
        _add.Text = L.T("btn.add");
        _remove.Text = L.T("btn.remove");
        _host.Text = L.T("btn.host");
        _repair.Text = L.T("btn.repair");
        ToolTip.SetTip(_repair, L.T("repair.tip"));
        ApplyState();
    }

    public void OnSettingsChanged()
    {
        ApplyState();
        _ = RefreshAsync();
    }

    // ---- status ---------------------------------------------------------------------------------------------------------------

    private async Task RefreshAsync()
    {
        if (_polling)
            return;
        _polling = true;
        try
        {
            if (IsOwn && ServerSession.Settings.IsConfigured)
                _snapshot = await Task.Run(ServerSession.Controller.GetSnapshot);
            else
                _snapshot = null;
            _mysqlSnapshot = IsOwn && ServerSession.MySql is { } mysql ? await Task.Run(mysql.GetSnapshot) : null;
            try
            {
                _hostOn = HostingState.Load(HostingState.DefaultPath(LauncherSettings.DefaultPath)).On;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _hostOn = false;
            }
            if (_snapshot is { Online: true })
                _started = false;
            ApplyState();
        }
        finally
        {
            _polling = false;
        }
    }

    /// <summary>The original's RefreshStatus() for the tab's own controls.</summary>
    private void ApplyState()
    {
        var server = Server;
        var local = IsOwn;
        var up = _snapshot is { } s && (s.AnyRunning || s.Login.Listening || s.World.Listening);
        var canHost = local && ServerSession.Settings.IsConfigured;
        _remove.IsEnabled = !local && !_busy;
        _start.IsEnabled = local && !_busy && !up && !_started && !_window.NeedsInstall;
        _stop.IsEnabled = local && !_busy && up;
        _restart.IsEnabled = local && !_busy && up;
        _auto.IsEnabled = local && !_busy && !_window.NeedsInstall;
        _auto.IsSelected = _snapshot?.AutoRestart ?? false;
        _update.IsEnabled = !_busy && !_window.IsGameRunning;
        // this PC's own server: Create account (needs the server up); a friend's server or the friend download: My account, the player's
        // own password through the game's chat (10 Dec 2026; a friend saw a greyed-out Create account before)
        _account.Text = FriendAccount ? ServerStrings.T("pw.my.open") : L.T("btn.account");
        _account.IsEnabled = FriendAccount ? !_busy : local && !_busy && up;
        _conf.IsEnabled = local && !_busy;
        _add.IsEnabled = !_busy;
        _join.IsEnabled = !_busy;
        _host.IsEnabled = !_busy;
        _host.IsSelected = _hostOn;
        // the original hides Host for friends where it cannot work (no own server here)
        _host.IsVisible = canHost;
        // the repack's own MySQL, when the server folder has one beside it: state on the button, start / stop / restart in its window
        _mysql.IsVisible = local && _mysqlSnapshot is not null;
        _mysql.IsEnabled = !_busy;
        // Repair: the launcher's own server from a package (Windows, the repack's scripts)
        _repair.IsVisible = local && OperatingSystem.IsWindows() && ServerSession.Settings.IsConfigured && PackagePrepare.RootOf(ServerSession.Settings.ServerDir) is not null;
        _repair.IsEnabled = !_busy && !_window.IsGameRunning;
        if (_mysqlSnapshot is { } my)
        {
            var key = (my.Operation, my.Running, my.Listening) switch
            {
                (MySqlOperation.Starting, _, _) or (_, true, false) => "mysql.btn.starting",
                (MySqlOperation.Stopping, _, _) => "mysql.btn.stopping",
                (_, true, true) => "mysql.btn.running",
                (_, false, true) => "mysql.btn.taken",
                _ => "mysql.btn.stopped",
            };
            _mysql.Text = ServerStrings.T(key, my.Port);
        }
        var auto = _snapshot?.AutoRestart ?? false;
        _lamp.Kind = auto ? LampKind.Green : LampKind.Off;
        _hint.Text = L.T("server.hint", L.T(auto ? "server.on" : "server.off"));

        if (_window.IsFriendMode)
        {
            foreach (var b in new[] { _start, _stop, _restart, _auto, _update, _conf, _console, _host, _mysql, _repair })
                b.IsVisible = false;
            _lamp.IsVisible = _hint.IsVisible = false;
        }

        var showLog = _busy || (_log.Text?.Length ?? 0) > 0;
        _info.IsVisible = !showLog;
        _log.IsVisible = showLog;
        var text = L.T("info.name") + ":  " + server.Name + "\n" + L.T("info.address") + ":  " + server.Address + "\n" +
                   L.T("info.portal") + ":  " + server.Portal + "\n" + L.T("info.group") + ":  " + server.RegionGroup + "\n" +
                   L.T("info.ports", server.LoginPort, server.WorldPort);
        if (local && _hostOn)
            text += "\n" + L.T("info.code");
        if (_info.Text != text)
            _info.Text = text;
    }

    // ---- log and tasks (AppendLog, RunTask) -----------------------------------------------------------------------------------

    private void OnControllerMessage(string text) => Dispatcher.UIThread.Post(() => AppendLog(text));

    private void AppendLog(string line)
    {
        var text = _log.Text ?? "";
        if (text.Length > 60000)
            text = text[^30000..];
        _log.Text = text + line + "\n";
        _log.CaretIndex = _log.Text.Length;
        ApplyState();
        LogScroll.ToEnd(_log);
    }

    private async Task Say(string text) => await FriendMessage.Info(_window, text, L.T("app"));

    private async Task<bool> Ask(string text) => await FriendMessage.Ask(_window, text, L.T("app"));

    /// <summary>Runs <paramref name="work"/> like the original ran a script: the log shows the progress, the buttons are off, "Done." or "That did not finish." ends it.</summary>
    private async Task RunTask(string started, Func<Task> work, Func<bool, Task>? done = null)
    {
        if (_busy)
        {
            await Say(L.T("task.busy"));
            return;
        }
        _window.SelectTab(TabId.Server);
        _log.Text = "";
        AppendLog(started);
        _busy = true;
        TaskText = started;
        Message?.Invoke(started, TabMessageKind.Warn);
        ApplyState();
        var ok = true;
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            ok = false;
            AppendLog(ServerStrings.T("tab.failed.cancel"));
        }
        catch (Exception e) when (e is ServerException or WowForeverLauncher.Core.Server.PortBusyException or IOException or UnauthorizedAccessException)
        {
            ok = false;
            AppendLog(e.Message);
        }
        _busy = false;
        TaskText = "";
        AppendLog("");
        AppendLog(ok ? L.T("task.done") : L.T("task.failed"));
        if (done is not null)
            await done(ok);
        await RefreshAsync();
    }

    /// <summary>
    /// The play button of a friend's tunnelled server found this PC's own server on the game ports: stops it (auto-restart off first, so the
    /// watcher does not start it again), then runs <paramref name="afterStop"/> when that worked (the original's StartTunnel).
    /// </summary>
    public async Task StopForTunnelAsync(Func<Task> afterStop)
    {
        _started = false;
        await RunTask(L.T("task.stop"), async () =>
        {
            await ServerSession.Controller.SetAutoRestartAsync(false);
            await ServerSession.Controller.StopAsync();
        }, ok => ok ? afterStop() : Task.CompletedTask);
    }

    /// <summary>
    /// Before the server folder is switched (the TortoiseBots beta and back): auto-restart off, the realm stopped and this folder's MySQL
    /// stopped, so the other folder's MySQL can take the same port. True when all of that worked.
    /// </summary>
    public async Task<bool> StopForFolderSwitchAsync()
    {
        if (_busy)
        {
            await Say(L.T("task.busy"));
            return false;
        }
        var stopped = false;
        _started = false;
        await RunTask(L.T("task.stop"), async () =>
        {
            await ServerSession.Controller.SetAutoRestartAsync(false);
            await ServerSession.Controller.StopAsync();
            if (ServerSession.MySql is { } mysql && (await Task.Run(mysql.GetSnapshot)).Running)
                await mysql.StopAsync();
        }, ok =>
        {
            stopped = ok;
            return Task.CompletedTask;
        });
        return stopped;
    }

    /// <summary>
    /// Restarts the server without asking: a change (a build let in, the bots, the realm type) takes effect only when the realm starts.
    /// <paramref name="done"/> runs after it, with true when the server is up again (the world port answers).
    /// </summary>
    public Task RestartAfterChangeAsync(Func<bool, Task>? done = null) => DoRestart(ask: false, done);

    /// <summary>
    /// The package update the way the old launcher ran it (DoUpdate: RunTask("update.ps1")): repack\update.ps1 in a hidden PowerShell, its
    /// text in this tab's log, "Done." or "That did not finish." at the end. No second window. True when the script finished.
    /// </summary>
    public async Task<bool> RunPackageUpdateAsync(string root, string? zip = null)
    {
        var ok = false;
        await RunTask(L.T("task.update"), async () =>
        {
            var script = Path.Combine(root, "repack", "update.ps1");
            int code;
            try
            {
                code = await PackagePrepare.RunPowerShellAsync(script, zip is null ? [] : ["-FromZip", zip], Path.Combine(root, "repack"),
                    line => Dispatcher.UIThread.Post(() => AppendLog(line)), null, CancellationToken.None);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                throw new ServerException(e.Message);
            }
            if (code != 0)
                throw new ServerException($"update.ps1: exit code {code}");
            ok = true;
        });
        return ok;
    }

    /// <summary>The start an update would have made (the launcher's heal after an update that left the server stopped): no questions.</summary>
    public Task StartAfterUpdateAsync() => DoStart(auto: true);

    /// <summary>Restarts the server when it runs (a build was let in from the Settings tab): bnetserver and worldserver read the builds only at startup.</summary>
    public async Task RestartIfRunningAsync()
    {
        if (_busy || !ServerSession.Settings.IsConfigured)
            return;
        var snapshot = await Task.Run(ServerSession.Controller.GetSnapshot);
        if (snapshot.AnyRunning || snapshot.Login.Listening || snapshot.World.Listening)
            await DoRestart(ask: false);
    }

    /// <summary>
    /// "Start the server when the launcher opens" (the original's autostart): the launcher's own server, when it is installed and neither
    /// of its ports answers yet; the same start as the button (log, the bots question, a friend's tunnel stopped).
    /// </summary>
    public async Task AutoStartAsync()
    {
        if (_busy || !IsOwn || !ServerSession.Settings.IsConfigured || !Directory.Exists(ServerSession.Settings.ServerDir))
            return;
        var snapshot = await Task.Run(ServerSession.Controller.GetSnapshot);
        if (snapshot.AnyRunning || snapshot.Login.Listening || snapshot.World.Listening)
            return;
        await DoStart(auto: true);
    }

    // ---- the buttons ----------------------------------------------------------------------------------------------------------

    /// <param name="auto">A start nobody clicked (the autostart setting, the start after an update).
    /// A MySQL that is down is started without asking in every case now, as the repack's own start always did (a player: after each
    /// Windows restart the question kept the server stopped until someone clicked Yes; no prompts that are not needed).</param>
    private async Task DoStart(bool auto = false)
    {
        if (ServerSession.Controller.GetSnapshot().World.Running)
        {
            await Say(L.T("task.alreadyup"));
            return;
        }
        if (!ServerSession.Settings.IsConfigured || ServerSession.Settings.Validate() is not null)
        {
            await OfferInstall();
            return;
        }
        await BotStartup.WarnTooManyAsync(_window, _window.Settings);
        // the servers need the repack's MySQL: started too when it is down, without a question, as the repack's own start always did
        var mysql = await MySqlStartup.AskAsync(_window, ask: false);
        PlaySession.Tunnel.Stop();   // a friend's tunnel holds the game ports on this PC
        PlaySession.Relay.Stop();    // and so does the relay to a friend's server
        _started = true;
        await RunTask(L.T("task.start"), async () =>
        {
            if (mysql is not null)
                await MySqlStartup.StartAsync(mysql, OnControllerMessage);
            await ServerSession.Controller.StartAsync();
        }, ok =>
        {
            if (!ok)
                _started = false;
            return Task.CompletedTask;
        });
    }

    /// <summary>Puts something on this PC right for the server, with its lines in the log like a start (<see cref="Main.MainWindow"/> asked the player first).</summary>
    public Task RunFixAsync(string started, Func<Action<string>, Task<bool>> work) => RunTask(started, async () =>
    {
        try
        {
            if (!await work(OnControllerMessage))
                throw new ServerException(L.T("task.failed"));
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new ServerException(e.Message);
        }
    });

    /// <summary>The original's OfferInstall(): no server on this PC yet, so offer the setup (it asks for the server folder).</summary>
    private async Task OfferInstall()
    {
        if (await Ask(L.T("start.own.start") + "\n\n" + ServerStrings.T("tab.noserver")))
            await _window.RunSetupAsync();
    }

    /// <summary>
    /// Repair: the one button for a server that does not come up right. Stops it cleanly (characters are saved), writes a missing
    /// secrets\first-login.txt, then starts it with the repack's full start preparation (MySQL, settings, accepted game builds, ports).
    /// Nothing of the player's (characters, accounts, own settings) is touched.
    /// </summary>
    private async Task DoRepair()
    {
        if (_window.IsGameRunning)
        {
            await Say(L.T("repair.game"));
            return;
        }
        if (!await Ask(L.T("repair.ask")))
            return;
        var root = PackagePrepare.RootOf(ServerSession.Settings.ServerDir);
        PlaySession.Tunnel.Stop();
        PlaySession.Relay.Stop();
        _started = true;
        await RunTask(L.T("task.repair"), async () =>
        {
            if (root is not null && await Task.Run(() => PackageHeal.WriteMissingFirstLogin(root)))
                AppendLog("secrets\\first-login.txt was missing: written.");
            if ((await Task.Run(ServerSession.Controller.GetSnapshot)).AnyRunning)
                await ServerSession.Controller.StopAsync();
            if (await MySqlStartup.AskAsync(_window, ask: false) is { } mysql)
                await MySqlStartup.StartAsync(mysql, OnControllerMessage);
            await ServerSession.Controller.StartAsync();
        }, ok =>
        {
            if (!ok)
                _started = false;
            return Task.CompletedTask;
        });
    }

    private async Task DoStop()
    {
        var s = ServerSession.Controller.GetSnapshot();
        if (!s.AnyRunning)
        {
            await Say(L.T("task.alreadydown"));
            return;
        }
        if (!await Ask(L.T("ask.stop")))
            return;
        _started = false;
        await RunTask(L.T("task.stop"), () =>
            MySqlShutdown.StopAsync(ServerSession.Controller, ServerSession.MySql, _window.Settings.StopMySqlWithServer, OnControllerMessage));
    }

    private async Task DoRestart(bool ask, Func<bool, Task>? done = null)
    {
        if (ask && !await Ask(L.T("ask.stop")))
            return;
        var wasAuto = ServerSession.Controller.AutoRestart;
        await RunTask(L.T("task.restart"), async () =>
        {
            await ServerSession.Controller.SetAutoRestartAsync(false);
            _started = true;
            await ServerSession.Controller.RestartAsync();
            if (wasAuto)
                await ServerSession.Controller.SetAutoRestartAsync(true);
        }, done);
    }

    private async Task ToggleAutoRestart()
    {
        var on = !ServerSession.Controller.AutoRestart;
        try
        {
            // auto-restart starts a stopped server, which needs the repack's MySQL
            if (on && await MySqlStartup.AskAsync(_window, ask: false) is { } mysql)
                await MySqlStartup.StartAsync(mysql, OnControllerMessage);
            await ServerSession.Controller.SetAutoRestartAsync(on);
        }
        catch (Exception e) when (e is ServerException or WowForeverLauncher.Core.Server.PortBusyException)
        {
            await Say(e.Message);
            return;
        }
        catch (OperationCanceledException)
        {
            // A Stop or Restart took over the start that auto-restart began: not an error, and auto-restart was ended with it
            await RefreshAsync();
            return;
        }
        Message?.Invoke(L.T(on ? "task.autoreston" : "task.autorestoff"), on ? TabMessageKind.Ok : TabMessageKind.Warn);
        await RefreshAsync();
    }

    /// <summary>
    /// The original's DoUpdate() runs the repack's update script, and so does this for a package. A native server was not installed from a
    /// repack, which the original answers with "Not an installed repack (version unknown)"; here the button explains it and opens the
    /// releases page instead.
    /// </summary>
    private async Task DoUpdate()
    {
        if (_window.IsGameRunning)
        {
            await Say(L.T("ask.update.game"));
            return;
        }
        // nothing newer than this one (asked again now, not only at start): nothing is downloaded, but a package may still be installed from a
        // zip the player picks; without a package it says so
        if (_window.NothingNewVersion is not null)
            await _window.RecheckReleasesAsync();
        if (_window.NothingNewVersion is { } current)
        {
            // an old copy of the launcher beside a newer package is told to start the real launcher
            if (_window.OtherLauncherNote() is { } note)
                await Say(note);
            // otherwise the player may pick a package zip by hand
            else if (!await _window.RunPackageUpdateAsync(upToDate: current))
                await Say(MainStrings.T("update.none", current));
            else
                await RefreshAsync();
            return;
        }
        // a newer signed launcher program for this copy (it is not the package's own launcher, which the package update replaces)
        if (await _window.RunSelfUpdateAsync())
            return;
        // a package (version.json and repack\Update-Window.ps1): its own updater runs, as in the original
        if (await _window.RunPackageUpdateAsync())
        {
            await RefreshAsync();
            return;
        }
        if (!await Ask(ServerStrings.T("tab.nonative")))
            return;
        var url = $"https://github.com/{ReleaseFeedClient.DefaultRepository}/releases/latest";
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            await Say($"{url}\n{e.Message}");
        }
    }

    private async Task CreateAccount()
    {
        if (FriendAccount)
        {
            await PasswordWindow.Open(_window, _window.Settings, false, serverName: Server.Name);
            return;
        }
        await CreateAccountWindow.Open(_window, _window.Settings);
        await RefreshAsync();
    }

    private async Task OpenBotCount()
    {
        if (_busy)
        {
            await Say(L.T("task.busy"));
            return;
        }
        var changed = await BotCountWindow.Open(_window, _window.Settings);
        await RefreshAsync();
        if (changed && ServerSession.Controller.GetSnapshot().AnyRunning && !_busy)
            await DoRestart(ask: false);
    }

    private async Task OpenJoin()
    {
        await JoinWindow.Open(_window, _window.Settings);
        _window.SettingsChanged();
    }

    private async Task OpenHost()
    {
        if (!ServerSession.Settings.IsConfigured)
        {
            await Say(ServerStrings.T("tab.hostneeds"));
            return;
        }
        await HostWindow.Open(_window, _window.Settings);
        await RefreshAsync();
    }

    private async Task AddServer()
    {
        if (await AddServerWindow.Ask(_window, _window.Settings) is not null)
            _window.SettingsChanged();
    }

    private async Task RemoveServer()
    {
        var server = Server;
        if (server.IsLocal || !await Ask(L.T("ask.remove", server.Name)))
            return;
        var settings = _window.Settings;
        var store = JoinedServerStore.Load();
        var caHash = store.Get(server.Name)?.CaHash ?? "";
        // the certificate authority this dialog trusted for the server goes with it, unless another server shares it. Taken back first:
        // when this PC refuses (the password prompt closed), the player decides whether the server goes anyway, its CA still trusted
        if (caHash.Length >= 16 && !settings.Servers.Any(s => s != server && store.Get(s.Name)?.CaHash == caHash)
            && await AddServerWindow.Untrust(caHash) is { IsOk: false } refused
            && !await Ask(L.T("remove.untrust.failed", server.Name, refused.Message)))
            return;
        settings.Servers.Remove(server);
        settings.SelectedServer = settings.Servers.FirstOrDefault(s => s.IsLocal)?.Name ?? settings.Servers[0].Name;
        store.Remove(server.Name);
        _window.SaveSettings();
        try
        {
            store.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        _window.SettingsChanged();
    }
}
