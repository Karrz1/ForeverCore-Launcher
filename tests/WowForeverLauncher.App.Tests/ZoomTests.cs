using Avalonia;
using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Tests;

/// <summary>The main window must fit the screen at any display scaling (0.1.37.3: cut off on scaled screens).</summary>
public sealed class ZoomTests
{
    [Theory]
    [InlineData(2560, 1400)]   // 2560 x 1440 at 100 %
    [InlineData(1920, 1040)]   // 1920 x 1080 at 100 %
    [InlineData(1280, 693)]    // 1920 x 1080 at 150 %
    [InlineData(1093, 590)]    // 1366 x 768 at 125 %
    [InlineData(1024, 552)]    // 1280 x 720 at 125 %
    public void The_main_window_fits_the_working_area(double width, double height)
    {
        var zoom = UiZoom.For(new Size(width, height));
        Assert.InRange(zoom, UiZoom.Smallest, UiZoom.Bigger);
        // the main window: 1120 x 700 design units at WindowScale 0.72
        Assert.True(1120 * 0.72 * zoom <= width, $"width at zoom {zoom}");
        Assert.True(700 * 0.72 * zoom <= height, $"height at zoom {zoom}");
        // and the reference size used for the zoom fits too
        Assert.True(UiZoom.ReferenceHeight * zoom <= height || zoom == UiZoom.Smallest);
    }

    [Fact]
    public void An_unknown_screen_size_keeps_zoom_1() => Assert.Equal(1, UiZoom.For(new Size(0, 0)));
}
