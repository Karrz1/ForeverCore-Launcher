using Avalonia.Media;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// The original uses Windows fonts (Segoe UI, Segoe UI Semibold, Consolas). Each family is a fallback list, the Windows font first, then
/// metric-alike fonts commonly installed on Linux (Open Sans and Noto Sans are the closest to Segoe UI); on macOS the list ends with the
/// system's own fonts (Helvetica Neue, SF Pro Text, Menlo) instead of the Linux ones. The Night Elf look uses Montserrat (SIL Open Font
/// License, Assets/Fonts/OFL.txt), which is shipped inside the program.
/// </summary>
public static class SkinFonts
{
    public static readonly string UiStack = OperatingSystem.IsMacOS()
        ? "Segoe UI, Open Sans, Noto Sans, Helvetica Neue, SF Pro Text, Arial"
        : "Segoe UI, Open Sans, Noto Sans, Cantarell, Adwaita Sans, DejaVu Sans, Liberation Sans, Arial";
    public static readonly string MonoStack = OperatingSystem.IsMacOS()
        ? "Consolas, Cascadia Mono, Menlo, SF Mono, Courier New"
        : "Consolas, Cascadia Mono, DejaVu Sans Mono, Noto Sans Mono, Liberation Mono, Courier New";

    /// <summary>Labels and buttons: Bahnschrift on Windows (part of Windows 10 and 11), the UI stack elsewhere.</summary>
    public static FontFamily Segoe { get; } = new(OperatingSystem.IsWindows() ? "Bahnschrift" : UiStack);
    public static FontFamily Montserrat { get; } = new("avares://WowForeverLauncher/Assets/Fonts#Montserrat");
    public static FontFamily Mono { get; } = new(MonoStack);

    /// <summary>Longer text (news, patch notes, descriptions): the system's own UI font, easier to read in small sizes.</summary>
    public static readonly FontFamily Reading = new(UiStack);
    public static readonly Typeface ReadingFace = new(Reading);
    /// <summary>Condensed headings: section titles, tab labels, card captions. Falls back to a plain sans font where none is installed.</summary>
    public static readonly FontFamily Display = new("Agency FB, Roboto Condensed, Arial Narrow, DejaVu Sans, sans-serif");
    public static readonly Typeface SectionFace = new(Display, FontStyle.Normal, FontWeight.Bold);

    private static readonly Typeface SegoeHead = new(Segoe, FontStyle.Normal, FontWeight.Bold);
    private static readonly Typeface SegoeLabel = new(Segoe, FontStyle.Normal, FontWeight.SemiBold);
    private static readonly Typeface SegoeBody = new(Segoe, FontStyle.Normal, FontWeight.Normal);
    private static readonly Typeface ElfHead = new(Montserrat, FontStyle.Normal, FontWeight.Bold);
    private static readonly Typeface ElfBody = new(Montserrat, FontStyle.Normal, FontWeight.Normal);

    // Both looks use the same letters, so a look change never moves text: Bahnschrift / the UI stack since the new home page
    // (Montserrat from 0.1.37 until then; it stays for the few places that ask for it by name).
    private static bool Elf => false;

    /// <summary>The family of every look.</summary>
    public static FontFamily Ui => Elf ? Montserrat : Segoe;

    /// <summary>Bold: headers, tab labels, the play button.</summary>
    public static Typeface Head => Elf ? ElfHead : SegoeHead;
    /// <summary>Semibold (Night Elf: regular): labels, button text, status lines.</summary>
    public static Typeface Label => Elf ? ElfBody : SegoeLabel;
    /// <summary>Regular: text boxes and lists.</summary>
    public static Typeface Body => Elf ? ElfBody : SegoeBody;
    public static Typeface Consolas { get; } = new(Mono, FontStyle.Normal, FontWeight.Normal);

    /// <summary>The original sizes fonts in points but draws them in pixels at 96 dpi: 9 pt is 12 px.</summary>
    public static double Px(double points) => points * 96 / 72;
}
