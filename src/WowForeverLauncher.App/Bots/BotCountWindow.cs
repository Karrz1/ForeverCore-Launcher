using Avalonia.Controls;
using Avalonia.Media;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Bots;

/// <summary>
/// The original's BotCountForm: how many wandering bots live in the world, and the master switch for all bots. From here the player edits
/// the settings file and opens the realm type and game settings windows.
/// </summary>
public sealed class BotCountWindow : SettingsFriendWindow
{
    private static Localizer L => Localizer.Current;

    private readonly IConfEditor _conf;
    private readonly BotCountSetting _count;
    private readonly BotSwitchSetting _master;
    private readonly Func<Window, Task<bool>>? _openGameSettings;
    private readonly int _ramGb;
    private readonly int _recommended;
    private readonly FCheck _masterBox = new() { Width = 600, Height = 28 };
    private readonly FButton[] _picks = new FButton[Slots];
    private readonly OutlineText _what, _now, _noteText;
    private readonly OutlineText[] _subs = new OutlineText[Slots];
    private readonly FButton _file, _realm, _game, _done;
    private string? _note;
    private Color? _noteColor;
    private bool _on = true;
    private BotCountState _state = new(BotCountSetting.NoLines, [], null);
    private string? _masterLater;

    /// <summary>True when the player changed something, so a running server should restart.</summary>
    public bool Changed { get; private set; }

    /// <summary>Off, Low, Normal, High, Living world.</summary>
    private const int Slots = 5;
    private const double SlotWidth = 112, SlotStep = 120;

    private BotCountWindow(IConfEditor conf, int ramGb, Func<Window, Task<bool>>? openGameSettings)
    {
        _conf = conf;
        _ramGb = ramGb;
        _openGameSettings = openGameSettings;
        _count = new BotCountSetting(conf);
        _master = new BotSwitchSetting(conf);
        _recommended = BotCountSetting.Recommended(ramGb);

        Place(_masterBox, 40, 196);
        _masterBox.Click += (_, _) => Switch(_masterBox.IsChecked);
        for (var i = 0; i < Slots; i++)
        {
            var which = i;
            _picks[i] = Button("", SlotX(i), 282, SlotWidth, 40);
            _picks[i].Click += async (_, _) => await ChooseAsync(which);
        }
        _what = Label(44, 228, 592, 52, 10, SkinPalette.Txt);
        for (var i = 0; i < Slots; i++)
            _subs[i] = Label(SlotX(i), 326, SlotWidth, 52, 9, SkinPalette.Txt2, align: TextAlignment.Center);
        _now = Label(44, 380, 592, 36, 9, SkinPalette.Txt2);
        _noteText = Label(44, 416, 592, 40, 9, SkinPalette.Txt2);

        _file = Button("", 44, 458, 170, 40);
        _file.Click += async (_, _) => await EditFileAsync();
        _realm = Button("", 224, 458, 150, 40);
        _realm.Click += async (_, _) =>
        {
            if (await RealmTypeWindow.Open(this, _conf))
                Changed = true;
        };
        _game = Button("", 384, 458, 152, 40);
        _game.IsVisible = _openGameSettings is not null;
        _game.Click += async (_, _) =>
        {
            if (await _openGameSettings!(this))
                Changed = true;
        };
        _done = Button("", 548, 458, 88, 40);
        _done.Click += (_, _) => Close();

        try
        {
            var adopted = _count.Adopt();
            if (adopted.Count > 0)
                Say(L.T("bots.adopted", string.Join(", ", adopted), Path.GetFileName(conf.LocalConfPath)), SkinPalette.Ok);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say(L.T("bots.failed", e.Message), SkinPalette.Bad);
        }
        ApplyTexts();
        Read();
    }

    /// <summary>Opens the window on the launcher's own server. Returns whether anything was changed.</summary>
    public static async Task<bool> Open(Window owner, LauncherSettings settings)
    {
        var paths = BotPaths.Default(settings);
        if (!paths.HasServer)
        {
            await BotDialogs.MessageAsync(owner, BotDialogs.NoServerMessage(paths));
            return false;
        }
        return await Open(owner, new LocalConfEditor(paths.ServerDir), HardwareProbe.RamGb(), w => GameSettingsWindow.Open(w, settings));
    }

