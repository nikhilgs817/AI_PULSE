using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;

namespace AiPulse;

/// <summary>A picture of what is behind the glass, softened, with the place on the screen it was taken from. It stays in memory and is freed when nothing draws it any more.</summary>
internal sealed class Backdrop(SKImage image,PixelPoint origin,double light)
{
    int users=1;
    internal SKImage Image=>image;internal PixelPoint Origin=>origin;
    /// <summary>How light it is on average, from 0 to 1. The text takes its colour from this.</summary>
    internal double Light=>light;
    internal Backdrop Keep(){Interlocked.Increment(ref users);return this;}
    internal void Drop(){if(Interlocked.Decrement(ref users)==0)image.Dispose();}
}

/// <summary>How the glass looks at one setting: at the clear end it only bends what is behind it, at the other end it is frosted.</summary>
internal readonly record struct GlassLook(double Blur,double Tint,bool Light)
{
    internal static GlassLook At(int clear,bool light)
    {
        double fog=1-Math.Clamp(clear,0,100)/100d;
        return new(18*Math.Pow(fog,1.4),(light?.18:.16)+(light?.62:.60)*Math.Pow(fog,1.15),light);
    }
    internal SKColor Colour=>Light?new(247,250,255):new(16,24,38);
}

/// <summary>
/// Draws the glass itself. Windows only offers one very strong blur, which hides everything behind a window.
/// So AI Pulse draws what is behind it, softened as much as you choose, bent at the edges and with light along the rim.
/// </summary>
internal static class GlassLens
{
    const string Code="""
        uniform shader behind; uniform float2 size; uniform float radius; uniform float3 tint; uniform float solid; uniform float picture;
        float box(float2 p){float2 q=abs(p-size*.5)-size*.5+radius;return length(max(q,float2(0)))+min(max(q.x,q.y),0.)-radius;}
        half4 main(float2 p){
          float d=-box(p);float cover=clamp(d+.5,0.,1.);if(cover<=0.)return half4(0);
          float2 n=float2(box(p+float2(.5,0))-box(p-float2(.5,0)),box(p+float2(0,.5))-box(p-float2(0,.5)));n/=max(length(n),.001);
          float t=clamp(1.-d/min(18.,min(size.x,size.y)*.3),0.,1.);float2 bend=-n*22.*(1.-sqrt(1.-t*t*.98));
          float a=dot(n,float2(-.55,-.835));
          float edge=smoothstep(1.5,.3,abs(d-.7));float shine=edge*(.20+.65*pow(abs(a),2.))+.10*t*t*max(a,0.)+.05*t*t*max(-a,0.);
          float rim=smoothstep(3.2,1.2,d)*(1.-edge)*.12;
          if(picture<.5){float o=clamp(solid+shine,0.,1.);return half4(half3(min(tint*solid+shine,o)),half(o))*half(cover);}
          float3 c=float3(behind.eval(p+bend*.96).r,behind.eval(p+bend).g,behind.eval(p+bend*1.04).b);
          float grey=dot(c,float3(.2126,.7152,.0722));c=clamp(mix(float3(grey),c,1.35),0.,1.);
          c=mix(c,tint,solid);c=c*(1.-rim)+shine*(1.-c*.35);
          return half4(half3(clamp(c,0.,1.)),1)*half(cover);}
        """;
    static readonly Lazy<SKRuntimeEffect?> effect=new(()=>{var e=SKRuntimeEffect.CreateShader(Code,out var wrong);if(e==null)Paths.Log("glass-lens",new InvalidOperationException(wrong));return e;});

