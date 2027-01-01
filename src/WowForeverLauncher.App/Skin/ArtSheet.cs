using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// The original's bitmap art (Assets/Art/*.png, embedded as Avalonia resources) and how each sheet is cut into states, exactly as the original
/// cut them: button 96x128 = four 96x32 states (normal, hover, pressed, disabled) drawn nine-sliced with a 9 px cap; tabs 150x216 = three
/// 150x72 states (normal, hover, selected); icons 200x40 = five 40x40 icons; play button 264x328 = four 264x82 states; window buttons
/// 78x52 = three 26x26 states (normal, hover, down) by two rows (close, minimize); checks 72x24 = three 24x24 cells (off, on, hover).
/// </summary>
public static class ArtSheet
{
    public const int ButtonCap = 9;

    private static readonly Dictionary<string, Bitmap?> Pics = [];
    private static readonly Dictionary<(string, Rect), CroppedBitmap> Slices = [];

    /// <summary>The whole sheet <paramref name="name"/> (window, setup, logo, tabs, icons, btn_blue, btn_red, play_blue, play_red, winbtns, checks), cached; null when the file is missing.</summary>
    /// The Night Elf look has its own copy of a sheet in Art/nightelf; a sheet it has no copy of is the shared one.
    public static Bitmap? Pic(string name)
    {
        if (SkinPalette.Name == SkinPalette.NightElf && Load(SkinPalette.NightElf + "/" + name) is { } own)
            return own;
        return Load(name);
    }

    private static Bitmap? Load(string path)
    {
        if (Pics.TryGetValue(path, out var cached))
            return cached;
        Bitmap? bitmap;
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://WowForeverLauncher/Assets/Art/{path}.png"));
            bitmap = new Bitmap(stream);
        }
        catch (Exception e) when (e is IOException or FileNotFoundException or ArgumentException)
        {
            bitmap = null;
        }
        Pics[path] = bitmap;
        return bitmap;
    }

    /// <summary>A part of a sheet as a bitmap of its own (for Image controls and brushes), cached.</summary>
    public static CroppedBitmap? Slice(string name, Rect part)
    {
        var key = (SkinPalette.Name == SkinPalette.NightElf ? SkinPalette.NightElf + "/" + name : name, part);
        if (Slices.TryGetValue(key, out var cached))
            return cached;
        if (Pic(name) is not { } sheet)
            return null;
        var slice = new CroppedBitmap(sheet, new PixelRect((int)part.X, (int)part.Y, (int)part.Width, (int)part.Height));
        Slices[key] = slice;
        return slice;
    }

    // ---- the cuts -------------------------------------------------------------------------------------------------------------

    /// <summary>State 0 normal, 1 hover, 2 pressed or selected, 3 disabled.</summary>
    public static Rect ButtonState(int state) => new(0, state * 32, 96, 32);
    /// <summary>State 0 normal, 1 hover, 2 selected.</summary>
    public static Rect TabState(int state) => new(0, state * 72, 150, 72);
    public static Rect Icon(int index) => new(index * 40, 0, 40, 40);
    /// <summary>State 0 normal, 1 hover, 2 pressed, 3 disabled.</summary>
    public static Rect PlayState(int state) => new(0, state * 82, 264, 82);
    /// <summary><paramref name="state"/> 0 normal, 1 hover, 2 down; <paramref name="minimize"/> picks the second row.</summary>
    public static Rect WinButton(int state, bool minimize) => new(state * 26, minimize ? 26 : 0, 26, 26);
    /// <summary>0 unchecked, 1 checked, 2 hover overlay.</summary>
    public static Rect Check(int cell) => new(cell * 24, 0, 24, 24);

    // ---- drawing --------------------------------------------------------------------------------------------------------------

    /// <summary>Draws <paramref name="source"/> of <paramref name="sheet"/> into <paramref name="target"/>.</summary>
    public static void Draw(DrawingContext dc, Bitmap sheet, Rect source, Rect target) => dc.DrawImage(sheet, source, target);

    /// <summary>
    /// Draws <paramref name="source"/> nine-sliced into <paramref name="target"/>: the four corners (at most <paramref name="cap"/> px, less
    /// when the target is small) keep their size, the edges and the middle stretch.
    /// </summary>
    public static void Nine(DrawingContext dc, Bitmap sheet, Rect source, Rect target, int cap = ButtonCap)
    {
        var dstCap = Math.Min(cap, Math.Min(target.Width / 2, target.Height / 2));
        double[] sx = [source.Left, source.Left + cap, source.Right - cap, source.Right];
        double[] sy = [source.Top, source.Top + cap, source.Bottom - cap, source.Bottom];
        double[] dx = [target.Left, target.Left + dstCap, target.Right - dstCap, target.Right];
        double[] dy = [target.Top, target.Top + dstCap, target.Bottom - dstCap, target.Bottom];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                var to = new Rect(dx[i], dy[j], dx[i + 1] - dx[i], dy[j + 1] - dy[j]);
                if (to.Width > 0 && to.Height > 0)
                    dc.DrawImage(sheet, new Rect(sx[i], sy[j], sx[i + 1] - sx[i], sy[j + 1] - sy[j]), to);
            }
        }
    }
}
