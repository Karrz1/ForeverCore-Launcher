using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WowForeverLauncher.App.Skin;

internal sealed class FalconerScene
{
    private const double W = 1586, H = 992;
    private static readonly Rect Canvas = new Rect(0, 0, W, H);
    private static readonly LinearGradientBrush Grade = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, .85, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#30101B2A"), 0),
                          new GradientStop(Color.Parse("#031C1924"), .52),
                          new GradientStop(Color.Parse("#166E4328"), 1) }
    };


    private static double SpringHarmonic(double t,double amplitude,double omega,double phase)
    {
        double stiffness=42-omega*omega, damping=6.5*omega;
        return 42*amplitude/Math.Sqrt(stiffness*stiffness+damping*damping)
               *Math.Sin(t*omega+phase-Math.Atan2(damping,stiffness));
    }
    private static readonly Rect Bodice=new Rect(500,435,354,265);
    private static readonly RadialGradientBrush Feather=new RadialGradientBrush
    {
        GradientStops={new GradientStop(Colors.White,0),new GradientStop(Colors.White,.50),
                       new GradientStop(Colors.Transparent,1)}
    };
    private static void DrawFalcon(DrawingContext dc,double t)
    {
        var poses=ArtSheet.Pic("falcon-flight");
        if (poses == null) return;
        double wingbeat=t*2.9+.19*Math.Sin(t*1.3);
        double frame=7.5*(1+Math.Sin(wingbeat));
        int first=(int)frame;
        var area=new Rect(860,0,656,352);
        Rect Tile(int index) => new Rect(index%4*660+2,index/4*356+2,
                                         656,352);
        dc.DrawImage(poses,Tile(first),area);
        if (first<15)
            using (dc.PushOpacity(frame-first)) dc.DrawImage(poses,Tile(first+1),area);
    }
    private static readonly Point[] Motes = {
        new Point(939,243), new Point(904,279), new Point(1293,325), new Point(1186,347), new Point(1230,346), new Point(1295,371),
        new Point(1250,434), new Point(1178,495), new Point(1194,513)
    };

    private static void DrawDust(DrawingContext dc, double t)
    {
        var atlas = ArtSheet.Pic("falcon-motes");
        if (atlas == null) return;
        for (int i=0; i<Motes.Length; i++)
        {
            var origin=Motes[i];
            var area=new Rect(origin.X-5,origin.Y-5,11,11);
            dc.DrawImage(atlas,new Rect(i*11,0,11,11),area);
            double p=t*(.49+i*.022)+i*2.35;
            var moved=area.Translate(new Vector(7.2*Math.Sin(p)+2.7*Math.Sin(p*.73),
                                                8.4*Math.Cos(p*.86)));
            using(dc.PushOpacity(.91+.09*Math.Sin(p*.57)))
                dc.DrawImage(atlas,new Rect(i*11,11,11,11),moved);
        }
    }

    public void Draw(DrawingContext dc, Bitmap art, double width, double height, double t)
    {
        if (width <= 0 || height <= 0) return;
        double scale = Math.Max(width / W, height / H);

        // Steady-state solution of the original damped spring, independent of render cadence.
        double offset=SpringHarmonic(t,3.9,1.65,0)+SpringHarmonic(t,1.1,3.3,.6);
        using (dc.PushClip(new Rect(0, 0, width, height)))
        using (dc.PushTransform(Matrix.CreateScale(scale, scale) *
                                Matrix.CreateTranslation((width - W * scale) / 2, (height - H * scale) / 2)))
        {
            dc.DrawImage(art, new Rect(art.Size), Canvas);

            if (ArtSheet.Pic("falcon-breath") is Bitmap poses)
            {
                double frame=14.5*(1+Math.Clamp(offset/5.3,-1,1));
                int k=(int)frame;
                Rect Tile(int n)=>new Rect(n%6*900+2,n/6*580+2,896,576);
                var dest=new Rect(324,112,896,576);
                dc.DrawImage(poses,Tile(k),dest);
                if(k<29) using(dc.PushOpacity(frame-k)) dc.DrawImage(poses,Tile(k+1),dest);
            }
            using (dc.PushOpacityMask(Feather,Bodice))
            {
                var sample=new Rect(Bodice.X*art.Size.Width/W,(Bodice.Y-offset)*art.Size.Height/H,
                                    Bodice.Width*art.Size.Width/W,Bodice.Height*art.Size.Height/H);
                dc.DrawImage(art,sample,Bodice);
            }
            if (ArtSheet.Pic("falcon-harness") is Bitmap harness)
                dc.DrawImage(harness,new Rect(harness.Size),new Rect(445,430,317,139));
            // Composite bird after the breathing patch, which overlaps the sky near its feet.
            using(dc.PushClip(new Rect(860,0,656,233))) DrawFalcon(dc,t);
            using(dc.PushClip(new Rect(1195,233,321,119))) DrawFalcon(dc,t);
            if (ArtSheet.Pic("falcon-feather-clean") is Bitmap clean && ArtSheet.Pic("falcon-feather") is Bitmap feather)
            {
                var area=new Rect(790,242,62,43);
                dc.DrawImage(clean,new Rect(clean.Size),area);
                using(dc.PushTransform(Matrix.CreateTranslation(-821,-264) *
                    Matrix.CreateRotation(.10*Math.Sin(t*.79)) *
                    Matrix.CreateTranslation(821+5.8*Math.Sin(t*.62),264+3.5*Math.Sin(t*.91))))
                    dc.DrawImage(feather,new Rect(feather.Size),area);
            }
            var contour=new Rect(505,450+offset*.83,325,217);
            if (ArtSheet.Pic("falcon-cloth-depth") is Bitmap depth)
                dc.DrawImage(depth,new Rect(depth.Size),contour);
            double glancing=Math.Clamp(.5+offset*.09,.05,.95);
            if (ArtSheet.Pic("falcon-window-0") is Bitmap nearLight)
                using(dc.PushOpacity((1-glancing)*.88))
                    dc.DrawImage(nearLight,new Rect(nearLight.Size),contour);
            if (ArtSheet.Pic("falcon-window-1") is Bitmap farLight)
                using(dc.PushOpacity(glancing*.88))
                    dc.DrawImage(farLight,new Rect(farLight.Size),contour);
            if (ArtSheet.Pic("falcon-moisture") is Bitmap beads)
            {
                double f=(t*8.6)%80;
                int index=(int)f;
                var dest=new Rect(565,471+offset,212,114);
                Rect Tile(int n) => new Rect(n%10*beads.Size.Width/10,n/10*beads.Size.Height/8,
                                             beads.Size.Width/10,beads.Size.Height/8);
                using (dc.PushOpacity(1-(f-index))) dc.DrawImage(beads,Tile(index),dest);
                using (dc.PushOpacity(f-index)) dc.DrawImage(beads,Tile((index+1)%80),dest);
            }
            DrawDust(dc,t);
            var masonry=new Rect(870,295,670,605);
            if (ArtSheet.Pic("falcon-light-0") is Bitmap stones)
                dc.DrawImage(stones,new Rect(stones.Size),masonry);
            if (ArtSheet.Pic("falcon-light-1") is Bitmap facets)
                using (dc.PushOpacity(.57+.19*Math.Sin(.77*t)+.10*Math.Sin(.31*t)))
                    dc.DrawImage(facets,new Rect(facets.Size),masonry);
            dc.DrawRectangle(Grade, null, Canvas);
        }
    }
}