    internal static void Warm()=>_=effect.Value;
    /// <summary>Draws glass in <paramref name="at"/>. <paramref name="screen"/> is where 0,0 of the canvas is on the screen.</summary>
    internal static void Draw(SKCanvas canvas,Rect at,double radius,GlassLook look,Backdrop? behind,PixelPoint screen,double scale)
    {
        using var paint=new SKPaint{IsAntialias=true};var tint=look.Colour;
        if(effect.Value is not {} lens){paint.Color=tint.WithAlpha((byte)(255*look.Tint));canvas.DrawRoundRect((float)at.X,(float)at.Y,(float)at.Width,(float)at.Height,(float)radius,(float)radius,paint);return;}
        using var values=new SKRuntimeEffectUniforms(lens);
        values["size"]=new[]{(float)at.Width,(float)at.Height};values["radius"]=(float)Math.Min(radius,Math.Min(at.Width,at.Height)/2);
        values["tint"]=new[]{tint.Red/255f,tint.Green/255f,tint.Blue/255f};values["solid"]=(float)look.Tint;values["picture"]=behind==null?0f:1f;
        float s=(float)(1/scale);
        using var picture=behind==null?SKShader.CreateColor(tint):behind.Image.ToShader(SKShaderTileMode.Clamp,SKShaderTileMode.Clamp,new SKSamplingOptions(SKFilterMode.Linear),
            SKMatrix.CreateScaleTranslation(s,s,(float)((behind.Origin.X-screen.X)*s-at.X),(float)((behind.Origin.Y-screen.Y)*s-at.Y)));
        using var children=new SKRuntimeEffectChildren(lens){["behind"]=picture};
        using var shader=lens.ToShader(values,children);paint.Shader=shader;
        canvas.Save();canvas.Translate((float)at.X,(float)at.Y);canvas.DrawRect(0,0,(float)at.Width,(float)at.Height,paint);canvas.Restore();
    }

    /// <summary>Softens a picture of the screen and measures how light its middle part is.</summary>
    internal static Backdrop Soften(SKBitmap taken,PixelPoint origin,double blur,double scale,int margin)
    {
        double light=0;int seen=0;
        for(int y=margin;y<taken.Height-margin;y+=7)for(int x=margin;x<taken.Width-margin;x+=7){var c=taken.GetPixel(x,y);light+=(.2126*c.Red+.7152*c.Green+.0722*c.Blue)/255;seen++;}
        light=seen==0?0:light/seen;
        float sigma=(float)(blur*scale);
        if(sigma<.3f)return new(SKImage.FromBitmap(taken),origin,light);
        using var sharp=SKImage.FromBitmap(taken);using var surface=SKSurface.Create(taken.Info);using var filter=SKImageFilter.CreateBlur(sigma,sigma,SKShaderTileMode.Clamp);using var paint=new SKPaint{ImageFilter=filter};
        surface.Canvas.DrawImage(sharp,0,0,paint);return new(surface.Snapshot(),origin,light);
    }
}

/// <summary>The glass as a part of a window.</summary>
internal sealed class GlassPane : Control
{
    Backdrop? behind;GlassLook look;PixelPoint screen;double scale=1;
    internal double Radius {get;init;}=22;
    internal void Set(Backdrop? next,GlassLook how,PixelPoint at,double scaling){if(!ReferenceEquals(next,behind)){behind?.Drop();behind=next?.Keep();}look=how;screen=at;scale=scaling;InvalidateVisual();}
    internal Backdrop? Behind=>behind;
    public override void Render(DrawingContext context)=>context.Custom(new GlassDrawing(new(Bounds.Size),new(Bounds.Size),Radius,look,behind,screen,scale));
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){behind?.Drop();behind=null;base.OnDetachedFromVisualTree(e);}
}

/// <summary>One drawing of the glass, done by the thread that draws.</summary>
internal sealed class GlassDrawing(Rect bounds,Rect at,double radius,GlassLook look,Backdrop? behind,PixelPoint screen,double scale) : ICustomDrawOperation
{
    readonly Backdrop? behind=behind?.Keep();int gone;
    public Rect Bounds=>bounds;
    public bool HitTest(Point p)=>at.Contains(p);
    public bool Equals(ICustomDrawOperation? other)=>false;
    public void Dispose(){if(Interlocked.Exchange(ref gone,1)==0)behind?.Drop();}
    public void Render(ImmediateDrawingContext context){if(context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not {} skia)return;using var lease=skia.Lease();GlassLens.Draw(lease.SkCanvas,at,radius,look,behind,screen,scale);}
}