    /// <summary>Opens the window on a given conf and memory size; the Game settings button shows only when <paramref name="openGameSettings"/> is given.</summary>
    public static async Task<bool> Open(Window owner, IConfEditor conf, int ramGb, Func<Window, Task<bool>>? openGameSettings = null)
    {
        var window = new BotCountWindow(conf, ramGb, openGameSettings);
        await window.ShowDialog(owner);
        return window.Changed;
    }

    /// <summary>The slot of a button: Off first, then Low, Normal, High, Living world.</summary>
    private static double SlotX(int preset)
        => 44 + (preset == BotCountSetting.Off ? 0 : preset == BotCountSetting.Living ? 4 : preset + 1) * SlotStep;

    private bool LivingTooSmall => LivingWorldSetting.Fit(_ramGb) == LivingWorldFit.TooSmall;

    private void Say(string text, Color color)
    {
        _note = text;
        _noteColor = color;
    }

    private string Suffix(ConfWriteResult result)
        => (result.Tidied > 0 ? " " + L.T("bots.tidied", result.Tidied, Path.GetFileName(_conf.LocalConfPath)) : "")
           + (result.LaterOff.Count > 0 ? " " + L.T("bots.lateroff", string.Join(", ", result.LaterOff)) : "");

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        ApplyTexts();
        Read();
    }

    private void ApplyTexts()
    {
        SetTitle(L.T("bots.title"));
        _masterBox.Text = L.T("bots.master");
        for (var i = 0; i < Slots; i++)
            _picks[i].Text = BotStrings.BotCountName(i);
        for (var i = 0; i < 3; i++)
        {
            _subs[i].Text = L.T("bots.sub", BotCountSetting.Values[i][1], BotCountSetting.Values[i][2]) + "\n" + (i == _recommended ? L.T("bots.best") : L.T("bots.ram" + i));
            _subs[i].Color = i == _recommended ? SkinPalette.Gold : SkinPalette.Txt2;
        }
        _subs[3].Text = L.T("bots.offsub");
        _subs[BotCountSetting.Living].Text = LivingTooSmall
            ? L.T("bots.livingsmall", _ramGb)
            : L.T("bots.livingsub", BotCountSetting.LivingValues[1]);
        _subs[BotCountSetting.Living].Color = SkinPalette.Txt2;
        _file.Text = L.T("bots.file");
        _realm.Text = L.T("btn.realmtype");
        _game.Text = L.T("btn.gamesettings");
        _done.Text = L.T("chat.close");
    }

    private void Read()
    {
        var master = _master.Read();
        _on = master.On;
        _masterLater = master.LaterFile;
        _masterBox.IsChecked = _on;
        _state = _count.Read();
        for (var i = 0; i < _picks.Length; i++)
        {
            _picks[i].IsSelected = i == _state.Preset;
            _picks[i].IsEnabled = _on && !(i == BotCountSetting.Living && LivingTooSmall && _state.Preset != BotCountSetting.Living);
        }

        var ram = _ramGb > 0 ? L.T("bots.ram", _ramGb, BotStrings.BotCountName(_recommended)) : "";
        _what.Text = (_state.Preset == BotCountSetting.Living ? L.T("bots.livingwhat") : L.T("bots.what")) + (ram.Length > 0 ? " " + ram : "");
        _what.Color = _on ? SkinPalette.Txt : SkinPalette.Txt2;

        string now;
        if (!_on)
            now = L.T("bots.nowmasteroff");
        else if (_state.Preset == BotCountSetting.Off)
            now = L.T("bots.nowoff");
        else if (_state.Preset >= 0)
            now = L.T("bots.now", BotStrings.BotCountName(_state.Preset), BotStrings.Describe(_state.Numbers));
        else
            now = _state.Preset == BotCountSetting.Custom ? L.T("bots.own", BotStrings.Describe(_state.Numbers)) : L.T("bots.none");
        if (_on && _state.LivingFile && _state.Preset != BotCountSetting.Living)
            now += " " + L.T("bots.livingalso", LivingWorldSetting.FileName);

        var warn = false;
        if (_masterLater is not null)
        {
            now += " " + L.T("bots.masterlater", Path.GetFileName(_masterLater));
            warn = true;
        }
        else if (_on && _state.LaterFile is not null)
        {
            now += " " + L.T("bots.later", Path.GetFileName(_state.LaterFile));
            warn = true;
        }
        _now.Text = now;
        _now.Color = warn ? SkinPalette.Warn : SkinPalette.Txt2;
        _noteText.Text = _note ?? L.T("bots.restart");
        _noteText.Color = _noteColor ?? SkinPalette.Txt2;
    }

    private void Switch(bool wantOn)
    {
        try
        {
            var result = _master.Write(wantOn);
            Changed = true;
            Say(L.T(wantOn ? "bots.savedmasteron" : "bots.savedmasteroff") + Suffix(result), SkinPalette.Ok);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(L.T("bots.failed", ex.Message), SkinPalette.Bad);
        }
        Read();
    }

    private async Task ChooseAsync(int preset)
    {
        // Living world on a PC with 16 to 23 GB, or one whose memory is unknown: say what it costs first (under 16 GB the button is off)
        if (preset == BotCountSetting.Living && _state.Preset != BotCountSetting.Living)
        {
            var fit = LivingWorldSetting.Fit(_ramGb);
            if (fit == LivingWorldFit.TooSmall)
                return;
            if (fit is LivingWorldFit.Tight or LivingWorldFit.Unknown)
            {
                var ask = fit == LivingWorldFit.Tight ? L.T("bots.livingtight", _ramGb) : L.T("bots.livingunknown");
                if (!await BotDialogs.ConfirmAsync(this, ask, BotStrings.T("yes"), BotStrings.T("no")))
                    return;
            }
        }
        Choose(preset);
    }

    private void Choose(int preset)
    {
        try
        {
            var result = _count.Write(preset);
            Changed = true;
            var saved = preset == BotCountSetting.Off
                ? L.T("bots.savedoff")
                : L.T("bots.saved", BotStrings.BotCountName(preset), BotStrings.Describe(BotCountSetting.NumbersOf(preset)))
                  + (preset == BotCountSetting.Living ? " " + L.T("bots.livingsaved") : "");
            Say(saved + Suffix(result), SkinPalette.Ok);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(L.T("bots.failed", ex.Message), SkinPalette.Bad);
        }
        Read();
    }

    private async Task EditFileAsync()
    {
        var path = _masterLater ?? _state.LaterFile ?? _conf.LocalConfPath;
        try
        {
            // the player's own file is made, or given its [worldserver] line, first (the server ignores a file that does not start with it)
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(_conf.LocalConfPath), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // a missing file, or the old stub, gets every setting players change, commented out with the realm's current value
                var confDir = Path.GetDirectoryName(Path.GetFullPath(path))!;
                if (Path.GetDirectoryName(confDir) is { } serverDir)
                    WowForeverLauncher.Core.Config.LocalSettingsTemplate.EnsureFile(new WowForeverLauncher.Core.Config.ServerLayout(serverDir, Path.GetFileName(path)));
                if (!File.Exists(path))
                    File.WriteAllText(path, "[worldserver]\n# Your own settings. Anything here overrides the realm settings and survives updates.\n"
                        + "# Example:  Playerbot.World.MaxBots = 300\n# Restart the server after saving.\n");
                else if (!System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path), @"(?m)^\s*\["))
                    File.WriteAllBytes(path, "[worldserver]\n"u8.ToArray().Concat(File.ReadAllBytes(path)).ToArray());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(L.T("bots.failed", ex.Message), SkinPalette.Bad);
            Read();
            return;
        }
        await BotDialogs.OpenFileAsync(this, path);
        Read();
    }
}
