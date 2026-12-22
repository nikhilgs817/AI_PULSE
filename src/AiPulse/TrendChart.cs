using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace AiPulse;
public record ChartSeries(string Name,IReadOnlyList<MetricPoint> Points,string Color);

internal record ChartEvent(long Time,string Title);
public sealed class TrendChart : Control
{
    public IReadOnlyList<MetricPoint> Points{get;set;}=[];
    public IReadOnlyList<ChartSeries> Series{get;set;}=[];
    public double? MaxValue{get;set;}=100;
    public string Unit{get;set;}="%";
    public long? WindowStart{get;set;}
    public long? WindowEnd{get;set;}
    public TimeZoneInfo Zone{get;set;}=TimeZoneInfo.Local;
    public long ExpectedIntervalSeconds{get;set;}=60;
    internal string EmptyMessage{get;set;}="Collecting history…";
    public static bool IsGap(long previous,long next,long interval)=>next<=previous||next-previous>Math.Max(1,interval)*1.5;
    public static string TimeLabel(long time,TimeZoneInfo zone)=>TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(time),zone).ToString("yyyy-MM-dd\nHH:mm");
    public static long[] TimeTicks(long first,long last,int count)=>Enumerable.Range(0,count).Select(i=>first+(long)((last-first)*(double)i/(count-1))).ToArray();
    IReadOnlyList<ChartSeries> Lines=>Series.Count>0?Series:[new("Value",Points,"#40d5ed")];
    internal ChartEvent[] Events=[];
    internal Action<long,long>? SelectWindow;
    /// <summary>Called with the clicked time. A double-click or a drag never triggers it.</summary>
    internal Action<long>? Inspect;
    internal (long Start,long End)? Highlight;
    double pressedAt;
    IDisposable? pendingInspect;
    long? cursor,anchor;
    internal static long At(double x,double width,long first,long last)
        =>first+(long)((last-first)*Math.Clamp((x-48)/Math.Max(1,width-64),0,1));
    void Share(long? time)
    {
        if(TopLevel.GetTopLevel(this) is not {} window)return;
        foreach(var plot in window.GetVisualDescendants().OfType<TrendChart>())
        {
            if(plot.cursor==time)continue;
            plot.cursor=time;
            plot.InvalidateVisual();
        }
    }
    public TrendChart()
    {
        PointerPressed+=(_,e)=>{
            if(SelectWindow==null||!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;
            e.Handled=true;
            pendingInspect?.Dispose();pendingInspect=null;pressedAt=e.GetPosition(this).X;
            if(e.ClickCount==2){SelectWindow(0,0);return;}
            if(WindowStart is long a&&WindowEnd is long b){
                anchor=At(e.GetPosition(this).X,Bounds.Width,a,b);
                e.Pointer.Capture(this);
            }
        };
        PointerReleased+=(_,e)=>{
            if(anchor is not long start||WindowStart is not long a||WindowEnd is not long b)return;
            long end=At(e.GetPosition(this).X,Bounds.Width,a,b);
            anchor=null;
            e.Pointer.Capture(null);
            Share(null);
            bool click=Math.Abs(e.GetPosition(this).X-pressedAt)<4;
            if(click&&Inspect is {} inspect)
                pendingInspect=Avalonia.Threading.DispatcherTimer.RunOnce(()=>{pendingInspect=null;inspect(start);},TimeSpan.FromMilliseconds(280));
            else if(Math.Abs(start-end)>=60)SelectWindow?.Invoke(Math.Min(start,end),Math.Max(start,end));
        };
        PointerCaptureLost+=(_,_)=>{anchor=null;InvalidateVisual();};
        PointerExited+=(_,_)=>{if(anchor==null)Share(null);};
        PointerMoved+=(_,e)=>
        {
            var lines=Lines.Where(s=>s.Points.Count>0).ToArray();if(lines.Length==0&&(WindowStart==null||WindowEnd==null))return;
            long first=WindowStart??lines.Min(s=>s.Points[0].Time),last=WindowEnd??lines.Max(s=>s.Points[^1].Time);
            double fraction=Math.Clamp((e.GetPosition(this).X-48)/Math.Max(1,Bounds.Width-64),0,1);
            long target=first+(long)((last-first)*fraction);var text=new List<string>();
            Share(target);
            foreach(var marker in Events.Where(m=>m.Time>=first&&m.Time<=last&&Math.Abs(m.Time-target)<=Math.Max(1,(last-first)*7/Math.Max(1,Bounds.Width-64))))
                text.Add($"{DateTimeOffset.FromUnixTimeSeconds(marker.Time).ToLocalTime():MMM d HH:mm:ss} · {marker.Title}");
            foreach(var line in lines)
            {
                var point=Nearest(line.Points,target);
                if(Math.Abs(point.Time-target)>Math.Max(1,ExpectedIntervalSeconds))continue;
                var at=TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(point.Time),Zone);
                text.Add($"{line.Name}: {point.Average:0.##} {Unit} · {at:yyyy-MM-dd HH:mm:ss zzz}");
            }
            ToolTip.SetTip(this,text.Count>0?string.Join("\n",text):"No observation near this time");
        };
    }
    static MetricPoint Nearest(IReadOnlyList<MetricPoint> points,long target)
    {
        int lo=0,hi=points.Count-1;
        while(lo<hi)
        {
            int middle=lo+(hi-lo)/2;
            if(points[middle].Time<target)lo=middle+1;
            else hi=middle;
        }
        return lo>0&&target-points[lo-1].Time<Math.Abs(points[lo].Time-target)?points[lo-1]:points[lo];
    }
    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);double width=Bounds.Width,height=Bounds.Height;if(width<140||height<100)return;
        double left=48,right=width-16,top=25,bottom=height-64;
        bool light=ActualThemeVariant==Avalonia.Styling.ThemeVariant.Light;
        var muted=Brush.Parse(light?"#435974":"#8ea3bf");var pen=new Pen(Brush.Parse(light?"#ccd8e8":"#28364b"),1);var lines=Lines;
        var points=lines.SelectMany(s=>s.Points).Where(p=>double.IsFinite(p.Average));
        double max=MaxValue??Math.Max(1,points.Select(p=>p.Maximum).DefaultIfEmpty(0).Max()*1.15);
        void Label(string value,double x,double y,bool centered=false)
        {
            var text=new FormattedText(value,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),10,muted);
            if(centered)x=Math.Clamp(x-text.Width/2,0,Math.Max(0,width-text.Width));ctx.DrawText(text,new Point(x,y));
        }
        for(int i=0;i<=4;i++){double y=top+(bottom-top)*i/4;ctx.DrawLine(pen,new Point(left,y),new Point(right,y));Label((max*(1-i/4.0)).ToString("0.#"),2,y-6);}
        Label(Unit,2,4);
        long last=WindowEnd??points.Select(p=>p.Time).DefaultIfEmpty(J.Now).Max();
        long first=WindowStart??points.Select(p=>p.Time).DefaultIfEmpty(last-900).Min();
        if(last<=first)last=first+60;
        foreach(var tick in TimeTicks(first,last,width>=500?5:3))
        {
            double x=left+(double)(tick-first)/(last-first)*(right-left);
            ctx.DrawLine(pen,new Point(x,top),new Point(x,bottom));Label(TimeLabel(tick,Zone),x,bottom+8,true);
        }
        Label("Date / time · "+Zone.Id,(left+right)/2,height-16,true);
        if(Highlight is {} band&&band.End>first&&band.Start<last)
        {
            double from=left+(double)(Math.Max(band.Start,first)-first)/(last-first)*(right-left),to=left+(double)(Math.Min(band.End,last)-first)/(last-first)*(right-left);
            ctx.FillRectangle(Brush.Parse(light?"#33e0762a":"#40ff9e64"),new Rect(from,top,Math.Max(3,to-from),bottom-top));
        }
        bool hasData=false;
        foreach(var series in lines)
        {
            var brush=Brush.Parse(MainWindow.ThemeInk(series.Color,light));var linePen=new Pen(brush,2);
            Point XY(MetricPoint p)=>new(left+(double)(p.Time-first)/(last-first)*(right-left),bottom-Math.Clamp(p.Average/max,0,1)*(bottom-top));
            var geometry=new StreamGeometry();
            using(var path=geometry.Open())
            {
                MetricPoint? previous=null;
                foreach(var point in series.Points)
                {
                    if(point.Time<first||point.Time>last||!double.IsFinite(point.Average))continue;
                    var position=XY(point);
                    if(previous is null||IsGap(previous.Time,point.Time,ExpectedIntervalSeconds))
                    {
                        if(previous is not null)path.EndFigure(false);
                        path.BeginFigure(position,false);
                        path.LineTo(new Point(position.X+.5,position.Y)); // Keep one-observation segments visible.
                    }
                    path.LineTo(position);
                    previous=point;
                }
                if(previous is not null){path.EndFigure(false);hasData=true;}
            }
            using(ctx.PushClip(new Rect(left,top,right-left,bottom-top)))
            {
                ctx.DrawGeometry(null,linePen,geometry);
                if(series.Points.Count<(right-left)/3)
                    foreach(var point in series.Points.Where(p=>p.Time>=first&&p.Time<=last&&double.IsFinite(p.Average)))ctx.DrawEllipse(brush,null,XY(point),2,2);
            }
        }
        double X(long t)=>left+(double)(t-first)/(last-first)*(right-left);
        var accent=Brush.Parse(light?"#995000":"#ffbe61");
        foreach(var m in Events.Where(m=>m.Time>=first&&m.Time<=last))
        {
            var x=X(m.Time);
            ctx.DrawLine(new Pen(accent,1),new(x,top),new(x,bottom));
            ctx.DrawEllipse(accent,null,new(x,top),3,3);
        }
        if(cursor is long t&&t>=first&&t<=last)
        {
            if(anchor is long a)ctx.FillRectangle(Brush.Parse("#334f93ff"),new Rect(Math.Min(X(a),X(t)),top,Math.Abs(X(a)-X(t)),bottom-top));
            ctx.DrawLine(new Pen(muted,1),new(X(t),top),new(X(t),bottom));
        }
        if(!hasData)Label(EmptyMessage,left+12,top+30);
    }
}
