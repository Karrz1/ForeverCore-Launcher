using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.App.Play;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Setup;

/// <summary>
/// The install of an unpacked package, in the launcher: the game folder to use and the room on the disk (ready), the eight steps of
/// <c>install.ps1</c> as they run with the last lines it printed (running), then what to do next (done) or why it stopped (failed). Cancelling
/// stops it and goes back to ready; the steps that are done stay done. <see cref="Open"/> is true when the install finished; the settings then
/// say the first-run setup is done (the install made the certificate, the hosts line and the add-on, and finds the game itself).
/// </summary>
internal sealed class InstallWindow : SettingsFriendWindow
{
    private const int StepCount = 8, LogLines = 200;

    private enum Mode { Ready, Running, Done, Failed }

    /// <summary>One entry of the game data list: what the install is told to do, the text in the list and the line below it.</summary>
    private sealed record DataOption(GameDataPlan Plan, string Text, string Info, Color Color);

    private readonly LauncherSettings _settings;
    private readonly string _root;
    private readonly bool _fromWelcome;
    private readonly GameDirectoryFinder _finder;
    private readonly BuildCatalog _catalog;   // the builds the package's install takes (InstallBuilds), with the launcher's untested answers
    private readonly string _configDir = Path.GetDirectoryName(LauncherSettings.DefaultPath)!;
    private readonly ConcurrentQueue<string> _incoming = new();
    private readonly List<string> _log = [];
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private Mode _mode;
    private string _gameDir = "", _gameText = "", _result = "";
    private Color _gameColor = SkinPalette.Txt2;
    private bool _picked, _installed, _accountMade;
    private int _step, _total = StepCount, _shownStep = -1;
    private int _untested = -1;   // the chosen game is this newer build: Install asks the untested question first
    private CancellationTokenSource? _run;

    private TextBox? _gameBox, _logBox;
    private FitText? _gameLabel, _head, _noteLabel;
    private FitText[] _stepLabels = [];
    private FButton? _installButton;
    private SetupBar? _bar;
    private ComboBox? _dataBox;
    private FitText? _dataInfo;
    private FButton? _dataBrowse;
    private List<DataOption> _dataOptions = [new(GameDataPlan.Default, T("install.data.extract"), T("install.data.looking"), SkinPalette.Txt2)];
    private int _dataIndex;
    private bool _dataOwn;   // this folder already has game data: nothing to copy from elsewhere

    private InstallWindow(LauncherSettings settings, string root, bool fromWelcome)
    {
        _settings = settings;
        _root = root;
        _fromWelcome = fromWelcome;
        _catalog = InstallBuilds.Catalog(root, _configDir);
        _finder = GameFinders.Create(settings, _catalog);
        _tick.Tick += (_, _) => OnTick();
        Opened += async (_, _) =>
        {
            var data = LoadDataAsync(null);
            await FindGameAsync();
            await data;
        };
        Closing += OnClosing;
        Closed += (_, _) => _tick.Stop();
        SetTitle(T("install.title"));
        Show(Mode.Ready, "");
    }

    /// <summary>
    /// Shows the install over <paramref name="owner"/> for the package at <paramref name="root"/>; true when the install finished.
    /// <paramref name="fromWelcome"/>: opened by the first choice of the Welcome form, so the second button goes back to it.
    /// </summary>
    public static async Task<bool> Open(Window owner, LauncherSettings settings, string root, bool fromWelcome)
        => (await OpenWithAccount(owner, settings, root, fromWelcome)).Installed;

    /// <summary>Like <see cref="Open"/>, and says whether the player also made an account in the window (so the caller does not ask again).</summary>
    public static async Task<(bool Installed, bool AccountMade)> OpenWithAccount(Window owner, LauncherSettings settings, string root, bool fromWelcome)
    {
        var window = new InstallWindow(settings, root, fromWelcome);
        await window.ShowDialog(owner);
        return (window._installed, window._accountMade);
    }

    private static string T(string key) => SetupText.T(key);

    private static string T(string key, params object[] args) => SetupText.T(key, args);

    // ---- the pages ------------------------------------------------------------------------------------------------------------

