using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace AiPulse;

/// <summary>A card of the small window: its place, and the colour of its edge when it has to stand out.</summary>
internal readonly record struct GlassCard(Rect At,SKColor? Edge);

/// <summary>
/// How the small window looks: a soft ground of colours with cards on it, and all of it as see-through as you choose.
/// What is behind stays sharp. This is the look of Command Center, with the same colours.
/// </summary>
internal readonly record struct GlassLook(int Opacity,bool Light)
{
    internal const int Clearest=28;
    /// <summary>How much of the window covers what is behind it. Never less than the clearest, so the window can always be found.</summary>
    internal double Solid=>Math.Clamp(Opacity,Clearest,100)/100d;
    internal SKColor Card=>Light?new(253,253,251,186):new(17,27,49,186);
    internal SKColor Edge=>Light?new(50,60,65,45):new(255,255,255,56);
}

internal static class GlassGround
{
    static readonly Lazy<SKImage> dark=new(()=>Colours([0x1d326a,0x563280,0x112039,0x134258],new(66,65,133))),light=new(()=>Colours([0xabbef2,0xc6b6ef,0xb7d4eb,0xa5d6df],SKColors.White));
    static SKColor Mix(SKColor a,SKColor b,float part)=>new((byte)(a.Red*part+b.Red*(1-part)),(byte)(a.Green*part+b.Green*(1-part)),(byte)(a.Blue*part+b.Blue*(1-part)));
    /// <summary>Four colours, one in each corner, that run into each other around a soft light in the middle.</summary>
    static SKImage Colours(uint[] corners,SKColor glow)
    {
        var c=corners.Select(x=>new SKColor(x|0xff000000)).ToArray();using var picture=new SKBitmap(new SKImageInfo(96,64,SKColorType.Bgra8888,SKAlphaType.Opaque));
        for(int y=0;y<64;y++)for(int x=0;x<96;x++)
        {
            float u=x/95f,v=y/63f,near=(float)Math.Exp(-8*((u-.48)*(u-.48)+(v-.54)*(v-.54)));
            picture.SetPixel(x,y,Mix(glow,Mix(Mix(c[3],c[2],u),Mix(c[1],c[0],u),v),near*.32f));
        }
        return SKImage.FromBitmap(picture);
    }

    /// <summary>
    /// Draws the ground in <paramref name="at"/> and the cards on it as one sheet, which is then made see-through as a whole.
    /// The cards are placed for a window at 0,0 and grow with <paramref name="size"/>; <paramref name="shown"/> lets them fade in.
    /// </summary>
    internal static void Draw(SKCanvas canvas,Rect at,double radius,GlassLook look,IReadOnlyList<GlassCard> cards,double size,double shown)
    {
        var box=new SKRect((float)at.X,(float)at.Y,(float)at.Right,(float)at.Bottom);
        using var sheet=new SKPaint{Color=SKColors.White.WithAlpha((byte)Math.Round(255*look.Solid))};canvas.SaveLayer(box,sheet);
        using var shape=new SKRoundRect(box,(float)radius);canvas.ClipRoundRect(shape,antialias:true);
        canvas.DrawImage((look.Light?light:dark).Value,box,new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var fill=new SKPaint{IsAntialias=true};using var line=new SKPaint{IsAntialias=true,IsStroke=true,StrokeWidth=1};
        if(shown>0)foreach(var card in cards)
        {
            fill.Color=look.Card.WithAlpha((byte)(look.Card.Alpha*shown));var edge=card.Edge??look.Edge;line.Color=edge.WithAlpha((byte)(edge.Alpha*shown));line.StrokeWidth=card.Edge==null?1:1.5f;
            var r=new SKRect((float)(at.X+card.At.X*size)+.5f,(float)(at.Y+card.At.Y*size)+.5f,(float)(at.X+card.At.Right*size)-.5f,(float)(at.Y+card.At.Bottom*size)-.5f);float round=(float)(GlassWindow.CardCorner*size);
            canvas.DrawRoundRect(r,round,round,fill);canvas.DrawRoundRect(r,round,round,line);
        }
        line.Color=look.Edge;line.StrokeWidth=1;box.Inflate(-.5f,-.5f);canvas.DrawRoundRect(box,(float)radius-.5f,(float)radius-.5f,line);
        canvas.Restore();
    }
}

/// <summary>The ground and the cards as a part of a window, under its text.</summary>
internal sealed class GlassPane : Control
{
    GlassLook look;IReadOnlyList<GlassCard> cards=[];
    internal IReadOnlyList<GlassCard> Cards=>cards;
    internal void Set(GlassLook how,IReadOnlyList<GlassCard> on){if(how==look&&on.SequenceEqual(cards))return;look=how;cards=on;InvalidateVisual();}
    public override void Render(DrawingContext context)=>context.Custom(new GlassDrawing(new(Bounds.Size),new(Bounds.Size),GlassWindow.Corner,look,cards,1,1));
}

/// <summary>One drawing of the glass, done by the thread that draws.</summary>
internal sealed class GlassDrawing(Rect bounds,Rect at,double radius,GlassLook look,IReadOnlyList<GlassCard> cards,double size,double shown) : ICustomDrawOperation
{
    public Rect Bounds=>bounds;
    public bool HitTest(Point p)=>at.Contains(p);
    public bool Equals(ICustomDrawOperation? other)=>false;
    public void Dispose(){}
    public void Render(ImmediateDrawingContext context){if(context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not {} skia)return;using var lease=skia.Lease();GlassGround.Draw(lease.SkCanvas,at,radius,look,cards,size,shown);}
}

/// <summary>Takes the picture of the dashboard for the move into the small window. It stays in memory and is never stored or sent.</summary>
internal static class ScreenPicture
{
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

    [StructLayout(LayoutKind.Sequential)] struct Info{internal int Size,Width,Height;internal short Planes,Bits;internal int Compression,ImageSize,Xppm,Yppm,Used,Important,Colour;}
    [DllImport("user32.dll")] static extern nint GetDC(nint window);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint window,nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc,ref Info info,uint use,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint thing);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint to,int x,int y,int width,int height,nint from,int fx,int fy,uint how);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint thing);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
}
