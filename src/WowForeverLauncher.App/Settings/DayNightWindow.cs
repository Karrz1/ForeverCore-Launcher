using Avalonia.Media;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Settings;

/// <summary>
/// Day and night speed (0.1.37): 1x, 2x, 3x, 5x or 10x, written as <c>Forever.DayCycle.Speed</c> into the player's zz-9-local.conf. The server reads
/// it at start, so the caller restarts a running server when <see cref="Changed"/> is true, as for the realm type and the bot count.
/// </summary>
public sealed class DayNightWindow : SettingsFriendWindow
{
    private static Localizer L => Localizer.Current;

    private readonly IConfEditor _conf;
    private readonly DayCycleSetting _setting;
    private readonly List<FButton> _picks = [];
    private readonly FitText _what, _now, _time, _noteText;
    private readonly FButton _done;
    private DayCycleSetting.State _state = new(0, 1, null);
    private string? _note;
    private Color? _noteColor;

    /// <summary>True when the player changed the speed, so a running server should restart.</summary>
    public bool Changed { get; private set; }

    private DayNightWindow(IConfEditor conf)
    {
        _conf = conf;
        _setting = new DayCycleSetting(conf);
        var columnWidth = (592.0 - 8 * (DayCycleSetting.Values.Count - 1)) / DayCycleSetting.Values.Count;
        for (var i = 0; i < DayCycleSetting.Values.Count; i++)
        {
            var index = i;
            var pick = Button("", 44 + i * (columnWidth + 8), 266, columnWidth, 40);   // across the 592 px text column, 8 px apart
            pick.Click += (_, _) => Choose(index);
            _picks.Add(pick);
        }
        _what = Label(44, 198, 592, 60, 10, SkinPalette.Txt);
        _now = Label(44, 322, 592, 40, 9, SkinPalette.Txt2);
        _time = Label(44, 364, 592, 40, 9, SkinPalette.Txt2);
        _noteText = Label(44, 406, 592, 48, 9, SkinPalette.Txt2);
        _done = Button("", 548, 458, 88, 40);
        _done.Click += (_, _) => Close();
        ApplyTexts();
        Read();
    }

    /// <summary>Opens the window on the launcher's own server. Returns whether the speed was changed.</summary>
    public static async Task<bool> Open(Avalonia.Controls.Window owner, LauncherSettings settings)
    {
        var paths = BotPaths.Default(settings);
        if (!paths.HasServer)
        {
            await BotDialogs.MessageAsync(owner, BotDialogs.NoServerMessage(paths));
            return false;
        }
        return await Open(owner, new LocalConfEditor(paths.ServerDir));
    }

    /// <summary>Opens the window on a given conf.</summary>
    public static async Task<bool> Open(Avalonia.Controls.Window owner, IConfEditor conf)
    {
        var window = new DayNightWindow(conf);
        await window.ShowDialog(owner);
        return window.Changed;
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        ApplyTexts();
        Read();
    }

    private void ApplyTexts()
    {
        SetTitle(DayNightStrings.T("day.title"));
        _what.Text = DayNightStrings.T("day.what");
        _time.Text = DayNightStrings.T("day.time");
        for (var i = 0; i < _picks.Count; i++)
            _picks[i].Text = DayNightStrings.SpeedName(i);
        _done.Text = L.T("chat.close");
    }

    private void Read()
    {
        _state = _setting.Read();
        for (var i = 0; i < _picks.Count; i++)
            _picks[i].IsSelected = i == _state.Index;

        var text = _state.Index >= 0
            ? DayNightStrings.T("day.now", DayNightStrings.SpeedName(_state.Index), DayCycleSetting.Hours(_state.Index))
            : DayNightStrings.T("day.own", _state.Speed);
        var warn = _state.LaterFile is not null;
        if (warn)
            text += " " + DayNightStrings.T("day.later", Path.GetFileName(_state.LaterFile!));
        _now.Text = text;
        _now.Color = warn ? SkinPalette.Warn : SkinPalette.Txt2;
        _noteText.Text = _note ?? DayNightStrings.T("day.restart");
        _noteText.Color = _noteColor ?? SkinPalette.Txt2;
    }

    private void Choose(int index)
    {
        if (index == _state.Index && _state.LaterFile is null)
            return;
        try
        {
            var result = _setting.Write(index);
            Changed = true;
            _note = DayNightStrings.T("day.saved", DayNightStrings.SpeedName(index))
                + (result.Tidied > 0 ? " " + L.T("bots.tidied", result.Tidied, Path.GetFileName(_conf.LocalConfPath)) : "")
                + (result.LaterOff.Count > 0 ? " " + L.T("bots.lateroff", string.Join(", ", result.LaterOff)) : "");
            _noteColor = SkinPalette.Ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _note = L.T("bots.failed", ex.Message);
            _noteColor = SkinPalette.Bad;
        }
        Read();
    }
}
