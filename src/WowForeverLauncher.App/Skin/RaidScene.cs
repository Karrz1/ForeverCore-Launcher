using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WowForeverLauncher.App.Skin;

internal static class RaidScene
{
    private static readonly LinearGradientBrush Grade=new() {
        StartPoint=new RelativePoint(0,0,RelativeUnit.Relative), EndPoint=new RelativePoint(0,1,RelativeUnit.Relative),
        GradientStops={new GradientStop(Color.Parse("#62091218"),0),new GradientStop(Color.Parse("#18213436"),.30),
            new GradientStop(Color.Parse("#30121419"),.53),new GradientStop(Color.Parse("#AE111318"),.70),
            new GradientStop(Color.Parse("#FA030508"),1)}
    };
    internal static readonly LinearGradientBrush LowerShade=new() {
        StartPoint=new RelativePoint(0,0,RelativeUnit.Relative), EndPoint=new RelativePoint(0,1,RelativeUnit.Relative),
        GradientStops={new GradientStop(Colors.Transparent,.52),new GradientStop(Color.Parse("#72111318"),.70),
            new GradientStop(Color.Parse("#DE06080A"),.89),new GradientStop(Color.Parse("#FA030508"),1)}
    };
    private static PortalFlow? portalFlow;
    private static readonly RadialGradientBrush CoreLight=new()
    {
        GradientStops={new GradientStop(Color.Parse("#57FFE0A0"),0),
            new GradientStop(Color.Parse("#32FFA24B"),.31),
            new GradientStop(Color.Parse("#0FF86B24"),.68),new GradientStop(Color.Parse("#00F86B24"),1)}
    };
    private static readonly IBrush Ember=SkinPalette.Brush(Color.Parse("#FFC075"));
    private static double Fract(double value) => value-Math.Floor(value);
    private static double EmberSeed(int i) => Fract(Math.Sin(i*127.1+311.7)*43758.5453);

    private static void DrawPortalLight(DrawingContext dc,Rect frame,double seconds)
    {
        double w=frame.Width,h=frame.Height;
        double breath=1+.052*Math.Sin(seconds*1.43)+.018*Math.Sin(seconds*2.63);
        dc.DrawEllipse(CoreLight,null,new Point(frame.X+.543*w,frame.Y+.508*h),
            w*.049*breath,h*.097*breath);
        double loop=Fract(seconds/12), radius=w*.07;
        var center=new Point(frame.X+.539*w,frame.Y+.505*h);
        for(int i=0;i<32;i++)
        {
            double age=Fract(EmberSeed(i)+loop*(1+i%3));
            double x=center.X+(EmberSeed(i+42)-.5)*radius*2.6
                +Math.Sin(Math.Tau*loop+age*4+i)*radius*.12;
            double y=center.Y+(1.43-2.95*age)*radius;
            using(dc.PushOpacity(.8*Math.Sin(Math.PI*age)))
                dc.DrawEllipse(Ember,null,new Point(x,y),.7+i%2,.9+i%2);
        }
    }

    private static void DrawChain(DrawingContext dc, Rect frame, string layer, int offset, double cycle)
    {
        var atlas = ArtSheet.Pic(layer);
        if (atlas == null) return;
        double w=atlas.Size.Width/6, h=atlas.Size.Height/16;
        int i=(int)(cycle*96)%96;
        dc.DrawImage(atlas,new Rect((i%6)*w,(i/6)*h,w,h),
            new Rect(frame.X+frame.Width*offset/1672,frame.Y,frame.Width*w/1672,frame.Height*h/941));
    }

    public static void Draw(DrawingContext dc,Bitmap image,double width,double height,double seconds,bool portal=false)
    {
        if(width<=0 || height<=0)return;
        var full=new Rect(0,0,width,height);
        double a=(seconds%12)/12*Math.Tau;
        double scale=Math.Max(width/image.Size.Width,height/image.Size.Height)*1.024;
        double w=image.Size.Width*scale,h=image.Size.Height*scale;
        var frame=new Rect((width-w)/2+width*.004*Math.Sin(a),(height-h)/2+height*.002*Math.Cos(a),w,h);
        using(dc.PushClip(full))
        {
            dc.DrawImage(image,new Rect(image.Size),frame);
            if(portal)
            {
                DrawChain(dc,frame,"portal-sway-left",359,seconds/4.6);
                DrawChain(dc,frame,"portal-sway-right",953,seconds/5.8+.28);
                RaidRain.DrawOutdoor(dc,frame,seconds,foreground:false);
            }
            else RaidRain.Draw(dc,frame,seconds,foreground:false);
            if (portal)
            {
                portalFlow ??= new PortalFlow(image);
                var glow=portalFlow.Frame(seconds);
                dc.DrawImage(glow,new Rect(glow.Size),new Rect(frame.X+.464*w,frame.Y+.327*h,.150*w,.339*h));
                DrawPortalLight(dc,frame,seconds);
            }
            BridgeMist.Draw(dc,frame,seconds);
            if(portal) RaidRain.DrawOutdoor(dc,frame,seconds,foreground:true);
            else RaidRain.Draw(dc,frame,seconds,foreground:true);
            dc.DrawRectangle(Grade,null,full);
            if(portal && ArtSheet.Pic("portal-path-light") is Bitmap spill)
            {
                using(dc.PushOpacity(.73+.055*Math.Sin(seconds*1.43)+.024*Math.Sin(seconds*2.63)))
                    dc.DrawImage(spill,new Rect(spill.Size),frame);
            }
        }
    }
}
