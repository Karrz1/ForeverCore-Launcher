using WowForeverLauncher.App.Main;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Client;
using WowForeverLauncher.App.Hosting;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Setup;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.App.Play;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Game;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Tabs;

/// <summary>
/// The SETTINGS tab in the original's layout (MainForm.BuildUi / OnPaint, tab 3): game folder with Browse (found automatically when none is
/// set), the tray, news and server-autostart checks, Host for friends and Untested builds (when the launcher has a server of its own), the
/// look (Horde / Alliance) and the language. The Linux launch settings the original does not have (preset, command, environment, process
/// name) sit in the "How to start the game" group at the bottom of the tab, under the look and language rows.
/// Give an instance to <see cref="MainWindow.SetTabContent"/>.
/// </summary>
public sealed class SettingsTab : Canvas, ITabContent
{
    private static Localizer L => Localizer.Current;

    private readonly MainWindow _window;
    private readonly OutlineText _folderLabel = Label(9, SkinPalette.Txt2);
    private readonly OutlineText _hostStatus = Label(9, SkinPalette.Txt2);
    private readonly OutlineText _lookLabel = Label(9, SkinPalette.Txt2);
    private readonly OutlineText _languageLabel = Label(9, SkinPalette.Txt2);
    private readonly OutlineText _startHeader = new() { Kind = FontKind.Head, PointSize = 9.5, Color = SkinPalette.Gold };
    private readonly TextBox _folder = new();
    private readonly FButton _browse = new() { Width = 92, Height = 32 };
    private readonly FCheck _tray = new() { Width = 414, Height = 24 };
    private readonly FCheck _update = new() { Width = 414, Height = 24 };
    private readonly FCheck _autoStart = new() { Width = 414, Height = 24 };
    private readonly FCheck _motion = new() { Width = 414, Height = 24 };
    private readonly FButton _host = new() { Width = 126, Height = 28 };
    private readonly FButton _untested = new() { Width = 126, Height = 28 };
    private readonly FButton _dayNight = new() { Width = 126, Height = 28 };
    private readonly FButton _respawn = new() { Width = 126, Height = 28 };
    // two looks: Universal ("slate") and Allure ("nightelf")
    private readonly FButton _slate = new() { Width = 105, Height = 30 };
    private readonly FButton _nightElf = new() { Width = 105, Height = 30 };
    // one button with the current language's name that opens the list of all of them (two buttons had no room for five languages)
    private readonly FButton _language = new() { Width = 178, Height = 30, DropDown = true };
    private readonly FButton _start = new() { Width = 184, Height = 30 };
    private readonly OutlineText _startSummary = Label(9, SkinPalette.Txt2);
    // the TortoiseBots beta: its own package beside the player's, switched to and back (TortoiseBeta)
    private readonly FButton _tortoise = new() { Width = 126, Height = 30 };

    protected override Type StyleKeyOverride => typeof(Canvas);

