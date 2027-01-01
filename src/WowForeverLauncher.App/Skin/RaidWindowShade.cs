using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WowForeverLauncher.App.Skin;

internal sealed class RaidWindowShade : Control
{
    private static readonly RadialGradientBrush Edge = new() {
        Center=new RelativePoint(.48,.45,RelativeUnit.Relative),
        GradientOrigin=new RelativePoint(.48,.45,RelativeUnit.Relative),
        RadiusX=new RelativeScalar(.70,RelativeUnit.Relative), RadiusY=new RelativeScalar(.75,RelativeUnit.Relative),
        GradientStops={new GradientStop(Color.FromArgb(0,0,0,0),0),new GradientStop(Color.FromArgb(0,0,0,0),.32),
            new GradientStop(Color.Parse("#15000000"),.49),new GradientStop(Color.Parse("#42000000"),.66),
            new GradientStop(Color.Parse("#81000000"),.84),new GradientStop(Color.Parse("#AE000000"),1)}
    };
    private static readonly LinearGradientBrush RightFalloff = new() {
        StartPoint=new RelativePoint(0,.5,RelativeUnit.Relative),EndPoint=new RelativePoint(1,.5,RelativeUnit.Relative),
        GradientStops={new GradientStop(Color.FromArgb(0,0,0,0),0),new GradientStop(Color.FromArgb(0,0,0,0),.54),
            new GradientStop(Color.Parse("#09000000"),.70),new GradientStop(Color.Parse("#1A000000"),.84),
            new GradientStop(Color.Parse("#36000000"),.95),new GradientStop(Color.Parse("#48000000"),1)}
    };
    public RaidWindowShade() { IsHitTestVisible=false; Focusable=false; ZIndex=100; }

    public override void Render(DrawingContext dc)
    {
        var full=new Rect(Bounds.Size);
        dc.DrawRectangle(Edge,null,full);
        dc.DrawRectangle(RightFalloff,null,full);
    }
}
