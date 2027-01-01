using System;
using Avalonia;
using Avalonia.Media;

namespace WowForeverLauncher.App.Skin;

public enum RaidMotif { Chronicle, Archive, Forge, Party, Constructs, Workshop }

public static class RaidIllustration
{
    private static readonly LinearGradientBrush Shade = new() {
        StartPoint=new RelativePoint(0,0,RelativeUnit.Relative),
        EndPoint=new RelativePoint(1,0,RelativeUnit.Relative),
        GradientStops={new GradientStop(Color.Parse("#FE090C10"),0),
            new GradientStop(Color.Parse("#EE0B0E13"),.32),
            new GradientStop(Color.Parse("#821A1920"),.68),
            new GradientStop(Color.Parse("#39151418"),1)}
    };

    public static void DrawService(DrawingContext dc, Rect area, RaidMotif motif, bool hot)
    {
        var art=ArtSheet.Pic("raid-services");
        if (art==null || area.Width<4 || area.Height<4) return;
        int row=motif switch { RaidMotif.Forge=>0, RaidMotif.Party=>1, _=>2 };
        double strip=art.Size.Height/3;
        // Keep faces, tankards and the doorway framed on the right across card sizes.
        double h=Math.Min(strip-6,art.Size.Width*area.Height/area.Width);
        double anchor=row==2 ? .19 : row==1 ? .62 : .56;
        var src=new Rect(0,row*strip+3+(strip-6-h)*anchor,art.Size.Width,h);
        var shape=new RoundedRect(area,8);
        using(dc.PushClip(shape))
        {
            dc.DrawRectangle(Brushes.Black,null,area);
            using(dc.PushOpacity(hot ? 1 : .84)) dc.DrawImage(art,src,area);
        }
        dc.DrawRectangle(null,new Pen(SkinPalette.Brush(Color.Parse(hot?"#DDDAAC77":"#887C6955")),1),shape);
    }

    public static void Draw(DrawingContext dc, Rect area, RaidMotif motif, bool lit)
    {
        if(area.Width<4 || area.Height<4) return;
        var sheet=ArtSheet.Pic("raid-chapters");
        if(sheet==null) return;
        var row=sheet.Size.Height/6;
        var source=new Rect(0,(int)motif*row+2,sheet.Size.Width,row-4);
        var scale=Math.Max(area.Width/source.Width,area.Height/source.Height);
        var width=area.Width/scale;
        var height=area.Height/scale;
        var crop=new Rect(source.Center.X-width/2,source.Center.Y-height/2,width,height);
        using(dc.PushClip(new RoundedRect(area,8)))
        {
            dc.DrawRectangle(Brushes.Black,null,area);
            using(dc.PushOpacity(lit ? .88 : .65)) dc.DrawImage(sheet,crop,area);
            dc.DrawRectangle(Shade,null,area);
            var edge=new LinearGradientBrush {
                StartPoint=new RelativePoint(0,0,RelativeUnit.Relative),
                EndPoint=new RelativePoint(0,1,RelativeUnit.Relative),
                GradientStops={new GradientStop(Color.Parse("#0011141A"),.45),
                    new GradientStop(Color.Parse("#A411141A"),1)}
            };
            dc.DrawRectangle(edge,null,area);
        }
        dc.DrawRectangle(null,new Pen(SkinPalette.Brush(Color.Parse(lit ? "#E6CC9A68" : "#827F705C")),1),new RoundedRect(area,8));
    }
}