/// <summary>
/// Looks at the piece of the screen behind a window. The window itself is left out of the picture, and with it out of screenshots, that is how Windows does it.
/// Nothing is stored or sent. It looks often while something moves behind the glass and rarely when nothing does.
/// </summary>
internal sealed class ScreenBehind : IDisposable
{
    internal const int Margin=48;
    readonly Action<Backdrop> changed;readonly CancellationTokenSource stop=new();readonly AutoResetEvent wake=new(false);
    volatile Where? where;byte[]? before;Where? drawn;
    sealed record Where(PixelRect Area,double Blur,double Scale);
    internal ScreenBehind(Action<Backdrop> changed){this.changed=changed;new Thread(Run){IsBackground=true,Name="Glass",Priority=ThreadPriority.BelowNormal}.Start();}
    internal void Look(PixelRect window,double blur,double scale){var next=new Where(new(window.X-Margin,window.Y-Margin,window.Width+2*Margin,window.Height+2*Margin),blur,scale);if(next==where)return;where=next;wake.Set();}
    public void Dispose(){stop.Cancel();wake.Set();}

    void Run()
    {
        int still=0;
        while(!stop.IsCancellationRequested)
        {
            if(where is {} w)
            {
                try
                {
                    using var taken=Take(w.Area);
                    if(taken!=null)
                    {
                        var now=taken.GetPixelSpan();bool same=w==drawn&&before!=null&&now.SequenceEqual(before);
                        if(same)still++;
                        else{still=0;if(before?.Length!=now.Length)before=new byte[now.Length];now.CopyTo(before);drawn=w;changed(GlassLens.Soften(taken,w.Area.Position,w.Blur,w.Scale,Margin));}
                    }
                    else still=100;
                }
                catch(Exception e)when(e is ExternalException or InvalidOperationException or ArgumentException){Paths.Log("glass-behind",e);still=100;}
            }
            wake.WaitOne(still<15?33:still<60?100:200);
        }
    }

    /// <summary>What the screen shows there now. Null when Windows doesn't allow a look, for example while it is locked.</summary>
    internal static SKBitmap? Take(PixelRect area)
    {
        if(!OperatingSystem.IsWindows()||area.Width<=0||area.Height<=0)return null;
        nint screen=GetDC(0);if(screen==0)return null;nint memory=CreateCompatibleDC(screen),old=0,picture=0;
        try
        {
            var info=new Info{Size=40,Width=area.Width,Height=-area.Height,Planes=1,Bits=32};
            picture=CreateDIBSection(memory,ref info,0,out nint pixels,0,0);if(picture==0)return null;
            old=SelectObject(memory,picture);if(!BitBlt(memory,0,0,area.Width,area.Height,screen,area.X,area.Y,0x00CC0020))return null;GdiFlush();
            var result=new SKBitmap(new SKImageInfo(area.Width,area.Height,SKColorType.Bgra8888,SKAlphaType.Opaque));
            var bytes=new byte[result.ByteCount];Marshal.Copy(pixels,bytes,0,bytes.Length);Marshal.Copy(bytes,0,result.GetPixels(),bytes.Length);
            return result;
        }
        finally{if(old!=0)SelectObject(memory,old);if(picture!=0)DeleteObject(picture);DeleteDC(memory);ReleaseDC(0,screen);}
    }

    /// <summary>Leaves a window out of pictures of the screen, or puts it back in. False when this Windows can't.</summary>
    internal static bool LeaveOut(Window window,bool on)=>OperatingSystem.IsWindows()&&window.TryGetPlatformHandle() is {} handle&&SetWindowDisplayAffinity(handle.Handle,on?0x11u:0);

    [StructLayout(LayoutKind.Sequential)] struct Info{internal int Size,Width,Height;internal short Planes,Bits;internal int Compression,ImageSize,Xppm,Yppm,Used,Important,Colour;}
    [DllImport("user32.dll")] static extern nint GetDC(nint window);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint window,nint dc);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(nint window,uint affinity);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc,ref Info info,uint use,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint thing);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint to,int x,int y,int width,int height,nint from,int fx,int fy,uint how);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint thing);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
}
