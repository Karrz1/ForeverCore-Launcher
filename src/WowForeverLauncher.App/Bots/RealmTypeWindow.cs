using Avalonia.Media;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Bots;

/// <summary>The original's RealmTypeForm: Normal, PvP, RP, RP-PvP or FFA, the realm's GameType.</summary>
public sealed class RealmTypeWindow : SettingsFriendWindow
{
    private static Localizer L => Localizer.Current;

    private readonly IConfEditor _conf;
    private readonly RealmTypeSetting _setting;
    private readonly List<FButton> _picks = [];
    private readonly OutlineText _what, _now, _noteText;
    private readonly FButton _done;
    private RealmTypeSetting.State _state = new(0, 0, null);
    private string? _note;
    private Color? _noteColor;

    /// <summary>True when the player changed the type, so a running server should restart.</summary>
    public bool Changed { get; private set; }

    private RealmTypeWindow(IConfEditor conf)
    {
        _conf = conf;
        _setting = new RealmTypeSetting(conf);
        // the buttons share the 592 px text column evenly, 8 px apart
        var columnWidth = (592.0 - 8 * (RealmTypeSetting.Names.Count - 1)) / RealmTypeSetting.Names.Count;
        for (var i = 0; i < RealmTypeSetting.Names.Count; i++)
        {
            var index = i;
            var pick = Button("", 44 + i * (columnWidth + 8), 266, columnWidth, 40);
            pick.Click += (_, _) => Choose(index);
            _picks.Add(pick);
        }
        _what = Label(44, 198, 592, 56, 10, SkinPalette.Txt);
        _now = Label(44, 314, 592, 90, 9, SkinPalette.Txt2);
        _noteText = Label(44, 406, 592, 48, 9, SkinPalette.Txt2);
        _done = Button("", 548, 458, 88, 40);
        _done.Click += (_, _) => Close();
        try
        {
            var adopted = _setting.Adopt();
            if (adopted.Count > 0)
                Say(L.T("realm.adopted", string.Join(", ", adopted), Path.GetFileName(conf.LocalConfPath)), SkinPalette.Ok);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say(L.T("bots.failed", e.Message), SkinPalette.Bad);
        }
        ApplyTexts();
        Read();
    }

    /// <summary>Opens the window on the launcher's own server. Returns whether the type was changed.</summary>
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
        var window = new RealmTypeWindow(conf);
        await window.ShowDialog(owner);
        return window.Changed;
    }

    private void Say(string text, Color color)
    {
        _note = text;
        _noteColor = color;
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        ApplyTexts();
        Read();
    }

    private void ApplyTexts()
    {
        SetTitle(L.T("realm.title"));
        _what.Text = L.T("realm.what");
        for (var i = 0; i < _picks.Count; i++)
            _picks[i].Text = BotStrings.RealmName(i);
        _done.Text = L.T("chat.close");
    }

    private void Read()
    {
        _state = _setting.Read();
        for (var i = 0; i < _picks.Count; i++)
            _picks[i].IsSelected = i == _state.Index;

        var text = _state.Index >= 0
            ? L.T("realm.now", BotStrings.RealmName(_state.Index)) + " " + BotStrings.RealmDescription(_state.Index)
              + (RealmTypeSetting.OneFaction(_state.Index) ? " " + L.T("realm.onefaction") : "")
            : L.T("realm.own", _state.GameType);
        var warn = _state.LaterFile is not null;
        if (warn)
            text += " " + L.T("realm.later", Path.GetFileName(_state.LaterFile!));
        _now.Text = text;
        _now.Color = warn ? SkinPalette.Warn : SkinPalette.Txt2;
        _noteText.Text = _note ?? L.T("realm.restart");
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
            Say(L.T("realm.saved", BotStrings.RealmName(index))
                + (result.Tidied > 0 ? " " + L.T("bots.tidied", result.Tidied, Path.GetFileName(_conf.LocalConfPath)) : "")
                + (result.LaterOff.Count > 0 ? " " + L.T("bots.lateroff", string.Join(", ", result.LaterOff)) : ""), SkinPalette.Ok);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(L.T("bots.failed", ex.Message), SkinPalette.Bad);
        }
        Read();
    }
}
