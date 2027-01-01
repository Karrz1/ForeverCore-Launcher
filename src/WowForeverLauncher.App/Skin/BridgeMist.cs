using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WowForeverLauncher.App.Skin;

internal static class BridgeMist
{
    private const int W=224,H=54;
    private readonly record struct Bank(double X,double Y,double Width,double Height,double Phase,byte R,byte G,byte B);
    private static readonly Bank[] Banks={
        new(RaidHallProfile.WestGrate.X-.085,RaidHallProfile.FloorY+.028,.22,.030,.1,124,169,142),
        new(RaidHallProfile.EastGrate.X-.049,RaidHallProfile.FloorY+.064,.25,.036,2.3,142,152,189),
        new((RaidHallProfile.WestGrate.X+RaidHallProfile.EastGrate.X)/2-.096,
            RaidHallProfile.FloorY+.110,.34,.046,4.8,130,154,172)
    };
    private static readonly Bitmap Wisps=MakeTexture();

    // Seeded, interpolated noise erodes each bank into separate, fine streamers.
    private static double Lattice(int x,int y)
    {
        uint hash=unchecked((uint)(x*374761393+y*668265263));
        hash=unchecked((hash^(hash>>13))*1274126177u);
        return (hash^(hash>>16))/(double)uint.MaxValue;
    }

    private static double Noise(double x,double y)
    {
        int ix=(int)Math.Floor(x), iy=(int)Math.Floor(y);
        double u=x-ix,v=y-iy;
        u=u*u*(3-2*u);
        v=v*v*(3-2*v);
        double a=Lattice(ix,iy),b=Lattice(ix+1,iy),c=Lattice(ix,iy+1),d=Lattice(ix+1,iy+1);
        return (1-v)*(a+(b-a)*u)+v*(c+(d-c)*u);
    }

    private static Bitmap MakeTexture()
    {
        var bitmap=new WriteableBitmap(new PixelSize(W,H*Banks.Length),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
        using var pixels=bitmap.Lock();
        var bytes=new byte[pixels.RowBytes*H*Banks.Length];
        for(int i=0;i<Banks.Length;i++)
        for(int y=0;y<H;y++)
        for(int x=0;x<W;x++)
        {
            double u=(x+.5)/W,v=(y+.5)/H;
            double seed=i*23.6;
            double ridge=.48+.15*Math.Sin(5.2*u+seed)+.24*(Noise(5*u+seed,1.7)-.5);
            double wx=(u-.5)*2,wy=(v-ridge)*2;
            double envelope=Math.Max(0,1-wx*wx)*Math.Exp(-6*wy*wy)*Math.Sin(Math.PI*v);
            double warp=Noise(u*4+seed,v*2);
            double grains=.54*Noise(8*u+seed,4*v+warp)+.30*Noise(18*u+2*warp,8*v+seed)+.16*Noise(37*u+seed,17*v);
            int alpha=(int)(67*envelope*Math.Clamp((grains-.32)*2.3,0,1));
            int k=(i*H+y)*pixels.RowBytes+4*x;
            var bank=Banks[i];
            bytes[k]=(byte)(bank.B*alpha/255);bytes[k+1]=(byte)(bank.G*alpha/255);
            bytes[k+2]=(byte)(bank.R*alpha/255);bytes[k+3]=(byte)alpha;
        }
        Marshal.Copy(bytes,0,pixels.Address,bytes.Length);
        return bitmap;
    }

    public static void Draw(DrawingContext dc,Rect frame,double seconds)
    {
        double phase=seconds%24/24*Math.Tau;
        for(int i=0;i<Banks.Length;i++)
        {
            var bank=Banks[i];
            double drift=Math.Sin(phase+bank.Phase);
            double x=bank.X+(.012+i*.006)*drift;
            double y=bank.Y+.002*Math.Sin(2*phase+bank.Phase);
            double width=bank.Width*(1+.065*Math.Cos(phase+bank.Phase));
            dc.DrawImage(Wisps,new Rect(0,i*H,W,H),new Rect(frame.X+(x-width*.5)*frame.Width,
                frame.Y+(y-bank.Height*.5)*frame.Height,width*frame.Width,bank.Height*frame.Height));
        }
    }
}
