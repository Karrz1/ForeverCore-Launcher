using System.Diagnostics;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Play;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.App.Setup;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.App.Tabs;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Game;
using WowForeverLauncher.Core.Keys;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Net;
using WowForeverLauncher.Core.News;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Main;

/// <summary>
/// The launcher's main window, laid out at the original's coordinates: header (logo, EN/RU, minimize, close), the left column of tabs, the
/// content panel, the right column (REALM STATUS, SERVER, AI BOTS) and the bottom bar (status line, PLAY NOW, version line).
/// NEWS and PATCH NOTES show the project's GitHub releases (cached on disk); the other tabs are filled through <see cref="SetTabContent"/>.
/// </summary>
public sealed partial class MainWindow : ForeverWindow
{
    /// <summary>Size of the tab body in design units: the dark area of the content panel below its framed header.</summary>
    public const double TabBodyWidth = 420, TabBodyHeight = 354;

    /// <summary>How much a page is scaled up in the page panel (PageBox 661 x 492, Uniform).</summary>
    private const double PageScale = 492 / TabBodyHeight;

    private static readonly string[] TabKeys = ["tab.news", "tab.notes", "tab.server", "tab.settings", "tab.ai"];
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly Color MessageGreen = Color.FromRgb(111, 207, 134);

    private readonly LauncherSettings _settings;
    private readonly string _configDir = Path.GetDirectoryName(LauncherSettings.DefaultPath)!;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromMilliseconds(2500) };
    private readonly DispatcherTimer _aiTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly DispatcherTimer _reapTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly TabButton[] _tabButtons;
    private readonly ContentControl[] _hosts;
    private readonly StackPanel _journal = new() { Spacing = 5, Margin = new Thickness(4, 2, 8, 5) };
    private readonly AiBotsTab _ai;
    private readonly SettingsTab _settingsTab;
    private readonly AiBotsServices? _aiServices;
    private readonly ReleaseFeedClient _feed;
    private string? _installedVersion;   // changes when the package update ran
    private readonly bool _serverWithoutVersion;

    private TabId _tab = TabId.News;
    private ReleaseNews? _news;
    private string? _latestVersion;
    private bool _releaseCheckOk;       // the newest release was read this start (no _latestVersion and no _selfUpdate then means: up to date)
    private string _newestTag = "";
    // what the first start took over from ForeverLauncher ("2 server(s) from ForeverLauncher"): the first status line says so for a while
    private readonly string? _foreverNote;
    private readonly LegacyImportResult? _legacyImport;

    // read when it is shown: the language is chosen after the import ran
    private string? ImportNote => _foreverNote
        ?? (_legacyImport is { } legacy ? MainStrings.T(legacy.Servers > 0 ? "import.legacy.servers" : "import.legacy", legacy.Servers) : null);
    private readonly DateTime _importUntil = DateTime.Now.AddSeconds(20);

    private int _loginMs = -1, _worldMs = -1;
    private bool _probing, _aiLooking, _loading;
    private LampKind _statusKind = LampKind.Amber;
    private string _statusText = Localizer.Current.T("status.checking");
    private string _messageText = Localizer.Current.T("msg.keepopen");
    private Color _messageColor = MessageGreen;

    // the game session
    private CancellationTokenSource? _session;
    private string _gameError = "", _patchLine = "", _patchKey = "";
    private bool _keyApplied, _trayDone, _hiddenToTray, _closeConfirmed;
    private TrayIcon? _tray;

    // the AI BOTS box
    private AiChoice _aiChoice = new();
    private bool _aiRunning;
    private AiOther? _aiOther;
    private bool _aiRemoteDown;

    /// <summary>The launcher settings the window works on. Tabs change them and call <see cref="SettingsChanged"/> or <see cref="SaveSettings"/>.</summary>
    public LauncherSettings Settings => _settings;

    /// <summary>The selected tab.</summary>
    public TabId CurrentTab => _tab;

    /// <summary>Raised when another tab was selected.</summary>
    public event Action<TabId>? TabSelected;

    public MainWindow()
    {
        // before the settings are read: either one writes them the first time (ForeverLauncher's servers, or the earlier launcher's config folder)
        WowForeverLauncher.Core.Server.ServerControllerBase.Trace = Log;
        _foreverNote = ForeverImport.Run();
        if (_foreverNote is null)
            _legacyImport = LegacyLauncherImport.Run();
        _settings = LauncherSettings.Load();
        IsFriendMode = FriendMode.IsOn(AppContext.BaseDirectory, WowForeverLauncher.App.Server.ServerSession.Settings);
        SkinPalette.Set(_settings.Look);
        // still on slow PCs unless the player chose (Settings, Moving background)
        ElfClock.SetStill(Motion.IsStill(_settings.MovingBackground, Environment.ProcessorCount, _settings.MovingBackground is null ? HardwareProbe.RamGb() : 0));
        var serverDir = SafeServerDir();
        Localizer.Current.SetLanguage(_settings.Language ?? Localizer.DetectLanguage(serverDir));
        // the server folder's package first, else the package the launcher itself sits in (a fresh install before the server is set up)
        _installedVersion = PackageVersion.Read(serverDir) ?? PackageVersion.Read(AppContext.BaseDirectory);
        // the start line names the program (assembly version 1.0.0.0 on every release); this one names the package and a stale copy of it
        Log($"Package: {_installedVersion ?? "none"}");
        if (OtherLauncherNote() is { } copy)
            Log(copy.Replace('\n', ' '));
        // a server that runs but has no version.json (built from source, or a copied folder): told as such, not as "not installed"
        _serverWithoutVersion = _installedVersion is null && serverDir is { Length: > 0 }
            && File.Exists(Path.Combine(serverDir, WowForeverLauncher.Core.Config.ServerLayout.WorldserverConfName));
        // the player's settings file: filled with every setting players change (commented out) when it is missing or the old stub
        if (serverDir is { Length: > 0 } && Directory.Exists(serverDir))
            WowForeverLauncher.Core.Config.LocalSettingsTemplate.EnsureFile(new WowForeverLauncher.Core.Config.ServerLayout(serverDir));
        _feed = new ReleaseFeedClient(Http, _configDir);
        _news = _feed.LoadCache();

        InitializeComponent();
        SceneLights.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
        SceneLights.RenderTransform = new ScaleTransform(0.78, 0.78);
        Canvas.SetTop(SceneLights, 38.5);
        FontFamily = SkinFonts.Ui;
        Title = Localizer.Current.T("app");

        _tabButtons = [TabNews, TabNotes, TabServer, TabSettings, TabAi];
        _hosts = [HostNews, HostNotes, HostServer, HostSettings, HostAi];
        for (var i = 0; i < _tabButtons.Length; i++)
        {
            var tab = (TabId)i;
            _tabButtons[i].Click += (_, _) => SelectTab(tab);
        }
        NavHome.Click += (_, _) => ShowHome();
        PageClose.Text = "\u00D7";
        PageClose.Click += (_, _) => ShowHome();
        NavMulti.Click += (_, _) => ShowMultiplayer();
        ReadNews.Click += (_, _) => SelectTab(TabId.News);
        PlayGear.Click += (_, _) => OpenPlayOptions();
        RealmToggle.Click += (_, _) =>
        {
            _settings.RealmExpanded = !_settings.RealmExpanded;
            SaveSettings();
            ApplyRealmExpanded();
        };
        MultiJoin.Click += async (_, _) =>
        {
            if (ServerTabContent is { } tab)
                await tab.JoinFromMenuAsync();
        };
        MultiHost.Click += async (_, _) =>
        {
            if (ServerTabContent is { } tab)
                await tab.HostFromMenuAsync();
        };
        AiHit.Focusable = true;
        AiHit.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                SelectTab(TabId.Ai);
            }
        };
        AiHit.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
                SelectTab(TabId.Ai);
        };

        HostNews.Content = new ScrollViewer { Content = _journal, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        HostNotes.Content = CreateNotesPage();
        var serverTab = new WowForeverLauncher.App.Tabs.ServerTab(this);
        serverTab.Message += ShowTabMessage;
        HostServer.Content = serverTab;
        _settingsTab = new SettingsTab(this);
        SetTabContent(TabId.Settings, _settingsTab);
        _ai = new AiBotsTab(_settings);
        SetTabContent(TabId.Ai, _ai);
        try
        {
            _aiServices = AiBotsServices.Create(BotPaths.Default(_settings), new PortBotServerState("127.0.0.1", _settings.Current.WorldPort));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }

        UpdateButton.Click += async (_, _) => await UpdateClickedAsync();
        PlayButton.Click += async (_, _) => await PlayAsync();
        RealmStart.Click += async (_, _) => await RealmStartClickAsync();
        // the launcher's own config folder, else the package's (config\ or repack\ beside the program), else our server's invite:
        // the card is always there (the launcher design)
        var discord = DiscordCard.ReadLink(Path.Combine(_configDir, "discord-link.txt"))
            ?? DiscordCard.ReadLink(Path.Combine(AppContext.BaseDirectory, "config", "discord-link.txt"))
            ?? DiscordCard.ReadLink(Path.Combine(AppContext.BaseDirectory, "repack", "discord-link.txt"))
            ?? DefaultDiscordLink;
        {
            DiscordRow.IsVisible = true;
            DiscordRow.Focusable = true;
            DiscordRow.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Space)
                {
                    e.Handled = true;
                    OpenLink(discord);
                }
            };
            DiscordRow.PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton == MouseButton.Left)
                    OpenLink(discord);
            };
        }
        BuildRaidHome();
        if (IsFriendMode)
            ApplyFriendMode();
        ElfPage.GlassCombo(ServerBox);   // the realm picker in the glass look, not the original brown and gold
        ServerBox.SelectionChanged += OnServerChanged;
        FillServers();

        _statusTimer.Tick += async (_, _) =>
        {
            await CheckLauncherReplacedAsync();
            await RefreshStatusAsync();
        };
        _aiTimer.Tick += async (_, _) => await LookAiAsync();
        _reapTimer.Tick += (_, _) => ChildSubreaper.ReapAdoptedZombies();

        Opened += OnOpened;
        Closing += OnClosing;
        Closed += (_, _) => Shutdown();

        ApplyLanguage();
        ApplyNews();
        ApplyRealmExpanded();
        SelectTab(TabId.News);
        ShowHome();
    }

    /// <summary>The friend download (<see cref="FriendMode"/>): only what joining a friend's server needs is shown.</summary>
    public bool IsFriendMode { get; }

    /// <summary>
    /// Friend mode: the bots tab and box, Host for friends (quick tools and the Multiplayer page) go; the Server tab keeps Join a friend and
    /// the server list (<see cref="ServerTab"/>); the realm card has no Start server; a friend's server is picked over this PC's own.
    /// </summary>
    private void ApplyFriendMode()
    {
        TabAi.IsVisible = false;
        AiHit.IsVisible = false;
        _host.IsVisible = false;
        MultiHost.IsVisible = false;
        if (_settings.Current.IsLocal && _settings.Servers.FirstOrDefault(s => !s.IsLocal) is { } friend)
        {
            _settings.SelectedServer = friend.Name;
            SaveSettings();
        }
    }

    /// <summary>The WoW Forever Bots Discord invite (the package's repack\discord-link.txt), used when no link file is found.</summary>
    private const string DefaultDiscordLink = "https://discord.gg/7kJH4YyvZf";

    private static string? SafeServerDir()
    {
        try
        {
            return ServerSettings.Load().ServerDir;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static TextBox ReadOnlyBox() => new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Foreground = SkinPalette.Brush(SkinPalette.Txt),
        FontFamily = SkinFonts.Ui,
        FontSize = SkinFonts.Px(9.5),
        Padding = new Thickness(3, 2),
        Margin = new Thickness(6, 4, 6, 12),
        IsTabStop = false,
    };

    // ---- startup / shutdown ---------------------------------------------------------------------------------------------------

    private async void OnOpened(object? sender, EventArgs e)
    {
        // the window has been up a few seconds: this start got through the GPU setup, so the next one need not fall back to software
        if (OperatingSystem.IsWindows())
            Avalonia.Threading.DispatcherTimer.RunOnce(() => SafeRender.Started(Program.LogFolder), TimeSpan.FromSeconds(5));
        // before anything is set up: a temporary folder, a package that was not unpacked completely or a path the install refuses is said once, plainly
        if (await PackageProblemAsync())
            return;
        _installRoot = InstallOffer.PendingRoot();
        _statusTimer.Start();
        _aiTimer.Start();
        _reapTimer.Start();
        await RefreshStatusAsync();
        _ = LookAiAsync();
        if (_settings.CheckForUpdates)
            _ = CheckReleasesAsync();
        if (Program.StartTab is { } startTab)
            SelectTab(startTab);
        StartGameSearch();
        try
        {
            // before any server start: the old bot numbers become the plain Bots lines, a small PC gets Low (BotStartup)
            await Task.Run(() => BotStartup.OnLauncherStart(_settings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log($"Bot count check at start: {ex.Message}");
        }
        HealLaunchPreset();
        await HelpBeforeStartAsync();
        // an update by an older launcher can leave the server stopped, or running its old program and old game builds: put that right first
        if (!await HealPackageAsync())
            _ = _settingsTab.AutoStartServerAsync();
        if (Program.OpenSetup)
            await RunSetupAsync();
        else if (!_settings.SetupDone && !Program.AutoPlay)
            await RunFirstRunAsync();
        if (Program.AutoPlay)
            await PlayAsync();
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || (_session is null && !_ai.IsBusy))
            return;
        e.Cancel = true;
        if (!IsVisible)
            ShowFromTray();
        if (_session is not null && !await AskAsync(Localizer.Current.T("ask.closegame")))
            return;
        // an AI bots download is running: closing stops it (what is downloaded so far is kept)
        if (!await _ai.ConfirmClosingAsync())
            return;
        _closeConfirmed = true;
        Close();
    }

    private void Shutdown()
    {
        SaveSettings();
        _statusTimer.Stop();
        _aiTimer.Stop();
        _reapTimer.Stop();
        _session?.Cancel();
        PlaySession.Tunnel.Stop();
        PlaySession.Relay.Stop();
        _ai.Dispose();
        // the Ollama the launcher started goes with it unless bot chat still needs it (at most a few seconds)
        if (_aiServices is { } botServices)
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                Task.Run(() => botServices.StopOllamaOnExitAsync(limit.Token)).Wait(TimeSpan.FromSeconds(6));
            }
            catch (Exception e) when (e is AggregateException or OperationCanceledException)
            {
            }
        }
        if (_tray is not null)
            _tray.IsVisible = false;
    }

    // ---- tabs -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Puts <paramref name="content"/> in the body of <paramref name="tab"/> (a <see cref="TabBodyWidth"/> x <see cref="TabBodyHeight"/> area at
    /// design scale), replacing what was there; null leaves the tab empty. When the control implements <see cref="ITabContent"/> the window
    /// calls it on tab changes, language changes and settings changes. NEWS and PATCH NOTES hold the release text boxes until replaced.
    /// </summary>
    public void SetTabContent(TabId tab, Control? content)
    {
        var host = _hosts[(int)tab];
        (host.Content as ITabContent)?.OnTabSelected(false);
        host.Content = content;
        (content as ITabContent)?.OnTabSelected(tab == _tab);
    }

    public Control? GetTabContent(TabId tab) => _hosts[(int)tab].Content as Control;

    public void SelectTab(TabId tab)
    {
        var changed = tab != _tab;
        _tab = tab;
        for (var i = 0; i < _hosts.Length; i++)
        {
            var on = i == (int)tab;
            _tabButtons[i].IsSelected = on;
            if (_hosts[i].IsVisible != on)
            {
                _hosts[i].IsVisible = on;
                if (_hosts[i].Content is ITabContent content)
                    content.OnTabSelected(on);
            }
        }
        ContentTitle.Text = TabName(tab);
        PagePanel.Motif = tab switch
        {
            TabId.Server => RaidMotif.Forge,
            TabId.Settings => RaidMotif.Workshop,
            TabId.Notes => RaidMotif.Archive,
            TabId.Ai => RaidMotif.Constructs,
            _ => RaidMotif.Chronicle,
        };
        PagePanel.InvalidateVisual();
        ShowPage(multiplayer: false);
        if (_hosts[(int)tab].Content is Control page)
            ElfPage.Restyle(page, PageScale);
        if (changed)
            TabSelected?.Invoke(tab);
    }

    private static string TabName(TabId tab) => Localizer.Current.T(TabKeys[(int)tab]);

    // ---- the realm card's fold and the play options (the launcher design) ---------------------------------------------------------------

    /// <summary>Folds the realm card to its title row or opens it again (remembered in the settings).</summary>
    private void ApplyRealmExpanded()
    {
        var open = _settings.RealmExpanded;
        SetRealmCardLayout(open);
        RealmToggle.Text = open ? "\u2212" : "+";
        foreach (var part in new Control[] { StatusLamp, StatusText, ServerBox, RealmRule, LoginLabel, LoginLamp, LoginMs, WorldLabel, WorldLamp, WorldMs })
            part.IsVisible = open;
        Recompute();
    }

    private string _noteText = "";
    private DateTime _noteUntil;
    private bool _checkingReleases;

    /// <summary>A short line for the bottom bar (the answer of Check for updates), shown for 8 seconds.</summary>
    private void ShowNote(string text)
    {
        _noteText = text;
        _noteUntil = DateTime.Now.AddSeconds(8);
        Recompute();
    }

    /// <summary>The gear beside PLAY: Check for updates, Game files, Supported client builds.</summary>
    private void OpenPlayOptions()
    {
        var l = Localizer.Current;
        MenuItem Item(string text, Action act, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled, Foreground = Brushes.White, FontFamily = SkinFonts.Ui };
            item.Click += (_, _) => act();
            return item;
        }
        var menu = new ContextMenu
        {
            Background = SkinPalette.Brush(Color.FromRgb(27, 27, 34)),
            BorderBrush = SkinPalette.Brush(NightElfArt.Rim),
            Foreground = Brushes.White,
            Placement = PlacementMode.TopEdgeAlignedRight,
            ItemsSource = new[]
            {
                Item(_checkingReleases ? l.T("play.checking") : l.T("play.check"), () => _ = CheckFromMenuAsync(), !_checkingReleases),
                Item(l.T("play.files"), () => _ = global::WowForeverLauncher.App.Settings.GameSettingsWindow.Open(this, _settings)),
                Item(l.T("play.builds"), () => _ = UntestedFromMenuAsync()),
            },
        };
        menu.Open(PlayGear);
    }

    // bnetserver and worldserver read the builds they let in (build_info rows, Realm.AlsoAcceptBuilds) only when they start: a running
    // server is restarted after the list changed, as from the Settings tab. Without it a build added here was never let in, and Play no
    // longer offered the restart either, because the build is on the list now (players: 71037, WOW51900309, 20 Nov 2026).
    private async Task UntestedFromMenuAsync()
    {
        if (await UntestedWindow.Show(this, _settings) && ServerTabContent is { } tab)
            await tab.RestartIfRunningAsync();
    }

    private async Task CheckFromMenuAsync()
    {
        if (_checkingReleases)
            return;
        _checkingReleases = true;
        var l = Localizer.Current;
        ShowNote(l.T("play.checking"));
        try
        {
            _releaseCheckOk = false;
            await CheckReleasesAsync();
            ShowNote(!_releaseCheckOk ? l.T("play.checkfail")
                : _latestVersion is not null ? l.T("version.new", _latestVersion)
                : l.T("play.uptodate"));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException)
        {
            ShowNote(l.T("play.checkfail"));
        }
        finally
        {
            _checkingReleases = false;
        }
    }

    // ---- home and pages (the ForeverCore layout) --------------------------------------------------------------------------------

    private bool _multiplayer;

    /// <summary>Home: the banner, News and the realm card; no page open.</summary>
    private void ShowHome()
    {
        PlacePlay(true);
        _multiplayer = false;
        PagePanel.IsVisible = ContentTitle.IsVisible = PageBox.IsVisible = MultiPage.IsVisible = PageClose.IsVisible = false;
        // Home draws its own cards over the scene (MainWindow.RaidHome)
        NewsCard.IsVisible = SceneLights.IsVisible = false;
        foreach (var button in _tabButtons)
            button.IsSelected = false;
        NavHome.IsSelected = true;
        NavMulti.IsSelected = false;
    }

    private void ShowMultiplayer()
    {
        ShowPage(multiplayer: true);
        foreach (var button in _tabButtons)
            button.IsSelected = false;
        ContentTitle.Text = Localizer.Current.T("nav.multi");
        PagePanel.Motif = RaidMotif.Party;
        PagePanel.InvalidateVisual();
        ShowHostState();
    }

    /// <summary>The line under Host for friends: whether friends can join this PC's server now.</summary>
    private void ShowHostState()
    {
        try
        {
            var state = WowForeverLauncher.Core.Hosting.HostingState.Load(WowForeverLauncher.Core.Hosting.HostingState.DefaultPath(LauncherSettings.DefaultPath));
            MultiHostState.Text = state.On ? Localizer.Current.T("set.host.on", state.ServerName) : Localizer.Current.T("set.host.off");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MultiHostState.Text = "";
        }
    }

    private void ShowPage(bool multiplayer)
    {
        PlacePlay(false);
        _multiplayer = multiplayer;
        NewsCard.IsVisible = SceneLights.IsVisible = false;
        PagePanel.IsVisible = ContentTitle.IsVisible = PageClose.IsVisible = true;
        PageBox.IsVisible = !multiplayer;
        MultiPage.IsVisible = multiplayer;
        if (multiplayer)
        {
            MultiPage.Measure(new Size(MultiPage.Width, double.PositiveInfinity));
            PagePanel.Height = Canvas.GetTop(MultiPage) - Canvas.GetTop(PagePanel) + MultiPage.DesiredSize.Height + 16;
        }
        else
            PagePanel.Height = _fullPageHeight;
        NavHome.IsSelected = false;
        NavMulti.IsSelected = multiplayer;
    }

    /// <summary>The News card of Home: each release's title and date in bold, its first lines under it.</summary>
    private void FillHomeNews()
    {
        HomeNewsList.Children.Clear();
        HomeNewsList.Orientation = Avalonia.Layout.Orientation.Horizontal;
        HomeNewsList.Spacing = 12;
        var entries = _news?.Entries;
        if (entries is null || entries.Count == 0)
        {
            HomeNewsList.Children.Add(new TextBlock { Text = Localizer.Current.T("news.empty"), Foreground = SkinPalette.Brush(Color.FromRgb(169, 162, 188)), FontSize = 12 });
            return;
        }
        foreach (var entry in entries.Take(3))
        {
            var item = new StackPanel { Spacing = 2 };
            item.Children.Add(new TextBlock
            {
                Text = entry.Date.Length > 0 ? entry.Title + "  \u00B7  " + entry.Date : entry.Title,
                FontWeight = FontWeight.Bold,
                FontSize = 12.5,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var summary = NewsSummary(entry);
            if (summary.Length > 0)
                item.Children.Add(new TextBlock
                {
                    Text = summary,
                    FontFamily = SkinFonts.Reading,
                    FontSize = FeedLayout.BodySize,
                    LineHeight = FeedLayout.LineHeight,
                    Foreground = SkinPalette.Brush(Color.FromRgb(184, 178, 202)),
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            HomeNewsList.Children.Add(new Border
            {
                Width = 328,
                Padding = new Thickness(14),
                Background = SkinPalette.Brush(Color.FromRgb(25, 28, 32)),
                BorderBrush = SkinPalette.Brush(NightElfArt.Rim),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Child = item,
            });
        }
    }

    private void ForEachTab(Action<ITabContent> action)
    {
        foreach (var host in _hosts)
        {
            if (host.Content is ITabContent content)
                action(content);
        }
    }

    // ---- settings -------------------------------------------------------------------------------------------------------------

    public void SaveSettings()
    {
        try
        {
            _settings.Save();
        }
        catch (IOException e)
        {
            Log($"Could not save the settings: {e.Message}");
        }
        catch (UnauthorizedAccessException e)
        {
            Log($"Could not save the settings: {e.Message}");
        }
    }

    /// <summary>Selects the look ("slate" = Universal, "nightelf" = Allure; anything else opens Universal) and remembers it.</summary>
    public void SetLook(string look)
    {
        SkinPalette.Set(look);
        StyleRealmHeading();
        // every open window repaints its art; text colours set when a control was made follow on the next start
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            foreach (var window in desktop.Windows)
                foreach (var visual in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window))
                    visual.InvalidateVisual();
        ElfPage.GlassCombo(ServerBox);
        FontFamily = SkinFonts.Ui;
        _settings.Look = SkinPalette.Name;
        SaveSettings();
    }

    /// <summary>The settings were changed from outside the window (setup wizard, join, a tab): refreshes the dropdown, the tabs and the status.</summary>
    public void SettingsChanged()
    {
        FillServers();
        ForEachTab(t => t.OnSettingsChanged());
        _ = RefreshStatusAsync();
    }

    public async Task RunFirstRunAsync()
    {
        SaveSettings();
        await WelcomeWindow.Open(this, _settings);
        RefreshInstallState();
        SettingsChanged();
    }

    public async Task RunSetupAsync()
    {
        SaveSettings();
        await SetupWizardWindow.Open(this, _settings);
        SettingsChanged();
    }

    private void FillServers()
    {
        _loading = true;
        // friend mode: this PC's own entry only while there is no friend's server to show
        var shown = IsFriendMode && _settings.Servers.Any(s => !s.IsLocal) ? _settings.Servers.Where(s => !s.IsLocal) : _settings.Servers;
        if (IsFriendMode && _settings.Current.IsLocal && shown.FirstOrDefault() is { IsLocal: false } friend)
            _settings.SelectedServer = friend.Name;
        ServerBox.ItemsSource = shown.Select(s => s.Name).ToList();
        ServerBox.SelectedItem = _settings.Current.Name;
        _loading = false;
    }

    private void OnServerChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || ServerBox.SelectedItem is not string name || name == _settings.Current.Name)
            return;
        _settings.SelectedServer = name;
        SaveSettings();
        ForEachTab(t => t.OnSettingsChanged());
        _loginMs = _worldMs = -1;
        _tunnelInfo = TunnelOf(_settings.Current);
        Recompute();
        _ = RefreshStatusAsync();
    }

    // ---- language -------------------------------------------------------------------------------------------------------------

    protected override void OnLanguageChanged()
    {
        _settings.Language = Localizer.Current.Language;
        SaveSettings();
        ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        var l = Localizer.Current;
        Title = l.T("app");
        TranslateRaidHome();
        TabNews.Text = TabName(TabId.News);
        TabNotes.Text = TabName(TabId.Notes);
        TabServer.Text = TabName(TabId.Server);
        TabSettings.Text = TabName(TabId.Settings);
        TabAi.Text = TabName(TabId.Ai);
        ContentTitle.Text = _multiplayer ? l.T("nav.multi") : TabName(_tab);
        NavHome.Text = l.T("nav.home");
        NavMulti.Text = l.T("nav.multi");
        FitTranslatedToolbar();
        NewsHead.Text = TabName(TabId.News);
        ReadNews.Text = l.T("news.read");
        DiscordTitle.Text = "DISCORD";
        DiscordSub.Text = RaidStrings.T("community");
        MultiJoinText.Text = l.T("multi.join");
        MultiHostText.Text = l.T("multi.host");
        _joinCardTitle.Text = l.T("btn.join");
        Avalonia.Automation.AutomationProperties.SetName(MultiJoin, _joinCardTitle.Text);
        _hostCardTitle.Text = l.T("btn.host");
        Avalonia.Automation.AutomationProperties.SetName(MultiHost, _hostCardTitle.Text);
        if (_multiplayer)
            ShowHostState();
        StatusTitle.Text = l.T("status.title").ToUpperInvariant();
        LoginLabel.Text = l.T("status.login");
        WorldLabel.Text = l.T("status.world");
        ServerTitle.Text = l.T("status.server");
        AiTitle.Text = l.T("ai.box").ToUpperInvariant();
        Discord.ApplyLanguage();
        ApplyNews();
        ForEachTab(t => t.OnLanguageChanged());
        Recompute();
    }

    // ---- news -----------------------------------------------------------------------------------------------------------------

    private void ApplyNews()
    {
        _journal.Children.Clear();
        if (_news?.Entries is { Count: > 0 } entries)
        {
            foreach (var entry in entries)
            {
                var card = new StackPanel { Spacing = 2 };
                if (!string.IsNullOrWhiteSpace(entry.Date))
                    card.Children.Add(new SelectableTextBlock { Text = entry.Date, FontSize = 8.5, Foreground = SkinPalette.Brush(NightElfArt.Accent) });
                var heading = new SelectableTextBlock
                {
                    Text = entry.Title,
                    FontSize = 11.5,
                    FontWeight = FontWeight.Bold,
                    Foreground = SkinPalette.Brush(NightElfArt.Letter),
                    TextWrapping = TextWrapping.Wrap,
                };
                Avalonia.Automation.AutomationProperties.SetHeadingLevel(heading, 1);
                card.Children.Add(heading);
                var summary = NewsSummary(entry);
                if (summary.Length > 0)
                    card.Children.Add(NewsBody(summary));
                _journal.Children.Add(new Border
                {
                    Padding = new Thickness(10, 6),
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    BorderBrush = SkinPalette.Brush(Color.Parse("#926B44")),
                    Background = SkinPalette.Brush(Color.Parse("#BC202127")),
                    Child = card,
                });
            }
        }
        else
            _journal.Children.Add(NewsBody(FeedLayout.Wrap(_news?.NewsText ?? Localizer.Current.T("news.empty"))));
        RefreshNotes();
        FillHomeNews();
    }

    /// <summary>A release's opening lines for News, without a first line that only repeats the title; where the feed gives only
    /// the title, the first paragraph of its notes.</summary>
    private static string NewsSummary(ReleaseEntry entry)
    {
        var summary = (entry.Summary ?? "").Trim().ReplaceLineEndings("\n");
        var lineEnd = summary.IndexOf('\n');
        var firstLine = lineEnd < 0 ? summary : summary[..lineEnd];
        if (string.Equals(firstLine.Trim().TrimStart('#').Trim().Trim('*').Trim(), entry.Title.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            summary = lineEnd < 0 ? "" : summary[(lineEnd + 1)..].TrimStart();
            if (summary.Length == 0)
            {
                var notes = (entry.Notes ?? "").Trim().ReplaceLineEndings("\n");
                var titleEnd = notes.IndexOf('\n');
                if (titleEnd > 0 && string.Equals(notes[..titleEnd].Trim(), firstLine.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    summary = notes[(titleEnd + 1)..].TrimStart();
                    var end = summary.IndexOf("\n\n", StringComparison.Ordinal);
                    if (end >= 0)
                        summary = summary[..end];
                }
            }
        }
        return FeedLayout.Wrap(summary);
    }

    private static SelectableTextBlock NewsBody(string text) => new()
    {
        Text = text,
        FontFamily = SkinFonts.Reading,
        FontSize = FeedLayout.BodySize,
        LineHeight = FeedLayout.LineHeight,
        Foreground = SkinPalette.Brush(Color.Parse("#D9D0C4")),
        TextWrapping = TextWrapping.Wrap,
    };

    private async Task CheckReleasesAsync()
    {
        try
        {
            var check = await _feed.CheckAsync(_installedVersion);
            if (check is null)
                return;
            if (check.News is not null)
            {
                _news = check.News;
                ApplyNews();
            }
            _latestVersion = check.NewerVersion ?? await CheckSelfUpdateAsync();
            _newestTag = check.LatestTag;
            _releaseCheckOk = true;
            Recompute();
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// The check again, right before the Update button answers "nothing to update": the check at start may be hours old, so a release
    /// that came out since was missed until the launcher was opened again (a player, 18 Nov). The installed version is read again too.
    /// </summary>
    public async Task RecheckReleasesAsync()
    {
        _installedVersion = PackageVersion.Read(SafeServerDir()) ?? PackageVersion.Read(AppContext.BaseDirectory) ?? _installedVersion;
        await CheckReleasesAsync();
    }

    /// <summary>
    /// The version the player has when the update check found nothing newer (the installed package, else the newest release the launcher
    /// program already is); null when there is something newer or the check did not run or failed.
    /// </summary>
    public string? NothingNewVersion =>
        _releaseCheckOk && _latestVersion is null && _selfUpdate is null ? (_installedVersion ?? (_newestTag.Length > 0 ? _newestTag : "?")) : null;

    private void OpenReleasePage()
    {
        var url = $"https://github.com/{_feed.Repository}/releases/latest";
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log($"Could not open {url}: {e.Message}");
        }
    }

    // ---- status ---------------------------------------------------------------------------------------------------------------

    private async Task RefreshStatusAsync()
    {
        // while the game plays the realm status keeps its last values: the server (often a friend's or a remote one) gets no
        // connect-and-close on its login and world ports every 2.5 s next to the game's own connection (a player's capture, 6 Dec 2026,
        // showed them beside a failed login), and the hosts check after a failed login probe waits for the game to close as its box does
        if (_probing || GameRunning)
            return;
        _probing = true;
        try
        {
            var server = _settings.Current;
            _tunnelInfo = TunnelOf(server);
            if (_tunnelInfo is { } tunnel)
            {
                // through a tunnel the host's own report, asked in the background (the original's TunnelJoin.Status)
                var ping = PlaySession.Tunnel.Status(tunnel.Endpoint, tunnel.Token);
                _loginMs = ping is not null && ping.Ports.TryGetValue(1119, out var loginOpen) && loginOpen ? ping.Milliseconds : -1;
                _worldMs = ping is not null && ping.Ports.TryGetValue(8085, out var worldOpen) && worldOpen ? ping.Milliseconds : -1;
            }
            else
            {
                // the login port is probed with the TLS handshake the game makes, so bnetserver does not log a failed handshake every 2.5 seconds
                var login = LoginPortProbe.MeasureAsync(server.Address, server.LoginPort);
                var world = PortProbe.MeasureAsync(server.Address, server.WorldPort, LoginPortProbe.ConnectTimeout);
                _loginMs = await login;
                _worldMs = await world;
            }
            try
            {
                await WatchBnetLogAsync(IsLocalServer(server), _loginMs >= 0);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ServerException)
            {
                Log($"Login log check: {e.Message}");
            }
        }
        finally
        {
            _probing = false;
        }
        Recompute();
    }

    private bool GameRunning => _session is not null;

    private async Task RealmStartClickAsync()
    {
        if (NeedsInstall)
        {
            await RunInstallAsync();
            return;
        }
        if (ServerTabContent is not { IsBusy: false } tab)
            return;
        if (_loginMs >= 0 || _worldMs >= 0)
            await tab.StopFromCardAsync();
        else
            await tab.StartFromCardAsync();
        Recompute();
    }

    /// <summary>Works out everything the window shows from the latest probes and the state of the game (the original's RefreshStatus).</summary>
    private void Recompute()
    {
        var l = Localizer.Current;
        var server = _settings.Current;
        var local = IsLocalServer(server);
        var tab = ServerTabContent;
        var busy = tab is { IsBusy: true };
        var up = _loginMs >= 0;
        var worldUp = _worldMs >= 0;
        var started = tab is { StartedServer: true };
        if (up && worldUp)
        {
            (_statusText, _statusKind) = (l.T("status.online"), LampKind.Green);
            tab?.NotifyOnline();
        }
        else if (up || worldUp || started)
            (_statusText, _statusKind) = (l.T("status.starting"), LampKind.Amber);
        else
            (_statusText, _statusKind) = (l.T("status.offline"), LampKind.Red);

        StatusText.Text = _statusText;
        _heroStatus.Text = _statusText;
        _heroLamp.Kind = _statusKind;
        StatusLamp.Kind = _statusKind;
        LoginLamp.Kind = up ? LampKind.Green : LampKind.Off;
        WorldLamp.Kind = worldUp ? LampKind.Green : LampKind.Off;
        LoginMs.Text = up ? l.T("status.ms", _loginMs) : l.T("status.noanswer");
        WorldMs.Text = worldUp ? l.T("status.ms", _worldMs) : l.T("status.noanswer");
        PortalText.Text = server.Portal;

        var running = GameRunning;
        PlayButton.IsEnabled = !running;
        PlayButton.Text = running ? l.T("btn.ingame") : l.Language == "en" ? "PLAY" : l.T("btn.play");
        PlayButton.Sub = running ? l.T("play.sub.running") : _statusKind == LampKind.Red ? l.T("play.sub.offline") : l.T("play.sub");

        if (busy)
            (_messageText, _messageColor) = (tab!.TaskText.Length > 0 ? tab.TaskText : l.T("task.running"), SkinPalette.Warn);
        else if (running)
            (_messageText, _messageColor) = _patchLine.Length > 0 ? (_patchLine, SkinPalette.Ok)
                : _untestedNote.Length > 0 ? (_untestedNote, SkinPalette.Warn)
                : _relayNote.Length > 0 ? (_relayNote, SkinPalette.Warn)
                : (l.T("msg.gamestarting"), SkinPalette.Ok);
        else if (_gameError.Length > 0)
            (_messageText, _messageColor) = (_gameError, SkinPalette.Bad);
        else if (_gameNotFound && GameFinders.Create(_settings).FindGameDir() is null)
            (_messageText, _messageColor) = (MainStrings.T("game.notfound"), SkinPalette.Warn);
        else if (_noteText.Length > 0 && DateTime.Now < _noteUntil)
            (_messageText, _messageColor) = (_noteText, Colors.White);
        else if (ImportNote is { } importNote && DateTime.Now < _importUntil)
            (_messageText, _messageColor) = (importNote, SkinPalette.Ok);
        else if (_hostsMissing is not null && local)
            (_messageText, _messageColor) = (MainStrings.T("hosts.missing.short", _hostsMissing), SkinPalette.Bad);
        else if (_statusKind == LampKind.Green)
            (_messageText, _messageColor) = (l.T("msg.ready"), SkinPalette.Ok);
        else if (_statusKind == LampKind.Amber)
            (_messageText, _messageColor) = (started ? l.T("msg.startingfirst") : l.T("msg.starting"), SkinPalette.Warn);
        else
            (_messageText, _messageColor) = (local ? l.T("msg.offline.local") : l.T("msg.offline.remote"), SkinPalette.Bad);
        Message.Text = _messageText;
        Message.Color = _messageColor;
        if (_statusKind == LampKind.Green && _messageText == l.T("msg.ready"))
            Message.Color = Color.Parse("#A0B3A6");
        if (InstallBlocksPlay)
        {
            Message.Text = MainStrings.T("install.msg");
            Message.Color = SkinPalette.Warn;
            StatusText.Text = MainStrings.T("install.status");
            StatusLamp.Kind = LampKind.Amber;
            PlayButton.IsEnabled = false;
            PlayButton.Sub = MainStrings.T("install.playsub");
        }

        VersionText.Text = _installedVersion is not null ? l.T("play.build", _installedVersion)
            : IsFriendMode ? MainStrings.T("friend.version")
            : l.T(_serverWithoutVersion ? "version.ownbuild" : "version.none");
        var update = _latestVersion is not null && _settings.CheckForUpdates;
        UpdateButton.ShowVersion(RaidStrings.T("update.available"), _latestVersion, update);
        Canvas.SetLeft(Message, 28);
        Message.Width = 770;
        // the realm card: Start server while this PC's own server is down, Stop server while it runs; when it can't, it says why
        RealmStart.IsVisible = _settings.RealmExpanded && !IsFriendMode;
        RealmStart.Text = up || worldUp ? l.T("btn.stop") : l.T("btn.start");
        var blockedBy = !local ? "realm.action.remote"
            : !HasOwnServer ? "realm.action.folder"
            : busy ? "realm.action.busy"
            : running ? "realm.action.game" : null;
        SetRealmActionAvailability(blockedBy is null ? null : RaidStrings.T(blockedBy));
        if (IsFriendMode && server.IsLocal)
        {
            // the friend download with no friend's server yet: PLAY opens Join a friend
            Message.Text = MainStrings.T("friend.msg");
            Message.Color = SkinPalette.Warn;
            PlayButton.Sub = MainStrings.T("friend.playsub");
        }
        if (InstallBlocksPlay)
        {
            // an unpacked package that was never installed, with its own server selected: the card's button installs it
            RealmStart.IsVisible = _settings.RealmExpanded;
            RealmStart.Text = MainStrings.T("install.button");
            SetRealmActionAvailability(null);
        }
        RefreshAiBox();
        UpdateTray();
    }

    // ---- the AI BOTS box --------------------------------------------------------------------------------------------------------

    private async Task LookAiAsync()
    {
        if (_aiLooking || _aiServices is null)
            return;
        _aiLooking = true;
        try
        {
            _aiChoice = AiChoiceStore.Load(_aiServices.Paths);
            var running = await _aiServices.Bridge.IsRunningAsync(CancellationToken.None);
            _aiRunning = running;
            _aiOther = running ? null : await _aiServices.Bridge.FindOtherAsync(CancellationToken.None);
            // another PC's Ollama that the saved choice relies on: the box turns red when it stops answering
            _aiRemoteDown = _aiChoice is { On: true, Service: AiService.Remote, RemoteUrl.Length: > 0 }
                && !await _aiServices.RemoteClient(_aiChoice.RemoteUrl).IsAnsweringAsync(TimeSpan.FromSeconds(3), CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or HttpRequestException)
        {
            _aiRunning = false;
            _aiOther = null;
            _aiRemoteDown = false;
        }
        finally
        {
            _aiLooking = false;
        }
        RefreshAiBox();
    }

    private void RefreshAiBox()
    {
        var view = AiBox.Compute(_aiChoice, _aiRunning, _aiOther, _worldMs >= 0, _aiRemoteDown);
        AiLamp.Kind = view.Lamp;
        AiText.Text = view.Text;
        AiText.Foreground = SkinPalette.Brush(view.Active ? SkinPalette.Txt : SkinPalette.Txt2);
        AiModel.Text = view.Model;
    }

    // ---- logging --------------------------------------------------------------------------------------------------------------

    private static readonly string LogFile = Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } c ? c : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"),
        "forever-launcher", "launcher.log");

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
            File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // ---- play -----------------------------------------------------------------------------------------------------------------

    private readonly Avalonia.Threading.DispatcherTimer _tabMessageTimer = new() { Interval = TimeSpan.FromSeconds(15) };

    /// <summary>Shows a message from a tab in the status line for a while, then the normal status comes back.</summary>
    private void ShowTabMessage(string text, WowForeverLauncher.App.Tabs.TabMessageKind kind)
    {
        Message.Text = text;
        Message.Color = kind switch
        {
            WowForeverLauncher.App.Tabs.TabMessageKind.Ok => SkinPalette.Ok,
            WowForeverLauncher.App.Tabs.TabMessageKind.Warn => SkinPalette.Warn,
            _ => SkinPalette.Bad,
        };
        _tabMessageTimer.Stop();
        _tabMessageTimer.Tick -= OnTabMessageExpired;
        _tabMessageTimer.Tick += OnTabMessageExpired;
        _tabMessageTimer.Start();
    }

    private void OnTabMessageExpired(object? sender, EventArgs e)
    {
        _tabMessageTimer.Stop();
        Recompute();
    }

    private void Fail(string message)
    {
        _gameError = message;
        Log(message);
        Recompute();
    }

    // ---- the tray ---------------------------------------------------------------------------------------------------------------
    // The gold "Type your account and password in the game, then press Log in" toast over the game's login screen is gone since 0.1.39:
    // players dismissed it every time and the login screen says the same (21 Nov 2026).

    /// <summary>Hides the window to the tray once the key is applied (when the player wants that) and shows it again when the game ends.</summary>
    private void UpdateTray()
    {
        if (GameRunning)
        {
            if (_settings.HideToTray && !_trayDone && _keyApplied && ServerTabContent is not { IsBusy: true } && WindowState != WindowState.Minimized && IsVisible)
            {
                _trayDone = true;
                _hiddenToTray = true;
                EnsureTray().IsVisible = true;
                Hide();
            }
        }
        else
        {
            _trayDone = false;
            if (_hiddenToTray)
                ShowFromTray();
        }
    }

    private TrayIcon EnsureTray()
    {
        if (_tray is not null)
            return _tray;
        var menu = new Avalonia.Controls.NativeMenu();
        var show = new NativeMenuItem(MainStrings.T("tray.show"));
        show.Click += (_, _) => ShowFromTray();
        var quit = new NativeMenuItem(MainStrings.T("tray.quit"));
        quit.Click += (_, _) => { ShowFromTray(); Close(); };
        menu.Items.Add(show);
        menu.Items.Add(quit);
        _tray = new TrayIcon { Icon = Icon, ToolTipText = Localizer.Current.T("app"), Menu = menu, IsVisible = false };
        _tray.Clicked += (_, _) => ShowFromTray();
        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _tray });
        return _tray;
    }

    private void ShowFromTray()
    {
        _hiddenToTray = false;
        if (_tray is not null)
            _tray.IsVisible = false;
        if (!IsVisible)
            Show();
        WindowState = WindowState.Normal;
        Activate();
    }
}
