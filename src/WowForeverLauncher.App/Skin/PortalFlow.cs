using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WowForeverLauncher.App.Skin;

// Two offset phases advect the original portal surface without rotating its stone rim.
internal sealed class PortalFlow
{
    private const int W=168,H=216;
    private readonly byte[] pixels=new byte[W*H*4], result=new byte[W*H*4];
    private readonly float[] vx=new float[W*H], vy=new float[W*H], phase=new float[W*H];
    private readonly float[] arm = new float[W*H], grain = new float[W*H], depth = new float[W*H];
    private readonly byte[] mask=new byte[W*H];
    private readonly WriteableBitmap surface=new(new PixelSize(W,H),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
    private int previous=-1;
    public PortalFlow(Bitmap image)
    {
        var crop=new PixelRect((int)(image.PixelSize.Width*.464),(int)(image.PixelSize.Height*.327),
            (int)(image.PixelSize.Width*.150),(int)(image.PixelSize.Height*.339));
        var raw=new byte[crop.Width*crop.Height*4];
        var pin=GCHandle.Alloc(raw,GCHandleType.Pinned);
        try { image.CopyPixels(crop,pin.AddrOfPinnedObject(),raw.Length,crop.Width*4); }
        finally { pin.Free(); }
        for(int y=0;y<H;y++) for(int x=0;x<W;x++)
            Buffer.BlockCopy(raw,4*((y*crop.Height/H)*crop.Width+x*crop.Width/W),pixels,4*(y*W+x),4);
        bool rgba=image.Format==PixelFormat.Rgba8888;
        for(int y=0;y<H;y++) for(int x=0;x<W;x++)
        {
            int i=y*W+x;
            if(rgba)(pixels[4*i],pixels[4*i+2])=(pixels[4*i+2],pixels[4*i]);
            double dx=(x-W*.52)/(W*.50),dy=(y-H*.53)/(H*.53);
            double r=Math.Sqrt(dx*dx+dy*dy);
            double noise=Math.Sin(8*dx+3*dy)*Math.Cos(5*dy-2*dx);
            double speed=1+.27*noise;
            vx[i]=(float)((dy*29+dx*12+3*noise)*speed);
            vy[i]=(float)((-dx*39+dy*13+3*Math.Sin(7*dy+dx))*speed);
            phase[i]=(float)(.25*r+.07*noise);
            double theta=Math.Atan2(dy,dx);
            arm[i]=(float)(2*theta+7.8*Math.Log(.22+r)+.48*noise+.19*Math.Sin(6*theta-15*r));
            grain[i]=(float)(6*theta-17*r+2.2*Math.Sin(dx*12+dy*8));
            depth[i]=(float)Math.Clamp((r-.04)/.27,0,1);
            mask[i]=(byte)(255*Math.Clamp((1-r)*8,0,1));
        }
    }
    public Bitmap Frame(double seconds)
    {
        int tick=(int)(seconds*30)%120;
        if(tick==previous)return surface;
        previous=tick;
        for(int y=0;y<H;y++) for(int x=0;x<W;x++)
        {
            int i=y*W+x, k=i*4;
            if(mask[i]==0)continue;
            double t=tick/120.0+phase[i]; t-=Math.Floor(t);
            double u=t+.5; u-=Math.Floor(u);
            double blend=1-Math.Abs(2*t-1);
            Sample(x+vx[i]*(t-.5),y+vy[i]*(t-.5),out int a,out double ax,out double ay);
            Sample(x+vx[i]*(u-.5),y+vy[i]*(u-.5),out int b,out double bx,out double by);
            double clock=tick*Math.Tau/120;
            double red=Interp(a+2,ax,ay)*blend+Interp(b+2,bx,by)*(1-blend);
            double green=Interp(a+1,ax,ay)*blend+Interp(b+1,bx,by)*(1-blend);
            double flame=.5+.5*Math.Cos(arm[i]-clock+.34*Math.Sin(grain[i]+clock));
            double knots=.67+.33*Math.Sin(grain[i]-2*clock);
            double hot=flame*flame*flame*(.53+.67*knots)*depth[i];
            double filament=hot*hot;
            double baseLight=.18+.55*depth[i];
            double alpha=mask[i]/255.0;
            result[k+2]=(byte)(alpha*Math.Min(255,red*baseLight+285*hot));
            result[k+1]=(byte)(alpha*Math.Min(255,green*baseLight+165*hot+80*filament));
            result[k]=(byte)(alpha*Math.Min(255,11*depth[i]+27*hot+125*filament*filament));
            result[k+3]=mask[i];
        }
        using var fb=surface.Lock();
        if(fb.RowBytes==W*4)Marshal.Copy(result,0,fb.Address,result.Length);
        else for(int y=0;y<H;y++)Marshal.Copy(result,y*W*4,IntPtr.Add(fb.Address,y*fb.RowBytes),W*4);
        return surface;
    }
    private static void Sample(double x,double y,out int index,out double fx,out double fy)
    {
        x=Math.Clamp(x,0,W-1.001);y=Math.Clamp(y,0,H-1.001);
        int ix=(int)x,iy=(int)y;index=(iy*W+ix)*4;fx=x-ix;fy=y-iy;
    }
    private double Interp(int i,double x,double y)
    {
        double a=pixels[i]+x*(pixels[i+4]-pixels[i]);
        i+=W*4;
        return a+(pixels[i]+x*(pixels[i+4]-pixels[i])-a)*y;
    }
}
