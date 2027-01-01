using Avalonia.Controls;
using Avalonia.Media;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Config;
using WowForeverLauncher.Core.Game;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Settings;

/// <summary>
/// The original's GameSettingsForm: server rates (experience, drops, gold, ...) and crafting skill-up chances, saved in the launcher's
/// worldserver drop-in.
/// </summary>
public sealed class GameSettingsWindow : SettingsFriendWindow
{
    private static Localizer L => Localizer.Current;

    private readonly GameSettingsStore? _store;
    private readonly string _localConfName = "";
    private readonly List<TextBox> _boxes = [];
    private readonly List<OutlineText> _labels = [];
    private readonly ComboBox _skill = new();
    private readonly OutlineText _skillLabel, _what, _noteText, _problem;
    private readonly FCheck _mail = new();
    private readonly FButton _save, _standard, _close;
    private GameSettingsState _shown = new([], -1, [], false, null);
    private bool _skillOwn;
    private string? _note;
    private Color? _noteColor;

    /// <summary>True when something was saved, so a running server should restart.</summary>
    public bool Changed { get; private set; }

    private GameSettingsWindow(ServerSettings server)
    {
        _what = Label(44, 198, 592, 44, 10, SkinPalette.Txt);
        _problem = Label(44, 198, 592, 240, 10, SkinPalette.Warn);
        _save = Button("", 44, 458, 150, 40);
        _standard = Button("", 206, 458, 190, 40);
        _close = Button("", 548, 458, 88, 40);
        _close.Click += (_, _) => Close();

        if (ProblemWith(server) is { } problem)
        {
            _problem.Text = problem;
            _what.IsVisible = false;
            _save.IsVisible = _standard.IsVisible = false;
            _skillLabel = new OutlineText();
            _noteText = new OutlineText();
            SetTitle(L.T("game.title"));
            _close.Text = L.T("chat.close");
            return;
        }
        var layout = new ServerLayout(server.ServerDir);
        _store = new GameSettingsStore(new ConfFile(layout));
        _localConfName = Path.GetFileName(layout.LocalConfPath);

        var left = GameSettingsStore.Left.Count;
        for (var i = 0; i < GameSettingsStore.Rates.Count; i++)
        {
            var isLeft = i < left;
            var row = isLeft ? i : i - left + 1;
            var y = 246 + row * 30;
            _labels.Add(Label(isLeft ? 44 : 344, y, 208, 26, 9, SkinPalette.Txt, centerVertically: true));
            var box = Box(isLeft ? 260 : 560, y, 76, 26, 10);
            box.MaxLength = 6;
            box.TextAlignment = TextAlignment.Center;
            _boxes.Add(box);
        }
        _skillLabel = Label(344, 246, 154, 26, 9, SkinPalette.Txt, centerVertically: true);
        Place(_skill, 506, 246, 130, 26);
        _skill.MinHeight = 26;
        _skill.FontSize = SkinFonts.Px(9.5);
        _skill.Padding = new Avalonia.Thickness(6, 0, 0, 0);
        Place(_mail, 344, 246 + (GameSettingsStore.Right.Count + 1) * 30, 292, 26);
        _noteText = Label(44, 428, 592, 28, 9, SkinPalette.Txt2);
        _save.Click += (_, _) => Save();
        _standard.Click += (_, _) => Standard();
        ApplyTexts();
        Read();
    }

    /// <summary>Opens the window on the server folder from server-settings.json. Returns true when settings were saved.</summary>
    public static async Task<bool> Open(Window owner, LauncherSettings settings)
    {
        var window = new GameSettingsWindow(ServerSettings.Load());
        await window.ShowDialog(owner);
        return window.Changed;
    }

    private static string? ProblemWith(ServerSettings server)
    {
        if (!server.IsConfigured)
            return BotStrings.T("game.noconfig");
        if (!Directory.Exists(server.ServerDir))
            return BotStrings.T("game.nodir", server.ServerDir);
        return null;
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        if (_store is null)
            return;
        ApplyTexts();
        Read();
    }