    public SettingsTab(MainWindow window)
    {
        _folderLabel.Kind = _lookLabel.Kind = _languageLabel.Kind = FontKind.Head;
        _folderLabel.PointSize = _lookLabel.PointSize = _languageLabel.PointSize = 11;
        _window = window;
        Width = MainWindow.TabBodyWidth;
        Height = MainWindow.TabBodyHeight;

        // positions are the original's form coordinates minus the body's origin (190, 200)
        Put(_folderLabel, 6, 16);
        _folder.IsReadOnly = true;
        _folder.BorderThickness = new Thickness(0);
        _folder.FontFamily = SkinFonts.Ui;
        _folder.FontSize = SkinFonts.Px(9.5);
        _folder.MinHeight = 22;
        _folder.VerticalContentAlignment = VerticalAlignment.Center;
        _folder.Padding = new Thickness(3, 2);
        _folder.Background = SkinPalette.Brush(SkinPalette.PanelMid);
        _folder.Focusable = false;
        Put(_folder, 6, 36, 300, 30);
        Put(_browse, 316, 36, 92, 30);
        Put(_tray, 6, 74);
        Put(_update, 6, 98);
        Put(_autoStart, 6, 122);
        Put(_motion, 6, 146);
        Put(_host, 6, 174);
        _hostStatus.CenterVertically = true;
        Put(_hostStatus, 138, 174, 270, 28);
        Put(_untested, 6, 206);
        Put(_dayNight, 144, 206);   // next to Untested builds, as in the original
        Put(_respawn, 282, 206);
        Put(_lookLabel, 6, 238);
        Put(_languageLabel, 230, 238);
        Put(_slate, 6, 258);
        Put(_nightElf, 115, 258);
        Put(_language, 230, 258);

        BuildStartGroup();

        _browse.Click += async (_, _) => await BrowseAsync();
        _tray.Click += (_, _) => { _window.Settings.HideToTray = _tray.IsChecked; _window.SaveSettings(); };
        _update.Click += (_, _) => { _window.Settings.CheckForUpdates = _update.IsChecked; _window.SaveSettings(); };
        _autoStart.Click += (_, _) => { _window.Settings.AutoStartServer = _autoStart.IsChecked; _window.SaveSettings(); };
        _motion.Click += (_, _) =>
        {
            _window.Settings.MovingBackground = _motion.IsChecked;
            _window.SaveSettings();
            ElfClock.SetStill(!_motion.IsChecked);
        };
        _host.Click += async (_, _) =>
        {
            await HostWindow.Open(_window, _window.Settings);
            ShowHost();
        };
        _dayNight.Click += async (_, _) =>
        {
            if (await DayNightWindow.Open(_window, _window.Settings))
                await RestartServerIfRunningAsync();
        };
        _respawn.Click += async (_, _) => await ToggleRespawnAsync();
        _untested.Click += async (_, _) =>
        {
            if (await UntestedWindow.Show(_window, _window.Settings))
                await RestartServerIfRunningAsync();
        };
        _slate.Click += (_, _) => _window.SetLook(SkinPalette.Slate);
        _nightElf.Click += (_, _) => _window.SetLook(SkinPalette.NightElf);
        _language.Click += (_, _) => ForeverWindow.OpenLanguageMenu(_language);

        SkinPalette.Changed += ShowLook;
        DetachedFromVisualTree += (_, _) => SkinPalette.Changed -= ShowLook;
        AttachedToVisualTree += (_, _) =>
        {
            SkinPalette.Changed -= ShowLook;
            SkinPalette.Changed += ShowLook;
            ShowLook();
        };

        OnLanguageChanged();
        OnSettingsChanged();
    }

    private static OutlineText Label(double points, Color color) => new() { PointSize = points, Color = color };

