using Avalonia.Controls;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Bots;

/// <summary>
/// The bot choice of the first start, before the package is installed: Forever bots (picked to begin with) or the TortoiseBots beta. Continue
/// gives the pick; Back or closing the window gives null, so the Welcome form shows again.
/// </summary>
public sealed class BotChoiceWindow : SettingsFriendWindow
{
    private readonly FButton _forever, _tortoise, _back, _go;
    private readonly FitText _what, _about, _later;
    private BotFlavor _pick = BotFlavor.Forever;
    private BotFlavor? _result;

    /// <summary>The window as the first start shows it (the pop-up tests open every window this way).</summary>
    public BotChoiceWindow()
    {
        _what = Label(44, 198, 592, 44, 10, SkinPalette.Txt);
        _forever = Button("", 44, 248, 292, 44);
        _tortoise = Button("", 344, 248, 292, 44);
        _about = Label(44, 302, 592, 120, 9, SkinPalette.Txt);
        _later = Label(44, 424, 592, 28, 9, SkinPalette.Txt2);
        _back = Button("", 44, 458, 144, 40);
        _go = Button("", 492, 458, 144, 40);
        _forever.Click += (_, _) => Pick(BotFlavor.Forever);
        _tortoise.Click += (_, _) => Pick(BotFlavor.Tortoise);
        _back.Click += (_, _) => Close();
        _go.Click += (_, _) =>
        {
            _result = _pick;
            Close();
        };
        ApplyTexts();
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        ApplyTexts();
    }

    private void Pick(BotFlavor pick)
    {
        _pick = pick;
        ApplyTexts();
    }

    private void ApplyTexts()
    {
        SetTitle(TortoiseStrings.T("choice.title"));
        _what.Text = TortoiseStrings.T("choice.what");
        _forever.Text = TortoiseStrings.T("choice.forever");
        _tortoise.Text = TortoiseStrings.T("choice.tortoise");
        _forever.IsSelected = _pick == BotFlavor.Forever;
        _tortoise.IsSelected = _pick == BotFlavor.Tortoise;
        _about.Text = TortoiseStrings.T(_pick == BotFlavor.Forever ? "choice.forever.what" : "choice.tortoise.what");
        _later.Text = TortoiseStrings.T("choice.later");
        _back.Text = TortoiseStrings.T("choice.back");
        _go.Text = TortoiseStrings.T("choice.go");
    }

    /// <summary>Shows the choice over <paramref name="owner"/>: the bots picked, or null when the player went back.</summary>
    public static async Task<BotFlavor?> Open(Window owner)
    {
        var window = new BotChoiceWindow();
        await window.ShowDialog(owner);
        return window._result;
    }
}
