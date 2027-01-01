using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WowForeverLauncher.App.Skin;

internal sealed class CoreMark : Control
{
    private static readonly LinearGradientBrush EdgeLight = new()
    {
        StartPoint = new RelativePoint(0, .2, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, .8, RelativeUnit.Relative),
        GradientStops = {
            new GradientStop(Color.Parse("#00EEF5FF"), 0),
            new GradientStop(Color.Parse("#27DAEDFF"), .38),
            new GradientStop(Color.Parse("#88F1F8FF"), .52),
            new GradientStop(Color.Parse("#00ECF6FF"), 1)
        }
    };
    private static Bitmap? mark;
    private static ImageBrush? silhouette;
    private readonly double _size;

    public CoreMark(double size)
    {
        _size=size; Width=size*4.72; Height=size*1.5; IsHitTestVisible=false;
        Avalonia.Automation.AutomationProperties.SetName(this,"ForeverCore");
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); ElfClock.Tick+=Tick; ElfClock.Join();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ElfClock.Tick-=Tick; ElfClock.Leave(); base.OnDetachedFromVisualTree(e);
    }
    private void Tick()
    {
        if(IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window window && window.WindowState!=WindowState.Minimized)
            InvalidateVisual();
    }
    public override void Render(DrawingContext dc) => Draw(dc,_size,0,0);
    public static void Draw(DrawingContext dc,double size,double x,double y)
    {
        if (mark == null)
        {
            var source = ArtSheet.Pic("forevercore-graphite");
            if (source == null) return;
            // Prefilter the master for the toolbar and dialogs, retaining detail on high-DPI screens.
            int pixelWidth = Math.Min(576, source.PixelSize.Width);
            int pixelHeight = (int)Math.Round(pixelWidth * source.Size.Height / source.Size.Width);
            mark = source.CreateScaledBitmap(new PixelSize(pixelWidth, pixelHeight), BitmapInterpolationMode.HighQuality);
            silhouette = new ImageBrush(mark) { Stretch = Stretch.Fill };
        }
        double height = Math.Min(size * 1.5, size * 4.72 * mark.Size.Height / mark.Size.Width);
        double width = height * mark.Size.Width / mark.Size.Height;
        var dest = new Rect(x, y + (size * 1.5 - height) / 2, width, height);
        dc.DrawImage(mark, new Rect(mark.Size), dest);

        double seconds = ElfClock.Seconds;
        double sweep = seconds % 6.4 / 2.8;
        if (sweep < 1)
        {
            double beamWidth = width * .25;
            double beamX = dest.X - beamWidth + (width + beamWidth) * sweep;
            using (dc.PushOpacityMask(silhouette!, dest))
                dc.DrawRectangle(EdgeLight, null, new Rect(beamX, dest.Y, beamWidth, height));
        }
    }
}