    private static TextBox Field(FontFamily font) => new()
    {
        FontFamily = font,
        FontSize = SkinFonts.Px(8.5),
        MinHeight = 22,
        Height = 22,
        Padding = new Thickness(4, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    private void Put(Control control, double x, double y, double width = double.NaN, double height = double.NaN)
    {
        SetLeft(control, x);
        SetTop(control, y);
        if (!double.IsNaN(width))
            control.Width = width;
        if (!double.IsNaN(height))
            control.Height = height;
        Children.Add(control);
    }

    /// <summary>
    /// The launch command is not in the original. It lives in its own dialog (<see cref="StartGameWindow"/>): the tab's body is too small for
    /// a command, an environment and a process name. Here only a gold header, the button and a one-line summary.
    /// </summary>
    private void BuildStartGroup()
    {
        Put(_startHeader, 6, 294);
        Put(new Border { Background = SkinPalette.Brush(SkinPalette.B2), Opacity = 0.7, Height = 1 }, 6, 313, 402);
        Put(_start, 6, 322);
        _startSummary.CenterVertically = true;
        Put(_startSummary, 196, 322, 80, 30);
        Put(_tortoise, 282, 322);
        _tortoise.Click += async (_, _) => await TortoiseAsync();
        _start.Click += async (_, _) =>
        {
            if (await StartGameWindow.Open(_window, _window.Settings))
                _window.SaveSettings();
            ShowStart();
        };
    }

    /// <summary>One line under the button: what the saved command does.</summary>
    private void ShowStart()
    {
        var command = _window.Settings.LaunchCommand.Trim();
        string program;
        try
        {
            program = LaunchTemplate.Split(command).FirstOrDefault() is { Length: > 0 } first ? Path.GetFileName(first) : "";
        }
        catch (FormatException)
        {
            program = command;
        }
        _startSummary.Text = program.Length == 0 ? RaidStrings.T("launch.direct") : string.Format(RaidStrings.T("launch.with"), program);
        Tip(_startSummary, _startSummary.Text);   // the line is short now that the beta button sits beside it
    }

    private static void Tip(Control control, string text) => ToolTip.SetTip(control, text);

    // ---- ITabContent ---------------------------------------------------------------------------------------------------------

    public void OnTabSelected(bool selected)
    {
        if (selected)
            ShowHost();
    }

    public void OnLanguageChanged()
    {
        _folderLabel.Text = L.T("set.folder");
        _folder.PlaceholderText = L.T("set.folder.none");
        _browse.Text = L.T("btn.browse");
        _tray.Text = L.T("set.tray");
        _update.Text = L.T("set.update");
        _autoStart.Text = L.T("set.autostart");
        _motion.Text = RaidStrings.T("set.motion");
        _host.Text = L.T("btn.hostset");
        _untested.Text = L.T("btn.untested");
        _dayNight.Text = DayNightStrings.T("btn.daycycle");
        Tip(_respawn, L.T("respawn.tip"));
        _lookLabel.Text = L.T("set.look");
        _languageLabel.Text = L.T("set.language");
        _slate.Text = "Universal";
        _nightElf.Text = "Allure";
        Tip(_nightElf, RaidStrings.T("look.allure.tip"));
        _startHeader.Text = RaidStrings.T("launch.group").ToUpperInvariant();
        _start.Text = RaidStrings.T("launch.edit");
        _language.Text = ForeverWindow.LanguageName(L.Language);
        ShowHost();
    }

    public void OnSettingsChanged()
    {
        var settings = _window.Settings;
        _folder.Text = settings.GameDir;
        _tray.IsChecked = settings.HideToTray;
        _update.IsChecked = settings.CheckForUpdates;
        _autoStart.IsChecked = settings.AutoStartServer;
        _motion.IsChecked = !ElfClock.ChosenStill;   // not Still: that is also true while the game runs
        ShowLook();
        ShowHost();
        ShowStart();
    }

    /// <summary>Marks the look button that is in use; follows <see cref="SkinPalette"/> by itself.</summary>
    public void ShowLook()
    {
        _slate.IsSelected = SkinPalette.Name == SkinPalette.Slate;
        _nightElf.IsSelected = SkinPalette.Name == SkinPalette.NightElf;
    }

    // ---- host for friends and untested builds ---------------------------------------------------------------------------------

    /// <summary>The original shows these two only when it has a server of its own to host or to let builds into.</summary>
    private void ShowHost()
    {
        var hasServer = BotPaths.Default(_window.Settings).HasServer;
        _host.IsVisible = _untested.IsVisible = _dayNight.IsVisible = _respawn.IsVisible = _hostStatus.IsVisible = hasServer;
        ShowTortoise();
        if (!hasServer)
            return;
        ShowRespawn();
        var state = HostingState.Load(HostingState.DefaultPath(LauncherSettings.DefaultPath));
        _hostStatus.Text = state.On ? L.T("set.host.on", state.ServerName) : L.T("set.host.off");
        _hostStatus.Color = state.On ? SkinPalette.Ok : SkinPalette.Txt2;
    }

    // ---- fast respawns (Respawn.DynamicMode in zz-9-local.conf) ----------------------------------------------------------------

    private RespawnSetting? RespawnConf()
    {
        var paths = BotPaths.Default(_window.Settings);
        return paths.HasServer ? new RespawnSetting(new LocalConfEditor(paths.ServerDir)) : null;
    }

    private void ShowRespawn()
    {
        var on = true;
        try
        {
            on = RespawnConf()?.Read().On ?? true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        _respawn.IsSelected = on;
        _respawn.Text = L.T(on ? "btn.respawn.on" : "btn.respawn.off");
    }

    /// <summary>
    /// One click switches it. The running server is not restarted for this: it takes the new value at its next start or after .reload config,
    /// and the box says so.
    /// </summary>
    private async Task ToggleRespawnAsync()
    {
        if (RespawnConf() is not { } setting)
            return;
        string message;
        try
        {
            var on = !setting.Read().On;
            var result = setting.Write(on);
            message = L.T("respawn.saved", L.T(on ? "respawn.word.on" : "respawn.word.off"))
                + (result.Tidied > 0 ? " " + L.T("bots.tidied", result.Tidied, Path.GetFileName(setting.LocalConfPath)) : "")
                + (result.LaterOff.Count > 0 ? " " + L.T("bots.lateroff", string.Join(", ", result.LaterOff)) : "");
            if (setting.Read() is { LaterFile: { } later } state && state.On != on)
                message += " " + L.T("respawn.later", Path.GetFileName(later));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            message = L.T("bots.failed", e.Message);
        }
        ShowRespawn();
        await BotDialogs.MessageAsync(_window, message);
    }

    // ---- the game folder ------------------------------------------------------------------------------------------------------

    /// <summary>The Browse button (the original's PickGameFolder): the shared picker, which also saves the choice.</summary>
    private async Task BrowseAsync()
    {
        var catalog = BuildCatalog.ForLauncher();
        await GameFolderPicker.PickAsync(_window, _window.Settings, GameFinders.Create(_window.Settings, catalog), catalog);
    }

    // ---- the bots: Forever bots or the TortoiseBots beta -------------------------------------------------------------------------

    /// <summary>Windows only for now (the beta is built for Windows), and only with a package of our own to switch from or back to.</summary>
    private void ShowTortoise()
    {
        var root = TortoiseSwitch.CurrentRoot();
        _tortoise.IsVisible = TortoiseSwitch.Offered && root is not null;
        var inBeta = TortoiseBeta.IsBeta(root);
        _tortoise.Text = TortoiseStrings.T(inBeta ? "btn.back" : "btn.beta");
        _tortoise.IsSelected = inBeta;
        Tip(_tortoise, TortoiseStrings.T("tip"));
    }

    /// <summary>
    /// The bots button. In the beta: back to the player's own package (Forever bots). Else: to the TortoiseBots beta, downloaded and installed
    /// into its own folder the first time (<see cref="TortoiseSwitch"/>).
    /// </summary>
    private async Task TortoiseAsync()
    {
        if (TortoiseSwitch.CurrentRoot() is not { } root)
            return;
        if (TortoiseBeta.IsBeta(root))
            await TortoiseSwitch.BackAsync(_window);
        else
            await TortoiseSwitch.ToBetaAsync(_window, root, askSwitch: true);
    }

    // ---- the server: autostart and restart after a change ---------------------------------------------------------------------

    /// <summary>
    /// Starts the launcher's own server when the player asked for that ("Start the server when the launcher opens") and it does not run yet.
    /// Call it once after the window opened.
    /// </summary>
    public async Task AutoStartServerAsync()
    {
        var settings = _window.Settings;
        if (!settings.AutoStartServer || !settings.Current.IsLocal || _window.GetTabContent(TabId.Server) is not ServerTab tab)
            return;
        await tab.AutoStartAsync();
    }

    private async Task RestartServerIfRunningAsync()
    {
        if (_window.GetTabContent(TabId.Server) is ServerTab tab)
            await tab.RestartIfRunningAsync();
    }
}
