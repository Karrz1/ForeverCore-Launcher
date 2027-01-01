using WowForeverLauncher.App.Settings;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.News;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Setup;

/// <summary>Where the wizard starts.</summary>
public enum SetupEntry
{
    /// <summary>The introduction first (the wizard opened from the menu).</summary>
    Welcome,
    /// <summary>At the game folder, the first real step ("Set up my server" of the Welcome form).</summary>
    Game,
    /// <summary>At the server folder ("Use my own server" of the Welcome form); the game steps stay one Back away.</summary>
    Server,
}

/// <summary>
/// The first-run wizard in the look of the original's SetupForm: game folder, how to start the game, the own server (optional),
/// certificates and hosts, an account, done. Every step is a call on <see cref="SetupEngine"/>; this window only collects answers and
/// shows what the engine says. Anything that changes the system (certificate store, hosts file, a started server) is explained and
/// confirmed first.
/// </summary>
public sealed partial class SetupWizardWindow : ForeverWindow
{
    private static IBrush Good => SkinPalette.Brush(SkinPalette.Ok);
    private static IBrush Warn => SkinPalette.Brush(SkinPalette.Warn);
    private static IBrush Bad => SkinPalette.Brush(SkinPalette.Bad);
    private static IBrush Muted => SkinPalette.Brush(SkinPalette.Txt2);
    private static IBrush Normal => SkinPalette.Brush(SkinPalette.Txt);

    private static string T(string key) => SetupText.T(key);

    private sealed record PresetEntry(RunnerPreset Preset, SetupResult<LaunchCheck>? Check)
    {
        public override string ToString() => Check?.Status switch
        {
            SetupStatus.Ok => SetupText.T("setup.preset.ok", Preset.Name),
            SetupStatus.Warning => SetupText.T("setup.preset.warn", Preset.Name),
            SetupStatus.Failed => SetupText.T("setup.preset.bad", Preset.Name),
            _ => Preset.Name,
        };
    }

    private readonly SetupEngine _engine;
    private readonly LauncherSettings _settings;
    private readonly SetupState _state;
    private readonly SetupEntry _entry;
    private readonly CancellationTokenSource _closing = new();
    private readonly DispatcherTimer _ticker = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private CancellationTokenSource? _work;
    private DateTime _workStarted;
    private SetupStep _step;
    private bool _loading;
    private bool _finished;
    private SetupResult<HostsResult>? _hosts;
    private bool _accountMade;
    private bool _installMadeCertificates;   // the package install ran here and finished: it made the certificate and the hosts line (step 5 of install.ps1)
    private bool _installMadeAccount;   // the player made an account in the install window: the Account step would ask again
    private SetupResult? _shown;

    public SetupWizardWindow() : this(new SetupEngine(SetupServices.CreateDefault(new LauncherSettings())), new LauncherSettings(), SetupEntry.Welcome)
    {
    }

    private SetupWizardWindow(SetupEngine engine, LauncherSettings settings, SetupEntry entry)
    {
        InitializeComponent();
        // the form keeps its 680 x 520 coordinates; RaidDialogFrame shows it under a short header, without the empty top
        var page = (Canvas)Content!;
        Content = null;   // the canvas must leave the window before the frame can hold it
        Content = RaidDialogFrame.CompactPage(page);
        FontFamily = SkinFonts.Reading;
        _engine = engine;
        _settings = settings;
        _entry = entry;
        _state = engine.CreateState(settings);
        _state.Language = Localizer.Current.Language;
        Closed += (_, _) =>
        {
            _ticker.Stop();
            _closing.Cancel();
        };
        Closing += (_, _) =>
        {
            if (_work is not null && !_finished)
                _work.Cancel();
        };
        _ticker.Tick += OnTick;
        WireEvents();
        ApplyTexts();
        Show(entry switch { SetupEntry.Game => SetupStep.Game, SetupEntry.Server => SetupStep.Server, _ => SetupStep.Welcome });
    }

    /// <summary>
    /// Runs the wizard for the launcher's own settings and completes when it closes. True when the setup finished (or the player chose
    /// to skip it): <paramref name="settings"/> then holds the answers and <see cref="LauncherSettings.SetupDone"/> is true.
    /// </summary>
    public static Task<bool> Open(Window owner, LauncherSettings settings) => Open(owner, settings, SetupEntry.Welcome);

    /// <summary>Like <see cref="Open(Window, LauncherSettings)"/>, starting at <paramref name="entry"/>.</summary>
    public static Task<bool> Open(Window owner, LauncherSettings settings, SetupEntry entry) => Open(owner, settings, CreateEngine(settings), entry);