    private void Show(Mode mode, string note)
    {
        _mode = mode;
        while (Page.Children.Count > 1)
            Page.Children.RemoveAt(1);
        _gameBox = _logBox = null;
        _gameLabel = _head = _noteLabel = null;
        _stepLabels = [];
        _installButton = null;
        _dataBox = null;
        _dataInfo = null;
        _dataBrowse = null;
        _bar = null;
        _shownStep = -1;
        switch (mode)
        {
            case Mode.Ready: BuildReady(note); break;
            case Mode.Running: BuildRunning(); break;
            case Mode.Done: BuildDone(); break;
            default: BuildFailed(); break;
        }
    }

    private void BuildReady(string note)
    {
        Label(44, 196, 592, 24, 13, Colors.White, T("install.ready.head"));
        Label(44, 220, 592, 38, 10, SkinPalette.Txt, T("install.ready.what"));
        if (note.Length > 0)
            Label(44, 258, 592, 16, 9.5, SkinPalette.Warn, note);
        Label(44, 280, 130, 18, 9, SkinPalette.Txt2, T("install.folder"));
        Box(180, 276, 456, 26, 9, readOnly: true).Text = _root;
        Label(44, 310, 130, 18, 9, SkinPalette.Txt2, T("install.game"));
        _gameBox = Box(180, 304, 348, 30, 9, readOnly: true);
        Button(T("install.browse"), 536, 304, 100, 30).Click += async (_, _) => await BrowseAsync();
        _gameLabel = Label(180, 334, 456, 16, 9, _gameColor);
        Label(44, 352, 130, 18, 9, SkinPalette.Txt2, T("install.space"));
        var free = DiskSpace.FreeBytes(_root);
        var low = free is { } bytes && bytes < 50L * 1024 * 1024 * 1024;
        Label(180, 352, 456, 18, 9, low ? SkinPalette.Bad : SkinPalette.Ok,
            free is { } room ? T(low ? "install.space.low" : "install.space.ok", DiskSpace.Format(room)) : T("install.space.unknown"));
        Label(44, 380, 130, 18, 9, SkinPalette.Txt2, T("install.data"));
        _dataBox = new ComboBox { FontSize = SkinFonts.Px(9), Padding = new Avalonia.Thickness(6, 0, 0, 0) };
        Place(_dataBox, 180, 372, 348, 30);
        _dataBox.SelectionChanged += (_, _) => OnDataPicked();
        _dataBrowse = Button(T("install.browse"), 536, 372, 100, 30);
        _dataBrowse.Click += async (_, _) => await BrowseDataAsync();
        _dataInfo = Label(180, 404, 456, 14, 8.5, SkinPalette.Txt2);
        Label(44, 418, 592, 38, 9, SkinPalette.Warn, T(OperatingSystem.IsWindows() ? "install.note.win" : OperatingSystem.IsMacOS() ? "install.note.mac" : "install.note.linux"));
        _installButton = Button(T("install.btn.install"), 340, 458, 144, 40);
        _installButton.Click += async (_, _) => await StartAsync();
        Button(_fromWelcome ? T("btn.back") : T("setup.q.notnow"), 492, 458, 144, 40).Click += (_, _) => Close();
        ShowGame();
        ShowData();
    }

    private void BuildRunning()
    {
        _head = Label(44, 196, 592, 26, 13, Colors.White);
        _stepLabels = StepList();
        _logBox = LogBox();
        _bar = Place(new SetupBar { Busy = true }, 44, 410, 592, 18);
        _noteLabel = Label(44, 432, 592, 20, 9, SkinPalette.Txt2);
        Button(T("btn.cancel"), 492, 458, 144, 40).Click += async (_, _) => await AskCancelAsync();
        ShowProgress();
    }

    private void BuildDone()
    {
        Label(44, 196, 592, 26, 13, SkinPalette.Ok, T("install.done.head"));
        _step = StepCount + 1;
        _stepLabels = StepList();
        _logBox = LogBox();
        ShowLog();
        Place(new SetupBar { Progress = 1 }, 44, 410, 592, 18);
        Label(44, 432, 592, 20, 9, SkinPalette.Txt2, T("install.done.next"));
        Button(T("install.btn.account"), 340, 458, 144, 40).Click += async (_, _) => _accountMade |= await CreateAccountWindow.Open(this, _settings);
        Button(Localizer.Current.T("chat.close"), 492, 458, 144, 40).Click += (_, _) => Close();
    }

