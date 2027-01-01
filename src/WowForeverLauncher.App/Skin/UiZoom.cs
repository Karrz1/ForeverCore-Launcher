using Avalonia;

namespace WowForeverLauncher.App.Skin;

/// <summary>
/// The original's UI zoom (Zoom.cs): everything is laid out at its design size and scaled by one factor, 1.2 at most, below 1 only when the screen is too small, and
/// small enough that the main window (1120 x 720 design units are the reference) fits 96% x 94% of the screen's working area.
/// Windows scale their art-framed content with a <see cref="Avalonia.Controls.Viewbox"/> and size themselves to design size x this factor.
/// </summary>
public static class UiZoom
{
    public const double Bigger = 1.2;
    public const double ReferenceWidth = 1120, ReferenceHeight = 720;   // the main window of the ForeverCore layout

    /// <summary>The zoom for a screen whose working area is <paramref name="workingArea"/> (in device-independent pixels).</summary>
    public static double For(Size workingArea)
        => workingArea.Width <= 0 || workingArea.Height <= 0
            ? 1
            : Math.Max(Smallest, Math.Min(Bigger, Math.Min(workingArea.Width * 0.96 / ReferenceWidth, workingArea.Height * 0.94 / ReferenceHeight)));

    /// <summary>
    /// Below 1 only for small screens or big Windows scaling (a 1366 x 768 laptop at 125 %): the window must fit, smaller letters are
    /// better than a window whose bottom is off the screen.
    /// </summary>
    public const double Smallest = 0.6;

    /// <summary>The zoom in use; set once when the first window is created.</summary>
    public static double Scale { get; set; } = Bigger;
}