    /// <summary>Like <see cref="Open(Window, LauncherSettings)"/> with an engine of your own (other folders, other stores).</summary>
    public static Task<bool> Open(Window owner, LauncherSettings settings, SetupEngine engine) => Open(owner, settings, engine, SetupEntry.Welcome);

    /// <summary>The engine over the launcher's own folders, with the compatibility prefixes searched for the game.</summary>
    internal static SetupEngine CreateEngine(LauncherSettings settings) => new(SetupServices.CreateDefault(settings, SearchRoots()));

    private static async Task<bool> Open(Window owner, LauncherSettings settings, SetupEngine engine, SetupEntry entry)
    {
        var window = new SetupWizardWindow(engine, settings, entry);
        return await window.ShowDialog<bool>(owner);
    }

    /// <summary>Folders inside the compatibility prefixes the start-command presets name: the game is often installed there.</summary>
    private static IEnumerable<string> SearchRoots() => RunnerPreset.All().SelectMany(preset => preset.DriveRoots());

    private void WireEvents()
    {
        NextButton.Click += OnNext;
        BackButton.Click += OnBack;
        SkipStepButton.Click += OnSkipStep;
        SkipSetupButton.Click += OnSkipSetup;
        CancelButton.Click += OnCancelWork;
        GameBrowseButton.Click += OnBrowseGame;
        GameFindButton.Click += OnFindGame;
        UseCandidateButton.Click += OnUseCandidate;
        CheckCommandButton.Click += OnCheckCommand;
        PresetBox.SelectionChanged += OnPresetChanged;
        SkipServerCheck.Click += OnServerChoice;
        ServerBrowseButton.Click += OnBrowseServer;
        GetServerButton.Click += OnGetServer;
        SetUpCertButton.Click += OnSetUpCertificates;
        CopyLineButton.Click += OnCopyHostsLine;
        StartServerButton.Click += OnStartServer;
    }

    // ---- texts ----------------------------------------------------------------------------------------------------------------

    protected override void OnLanguageChanged()
    {
        _state.Language = Localizer.Current.Language;
        ApplyTexts();
        // the preset entries carry their status in their text
        if (_step == SetupStep.Launch && PresetBox.ItemsSource is IReadOnlyList<PresetEntry> entries)
        {
            var selected = PresetBox.SelectedItem;
            _loading = true;
            PresetBox.ItemsSource = null;
            PresetBox.ItemsSource = entries;
            PresetBox.SelectedItem = selected;
            _loading = false;
        }
        UpdateStepChrome();
        if (_shown is not null)
            ShowResult(_shown);
    }

    private void ApplyTexts()
    {
        Title = "WoW Forever - " + T("setup.title");
        HeaderText.Text = T("setup.title");
        WelcomeText.Text = T("setup.welcome");
        GameIntro.Text = T("setup.game.what");
        GameDirBox.PlaceholderText = T("setup.game.hint");
        GameBrowseButton.Text = T("btn.browse");
        GameFindButton.Text = T("setup.find");
        UseCandidateButton.Text = T("setup.usefolder");
        LaunchIntro.Text = T("setup.launch.what");
        PresetLabel.Text = T("setup.launch.startwith");
        CommandLabel.Text = T("setup.launch.command");
        EnvLabel.Text = T("setup.launch.env");
        CommandBox.PlaceholderText = T("setup.launch.commandhint");
        EnvBox.PlaceholderText = T("setup.launch.envhint");
        CheckCommandButton.Text = T("setup.check");
        ServerIntro.Text = T("setup.server.what");
        SkipServerCheck.Text = T("setup.server.skip");
        ServerDirBox.PlaceholderText = T("setup.server.hint");
        ServerBrowseButton.Text = T("btn.browse");
        GetServerButton.Text = T("setup.getserver");
        CertIntro.Text = T("setup.certs.what");
        PortalLabel.Text = T("setup.certs.portal");
        SetUpCertButton.Text = T("setup.certs");
        CopyLineButton.Text = T("setup.copyline");
        AccountIntro.Text = T("setup.account.what");
        AccountNameLabel.Text = T("setup.account.name");
        PasswordLabel.Text = T("setup.account.password");
        PasswordAgainLabel.Text = T("setup.account.again");
        AccountNameBox.PlaceholderText = "";
        PasswordHint.Text = T("setup.account.passhint");
        StartServerButton.Text = T("btn.start");
        SkipSetupButton.Text = T("setup.skipsetup");
        CancelButton.Text = T("btn.cancel");
        BackButton.Text = T("btn.back");
        AccountNameBox.TextChanged -= OnAccountNameChanged;
        AccountNameBox.TextChanged += OnAccountNameChanged;
        OnAccountNameChanged(null, null!);
    }