    private void ApplyTexts()
    {
        SetTitle(L.T("game.title"));
        _what.Text = L.T("game.what");
        _skillLabel.Text = L.T("game.skill");
        _mail.Text = L.T("game.mail");
        _save.Text = L.T("game.save");
        _standard.Text = L.T("game.standard");
        _close.Text = L.T("chat.close");
    }

    private void Read()
    {
        _shown = _store!.Load();
        for (var i = 0; i < _boxes.Count; i++)
        {
            _boxes[i].Text = _shown.RateTexts[i];
            var mixed = _shown.RateTexts[i].Length == 0;
            _labels[i].Text = L.T(GameSettingsStore.Rates[i].LabelKey) + (mixed ? " " + L.T("game.mixed") : "");
            _labels[i].Color = mixed ? SkinPalette.Warn : SkinPalette.Txt;
        }

        _skill.Items.Clear();
        foreach (var key in GameSettingsStore.SkillPresetNameKeys)
            _skill.Items.Add(L.T(key));
        _skillOwn = _shown.SkillPreset < 0;
        if (_skillOwn)
            _skill.Items.Add(L.T("game.skill.own", string.Join(" / ", _shown.SkillValues)));
        _skill.SelectedIndex = _skillOwn ? _skill.Items.Count - 1 : _shown.SkillPreset;
        _mail.IsChecked = _shown.MailInstant;
        ShowNote();
    }

    private void ShowNote()
    {
        if (_note is not null)
        {
            _noteText.Text = _note;
            _noteText.Color = _noteColor ?? SkinPalette.Txt2;
        }
        else if (_shown.OverriddenBy is { } later)
        {
            _noteText.Text = L.T("bots.later", Path.GetFileName(later));
            _noteText.Color = SkinPalette.Warn;
        }
        else
        {
            _noteText.Text = L.T("game.restart");
            _noteText.Color = SkinPalette.Txt2;
        }
    }

    private void Say(string text, Color color)
    {
        _note = text;
        _noteColor = color;
        ShowNote();
    }

    private void Standard()
    {
        var standard = GameSettingsStore.Standard();
        for (var i = 0; i < _boxes.Count; i++)
            _boxes[i].Text = standard.RateTexts[i];
        _skill.SelectedIndex = standard.SkillPreset;
        _mail.IsChecked = standard.MailInstant;
        Say(L.T("game.standard.note"), SkinPalette.Txt2);
    }

    private void Save()
    {
        var skill = _skillOwn && _skill.SelectedIndex == _skill.Items.Count - 1 ? -1 : _skill.SelectedIndex;
        var edit = new GameSettingsEdit([.. _boxes.Select(b => b.Text ?? "")], skill, _mail.IsChecked);
        GameSettingsSaveResult result;
        try
        {
            result = _store!.Save(_shown, edit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(L.T("bots.failed", ex.Message), SkinPalette.Bad);
            return;
        }

        switch (result.Status)
        {
            case GameSettingsSaveStatus.InvalidNumber:
                var rate = GameSettingsStore.Rates[result.BadRate];
                Say(L.T("game.bad", L.T(rate.LabelKey), GameSettingsStore.Format(rate.Min), GameSettingsStore.Format(GameSettingsStore.MaxRate)), SkinPalette.Bad);
                _boxes[result.BadRate].Focus();
                break;
            case GameSettingsSaveStatus.NothingChanged:
                Say(L.T("game.nothing"), SkinPalette.Txt2);
                break;
            default:
                Changed = true;
                var change = result.Change!;
                Read();
                Say(L.T("game.saved", _localConfName)
                    + (change.DisabledLines > 0 ? " " + L.T("bots.tidied", change.DisabledLines, _localConfName) : "")
                    + (change.LaterFilesOff.Count > 0 ? " " + L.T("bots.lateroff", string.Join(", ", change.LaterFilesOff)) : ""), SkinPalette.Ok);
                break;
        }
    }
}
