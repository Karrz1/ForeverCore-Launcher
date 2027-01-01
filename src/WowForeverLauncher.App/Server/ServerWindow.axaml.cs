using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Net;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// The "Console menu" of the SERVER tab (the original opened its control-panel script there): the server folder, the servers' state lamps,
/// start / stop / restart / auto-restart, the conf files, the server logs, a command line typed into the world server's console, and
/// the backup and restore of the old console menu (B: repack/Backup-Now.ps1 and repack/restore-backup.ps1, run hidden).
/// </summary>
public sealed class ServerWindow : ServerFriendWindow
{
    private const int MaxLogLines = 500;

    private sealed record LogChoice(string Title, string Path)
    {
        public override string ToString() => Title;
    }

    private readonly ServerSettings _settings;
    private readonly IServerController _controller;
    private readonly LauncherSettings _launcher;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly ConcurrentQueue<string> _pendingLines = new();
    private readonly List<string> _lines = [];

    private readonly OutlineText _status, _folderLabel, _problem;
    private readonly TextBox _dir, _logText, _command;
    private readonly Lamp[] _lamps = [new() { Radius = 4.5 }, new() { Radius = 4.5 }, new() { Radius = 4.5 }, new() { Radius = 4.5 }];
    private readonly OutlineText[] _lampText = new OutlineText[4];
    private readonly ComboBox _logBox = new() { Height = 28, MinHeight = 0, FontSize = Skin.SkinFonts.Px(9) };
    private readonly FButton _browse, _start, _stop, _restart, _auto, _worldConf, _loginConf, _send, _backup, _restoreBtn, _close;
    private readonly string[] _lampNames = ["status.login", "console.lamp.rest", "status.world", "console.lamp.db"];
    private string[] _lampInfo = ["", "", "", ""];
    private ServerSnapshot? _last;
    private CancellationTokenSource? _follow;
    private bool _polling, _fillingLogs, _backupBusy;

    /// <summary>Shows the window (not modal: the servers keep being watched). Completes when it is closed.</summary>
    public static Task Open(Window owner, LauncherSettings settings)
    {
        var window = new ServerWindow(ServerSession.Settings, ServerSession.Controller, settings);
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show(owner);
        return closed.Task;
    }

    public ServerWindow() : this(new ServerSettings(), ServerControllers.Create(new ServerSettings()), new LauncherSettings())
    {
    }

    private ServerWindow(ServerSettings settings, IServerController controller, LauncherSettings launcher)
    {
        _settings = settings;
        _controller = controller;
        _launcher = launcher;

        _status = AddStatusLine();
        _folderLabel = AddText("", 44, 224, 592, 16, 9, SkinPalette.Txt2);
        _dir = AddBox(44, 242, 440, 30);
        _dir.Text = _settings.ServerDir;
        _dir.LostFocus += async (_, _) => await ApplyDirAsync();
        _browse = AddButton("", 492, 242, 144, 30, async (_, _) => await OnBrowse());
        _problem = AddText("", 44, 274, 592, 22, 8.5);

        for (var i = 0; i < 4; i++)
        {
            var x = 44 + i * 148;
            Place(_lamps[i], x - _lamps[i].Offset + 5, 306 - _lamps[i].Offset);
            _lampText[i] = AddText("", x + 14, 297, 134, 30, 8.5);
        }

        _logBox.Width = 250;
        Place(_logBox, 44, 330);
        _logBox.SelectionChanged += (_, _) =>
        {
            if (!_fillingLogs)
                ShowLog((_logBox.SelectedItem as LogChoice)?.Path);
        };
        _worldConf = AddButton("", 304, 330, 164, 28, (_, _) => OpenConf(_settings.WorldConfPath));
        _loginConf = AddButton("", 472, 330, 164, 28, (_, _) => OpenConf(_settings.LoginConfPath));
        _logText = AddBox(44, 364, 592, 54, readOnly: true, points: 8.5, mono: true, multiline: true);
        _logText.BorderThickness = new Avalonia.Thickness(0);
        _command = AddBox(44, 422, 256, 30, points: 9.5, mono: true);
        _command.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
                await OnSend();
        };
        _send = AddButton("", 306, 422, 80, 30, async (_, _) => await OnSend());
        _backup = AddButton("", 392, 422, 120, 30, async (_, _) => await OnBackupAsync());
        _restoreBtn = AddButton("", 516, 422, 120, 30, (_, _) => OpenRestoreMenu());

