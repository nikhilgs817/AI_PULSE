using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AiPulse;

/// <summary>The dashboard window at the moment it was put away: its picture and its place on the screen.</summary>
internal sealed record DashboardPicture(Bitmap Picture,PixelRect Place)
{
    internal static DashboardPicture? Take(PixelRect place)
    {
        using var taken=ScreenPicture.Take(place);if(taken==null)return null;
        return new(new(PixelFormat.Bgra8888,AlphaFormat.Opaque,taken.GetPixels(),new(taken.Width,taken.Height),new(96,96),taken.RowBytes),place);
    }
}

/// <summary>
/// Turns the dashboard into the small glass window and back, in one movement. It lies over both while they change places:
/// first it is an exact picture of the one, at the end it is an exact picture of the other.
/// </summary>
internal sealed class GlassMove : Window
{
    static readonly SplineEasing Glide=new(.3,.75,.1,1);
    internal static readonly TimeSpan Length=TimeSpan.FromMilliseconds(480);
    readonly Stage stage;
    /// <summary>Pictures a second in the last movement.</summary>
    internal static double Rate{get;private set;}
    GlassMove(PixelRect area,double scale,DashboardPicture page,PixelRect small,Bitmap words,GlassLook look,IReadOnlyList<GlassCard> cards,bool back)
    {
        Title="AI Pulse";WindowDecorations=WindowDecorations.None;CanResize=false;Topmost=true;ShowInTaskbar=false;ShowActivated=false;IsHitTestVisible=false;Focusable=false;
        Background=Brushes.Transparent;TransparencyLevelHint=[WindowTransparencyLevel.Transparent];WindowStartupLocation=WindowStartupLocation.Manual;
        Position=area.Position;Width=area.Width/scale;Height=area.Height/scale;Content=stage=new(area,scale,page,small,words,look,cards,back);
    }

    /// <summary>
    /// Shows the movement. <paramref name="ready"/> runs when its first picture covers the window that leaves,
    /// <paramref name="arrived"/> when its last picture lies where the other window has to appear.
    /// </summary>
    internal static async Task Run(GlassWindow glass,DashboardPicture page,bool toSmall,Func<Task> ready,Func<Task> arrived)
    {
        var small=glass.Here;var look=glass.Now;double scale=glass.RenderScaling;
        using var words=glass.Words();var move=new GlassMove(page.Place.Union(small),scale,page,small,words,look,glass.Cards,!toSmall);
        try
        {
            move.stage.Set(toSmall?0:1,1);move.Show();move.Position=page.Place.Union(small).Position;
            await move.Frames(2);await ready();
            await move.Frames(1);await move.Play(Length,t=>move.stage.Set(toSmall?t:1-t,1));
            await arrived();
            // The real window is there now, so the picture of it can fade.
            await move.Play(TimeSpan.FromMilliseconds(toSmall?90:160),t=>move.stage.Set(toSmall?1:0,1-t));
        }
        finally{move.Close();}
    }

    async Task Frames(int count){for(int i=0;i<count;i++){var next=new TaskCompletionSource();RequestAnimationFrame(_=>next.TrySetResult());await Task.WhenAny(next.Task,Task.Delay(100));}}
    async Task Play(TimeSpan length,Action<double> step)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        int shown=0;while(clock.Elapsed<length){shown++;step(clock.Elapsed/length);await Frames(1);}
        step(1);Rate=shown/clock.Elapsed.TotalSeconds;await Frames(2);
    }

    internal sealed class Stage(PixelRect area,double scale,DashboardPicture page,PixelRect small,Bitmap words,GlassLook look,IReadOnlyList<GlassCard> cards,bool back) : Control
    {
        double at;
        internal void Set(double t,double opacity){at=t;Opacity=opacity;InvalidateVisual();}
        Rect Of(PixelRect r)=>new((r.X-area.X)/scale,(r.Y-area.Y)/scale,r.Width/scale,r.Height/scale);
        static double Part(double t,double from,double to)=>Math.Clamp((t-from)/(to-from),0,1);
        /// <summary>Quick at first and gentle at the end, in both directions.</summary>
        static double Along(double t,bool back)=>t<=0?0:t>=1?1:back?1-Glide.Ease(1-t):Glide.Ease(t);
        /// <summary>Where the moving window is at one moment, from 0, the dashboard, to 1, the small window.</summary>
        internal static Rect Between(Rect a,Rect b,double t,bool back){double e=Along(t,back);return new(a.X+(b.X-a.X)*e,a.Y+(b.Y-a.Y)*e,a.Width+(b.Width-a.Width)*e,a.Height+(b.Height-a.Height)*e);}
        public override void Render(DrawingContext context)
        {
            var now=Between(Of(page.Place),Of(small),at,back);double e=Along(at,back),radius=8+(GlassWindow.Corner-8)*e,picture=back?Part(1-at,.05,.36):1-Part(at,.12,.6),text=back?1-Part(1-at,0,.24):Part(at,.42,.85);
            double size=now.Width/small.Width*scale;if(picture<1)context.Custom(new GlassDrawing(new(Bounds.Size),now,radius,look,cards,size,text));
            using(context.PushClip(new RoundedRect(now,at<=0?0:radius)))
            {
                if(picture>0)using(context.PushOpacity(picture)){double part=Math.Max(now.Width/page.Place.Width,now.Height/page.Place.Height);context.DrawImage(page.Picture,new(page.Picture.Size),new(now.X,now.Y,page.Place.Width*part,page.Place.Height*part));}
                if(text>0)using(context.PushOpacity(text))context.DrawImage(words,new(words.Size),new(now.X,now.Y,words.Size.Width*size,words.Size.Height*size));
            }
        }
    }
}
