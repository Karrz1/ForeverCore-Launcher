using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace WowForeverLauncher.App.Skin;

internal static class RaidDialogFrame
{
    public const double HeaderHeight=56;
    public const double ContentShift=116;
    public const double DialogHeight=520-ContentShift;

    // Keep each form's internal coordinates intact, including controls moved by live state changes.
    public static Canvas CompactPage(Canvas page)
    {
        var viewport=new Canvas {Width=680,Height=DialogHeight,ClipToBounds=true};
        viewport.Children.Add(page);
        Canvas.SetTop(page,-ContentShift);
        return viewport;
    }

    private sealed class Banner : Control
    {
        public override void Render(DrawingContext dc) =>
            RaidIllustration.Draw(dc,new Rect(Bounds.Size),RaidMotif.Forge,true);
    }

    public static void Apply(Window window)
    {
        var body = (Control)window.Content!;
        window.Content=null;
        window.WindowDecorations=WindowDecorations.None;
        window.Background=SkinPalette.Brush(Color.Parse("#15181D"));
        window.FontFamily=SkinFonts.Reading;
        var heading=new Grid {Height=HeaderHeight};
        heading.Children.Add(new Banner());
        heading.Children.Add(new TextBlock {Text=window.Title, Margin=new Thickness(14,0,48,0),
            VerticalAlignment=VerticalAlignment.Center,FontFamily=SkinFonts.Display,FontWeight=FontWeight.Bold,FontSize=21,
            Foreground=SkinPalette.Brush(NightElfArt.Letter)});
        var close=new WinButton(WinGlyph.Close) {HorizontalAlignment=HorizontalAlignment.Right,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
        close.Click+=(_,_)=>window.Close(false);
        heading.Children.Add(close);
        heading.PointerPressed+=(_,e)=>{if(!e.Handled && e.GetCurrentPoint(heading).Properties.IsLeftButtonPressed)
            window.BeginMoveDrag(e);};
        var panel=new StackPanel();
        panel.Children.Add(heading);
        panel.Children.Add(body);
        window.Content=new Border {CornerRadius=new CornerRadius(8),ClipToBounds=true,
            BorderBrush=SkinPalette.Brush(NightElfArt.Rim),BorderThickness=new Thickness(1),Child=panel};
    }
}