    private void OnAccountNameChanged(object? sender, TextChangedEventArgs e)
    {
        var name = (AccountNameBox.Text ?? "").Trim();
        LoginHint.Text = name.Length == 0 ? "" : T("setup.account.login") + " " + name;
    }

    // ---- navigation -----------------------------------------------------------------------------------------------------------

    private IReadOnlyList<SetupStep> Steps
    {
        get
        {
            var steps = new List<SetupStep>();
            if (_entry == SetupEntry.Welcome)
                steps.Add(SetupStep.Welcome);
            steps.AddRange([SetupStep.Game, SetupStep.Launch, SetupStep.Server]);
            if (!_state.SkipServer)
            {
                if (!_installMadeCertificates)
                    steps.Add(SetupStep.Certificates);
                if (!_installMadeAccount)
                    steps.Add(SetupStep.Account);
            }
            steps.Add(SetupStep.Done);
            return steps;
        }
    }

    private int Index => Steps.ToList().IndexOf(_step);

    private string StepTitleText(SetupStep step) => step switch
    {
        SetupStep.Welcome => T("start.title"),
        SetupStep.Game => T("setup.t.game"),
        SetupStep.Launch => RaidStrings.T("launch.title"),
        SetupStep.Server => T("setup.t.server"),
        SetupStep.Certificates => T("setup.t.certs"),
        SetupStep.Account => T("setup.t.account"),
        _ => T("setup.t.done"),
    };

    private void Show(SetupStep step)
    {
        _step = step;
        WelcomePanel.IsVisible = step == SetupStep.Welcome;
        GamePanel.IsVisible = step == SetupStep.Game;
        LaunchPanel.IsVisible = step == SetupStep.Launch;
        ServerPanel.IsVisible = step == SetupStep.Server;
        CertPanel.IsVisible = step == SetupStep.Certificates;
        AccountPanel.IsVisible = step == SetupStep.Account;
        DonePanel.IsVisible = step == SetupStep.Done;

        UpdateStepChrome();
        SkipStepButton.IsVisible = step is SetupStep.Server or SetupStep.Certificates or SetupStep.Account;
        SkipSetupButton.IsVisible = step != SetupStep.Done;
        NextButton.IsEnabled = true;
        ClearStatus();

        switch (step)
        {
            case SetupStep.Welcome: break;
            case SetupStep.Game: EnterGame(); break;
            case SetupStep.Launch: EnterLaunch(); break;
            case SetupStep.Server: EnterServer(); break;
            case SetupStep.Certificates: EnterCertificates(); break;
            case SetupStep.Account: EnterAccount(); break;
            default: EnterDone(); break;
        }
    }

    /// <summary>The stage header: title, "Step n of m", the bar and the texts of the bottom buttons that depend on the step.</summary>
    private void UpdateStepChrome()
    {
        var steps = Steps;
        var index = Math.Max(0, Index);
        StepTitle.Text = StepTitleText(_step);
        Bar.Progress = steps.Count > 1 ? (double)index / (steps.Count - 1) : 1;
        UpdateCounter();
        BackButton.IsEnabled = index > 0 && _work is null;
        NextButton.Text = _step switch
        {
            SetupStep.Done => T("btn.finish"),
            SetupStep.Account when !_accountMade => T("btn.account"),
            _ => T("btn.next"),
        };
        SkipStepButton.Text = _step == SetupStep.Account ? T("setup.skipnow") : T("setup.skipstep");
    }

    private void UpdateCounter()
    {
        var text = SetupText.T("setup.step", Math.Max(0, Index) + 1, Steps.Count);
        if (_work is not null)
        {
            var elapsed = DateTime.Now - _workStarted;
            text += $"   -   {(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}";
        }
        StepCounter.Text = text;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        Bar.Phase++;
        UpdateCounter();
    }

    private async void OnNext(object? sender, RoutedEventArgs e)
    {
        switch (_step)
        {
            case SetupStep.Welcome: Show(SetupStep.Game); break;
            case SetupStep.Game when await CheckGameBeforeLeaving(): Show(SetupStep.Launch); break;
            case SetupStep.Launch when CheckLaunch(): Show(SetupStep.Server); break;
            case SetupStep.Server when await CheckServerBeforeLeaving(): Show(Steps[Index + 1]); break;
            case SetupStep.Certificates when await CertificatesDone(): Show(SetupStep.Account); break;
            case SetupStep.Account:
                if (!_accountMade)
                    await CreateAccount();
                else
                    Show(SetupStep.Done);
                break;
            case SetupStep.Done:
                _finished = true;
                Close(true);
                break;
        }
    }

