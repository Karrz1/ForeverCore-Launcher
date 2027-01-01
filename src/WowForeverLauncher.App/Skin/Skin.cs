using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// The launcher's palette and its two looks: "slate" (Universal, the raid portal scene, the default) and "nightelf" (Allure, the falconer
/// scene; its art sheets stay in Assets/Art/nightelf). "ember" (the old Horde look) and any other saved name open Universal.
/// </summary>
public static class SkinPalette
{
    public const string Slate = "slate", Ember = "ember", NightElf = "nightelf";

    /// <summary>Raised after <see cref="Set"/> changed the look; controls drawing art redraw themselves.</summary>
    public static event Action? Changed;

    public static string Name { get; private set; } = NightElf;

    public static Color Head { get; private set; }
    public static Color Txt { get; private set; }
    public static Color Txt2 { get; private set; }
    public static Color Glow { get; private set; }
    public static Color Gem1 { get; private set; }
    public static Color Gem2 { get; private set; }
    /// <summary>Light and dark edge of the golden frames.</summary>
    public static Color B1 { get; private set; }
    public static Color B2 { get; private set; }

    public static Color Ok { get; } = Color.FromRgb(30, 255, 0);
    public static Color Warn { get; } = Color.FromRgb(255, 176, 32);
    public static Color Bad { get; } = Color.FromRgb(255, 48, 32);
    public static Color Gold { get; } = Color.FromRgb(235, 198, 139);

    /// <summary>Background of the big text areas (news, logs, text boxes).</summary>
    public static Color PanelMid { get; } = Color.FromRgb(14, 10, 8);
    /// <summary>Background of small inputs (the server dropdown).</summary>
    public static Color PanelSmall { get; } = Color.FromRgb(18, 13, 10);
    /// <summary>Fill of a window whose art is missing.</summary>
    public static Color Fallback { get; } = Color.FromRgb(24, 18, 15);

    public static string ButtonPic => Name == Ember ? "btn_red" : "btn_blue";
    public static string PlayPic => Name == Ember ? "play_red" : "play_blue";

    static SkinPalette() => Apply(Slate);   // Universal, the default look (27 Nov 2026), also for windows shown before the main window

    /// <summary>Selects a look: "nightelf" (Allure), or "slate" (Universal) for any other name, the old "ember" included.</summary>
    public static void Set(string? name)
    {
        var look = name == NightElf ? NightElf : Slate;
        if (look == Name)
            return;
        Apply(look);
        Changed?.Invoke();
    }

    private static void Apply(string look)
    {
        Name = look;
        Head = Gold;
        Txt = Color.FromRgb(240, 232, 216);
        Txt2 = Color.FromRgb(214, 198, 168);
        B1 = Color.FromRgb(255, 240, 184);
        B2 = Color.FromRgb(224, 176, 72);
        if (look == NightElf)
        {
            Head = Color.FromRgb(226, 214, 255);
            Txt = Color.FromRgb(244, 240, 255);
            Txt2 = Color.FromRgb(204, 194, 228);
            B1 = Color.FromRgb(236, 230, 255);
            B2 = Color.FromRgb(150, 122, 210);
            Glow = Color.FromRgb(176, 120, 255);
            Gem1 = Color.FromRgb(232, 214, 255);
            Gem2 = Color.FromRgb(110, 48, 196);
        }
        else if (look == Slate)
        {
            Glow = Color.FromRgb(90, 160, 255);
            Gem1 = Color.FromRgb(200, 230, 255);
            Gem2 = Color.FromRgb(24, 90, 200);
        }
        else
        {
            Glow = Color.FromRgb(255, 150, 50);
            Gem1 = Color.FromRgb(255, 208, 138);
            Gem2 = Color.FromRgb(210, 40, 16);
        }
    }

    /// <summary>Linear mix of two colours, <paramref name="t"/> 0 = <paramref name="a"/>, 1 = <paramref name="b"/> (alpha ignored, as in the original).</summary>
    public static Color Mix(Color a, Color b, double t)
        => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static IBrush Brush(Color color) => new ImmutableSolidColorBrush(color);
}
