using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// Keeps a new window from showing as an empty white box before its first frame (2026-11-16 under Wine; Windows can show it
/// too for a moment): the window opens off screen and moves to where it belongs once it has drawn twice. Centred on the screen,
/// centred on its owner, or at its own position, as it was set.
/// </summary>
public static class NoWhiteFlash
{
    private static readonly PixelPoint Parked = new(-32000, -32000);

    // On real Windows the window is hidden in place (DWM "cloak") instead of parked off screen: a window parked at -32000 belongs to
    // no screen, so on a screen with display scaling (125 %, 150 %) it was sized for 100 % and, once moved onto the screen, showed only
    // the top left part of its page, zoomed in (0.1.37.3, players). Wine has no cloaking: there it is still parked.
    private const int DwmwaCloak = 13;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, BestFitMapping = false)]
    private static extern nint GetProcAddress(nint module, string name);

    private static readonly bool CanCloak = OperatingSystem.IsWindows() && !UnderWine();

    private static bool UnderWine()
    {
        try
        {
            var ntdll = GetModuleHandleW("ntdll.dll");
            return ntdll != 0 && GetProcAddress(ntdll, "wine_get_version") != 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static bool Cloak(Window window, bool on)
    {
        try
        {
            if (window.TryGetPlatformHandle()?.Handle is not { } handle || handle == 0)
                return false;
            var value = on ? 1 : 0;
            return DwmSetWindowAttribute(handle, DwmwaCloak, ref value, sizeof(int)) == 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public static void Attach(Window window)
    {
        var parked = false;
        var cloaked = false;
        var wanted = WindowStartupLocation.Manual;
        var position = default(PixelPoint);
        window.PropertyChanged += (_, e) =>
        {
            // the window turns visible before it is placed and shown, so it is still in time to change where it opens
            if (parked || cloaked || e.Property != Visual.IsVisibleProperty || e.NewValue is not true)
                return;
            if (CanCloak && Cloak(window, true))
            {
                cloaked = true;   // it opens where it belongs, at that screen's scaling, and shows once it has drawn
                return;
            }
            parked = true;
            wanted = window.WindowStartupLocation;
            position = window.Position;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = Parked;
        };
        window.Opened += (_, _) =>
        {
            // Windows 11: rounded window corners (DWMWA_WINDOW_CORNER_PREFERENCE = round); the main window draws its own edge, so no
            // system border colour there (DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE).
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && CanCloak && window.TryGetPlatformHandle() is { } handle)
            {
                var rounded = 2;
                DwmSetWindowAttribute(handle.Handle, 33, ref rounded, sizeof(int));
                if (window is Main.MainWindow)
                {
                    var noSystemBorder = unchecked((int)0xFFFFFFFE);
                    DwmSetWindowAttribute(handle.Handle, 34, ref noSystemBorder, sizeof(int));
                }
            }
            if (cloaked)
            {
                window.RequestAnimationFrame(_ => window.RequestAnimationFrame(_ => Cloak(window, false)));
                // never left hidden: shown after a second whatever happens to the frames
                Avalonia.Threading.DispatcherTimer.RunOnce(() => Cloak(window, false), TimeSpan.FromSeconds(1));
            }
            if (!parked)
                return;
            var placed = false;
            void PlaceOnce()
            {
                if (placed)
                    return;
                placed = true;
                Place(window, wanted, position);
            }
            window.RequestAnimationFrame(_ => window.RequestAnimationFrame(_ => PlaceOnce()));
            // never left off screen: placed after a second whatever happens to the frames (0.1.37 to 0.1.37.3 waited for two frames only,
            // and a PC whose graphics gave no frame to a window off screen kept the launcher running there, unseen: issue #15)
            Avalonia.Threading.DispatcherTimer.RunOnce(PlaceOnce, TimeSpan.FromSeconds(1));
        };
    }

    private static void Place(Window window, WindowStartupLocation wanted, PixelPoint position)
    {
        try
        {
            var size = window.FrameSize ?? window.ClientSize;
            var scale = window.DesktopScaling;
            var pixels = new PixelSize((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale));
            PixelRect? area = null;
            if (wanted == WindowStartupLocation.CenterOwner && window.Owner is Window owner && owner.Position != Parked)
            {
                var ownerSize = owner.FrameSize ?? owner.ClientSize;
                area = new PixelRect(owner.Position, new PixelSize((int)Math.Round(ownerSize.Width * owner.DesktopScaling), (int)Math.Round(ownerSize.Height * owner.DesktopScaling)));
            }
            else if (wanted is WindowStartupLocation.CenterScreen or WindowStartupLocation.CenterOwner)
            {
                var screen = (window.Owner as Window) is { } o ? window.Screens.ScreenFromWindow(o) : null;
                area = (screen ?? window.Screens.Primary ?? window.Screens.All.FirstOrDefault())?.WorkingArea;
            }
            window.Position = area is { } a
                ? new PixelPoint(a.X + (a.Width - pixels.Width) / 2, a.Y + (a.Height - pixels.Height) / 2)
                : position;
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException)
        {
            window.Position = position == Parked ? new PixelPoint(100, 100) : position;
        }
    }
}