    private void OnBack(object? sender, RoutedEventArgs e)
    {
        var steps = Steps;
        if (Index > 0)
            Show(steps[Index - 1]);
    }

    private async void OnSkipStep(object? sender, RoutedEventArgs e)
    {
        switch (_step)
        {
            case SetupStep.Server:
                SkipServerCheck.IsChecked = true;
                OnServerChoice(null, new RoutedEventArgs());
                await CheckServerBeforeLeaving();
                Show(SetupStep.Done);
                break;
            case SetupStep.Certificates:
                Show(SetupStep.Account);
                break;
            case SetupStep.Account:
                Show(SetupStep.Done);
                break;
        }
    }

    private async void OnSkipSetup(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmWindow.Ask(this, T("setup.q.skip.title"), T("setup.q.skip"), T("setup.q.skip.yes"), T("setup.q.skip.no")))
            return;
        var result = _engine.Skip(_settings);
        if (!result.IsOk)
        {
            ShowResult(result);
            return;
        }
        _finished = true;
        Close(true);
    }

    // ---- status line ----------------------------------------------------------------------------------------------------------

    private static IBrush BrushFor(SetupStatus status) => status switch
    {
        SetupStatus.Ok => Good,
        SetupStatus.Failed => Bad,
        SetupStatus.Skipped => Muted,
        _ => Warn,
    };

    private static string Glyph(SetupStatus status) => status switch
    {
        SetupStatus.Ok => "✓ ",
        SetupStatus.Failed => "✗ ",
        SetupStatus.Skipped => "– ",
        _ => "! ",
    };

    private void ClearStatus()
    {
        _shown = null;
        StatusText.Inlines?.Clear();
        StatusText.Text = "";
        ToolTip.SetTip(StatusText, null);
    }

    /// <summary>The message in the status line, coloured by how it went, with the advice under it in the muted text colour.</summary>
    private void ShowResult(SetupResult result)
    {
        _shown = result;
        ShowStatus(Glyph(result.Status) + result.Message, BrushFor(result.Status), result.Advice, result.Status == SetupStatus.Failed ? Bad : Muted);
    }

    private void ShowStatus(string message, IBrush color, string? advice = null, IBrush? adviceColor = null)
    {
        StatusText.Text = null;
        StatusText.Inlines ??= new();
        StatusText.Inlines.Clear();
        StatusText.Inlines.Add(new Avalonia.Controls.Documents.Run(message) { Foreground = color });
        if (!string.IsNullOrEmpty(advice))
        {
            StatusText.Inlines.Add(new Avalonia.Controls.Documents.LineBreak());
            StatusText.Inlines.Add(new Avalonia.Controls.Documents.Run(advice) { Foreground = adviceColor ?? Muted });
        }
        ToolTip.SetTip(StatusText, string.IsNullOrEmpty(advice) ? message : message + "\n" + advice);
    }

    private static void Paint(TextBlock block, SetupResult? result, string label = "")
    {
        block.IsVisible = result is not null;
        if (result is null)
            return;
        block.Foreground = BrushFor(result.Status);
        block.Text = Glyph(result.Status) + label + result.Message + (result.Advice is { Length: > 0 } advice ? "\n" + advice : "");
    }

    /// <summary>Runs <paramref name="job"/> with the bar's glint travelling and a Cancel button; the page cannot be used meanwhile. Returns default when cancelled or failed.</summary>
    private async Task<TResult?> Work<TResult>(string text, Func<CancellationToken, Task<TResult>> job)
    {
        _work = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        SetBusy(true, text);
        try
        {
            return await job(_work.Token);
        }
        catch (OperationCanceledException)
        {
            ShowStatus(T("setup.cancelled"), Muted);
            return default;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ShowStatus("✗ " + SetupText.T("setup.wrong", e.Message), Bad);
            return default;
        }
        finally
        {
            var done = _work;
            _work = null;
            done?.Dispose();
            if (!_closing.IsCancellationRequested)
                SetBusy(false, null);
        }
    }

    private void SetBusy(bool busy, string? text)
    {
        if (busy)
        {
            _workStarted = DateTime.Now;
            Bar.Phase = 0;
            _ticker.Start();
        }
        else
        {
            _ticker.Stop();
        }
        Bar.Busy = busy;
        CancelButton.IsVisible = busy;
        foreach (var panel in new[] { WelcomePanel, GamePanel, LaunchPanel, ServerPanel, CertPanel, AccountPanel, DonePanel })
            panel.IsEnabled = !busy;
        BackButton.IsEnabled = !busy && Index > 0;
        NextButton.IsEnabled = !busy;
        SkipStepButton.IsEnabled = !busy;
        SkipSetupButton.IsEnabled = !busy;
        UpdateCounter();
        if (busy)
            ShowStatus(text ?? "", Normal);
    }

    private void OnCancelWork(object? sender, RoutedEventArgs e) => _work?.Cancel();

    private async Task<string?> PickFolder(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    // ---- game folder ----------------------------------------------------------------------------------------------------------

    private void EnterGame()
    {
        GameDirBox.Text = _state.GameDir;
        CandidatesPanel.IsVisible = _state.Results.TryGetValue(SetupStep.Game, out var r) && r.Status == SetupStatus.NeedsChoice;
        if (_state.Results.TryGetValue(SetupStep.Game, out var shown))
            ShowResult(shown);
        else if (_state.GameDir.Length == 0)
            _ = FindGame();
        else
            _ = CheckTypedGame();
    }

    private async void OnFindGame(object? sender, RoutedEventArgs e)
    {
        _state.GameDir = "";
        _state.Game = null;
        _state.GamePicked = false;
        GameDirBox.Text = "";
        await FindGame();
    }

    private async Task FindGame()
    {
        var result = await Work(T("setup.work.find"), ct => _engine.FindGameAsync(_state, ct));
        if (result is not null)
            await HandleGame(result);
    }

    private async void OnBrowseGame(object? sender, RoutedEventArgs e)
    {
        if (await PickFolder(T("setup.pick.game")) is not { } path)
            return;
        GameDirBox.Text = path;
        await CheckTypedGame();
    }

    private async Task CheckTypedGame()
    {
        var path = (GameDirBox.Text ?? "").Trim();
        if (path.Length == 0)
        {
            await FindGame();
            return;
        }
        var result = await Work(T("setup.work.folder"), ct => Task.Run(() => _engine.CheckGameFolder(_state, path), ct));
        if (result is not null)
            await HandleGame(result);
    }

    private async void OnUseCandidate(object? sender, RoutedEventArgs e)
    {
        if (CandidatesList.SelectedItem is not string folder)
            return;
        GameDirBox.Text = folder;
        await CheckTypedGame();
    }

    private async Task HandleGame(SetupResult<GameCheck> result)
    {
        _state.Record(SetupStep.Game, result);
        if (_state.Game is not null)
            GameDirBox.Text = _state.GameDir;
        CandidatesPanel.IsVisible = result.Status == SetupStatus.NeedsChoice;
        if (result.Status == SetupStatus.NeedsChoice)
        {
            CandidatesList.ItemsSource = result.Value!.Candidates;
            CandidatesList.SelectedIndex = 0;
        }
        ShowResult(result);
        if (result is not { Status: SetupStatus.NeedsConfirmation, Value: { Game: { } game } check })
            return;

        if (check.UntestedBuild >= 0)
        {
            if (await UntestedWindow.Ask(this, _engine.Services.Catalog, game.Dir, check.UntestedBuild))
                await HandleGame(_engine.CheckGameFolder(_state, game.Dir));
        }
        else if (await ConfirmWindow.Ask(this, T("setup.sel.title"), check.Question ?? result.Message, T("setup.sel.use"), T("setup.sel.other")))
        {
            await HandleGame(_engine.AcceptGameFolder(_state, game));
        }
    }

    private async Task<bool> CheckGameBeforeLeaving()
    {
        if (_state.Game is null || (GameDirBox.Text ?? "").Trim() != _state.GameDir)
            await CheckTypedGame();
        if (_state.Game is not null)
            return true;
        if (_state.Results.TryGetValue(SetupStep.Game, out var last) && last.Status == SetupStatus.Failed)
            return false;
        ShowStatus("! " + T("setup.choosefirst"), Warn);
        return false;
    }

    // ---- how to start the game ------------------------------------------------------------------------------------------------

    private void EnterLaunch()
    {
        var entries = RunnerPreset.All().Select(p => new PresetEntry(p, p.Name == RunnerPreset.Custom ? null : _engine.CheckCommand(p.Command, p.Environment, _state.Game))).ToList();
        _loading = true;
        PresetBox.ItemsSource = entries;
        CommandBox.Text = _state.LaunchCommand;
        EnvBox.Text = RunnerPreset.FormatEnvironment(_state.LaunchEnvironment);
        PresetEntry? selected;
        // macOS: an empty command is the native Mac client and is the default; only a Windows client (Wow.exe) wants a runner
        var nativeMac = OperatingSystem.IsMacOS() && _state.Game?.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) != true;
        if (_state.Results.ContainsKey(SetupStep.Launch) || _state.LaunchCommand.Length > 0)
        {
            selected = entries.FirstOrDefault(p => p.Preset.Command.Length > 0 && p.Preset.Command == _state.LaunchCommand)
                ?? (nativeMac && _state.LaunchCommand.Length == 0 ? entries[0] : entries.Last());
        }
        else
        {
            // the first ready-made command whose program exists here; the plain "run directly" entry comes first and is the fallback
            // (the same rule as RunnerPreset.FirstReady, which PLAY uses when no command was ever chosen)
            selected = nativeMac ? entries[0] : entries.Skip(1).FirstOrDefault(p => RunnerPreset.IsReady(p.Check) && p.Preset.Command.Length > 0) ?? entries[0];
            CommandBox.Text = selected.Preset.Command;
            EnvBox.Text = RunnerPreset.FormatEnvironment(selected.Preset.Environment);
        }
        PresetBox.SelectedItem = selected;
        _loading = false;
        if (_state.Results.TryGetValue(SetupStep.Launch, out var shown))
            ShowResult(shown);
        else
            ShowPresetHint(selected, entries);
    }

    /// <summary>Which ready-made commands found their program on this PC, in the status line until a check replaces it.</summary>
    private void ShowPresetHint(PresetEntry? selected, IReadOnlyList<PresetEntry> entries)
    {
        var found = entries.Where(p => p.Check?.Status == SetupStatus.Ok && p.Preset.Command.Length > 0).Select(p => p.Preset.Name).ToList();
        var suggestion = OperatingSystem.IsMacOS() && selected?.Preset.Name == RunnerPreset.MacNative
            ? T("setup.launch.native")
            : found.Count > 0
                ? SetupText.T("setup.launch.found", string.Join(", ", found))
                : OperatingSystem.IsWindows()
                    ? T("setup.launch.windows")
                    : T("setup.launch.nonefound");
        var detail = selected?.Check is { } check && selected.Preset.Command.Length > 0 ? $"{selected.Preset.Name}: {check.Message}" : null;
        _shown = null;
        ShowStatus(suggestion, Muted, detail, Muted);
    }

    private void OnPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || PresetBox.SelectedItem is not PresetEntry entry)
            return;
        if (entry.Preset.Name != RunnerPreset.Custom)
        {
            CommandBox.Text = entry.Preset.Command;
            EnvBox.Text = RunnerPreset.FormatEnvironment(entry.Preset.Environment);
        }
        ShowPresetHint(entry, (IReadOnlyList<PresetEntry>)PresetBox.ItemsSource!);
    }

    private bool CheckLaunch()
    {
        _state.LaunchCommand = (CommandBox.Text ?? "").Trim();
        _state.LaunchEnvironment = RunnerPreset.ParseEnvironment(EnvBox.Text ?? "");
        var result = _engine.ChooseLaunchCommand(_state);
        _shown = result;
        var advice = result.Value is { CommandLine.Count: > 0 } check
            ? SetupText.T("setup.launch.wouldrun", string.Join(' ', check.CommandLine.Select(Quote)))
            : result.Advice;
        ShowStatus(Glyph(result.Status) + result.Message, BrushFor(result.Status), advice, result.Status == SetupStatus.Failed ? Bad : Muted);
        return result.CanContinue;
    }

    private void OnCheckCommand(object? sender, RoutedEventArgs e) => CheckLaunch();

    private static string Quote(string word) => word.Length == 0 || word.Any(char.IsWhiteSpace) ? $"\"{word}\"" : word;

    // ---- server folder --------------------------------------------------------------------------------------------------------

    private void EnterServer()
    {
        SkipServerCheck.IsChecked = _state.SkipServer;
        // a launcher inside the package: its own server folder, so the player has nothing to look for
        if (string.IsNullOrWhiteSpace(_state.Server.ServerDir) && ServerSettings.SiblingServerDir(Environment.ProcessPath) is { } beside)
            _state.Server.ServerDir = beside;
        ServerDirBox.Text = _state.Server.ServerDir;
        OnServerChoice(null, new RoutedEventArgs());
        // coming back to the step: only a result that let the player go on is shown again; a failure from an install that was not finished is stale
        if (_state.Results.TryGetValue(SetupStep.Server, out var shown) && shown.Status is SetupStatus.Ok or SetupStatus.Skipped)
        {
            ShowResult(shown);
            ShowServerFound(shown as SetupResult<ServerFolderReport>);
        }
        else
            ServerFound.Text = "";
    }

    private void OnServerChoice(object? sender, RoutedEventArgs e)
    {
        var own = SkipServerCheck.IsChecked != true;
        _state.SkipServer = !own;
        ServerFolderRow.IsEnabled = own;
        ServerFolderRow.Opacity = own ? 1 : 0.45;
        if (!own)
        {
            ServerFound.Text = "";
            ClearStatus();
        }
        UpdateStepChrome();
    }

    private async void OnBrowseServer(object? sender, RoutedEventArgs e)
    {
        if (await PickFolder(T("setup.pick.server")) is not { } path)
            return;
        ServerDirBox.Text = path;
        await CheckServerBeforeLeaving();
    }

    private void OnGetServer(object? sender, RoutedEventArgs e)
    {
        var url = $"https://github.com/{ReleaseFeedClient.DefaultRepository}/releases/latest";
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowStatus("✗ " + SetupText.T("setup.logline", url, ex.Message), Bad);
        }
    }

    private async Task<bool> CheckServerBeforeLeaving()
    {
        _state.SkipServer = SkipServerCheck.IsChecked == true;
        // the folder the package was unpacked into (or one above it) is taken for its server folder
        var picked = (ServerDirBox.Text ?? "").Trim();
        var serverDir = ServerSettings.ServerFolderFrom(picked);
        if (serverDir != picked)
            ServerDirBox.Text = serverDir;
        _state.Server.ServerDir = serverDir;
        // an unpacked package that was never installed has only .conf.dist files: its own install makes the settings, database and certificate
        if (!_state.SkipServer
            && PackageCheck.FindRoot(serverDir, Path.GetDirectoryName(serverDir)) is { } root
            && PackageCheck.NeedsInstall(root)
            && await ConfirmWindow.Ask(this, T("setup.q.install.title"), T("setup.q.install"), T("setup.q.continue"), T("setup.q.notnow"))
            && !await InstallOffer.RefusedAsync(this, root))
        {
            var (installed, account) = await InstallWindow.OpenWithAccount(this, _settings, root, fromWelcome: false);
            _installMadeCertificates |= installed;
            _installMadeAccount |= account;
        }
        var result = await Work(T("setup.work.server"), ct => Task.Run(() => _engine.ConfigureServer(_state), ct));
        if (result is null)
            return false;
        ShowResult(result);
        ShowServerFound(result);
        return result.CanContinue;
    }

    private void ShowServerFound(SetupResult<ServerFolderReport>? result)
    {
        if (result?.Value is not { } report)
        {
            ServerFound.Text = "";
            return;
        }
        static string Line(bool found, string name) => $"{(found ? "✓" : "✗")} {name}";
        var settings = _state.Server;
        ServerFound.Text = string.Join("   ",
            Line(report.LoginBinary, Path.GetFileName(settings.LoginBinary)),
            Line(report.WorldBinary, Path.GetFileName(settings.WorldBinary)),
            Line(report.LoginConf, settings.LoginConf),
            Line(report.WorldConf, settings.WorldConf)) + "\n" +
            SetupText.T("setup.server.ports", report.Ports.Login, report.Ports.Rest, report.Ports.World);
    }

    // ---- certificates and hosts -----------------------------------------------------------------------------------------------

    private void EnterCertificates()
    {
        PortalBox.Text = _state.Portal;
        _state.Results.TryGetValue(SetupStep.Certificates, out var certs);
        Paint(CertResult, certs, T("setup.certs.certs"));
        Paint(HostsResultText, _hosts, T("setup.certs.hosts"));
        CopyLineButton.IsVisible = _hosts is { IsOk: false, Value.Line.Length: > 0 };
    }

    private async void OnSetUpCertificates(object? sender, RoutedEventArgs e) => await SetUpCertificates();

    /// <summary>Explains, asks, then makes the certificates and the hosts line. True when both worked or only warned.</summary>
    private async Task<bool> SetUpCertificates()
    {
        _state.Portal = (PortalBox.Text ?? "").Trim().ToLowerInvariant();
        var services = _engine.Services;
        var question = SetupText.T("setup.q.certs", _state.EffectiveCertsDir, services.Trust.Description, _state.Address, _state.Portal, services.Hosts.Path);
        if (!await ConfirmWindow.Ask(this, T("setup.q.certs.title"), question, T("setup.q.continue"), T("setup.q.notnow")))
            return false;

        var certs = await Work(T("setup.work.certs"), ct => _engine.EnsureCertificatesAsync(_state, replaceUnusable: false, ct));
        if (certs is null)
            return false;
        if (certs.Status == SetupStatus.NeedsConfirmation)
        {
            Paint(CertResult, certs, T("setup.certs.certs"));
            if (!await ConfirmWindow.Ask(this, T("setup.q.replace.title"), $"{certs.Message}\n\n{certs.Advice}", T("setup.q.replace.yes"), T("setup.q.replace.no")))
                return false;
            certs = await Work(T("setup.work.certs2"), ct => _engine.EnsureCertificatesAsync(_state, replaceUnusable: true, ct));
            if (certs is null)
                return false;
        }
        Paint(CertResult, certs, T("setup.certs.certs"));

        _hosts = await Work(T("setup.work.hosts"), ct => _engine.EnsureHostsAsync(_state, ct));
        Paint(HostsResultText, _hosts, T("setup.certs.hosts"));
        CopyLineButton.IsVisible = _hosts is { IsOk: false, Value.Line.Length: > 0 };
        ClearStatus();
        return certs.CanContinue && _hosts is { CanContinue: true };
    }

    private async void OnCopyHostsLine(object? sender, RoutedEventArgs e)
    {
        if (_hosts?.Value?.Line is { Length: > 0 } line && GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(line);
            ShowStatus("✓ " + T("setup.certs.copied"), Good);
        }
    }

    private async Task<bool> CertificatesDone()
    {
        _state.Portal = (PortalBox.Text ?? "").Trim().ToLowerInvariant();
        if (_state.Results.TryGetValue(SetupStep.Certificates, out var certs) && certs.CanContinue && _hosts is { CanContinue: true })
            return true;
        return await SetUpCertificates();
    }

    // ---- account --------------------------------------------------------------------------------------------------------------

    private async void EnterAccount()
    {
        UpdateStepChrome();
        await RefreshServerState();
        // a failed attempt from an earlier visit (the server could not be typed into) is stale once the player comes back
        if (_state.Results.GetValueOrDefault(SetupStep.Account) is { CanContinue: true } shown)
            ShowResult(shown);
    }

    private async Task RefreshServerState()
    {
        var state = await Work(T("setup.work.look"), ct => Task.Run(() => _engine.CheckServerRunning(_state), ct));
        if (state is null)
            return;
        StartServerButton.IsVisible = state.Status != SetupStatus.Ok;
        ShowResult(state);
    }

    private async void OnStartServer(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmWindow.Ask(this, T("setup.q.start.title"), SetupText.T("setup.q.start", _state.Server.ServerDir), T("setup.q.start.yes"), T("setup.q.notnow")))
            return;
        var progress = new Progress<string>(line => ShowStatus(line, Normal));
        var result = await Work(T("setup.work.start"), ct => _engine.StartServerAsync(_state, progress, ct));
        await RefreshServerState();
        if (result is not null)
            ShowResult(result);
    }

    /// <summary>Makes the account through the running server (the Next button of this step, as the original's "Create account").</summary>
    private async Task CreateAccount()
    {
        var name = (AccountNameBox.Text ?? "").Trim();
        var password = PasswordBox.Text ?? "";
        if (password != (PasswordAgainBox.Text ?? ""))
        {
            ShowResult(new SetupResult(SetupStatus.Failed, T("setup.account.differ")));
            return;
        }
        var result = await Work(T("setup.work.account"), ct => _engine.CreateAccountAsync(_state, name, password, ct));
        if (result is null)
            return;
        ShowResult(result);
        if (result.Status is SetupStatus.Ok or SetupStatus.Warning)
        {
            _accountMade = true;
            PasswordBox.Text = PasswordAgainBox.Text = "";
            UpdateStepChrome();
        }
    }

    // ---- done -----------------------------------------------------------------------------------------------------------------

    private void EnterDone()
    {
        var summary = _engine.Summary(_state, _settings);
        DoneText.Text = T(summary.IsOk ? "setup.done.ok" : "setup.done.fail");
        SummaryText.Text = string.Join("\n", summary.Value ?? []);
        NextButton.IsEnabled = summary.IsOk;
        if (summary.IsOk)
            ShowStatus("✓ " + T("setup.done.next"), Good);
        else
            ShowResult(summary);
    }
}
