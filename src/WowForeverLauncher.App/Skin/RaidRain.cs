using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WowForeverLauncher.App.Skin;

// Normalized image coordinates. Rain, bounce light and ground mist share these anchors.
internal static class RaidHallProfile
{
    internal static readonly Point WestGrate=new(.21,.11), EastGrate=new(.30,.035);
    internal static readonly Point Channel=new(.84,.74), Tank=new(.80,.31);
    internal const double FloorY=.58;
}

internal static class RaidRain
{
    // Water enters through two ceiling grates and lands on the stone floor.
    private const int Count=480, Tints=7, Levels=32, TileW=16, TileH=32, Loop=24;
    private readonly record struct Drop(double OriginX, double OriginY, double Ground, double Depth,
        double Slant, double Intensity, double Eddy, bool Splash);
    private sealed record Track(int Cycles, double Offset, Drop[] Falls);
    private static readonly Track[] Tracks=MakeTracks();
    private static readonly Bitmap Sprites=MakeSprites();
    private static readonly Pen[,] Rings=MakeRings();

    private static Track[] MakeTracks()
    {
        var random=new Random(50491);
        var tracks=new Track[Count];
        for(int i=0;i<tracks.Length;i++)
        {
            double depth=Math.Pow((i+.5)/Count,1.4);
            int cycles=(int)(14+depth*20+random.NextDouble()*8);
            var drops=new Drop[cycles];
            for(int j=0;j<cycles;j++)
            {
                bool west=random.NextDouble()<.55;
                var grate=west ? RaidHallProfile.WestGrate : RaidHallProfile.EastGrate;
                double spread=random.NextDouble()+random.NextDouble()-1;
                double x=grate.X+(west?.070:.065)*spread;
                double y=grate.Y+.029*random.NextDouble();
                double ground=RaidHallProfile.FloorY+(1-RaidHallProfile.FloorY)*(.92*depth+.067*random.NextDouble());
                drops[j]=new Drop(x,y,ground,depth,.012+.072*random.NextDouble()+.029*depth,
                    .43+.55*random.NextDouble(),random.NextDouble()*Math.Tau,random.NextDouble()<.80);
            }
            tracks[i]=new Track(cycles,random.NextDouble(),drops);
        }
        return tracks;
    }

    // A small premultiplied atlas bakes the soft taper and the light/colour levels.
    // A drop requires one image draw and no offscreen opacity layer.
    private static (byte R,byte G,byte B) Tint(int tint)
    {
        double f=tint/(Tints-1.0);
        // Violet-blue in the main hall, pale turquoise in the grate light, green by the channel.
        if(f<=.5) return ((byte)(172+6*f),(byte)(164+112*f),(byte)(235-24*f));
        return ((byte)(175-36*(f-.5)),(byte)(220+42*(f-.5)),(byte)(223-165*(f-.5)));
    }