    private void BuildFailed()
    {
        Label(44, 196, 592, 26, 13, SkinPalette.Bad, _step > 0 ? T("install.fail.head", _step, _total) : T("install.fail.nostart"));
        _stepLabels = StepList(failed: true);
        _logBox = LogBox();
        _logBox.Text = _result + "\n\n" + string.Join("\n", _log.TakeLast(6));
        Place(new SetupBar { Progress = Math.Max(0, _step - 0.6) / _total }, 44, 410, 592, 18);
        Label(44, 432, 592, 20, 9, SkinPalette.Txt2, T("install.fail.fix"));
        Button(T("install.btn.retry"), 188, 458, 144, 40).Click += async (_, _) => await StartAsync();
        Button(T("install.btn.log"), 340, 458, 144, 40).Click += async (_, _) => await OpenLogAsync();
        Button(Localizer.Current.T("chat.close"), 492, 458, 144, 40).Click += (_, _) => Close();
    }

    private FitText[] StepList(bool failed = false)
    {
        var labels = new FitText[StepCount];
        for (var i = 0; i < StepCount; i++)
            labels[i] = Label(44, 230 + i * 21, 290, 18, 9.5, SkinPalette.Txt2);
        MarkSteps(labels, failed);
        return labels;
    }

    private void MarkSteps(FitText[] labels, bool failed)
    {
        for (var i = 0; i < labels.Length; i++)
        {
            var n = i + 1;
            var (mark, color) = n < _step ? ("✓", SkinPalette.Ok)
                : n == _step ? (failed ? "✗" : "▶", failed ? SkinPalette.Bad : Colors.White)
                : ("·", SkinPalette.Txt2);
            labels[i].Text = $"{mark}  {n}. {StepTitle(n)}";
            labels[i].Color = color;
        }
    }

    private static string StepTitle(int n) =>
        n == 7 && OperatingSystem.IsWindows() ? T("install.step.7.win") : T($"install.step.{n}");

    private TextBox LogBox()
    {
        var box = Box(344, 230, 292, 168, 8.5, readOnly: true);
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top;
        box.Padding = new Avalonia.Thickness(6, 4);
        return box;
    }

    // ---- the game folder ------------------------------------------------------------------------------------------------------

    private async Task FindGameAsync()
    {
        SetGame("", T("install.game.looking"), SkinPalette.Txt2);
        var start = _settings.GameDir.Length > 0 ? _settings.GameDir : await Task.Run(_finder.FindGameDir);
        if (start is null)
        {
            SetGame("", T("install.game.none"), SkinPalette.Warn);
            return;
        }
        await JudgeAsync(start, picked: false);
    }