        _start = AddButton("", 44, 458, 110, 40, async (_, _) => await StartAsync());
        _stop = AddButton("", 160, 458, 110, 40, async (_, _) => await RunAsync(() =>
            MySqlShutdown.StopAsync(_controller, ServerSession.MySql, _launcher.StopMySqlWithServer, OnMessage)));
        _restart = AddButton("", 276, 458, 110, 40, async (_, _) => await RunAsync(() => _controller.RestartAsync()));
        _auto = AddButton("", 392, 458, 144, 40, async (_, _) => await ToggleAutoRestartAsync());
        _close = AddButton("", 548, 458, 88, 40, (_, _) => Close());

        RefreshLogChoices();
        _controller.Message += OnMessage;
        _statusTimer.Tick += async (_, _) => await RefreshAsync();
        _logTimer.Tick += (_, _) => FlushLog();
        _statusTimer.Start();
        _logTimer.Start();
        Opened += async (_, _) => await RefreshAsync();
        Closed += (_, _) =>
        {
            _controller.Message -= OnMessage;
            _statusTimer.Stop();
            _logTimer.Stop();
            _follow?.Cancel();
        };
        OnLanguageChanged();
    }

    private static Localizer L => Localizer.Current;

    protected override void OnLanguageChanged()
    {
        FrameTitle = L.T("btn.console");
        _folderLabel.Text = ServerStrings.T("console.folder");
        _browse.Text = ServerStrings.T("console.browse");
        _start.Text = L.T("btn.start");
        _stop.Text = L.T("btn.stop");
        _restart.Text = L.T("btn.restart");
        _auto.Text = L.T("btn.autorestart");
        _worldConf.Text = ServerStrings.T("console.world.conf");
        _loginConf.Text = ServerStrings.T("console.login.conf");
        _send.Text = ServerStrings.T("console.send");
        _backup.Text = ServerStrings.T("console.backup");
        _restoreBtn.Text = ServerStrings.T("console.restore");
        _close.Text = L.T("chat.close");
        if (!_launcher.Current.IsLocal)
            Say(ServerStrings.T("console.remote", _launcher.Current.Name, _launcher.Current.Address), SkinPalette.Warn);
        else if (_status.Text is { Length: 0 })
            Say(L.T("btn.console"), Colors.White);
        RefreshLogChoices();
        ShowLamps();
        if (_last is not null)
            Apply(_last);
    }

    // ---- status ---------------------------------------------------------------------------------------------------------------

    private async Task RefreshAsync()
    {
        if (_polling)
            return;
        _polling = true;
        try
        {
            var snapshot = await Task.Run(_controller.GetSnapshot);
            var database = await ProbeDatabaseAsync();
            _last = snapshot;
            Apply(snapshot);
            _lamps[3].Kind = database switch { true => LampKind.Green, false => LampKind.Red, null => LampKind.Off };
        }
        finally
        {
            _polling = false;
        }
    }

    private async Task<bool?> ProbeDatabaseAsync()
    {
        if (!_settings.IsConfigured)
            return null;
        var endpoint = ServerConfFile.Load(_settings.LoginConfPath).DatabaseEndpoint() ?? ServerConfFile.Load(_settings.WorldConfPath).DatabaseEndpoint();
        _lampInfo[3] = endpoint is { } e ? $":{e.Port}" : "";
        ShowLamps();
        return endpoint is { } ep ? await PortProbe.IsOpenAsync(ep.Host, ep.Port, TimeSpan.FromMilliseconds(500)) : null;
    }

    private void Apply(ServerSnapshot s)
    {
        SetLamp(0, s.Login);
        SetLamp(2, s.World);
        _lamps[1].Kind = s.RestListening ? LampKind.Green : LampKind.Off;
        _lampInfo[1] = $":{s.RestPort}";
        ShowLamps();

        var problem = _settings.Validate();
        _problem.Text = problem ?? ServerStrings.T("console.found");
        _problem.Color = problem is null ? SkinPalette.Ok : SkinPalette.Bad;

        var idle = s.Operation == ServerOperation.Idle;
        var ready = problem is null;
        _start.IsEnabled = ready && idle && !s.AnyRunning;
        _stop.IsEnabled = s.AnyRunning || s.Operation == ServerOperation.Starting;
        _restart.IsEnabled = ready && idle && s.AnyRunning;
        _auto.IsEnabled = ready && idle;
        _auto.IsSelected = s.AutoRestart;
        _send.IsEnabled = s.World.Running;
        var repack = RepackDir();
        _backup.IsEnabled = !_backupBusy && repack is not null && File.Exists(Path.Combine(repack, BackupScript));
        _restoreBtn.IsEnabled = !_backupBusy && idle && repack is not null && File.Exists(Path.Combine(repack, RestoreScript));
    }

    private void SetLamp(int index, ServerProcessInfo p)
    {
        _lamps[index].Kind = (p.Running, p.Listening) switch
        {
            (true, true) => LampKind.Green,
            (true, false) => LampKind.Amber,
            (false, true) => LampKind.Red,
            _ => LampKind.Off,
        };
        _lampInfo[index] = p.Running
            ? $":{p.Port}  pid {p.Pid}{(p.Adopted ? ServerStrings.T("console.external") : "")}"
            : p.Listening ? $":{p.Port}  {ServerStrings.T("console.inuse")}" : $":{p.Port}";
    }

    private void ShowLamps()
    {
        for (var i = 0; i < 4; i++)
            _lampText[i].Text = ServerStrings.T(_lampNames[i]) + "\n" + _lampInfo[i];
    }

    private void OnMessage(string text) => Dispatcher.UIThread.Post(() => Say(text, Colors.White));

    private void Say(string text, Color color)
    {
        _status.Text = text;
        _status.Color = color;
    }

    // ---- actions --------------------------------------------------------------------------------------------------------------

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            Say(ServerStrings.T("tab.failed.cancel"), SkinPalette.Warn);
        }
        catch (Exception e) when (e is ServerException or WowForeverLauncher.Core.Server.PortBusyException or IOException or UnauthorizedAccessException)
        {
            Say(e.Message, SkinPalette.Bad);
        }
        await RefreshAsync();
    }

    /// <summary>Starts the servers; when the repack's MySQL is down, asks whether to start it first.</summary>
    private async Task StartAsync()
    {
        // stopped with the server on the player's own wish: started with it again without a question
        var mysql = await MySqlStartup.AskAsync(this, ask: !_launcher.StopMySqlWithServer);
        await RunAsync(async () =>
        {
            if (mysql is not null)
                await MySqlStartup.StartAsync(mysql, OnMessage);
            await _controller.StartAsync();
        });
    }

    /// <summary>Auto-restart starts stopped servers, so a MySQL that is down is started first, as for Start.</summary>
    private async Task ToggleAutoRestartAsync()
    {
        var on = !_controller.AutoRestart;
        var mysql = on ? await MySqlStartup.AskAsync(this, ask: false) : null;
        await RunAsync(async () =>
        {
            if (mysql is not null)
                await MySqlStartup.StartAsync(mysql, OnMessage);
            await _controller.SetAutoRestartAsync(on);
        });
    }

    private async Task OnSend()
    {
        var text = (_command.Text ?? "").Trim();
        if (text.Length == 0)
            return;
        try
        {
            await _controller.SendConsoleCommandAsync(ServerRole.World, text);
            Say(ServerStrings.T("console.sent", text), SkinPalette.Ok);
            _command.Text = "";
        }
        catch (Exception e) when (e is ServerException or ArgumentException)
        {
            Say(e.Message, SkinPalette.Bad);
        }
    }

    private void OpenConf(string path)
    {
        try
        {
            ServerConfigOpener.Open(path);
        }
        catch (ServerException e)
        {
            Say(e.Message, SkinPalette.Bad);
        }
    }

    // ---- backup / restore (the old console menu's B) --------------------------------------------------------------------------

    private const string BackupScript = "Backup-Now.ps1", RestoreScript = "restore-backup.ps1";

    /// <summary>repack\ of the package this server folder belongs to; null for a server that did not come from a repack.</summary>
    private string? RepackDir() =>
        _launcher.Current.IsLocal && PackagePrepare.RootOf(_settings.ServerDir) is { } root ? Path.Combine(root, "repack") : null;

    /// <summary>The backups the console menu lists (backups\pre-*, newest first): Backup-Now.ps1 and every update make one.</summary>
    private static List<DirectoryInfo> ListBackups(string repack)
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(repack)!, "backups"));
            return dir.Exists ? dir.GetDirectories("pre-*").OrderByDescending(d => d.CreationTimeUtc).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private async Task<bool> RunScriptAsync(string repack, string script, string[] arguments)
    {
        _backupBusy = MySqlShutdown.DatabaseBusy = true;
        if (_last is not null)
            Apply(_last);
        try
        {
            var lines = new List<string>();
            var code = await PackagePrepare.RunPowerShellAsync(Path.Combine(repack, script), arguments, repack,
                line => { lines.Add(line); _pendingLines.Enqueue(line); }, null, CancellationToken.None);
            if (code != 0)
            {
                Say(ServerStrings.T("console.script.failed", script, code), SkinPalette.Bad);
                return false;
            }
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Say(e.Message, SkinPalette.Bad);
            return false;
        }
        finally
        {
            _backupBusy = MySqlShutdown.DatabaseBusy = false;
            await RefreshAsync();
        }
    }

    private async Task OnBackupAsync()
    {
        if (RepackDir() is not { } repack || _backupBusy)
            return;
        Say(L.T("task.backup"), Colors.White);
        if (await RunScriptAsync(repack, BackupScript, []))
            Say(ServerStrings.T("console.backup.done", ListBackups(repack).FirstOrDefault()?.Name ?? ""), SkinPalette.Ok);
    }

    private void OpenRestoreMenu()
    {
        if (RepackDir() is not { } repack || _backupBusy)
            return;
        var backups = ListBackups(repack);
        if (backups.Count == 0)
        {
            Say(ServerStrings.T("console.restore.none"), SkinPalette.Warn);
            return;
        }
        MenuItem Item(DirectoryInfo d)
        {
            var item = new MenuItem { Header = d.Name + "   (" + d.CreationTime.ToString("g", System.Globalization.CultureInfo.CurrentCulture) + ")", Foreground = Brushes.White, FontFamily = SkinFonts.Ui };
            item.Click += async (_, _) => await RestoreAsync(repack, d.Name);
            return item;
        }
        var menu = new ContextMenu
        {
            Background = SkinPalette.Brush(Color.FromRgb(27, 27, 34)),
            BorderBrush = SkinPalette.Brush(NightElfArt.Rim),
            Foreground = Brushes.White,
            Placement = PlacementMode.TopEdgeAlignedRight,
            ItemsSource = backups.Take(15).Select(Item).ToArray(),
        };
        menu.Open(_restoreBtn);
    }

    private async Task RestoreAsync(string repack, string name)
    {
        // restore-backup.ps1 asks "Type YES" on its own console; the window asks here instead and passes -Yes
        if (!await FriendMessage.Ask(this, ServerStrings.T("console.restore.ask", name), ServerStrings.T("console.restore")))
            return;
        Say(ServerStrings.T("console.restore.running", name), Colors.White);
        if (await RunScriptAsync(repack, RestoreScript, ["-Backup", name, "-Yes"]))
            Say(ServerStrings.T("console.restore.done", name), SkinPalette.Ok);
    }

    // ---- server folder --------------------------------------------------------------------------------------------------------

    private async Task OnBrowse()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = ServerStrings.T("console.folder"), AllowMultiple = false });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            _dir.Text = path;
            await ApplyDirAsync();
        }
    }

    private async Task ApplyDirAsync()
    {
        var dir = _dir.Text?.Trim() ?? "";
        if (dir == _settings.ServerDir)
            return;
        try
        {
            await ServerSession.ChangeFolderAsync(dir);
        }
        catch (IOException ex)
        {
            Say(ServerStrings.T("console.nosave", ex.Message), SkinPalette.Bad);
        }
        RefreshLogChoices();
        await RefreshAsync();
    }

    // ---- log ------------------------------------------------------------------------------------------------------------------

    private void RefreshLogChoices()
    {
        var previous = (_logBox.SelectedItem as LogChoice)?.Title;
        _fillingLogs = true;
        try
        {
            if (!_settings.IsConfigured)
            {
                _logBox.ItemsSource = Array.Empty<LogChoice>();
                ShowLog(null);
                return;
            }
            var choices = new[]
            {
                new LogChoice(ServerStrings.T("console.logs.world"), _settings.LogFilePath(ServerRole.World)),
                new LogChoice(ServerStrings.T("console.logs.login"), _settings.LogFilePath(ServerRole.Login)),
                new LogChoice(ServerStrings.T("console.logs.worldout"), _settings.ConsoleLogPath(ServerRole.World)),
                new LogChoice(ServerStrings.T("console.logs.loginout"), _settings.ConsoleLogPath(ServerRole.Login)),
            };
            _logBox.ItemsSource = choices;
            var pick = choices.FirstOrDefault(c => c.Title == previous) ?? choices[0];
            _logBox.SelectedItem = pick;
            ShowLog(pick.Path);
        }
        finally
        {
            _fillingLogs = false;
        }
    }

    private void ShowLog(string? path)
    {
        _follow?.Cancel();
        _lines.Clear();
        _pendingLines.Clear();
        _logText.Text = "";
        if (path is null)
            return;
        _follow = new CancellationTokenSource();
        var cancel = _follow.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var line in LogTail.FollowAsync(path, 200, TimeSpan.FromMilliseconds(500), cancel))
                    _pendingLines.Enqueue(line);
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private void FlushLog()
    {
        if (_pendingLines.IsEmpty)
            return;
        while (_pendingLines.TryDequeue(out var line))
            _lines.Add(line);
        if (_lines.Count > MaxLogLines)
            _lines.RemoveRange(0, _lines.Count - MaxLogLines);
        _logText.Text = string.Join('\n', _lines);
        _logText.CaretIndex = _logText.Text.Length;
        LogScroll.ToEnd(_logText);
    }
}