    private static Bitmap MakeSprites()
    {
        int width=TileW*Tints,height=TileH*Levels;
        var bitmap=new WriteableBitmap(new PixelSize(width,height),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
        using var pixels=bitmap.Lock();
        var bytes=new byte[pixels.RowBytes*height];
        for(int tint=0;tint<Tints;tint++)
        {
            var c=Tint(tint);
            for(int y=0;y<TileH;y++)
            {
                double along=(y+.5)/TileH;
                double taper=Math.Sin(Math.PI*along)*(.45+.85*along);
                double center=10.8-6.4*along;
                for(int x=0;x<TileW;x++)
                {
                    double d=(x+.5-center)/(.85+1.30*along);
                    double coverage=taper*Math.Exp(-.67*d*d);
                    for(int level=1;level<Levels;level++)
                    {
                        int alpha=(int)Math.Clamp(coverage*level*255/(Levels-1),0,255);
                        int k=(level*TileH+y)*pixels.RowBytes+4*(tint*TileW+x);
                        bytes[k]=(byte)(c.B*alpha/255);
                        bytes[k+1]=(byte)(c.G*alpha/255);
                        bytes[k+2]=(byte)(c.R*alpha/255);
                        bytes[k+3]=(byte)alpha;
                    }
                }
            }
        }
        Marshal.Copy(bytes,0,pixels.Address,bytes.Length);
        return bitmap;
    }

    private static Pen[,] MakeRings()
    {
        var pens=new Pen[Tints,Levels];
        for(int tint=0;tint<Tints;tint++)
        {
            var c=Tint(tint);
            for(int level=0;level<Levels;level++)
                pens[tint,level]=new Pen(SkinPalette.Brush(Color.FromArgb((byte)(level*255/(Levels-1)),c.R,c.G,c.B)),.75);
        }
        return pens;
    }

    private static double Light(double x,double y,double cx,double cy,double rx,double ry)
    {
        double dx=(x-cx)/rx,dy=(y-cy)/ry;
        return Math.Exp(-dx*dx-dy*dy);
    }

    private readonly record struct OutdoorDrop(double X,double Phase,double Speed,double Depth,double Glint);
    private static readonly OutdoorDrop[] OutdoorDrops=MakeOutdoorDrops();
    private static OutdoorDrop[] MakeOutdoorDrops()
    {
        var rng=new Random(19417);
        var drops=new OutdoorDrop[860];
        for(int i=0;i<drops.Length;i++)
            drops[i]=new((i+rng.NextDouble())/drops.Length,rng.NextDouble(),
                rng.NextDouble(),rng.NextDouble(),rng.NextDouble());
        return drops;
    }

    internal static void DrawOutdoor(DrawingContext dc,Rect frame,double seconds,bool foreground)
    {
        var lens=ArtSheet.Pic("portal-rain-lens");
        if(lens==null) return;
        double wind=.023*Math.Sin(seconds*.82)+.009*Math.Sin(seconds*1.73);
        foreach(var d in OutdoorDrops)
        {
            int layer=d.Depth<.62?0:d.Depth<.94?1:2;
            if((layer!=0)!=foreground) continue;
            double travel=seconds*(.55+.87*d.Depth*d.Depth+.19*d.Speed)+d.Phase;
            double fall=travel-Math.Floor(travel);
            double y=fall*1.12-.06;
            double gust=.008*Math.Sin(seconds*.71+d.X*5);
            double x=d.X+Math.Floor(travel)*.381966-fall*(.065+.077*d.Depth+wind)+gust;
            x=(x-Math.Floor(x))*1.10-.05;
            double light=Light(x,y,.54,.53,.124,.25);
            double curtain=.72+.20*Math.Sin(seconds*1.14+16*x+3*y)+.08*Math.Cos(28*x-seconds*.67);
            double opacity=(.13+.31*d.Glint+.20*light)*curtain*(layer==2?.77:1);
            int level=Math.Clamp((int)Math.Round(opacity*23),1,23);
            int tint=light>.59?2:light>.24?1:0;
            double length=frame.Height*(layer==0?.008:layer==1?.022:.053)*(.65+.7*d.Speed);
            double width=length*(.35+wind*4+.07*d.Speed);
            dc.DrawImage(lens,new Rect((level*3+tint)*30,layer*56,30,56),
                new Rect(frame.X+x*frame.Width-width*.5,frame.Y+y*frame.Height-length,width,length));
        }
        if(!foreground) return;
        for(int i=0;i<34;i++)
        {
            var d=OutdoorDrops[i*19];
            double age=(seconds*(.68+d.Speed*.45)+d.Phase)%1;
            if(age>.38) continue;
            double life=age/.38, z=d.Glint;
            double px=.535+(d.Speed-.5)*(.19+.67*z);
            double py=.694+.246*z;
            double radius=frame.Height*(.0008+.0045*z)*(.38+life);
            int level=(int)(9*(1-life)*Math.Sin(Math.PI*Math.Sqrt(life)));
            dc.DrawEllipse(null,Rings[2,level],new Point(frame.X+px*frame.Width,frame.Y+py*frame.Height),radius,radius*.24);
        }
    }

    public static void Draw(DrawingContext dc,Rect frame,double seconds,bool foreground)
    {
        double loop=seconds%Loop/Loop;
        double phase=Math.Tau*loop;
        double gust=Math.Sin(phase)+.32*Math.Sin(3*phase+.8);
        double surge=.5+.5*Math.Cos(2*phase+.8*Math.Sin(phase));
        var west=RaidHallProfile.WestGrate;
        var east=RaidHallProfile.EastGrate;
        var channel=RaidHallProfile.Channel;
        var tank=RaidHallProfile.Tank;
        foreach(var track in Tracks)
        {
            double step=loop*track.Cycles+track.Offset;
            int index=(int)step;
            var drop=track.Falls[index%track.Cycles];
            if ((drop.Depth >= .55) != foreground) continue;
            double age=step-index;
            const double landing=.82;
            if(age>=landing && !drop.Splash) continue;

            double fallen=Math.Min(1,age/landing);
            double eddy=Math.Sin(drop.Eddy+phase*3+Math.Min(age,landing)*2.6);
            double wind=drop.Slant+.014*gust+.021*eddy*(1-drop.Depth);
            double px=drop.OriginX-fallen*wind;
            double py=drop.OriginY+fallen*(drop.Ground-drop.OriginY);
            if(py<-.03 || px<-.015 || px>1.015) continue;
            double westLight=Light(px,py,west.X-.065*fallen,west.Y+.25,.09,.45);
            double eastLight=Light(px,py,east.X-.055*fallen,east.Y+.24,.075,.43);
            double plague=Light(px,py,channel.X,channel.Y,.17,.25)+.80*Light(px,py,tank.X,tank.Y,.095,.18);
            double reflected=Light(px,py,west.X-.07,RaidHallProfile.FloorY+.09,.10,.18)
                +.77*Light(px,py,east.X-.04,RaidHallProfile.FloorY+.11,.11,.20);
            int tint=(int)Math.Round(Math.Clamp(.15+.32*westLight+.82*plague,0,1)*(Tints-1));
            double x=frame.X+px*frame.Width,y=frame.Y+py*frame.Height;
            if(age<landing)
            {
                double fade=Math.Min(1,age*15);
                double sidePulse=.5+.5*Math.Sin(3*phase-.7);
                double sheet=.52+(.37+.75*surge)*westLight+(.40+.62*sidePulse)*eastLight;
                double strength=(.095+.55*westLight+.57*eastLight+.32*plague+.44*reflected)
                    *sheet*drop.Intensity*(.67+.58*drop.Depth)*fade;
                int level=(int)Math.Round(Math.Min(.93,strength)*(Levels-1));
                if(level==0) continue;
                double length=frame.Height*(.008+drop.Depth*drop.Depth*.025)*(.74+.54*drop.Intensity)*(.86+.22*surge);
                double width=length*(.23+Math.Max(0,wind)*2.8)+1.4*drop.Depth;
                dc.DrawImage(Sprites,new Rect(tint*TileW,level*TileH,TileW,TileH),
                    new Rect(x-width*.31,y-length,width,length));
            }
            else
            {
                double life=(age-landing)/(1-landing);
                double brightness=(.20+.50*reflected)*drop.Intensity*Math.Sin(Math.PI*Math.Sqrt(life))*(1-life);
                int level=(int)Math.Round(brightness*(Levels-1));
                if(level==0) continue;
                double r=(.7+5.8*life)*(.55+drop.Depth)*frame.Height/850;
                dc.DrawEllipse(null,Rings[tint,level],new Point(x,y),r,r*(.21+.09*drop.Depth));
            }
        }
    }
}