    private async Task BrowseAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("install.game"), AllowMultiple = false });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            await JudgeAsync(path, picked: true);
    }

    private async Task JudgeAsync(string path, bool picked)
    {
        var choice = await Task.Run(() => _finder.Evaluate(path));
        _picked = picked;
        _untested = -1;
        if (choice.Game is { } newer && InstallBuilds.ToAsk(_root, _catalog, newer.Version) is >= 0 and var build)
        {
            // a build newer than the package knows (Battle.net patched the game before the package caught up): the install may go ahead
            // once the player agreed to play it untested, which Install asks
            _untested = build;
            SetGame(newer.Dir, T("install.game.untested", build), SkinPalette.Warn);
        }
        else if (choice.Game is { } game && !choice.NeedsConfirmation)
            SetGame(game.Dir, T("install.game.ok", game.Version ?? "?"), SkinPalette.Ok);
        else if (choice.Game is { } other)
            SetGame("", T("install.game.bad", other.Version ?? "?"), SkinPalette.Bad);
        else
            SetGame("", "✗ " + (choice.Error ?? T("install.game.none")), SkinPalette.Bad);
    }

    private void SetGame(string dir, string text, Color color)
    {
        (_gameDir, _gameText, _gameColor) = (dir, text, color);
        ShowGame();
    }

    private void ShowGame()
    {
        if (_gameBox is null || _gameLabel is null || _installButton is null)
            return;
        _gameBox.Text = _gameDir;
        _gameLabel.Text = _gameText;
        _gameLabel.Color = _gameColor;
        _installButton.IsEnabled = _gameDir.Length > 0;
    }

    // ---- the game data --------------------------------------------------------------------------------------------------------

    private GameDataPlan SelectedPlan() => _dataIndex >= 0 && _dataIndex < _dataOptions.Count ? _dataOptions[_dataIndex].Plan : GameDataPlan.Default;

    private async Task LoadDataAsync(string? picked)
    {
        var (own, found) = await Task.Run(() => (GameData.Inspect(GameData.OwnDir(_root), _root), GameData.Find(_root, picked)));
        ApplyData(own, found, picked);
    }

    /// <summary>
    /// What the player can do about the game data (what install.ps1 does with -Data): keep or redo the data this folder already has, or
    /// copy the data of an earlier install and skip the extraction (complete) or build only what is missing (not finished).
    /// </summary>
    private void ApplyData(GameDataInfo own, IReadOnlyList<GameDataInfo> found, string? picked)
    {
        static string Counts(GameDataInfo d) => T("install.data.counts", d.Maps, d.Mmaps);
        _dataOwn = own.State != GameDataState.None;
        var options = new List<DataOption>();
        if (own.State is GameDataState.Complete or GameDataState.Stale)
        {
            var stale = own.State == GameDataState.Stale;
            options.Add(new(GameDataPlan.Default, T("install.data.keep"), stale ? T("install.data.stale.own", own.Note) : T("install.data.own", Counts(own)), stale ? SkinPalette.Warn : SkinPalette.Ok));
            options.Add(new(new GameDataPlan(GameDataChoice.Rebuild), T("install.data.again"), T("install.data.again.info"), SkinPalette.Txt2));
        }
        else if (own.State == GameDataState.Partial)
        {
            options.Add(new(GameDataPlan.Default, T("install.data.continue"), T("install.data.own.partial", Counts(own)), SkinPalette.Warn));
            options.Add(new(new GameDataPlan(GameDataChoice.Rebuild), T("install.data.again"), T("install.data.again.info"), SkinPalette.Txt2));
        }
        else
        {
            var usable = found.Where(f => f.State is GameDataState.Complete or GameDataState.Partial).ToList();
            foreach (var f in usable)
            {
                var complete = f.State == GameDataState.Complete;
                options.Add(new(new GameDataPlan(complete ? GameDataChoice.Reuse : GameDataChoice.Missing, f.Dir),
                    T(complete ? "install.data.copy" : "install.data.finish", GameData.Label(f.Dir)),
                    f.Dir + ": " + Counts(f) + (complete ? "" : T("install.data.unfinished")), complete ? SkinPalette.Ok : SkinPalette.Warn));
            }
            string info;
            var color = SkinPalette.Txt2;
            if (usable.Count > 0)
                info = T("install.data.fresh.info");
            else if (found.FirstOrDefault(f => f.State == GameDataState.Stale) is { } stale)
            {
                (info, color) = (T("install.data.stale", GameData.Label(stale.Dir), stale.Note), SkinPalette.Warn);
            }
            else if (picked is not null)
                (info, color) = (T("install.data.none.picked"), SkinPalette.Warn);
            else
                info = T("install.data.none");
            options.Add(usable.Count > 0
                ? new DataOption(new GameDataPlan(GameDataChoice.Rebuild), T("install.data.fresh"), info, color)
                : new DataOption(GameDataPlan.Default, T("install.data.extract"), info, color));
        }
        _dataOptions = options;
        _dataIndex = 0;
        ShowData();
    }

    private void ShowData()
    {
        if (_dataBox is null || _dataInfo is null || _dataBrowse is null)
            return;
        _dataBox.ItemsSource = _dataOptions.Select(o => o.Text).ToList();
        _dataBox.SelectedIndex = _dataIndex;
        _dataBox.IsEnabled = _dataOptions.Count > 1;
        // only a folder without game data of its own can take some from elsewhere
        _dataBrowse.IsEnabled = !_dataOwn;
        ShowDataInfo();
    }

    private void OnDataPicked()
    {
        if (_dataBox is { SelectedIndex: var i } && i >= 0 && i < _dataOptions.Count && i != _dataIndex)
        {
            _dataIndex = i;
            ShowDataInfo();
        }
    }

    private void ShowDataInfo()
    {
        if (_dataInfo is null || _dataIndex < 0 || _dataIndex >= _dataOptions.Count)
            return;
        _dataInfo.Text = _dataOptions[_dataIndex].Info;
        _dataInfo.Color = _dataOptions[_dataIndex].Color;
    }

    private async Task BrowseDataAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("install.data.browse"), AllowMultiple = false });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            await LoadDataAsync(path);
    }

    // ---- the run --------------------------------------------------------------------------------------------------------------

    private async Task StartAsync()
    {
        if (_mode == Mode.Running || _gameDir.Length == 0)
            return;
        if (_untested >= 0)
        {
            if (!await UntestedWindow.Ask(this, _catalog, _gameDir, _untested))
                return;
            _untested = -1;
        }
        (_step, _total) = (0, StepCount);
        try
        {
            // the package's scripts take the game only with the build in its own config\untested-builds.txt
            InstallBuilds.Share(_root, _configDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _result = e.Message;
            Show(Mode.Failed, "");
            return;
        }
        _log.Clear();
        while (_incoming.TryDequeue(out _))
        {
        }
        Show(Mode.Running, "");
        _tick.Start();
        _run = new CancellationTokenSource();
        InstallResult result;
        try
        {
            result = await InstallRunner.RunAsync(_root, _gameDir,
                s =>
                {
                    Volatile.Write(ref _step, s.Number);
                    Volatile.Write(ref _total, s.Total);
                },
                _incoming.Enqueue, _run.Token, data: SelectedPlan());
        }
        finally
        {
            _tick.Stop();
            _run.Dispose();
            _run = null;
        }
        DrainLog();
        switch (result.Outcome)
        {
            case InstallOutcome.Finished:
                Finish();
                Show(Mode.Done, "");
                break;
            case InstallOutcome.Cancelled:
                Show(Mode.Ready, T("install.cancelled"));
                break;
            default:
                _result = result.Reason;
                Show(Mode.Failed, "");
                break;
        }
    }

    /// <summary>The install made the server, the certificate and the add-on: the first-run setup has nothing left to ask.</summary>
    private void Finish()
    {
        _installed = true;
        try
        {
            if (_picked)
                _finder.SavePicked(_gameDir);
            _settings.GameDir = _gameDir;
            _settings.SetupDone = true;
            _settings.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the install itself is done; the launcher finds the game folder again at the next start
        }
    }

    private void OnTick()
    {
        DrainLog();
        if (_bar is not null)
            _bar.Phase++;
        ShowProgress();
    }

    private void DrainLog()
    {
        var added = false;
        while (_incoming.TryDequeue(out var line))
        {
            _log.Add(line);
            added = true;
        }
        if (!added)
            return;
        if (_log.Count > LogLines)
            _log.RemoveRange(0, _log.Count - LogLines);
        ShowLog();
    }

    private void ShowLog()
    {
        if (_logBox is null)
            return;
        _logBox.Text = string.Join("\n", _log.TakeLast(40));
        _logBox.CaretIndex = _logBox.Text.Length;
    }

    private void ShowProgress()
    {
        if (_mode != Mode.Running || _head is null || _noteLabel is null || _bar is null)
            return;
        var step = Volatile.Read(ref _step);
        var total = Volatile.Read(ref _total);
        if (step == _shownStep)
            return;
        _shownStep = step;
        _head.Text = step == 0 ? T("install.run.starting") : T("install.run.head", step, total);
        MarkSteps(_stepLabels, failed: false);
        _bar.Progress = step == 0 ? 0.02 : (step - 0.5) / total;
        _noteLabel.Text = step == 4 ? T("install.run.slow") : step == 5 || (step == 0 && OperatingSystem.IsWindows()) ? T("install.run.perm") : "";   // Windows asks once, before step 1
    }

    // ---- cancel, close, log ---------------------------------------------------------------------------------------------------

    private async Task AskCancelAsync()
    {
        if (_mode != Mode.Running || _run is null)
            return;
        if (await ConfirmWindow.Ask(this, T("install.title"), T("install.cancel.ask"), T("install.cancel.yes"), T("install.cancel.no")))
            _run?.Cancel();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_mode != Mode.Running)
            return;
        e.Cancel = true;
        _ = AskCancelAsync();
    }

    private async Task OpenLogAsync()
    {
        var log = InstallRunner.LogPath(_root);
        try
        {
            if (File.Exists(log))
            {
                Process.Start(new ProcessStartInfo(log) { UseShellExecute = true })?.Dispose();
                return;
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
        }
        await ConfirmWindow.Tell(this, T("install.title"), log);
    }
}
