using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace AiPulse;

internal sealed record MetricHistoryLine(string Name,string SensorId,string Color,string? FallbackId=null,double Scale=1,bool OmitWhenEmpty=false);
internal sealed record HistoryMetric(string Id,string Name,string Device,string Unit,bool HasSamples);
internal sealed record HistoryPageSnapshot(long Input,long Output,long Cached,ImmutableArray<HistoryMetric> Metrics);
internal sealed record MetricHistoryResult(ImmutableArray<ChartSeries> Series,string EmptyMessage);

// The UI thread owns the request and only publishes the result of the current request.
internal sealed class HistoryLoad<T>(SemaphoreSlim lane)
{
    CancellationTokenSource? pending;
    long refreshAfter;

    public void Request(long intervalMilliseconds,Func<CancellationToken,T> read,Action<T> publish,Action failed)
        =>RequestAsync(intervalMilliseconds,ct=>Task.FromResult(read(ct)),publish,failed);

    public void RequestAsync(long intervalMilliseconds,Func<CancellationToken,Task<T>> read,Action<T> publish,Action failed)
    {
        if(pending is not null||Environment.TickCount64<refreshAfter)return;
        pending=new CancellationTokenSource();
        _=Run(pending,intervalMilliseconds,read,publish,failed);
    }

    public void Reset()
    {
        var previous=pending;
        pending=null;
        refreshAfter=0;
        previous?.Cancel();
    }

    async Task Run(CancellationTokenSource request,long intervalMilliseconds,Func<CancellationToken,Task<T>> read,Action<T> publish,Action failed)
    {
        T result=default!;
        bool success=false;
        try
        {
            await lane.WaitAsync(request.Token);
            try
            {
                request.CancelAfter(TimeSpan.FromSeconds(15));
                result=await Task.Run(()=>read(request.Token),request.Token);
                success=!request.IsCancellationRequested;
            }
            finally{lane.Release();}
        }
        catch(OperationCanceledException) when(request.IsCancellationRequested){}
        catch(Exception error){Paths.Log("chart-history",error);}
        finally
        {
            request.Dispose();
        }
        if(pending!=request)return;
        pending=null;
        refreshAfter=Environment.TickCount64+intervalMilliseconds;
        if(success)publish(result);
        else failed();
    }
}

internal sealed record MetricHistoryRequest(string Id,Storage Store,long Start,long End,IReadOnlyList<MetricHistoryLine> Lines,FleetDashboard? Fleet=null,string HostId="")
{
    public long Duration=>End-Start;
    public bool SameSelection(MetricHistoryRequest next)=>
        Id==next.Id&&ReferenceEquals(Store,next.Store)&&Fleet==next.Fleet&&HostId==next.HostId&&Duration==next.Duration&&Lines.SequenceEqual(next.Lines);
    public Task<MetricHistoryResult> Read(CancellationToken cancellation)=>Fleet!=null&&HostId.Length>0
        ? Fleet.ReadChartHistory(HostId,Store,new(Start,End,Lines.ToArray()),cancellation)
        : Task.FromResult(new MetricHistoryResult(Store.ReadMetricHistory(Start,End,Lines,cancellation),"No recorded samples in this range"));
}

internal sealed class MetricHistoryPlot : StackPanel
{
    readonly HistoryLoad<MetricHistoryResult> load;
    readonly WrapPanel legend=new(){Orientation=Orientation.Horizontal,ItemSpacing=16};
    readonly TrendChart chart;
    MetricHistoryRequest request;
    bool light;

    public MetricHistoryPlot(MetricHistoryRequest request,SemaphoreSlim lane,string automationName,string unit,double? maximum,int height,bool light,ChartEvent[]? events=null,Action<long,long>? shared=null,Action<long>? inspect=null,(long,long)? highlight=null)
    {
        this.request=request;
        this.light=light;
        load=new(lane);
        Spacing=6;
        chart=new TrendChart{Height=height,Unit=unit,MaxValue=maximum};
        chart.Events=events??[];
        chart.Inspect=inspect;
        chart.Highlight=highlight;
        relay=shared;
        chart.SelectWindow=(from,to)=>{
            if(relay!=null){relay(from,to);return;}
            zoom=from<to?(from,to):null;
            load.Reset();
            ClearPlot();
            Refresh();
        };
        AutomationProperties.SetName(chart,automationName);
        Children.Add(legend);
        Children.Add(chart);
        ClearPlot();
    }

    Action<long,long>? relay;
    (long From,long To)? zoom;
    MetricHistoryRequest Window=>zoom is {} z?request with{Start=z.From,End=z.To}:request;
    public string Id=>request.Id;

    public void UpdateFrom(MetricHistoryPlot next)
    {
        bool sameSelection=request.SameSelection(next.request)&&relay==next.relay&&Math.Abs(next.request.End-request.End)<15;
        relay=next.relay;
        request=next.request;
        chart.Events=next.chart.Events;chart.Inspect=next.chart.Inspect;chart.Highlight=next.chart.Highlight;chart.InvalidateVisual();
        if(!sameSelection)zoom=null;
        if(chart.MaxValue!=next.chart.MaxValue)
        {
            chart.MaxValue=next.chart.MaxValue;
            chart.InvalidateVisual();
        }
        if(!sameSelection)
        {
            load.Reset();
            ClearPlot();
        }
        if(light!=next.light)
        {
            light=next.light;
            ShowLegend(chart.Series);
        }
        if(this.IsAttachedToVisualTree())Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        load.Reset();
        base.OnDetachedFromVisualTree(e);
    }

    void Refresh()
    {
        var selected=Window;
        load.RequestAsync(selected.Duration<=86400?15_000:60_000,
            selected.Read,
            history=>Show(selected,history.Series,history.EmptyMessage),
            ()=>{chart.EmptyMessage="History is temporarily unavailable";chart.InvalidateVisual();});
    }

    void ClearPlot()=>Show(Window,request.Lines.Select(line=>new ChartSeries(line.Name,ImmutableArray<MetricPoint>.Empty,line.Color)).ToImmutableArray(),"Loading history…");

    void Show(MetricHistoryRequest window,ImmutableArray<ChartSeries> series,string emptyMessage)
    {
        chart.Series=series;
        chart.WindowStart=window.Start;
        chart.WindowEnd=window.End;
        chart.ExpectedIntervalSeconds=Storage.HistoryBucket(window.Start,window.End);
        chart.EmptyMessage=emptyMessage;
        chart.InvalidateVisual();
        ShowLegend(series);
    }

    void ShowLegend(IReadOnlyList<ChartSeries> series)
    {
        legend.Children.Clear();
        foreach(var item in series)
            legend.Children.Add(new TextBlock{Text="● "+item.Name+(item.Points.Count==0?" · no samples":" · "+DateTimeOffset.FromUnixTimeSeconds(item.Points[^1].Time).ToLocalTime().ToString("MMM d HH:mm")),FontSize=11,Foreground=Brush.Parse(MainWindow.ThemeInk(item.Color,light))});
    }
}
