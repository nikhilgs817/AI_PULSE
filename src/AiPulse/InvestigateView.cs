using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AiPulse;

// Investigate page: one interval, one shared time axis, and everything recorded about it.
public sealed partial class MainWindow
{
    int investigateSeconds=3600;
    (long Start,long End)? investigateWindow;
    long? investigateFocus;
    string investigateMetric="",investigateNotice="";
    HistoryLoad<(Investigation Value,bool Cached)>? investigationLoad;
    Investigation? investigation;
    bool investigationCached,investigationFailed;
    (Storage? Store,long Start,long End,long? Focus,string Metric,string Model,string Agent) investigationKey;
    // Page-wide filters set the interval too, unless one was picked here.
    (long Start,long End)? FixedWindow=>investigateWindow??(linkedRange&&(focus!=null||scopeLab!=null)?(Math.Max(ScopeStart(0),ScopeEnd-Storage.MaxInvestigation),ScopeEnd):null);
    int LiveSeconds=>linkedRange&&investigateWindow==null?(int)Math.Min(overviewSeconds,Storage.MaxInvestigation):investigateSeconds;

    int logLevel=2;
    bool logAllHosts;
    HistoryLoad<(List<HostLog> Value,bool Cached)>? logLoad;
    List<HostLog>? foundLogs;
    bool logsCached,logsFailed;

    string openTrace="";
    HistoryLoad<(List<HostSpan> Value,bool Cached)>? traceLoad;
    List<HostSpan>? traceSpans;
    bool traceCached,traceFailed;

    /// <summary>Opens Investigate around one moment. Used by chart clicks, spikes, alerts and events.</summary>
    void InspectAt(long time)=>InspectAt(time,"");
    void InspectAt(long time,string metric)
    {
        // Enough time on both sides to show what is typical.
        long end=Math.Min(J.Now,time+1800);
        investigateWindow=(Math.Min(time,end)-1800,end);
        investigateFocus=time;investigateMetric=metric;investigateNotice="";
        ResetInvestigation();ResetLogSearch();
        if(page!="Investigate"){page="Investigate";scroller=null;layoutPage=null;}
        RenderBody();
    }
    void InvestigateRange(long start,long end)
    {
        // Double-click on a chart sends an empty range: return to the live window.
        investigateWindow=end>start?(start,end):null;
        investigateFocus=null;investigateMetric="";investigateNotice="";
        ResetInvestigation();ResetLogSearch();RenderBody();
    }
    void ResetInvestigation(){investigationLoad?.Reset();investigation=null;investigationFailed=false;investigationKey=default;}
    void ResetLogSearch(){logLoad?.Reset();foundLogs=null;logsFailed=false;}
    void OpenTrace(string id){openTrace=openTrace==id?"":id;traceLoad?.Reset();traceSpans=null;traceFailed=false;RenderBody();}
    string InvestigatedHost=>fleet?.SelectedHost??"";

    void PublishInvestigation(){if(page=="Investigate"&&!localService.Settings.Compact)RenderBody();}

    void LoadInvestigation(long start,long end)
    {
        var store=service.Store;var remote=fleet;string host=InvestigatedHost;
        // A live window moves with the clock, so only its choices identify it.
        (Storage?,long,long,long?,string,string,string) key=(store,FixedWindow?.Start??LiveSeconds,FixedWindow?.End??0L,investigateFocus,investigateMetric,scopeModel,scopeAgent);
        if(key!=investigationKey){ResetInvestigation();investigationKey=key;}
        var query=new InvestigationQuery(start,end,investigateFocus,investigateMetric,scopeModel,scopeAgent);
        investigationLoad??=new(historyLane);
        investigationLoad.RequestAsync(FixedWindow!=null&&end<J.Now-300?120_000:15_000,
            ct=>remote!=null&&host!=""?remote.Investigate(host,store,query,ct):Task.FromResult((store.Investigate(query,ct),false)),
            r=>{investigation=r.Item1;investigationCached=r.Item2;investigationFailed=false;PublishInvestigation();},
            ()=>{investigationFailed=true;PublishInvestigation();});
    }
    void LoadLogs(long start,long end)
    {
        var store=service.Store;var remote=fleet;string host=InvestigatedHost,name=service.HostName;
        var query=new LogQuery(start,end,Query.Trim(),LogText.Levels[logLevel],Host:logAllHosts?"":host,Limit:200);
        logLoad??=new(historyLane);
        logLoad.RequestAsync(15_000,
            ct=>remote!=null&&host!=""?remote.SearchLogs(host,name,store,query,ct):Task.FromResult((store.SearchLogs(query,ct).Select(e=>new HostLog("",name,e)).ToList(),false)),
            r=>{foundLogs=r.Item1;logsCached=r.Item2;logsFailed=false;PublishInvestigation();},
            ()=>{logsFailed=true;PublishInvestigation();});
    }
    void LoadTrace()
    {
        var store=service.Store;var remote=fleet;string host=InvestigatedHost,name=service.HostName,id=openTrace;
        traceLoad??=new(historyLane);
        traceLoad.RequestAsync(30_000,
            ct=>remote!=null&&host!=""?remote.Trace(host,name,store,id,ct):Task.FromResult((store.TraceSpans(id,ct).Select(s=>new HostSpan("",name,s)).ToList(),false)),
            r=>{traceSpans=r.Item1;traceCached=r.Item2;traceFailed=false;PublishInvestigation();},
            ()=>{traceFailed=true;PublishInvestigation();});
    }

    static string At(long seconds)=>DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("MMM d HH:mm:ss");
    Button Named(string label,string name,Action action){var b=Btn(label);AutomationProperties.SetName(b,name);b.Click+=(_,_)=>action();return b;}

    Control InvestigatePage()
    {
        long now=J.Now;
        long start=FixedWindow?.Start??now-LiveSeconds,end=FixedWindow?.End??now;
        LoadInvestigation(start,end);LoadLogs(start,end);if(openTrace!="")LoadTrace();
        var stack=new StackPanel{Spacing=16};
        stack.Children.Add(Heading("Investigate","Hardware, workloads, events, logs and traces for one interval"));

        var row=new WrapPanel{ItemSpacing=8,LineSpacing=6};
        foreach(var (label,seconds) in new[]{("15 minutes",900),("1 hour",3600),("6 hours",21600),("24 hours",86400),("7 days",604800)})
        {
            var b=Named(label,"Investigate last "+label,()=>{linkedRange=false;ResetWindow();investigateSeconds=seconds;InvestigateRange(0,0);});
            if(FixedWindow==null&&LiveSeconds==seconds)b.Background=Selected;
            row.Children.Add(b);
        }
        if(investigateWindow!=null)
        {
            row.Children.Add(Named("Wider","Widen interval",()=>{long pad=Math.Max(60,(end-start)/2);long s=start-pad,e=Math.Min(J.Now,end+pad);if(e-s<=Storage.MaxInvestigation){investigateWindow=(s,e);ResetInvestigation();ResetLogSearch();}RenderBody();}));
            row.Children.Add(Named("Live","Return to live interval",()=>InvestigateRange(0,0)));
        }
        var save=Named("Save report","Save investigation report",SaveInvestigation);save.IsEnabled=investigation!=null;row.Children.Add(save);
        row.Children.Add(Text($"{At(start)} – {At(end)}"+(FixedWindow!=null?" · fixed":""),12,"#8ba0bd"));
        stack.Children.Add(row);
        if(investigateNotice!="")stack.Children.Add(Text(investigateNotice,12,"#59dfae"));

        stack.Children.Add(FindingsCard());
        stack.Children.Add(InvestigationCharts(start,end));
        if(investigation is {} found){stack.Children.Add(WorkloadCard(found));stack.Children.Add(EventCard(found));}
        stack.Children.Add(LogCard());
        stack.Children.Add(TraceCard());
        return stack;
    }

    Control FindingsCard()
    {
        var s=new StackPanel{Spacing=8};
        s.Children.Add(Text(investigation?.Focus is {} spike?"What happened · "+spike.Label+" spike":"What happened",16,null,true));
        if(investigation is not {} found)
        {
            if(investigationFailed)s.Children.Add(Text("This interval could not be read. It will be retried.",12,"#e8b65f"));
            else{s.Children.Add(Text("Reading the interval…",12,"#8ba0bd"));s.Children.Add(Busy());}
            return Card(s);
        }
        if(investigationCached)s.Children.Add(Text("The hub is unavailable or older than 5.0. This uses the copy kept on this desktop.",12,"#e8b65f"));
        foreach(var line in found.Findings)s.Children.Add(Text("•  "+line,13));
        if(found.Spikes.Count>0)
        {
            s.Children.Add(Text($"Spikes in this interval · {found.Spikes.Count}",13,null,true));
            var spikes=new WrapPanel{ItemSpacing=8,LineSpacing=8};
            foreach(var p in found.Spikes.OrderByDescending(p=>p.Peak).Take(16))
            {
                string value=p.Unit=="%"?$"{p.Value:0}%":$"{p.Value:0.#} {p.Unit}";
                var b=Named($"{p.Label} {value} · {At(p.Peak)}",$"Investigate {p.Label} spike at {At(p.Peak)}",()=>InspectAt(p.Peak,p.Metric));
                b.FontSize=12;if(found.Focus==p)b.Background=Selected;
                spikes.Children.Add(b);
            }
            s.Children.Add(spikes);
        }
        else if(found.Metrics.Count>0)s.Children.Add(Text("No spikes. Readings stayed close to what is typical for this interval.",12,"#8ba0bd"));
        return Card(s);
    }

    Control InvestigationCharts(long start,long end)
    {
        var s=new StackPanel{Spacing=8};
        s.Children.Add(Text("Hardware",16,null,true));
        s.Children.Add(Text("All charts share this interval. Click a point to investigate it, drag to zoom, double-click to go back to live.",11,"#8ba0bd"));
        (long,long)? highlight=investigation?.Focus is {} f?(f.Start,f.End):null;
        var events=(investigation?.Events??[]).Select(e=>new ChartEvent(e.Time,e.Title)).ToArray();
        void Chart(string id,string title,string unit,double? maximum,IReadOnlyList<MetricHistoryLine> lines)
        {
            s.Children.Add(Text(title,12,"#9eb1ca",true));
            s.Children.Add(new MetricHistoryPlot(new("investigate:"+id,service.Store,start,end,lines,fleet,InvestigatedHost),historyLane,"Investigate "+title,unit,maximum,150,LightTheme,events,InvestigateRange,InspectAt,highlight));
        }
        Chart("utilization","CPU / GPU utilization","%",100,[new("CPU","cpu.load","#40d5ed"),GpuUtilizationLine]);
        Chart("memory","Memory in use","GiB",null,[new("System memory","ram.used","#40d5ed"),new("GPU local memory","gpu.local","#ad8bfa",OmitWhenEmpty:true),new("GPU shared memory","gpu.shared","#ff9e64",OmitWhenEmpty:true)]);
        Chart("temperature","Temperature","°C",null,TemperatureLines(includeCpu:true));
        // Which model held the GPU, over the same axis.
        string[] colors=["#59dfae","#ff9e64","#bba3ff","#e8d45f","#5aa9ff","#f78fd2"];
        var models=(investigation?.Resources??[]).Where(r=>r.Kind=="Model").Take(6).ToList();
        if(models.Count>0)Chart("models","Memory by model","GiB",null,models.Select((m,i)=>new MetricHistoryLine(m.Name,(m.GpuGiB>0?Storage.ModelGpu:Storage.ModelMemory)+m.Name,colors[i],OmitWhenEmpty:true)).ToArray());
        return Card(s);
    }

    Control WorkloadCard(Investigation found)
    {
        var s=new StackPanel{Spacing=10};
        s.Children.Add(Text(found.Focus!=null?"Work during the spike":"Work during this interval",16,null,true));
        s.Children.Add(Text($"{At(found.From)} – {At(found.To)} · Busy is the time at least one request was open. It shows overlap, not each request's share of the hardware.",11,"#8ba0bd"));
        if(found.Workloads.Count==0)s.Children.Add(Text("No recorded requests overlapped. Clients that bypass Ollama capture and OTLP are not visible here.",12));
        else s.Children.Add(Table(["Model","Agent / source","Busy","Requests","Tokens in / out"],found.Workloads.Select(w=>new[]
        {
            w.Model==""?"—":w.Model,w.Agent==""?w.Source:w.Agent+"\n"+w.Source,w.BusySeconds>0?$"{w.BusySeconds:0.#} s · {Math.Min(1,w.Overlap)*100:0}%":"No duration",
            w.Requests.ToString("N0")+(w.Failed>0?$"\n{w.Failed:N0} failed":""),$"{J.Count(w.Input)} / {J.Count(w.Output)}"
        }),"2*,1.6*,1.2*,*,1.3*"));
        var timed=found.Requests.Where(r=>r.EndMs>r.StartMs).ToList();
        if(timed.Count>0)s.Children.Add(new AgentTimeline{Traces=timed,From=found.From*1000,To=found.To*1000,Height=AgentTimeline.HeightFor(timed),LightTheme=LightTheme});
        if(found.Resources.Count>0)
            s.Children.Add(Table(["Loaded models and apps","GPU memory · peak","Memory · peak","CPU · average"],found.Resources.Select(r=>new[]{r.Name+(r.Kind=="App"?" processes":""),J.Size(r.GpuGiB),J.Size(r.MemoryGiB),r.Cpu is double c?$"{c:0.#}%":"—"}),"2*,*,*,*"));
        else s.Children.Add(Text("Per-model and per-app consumption is recorded from version 5.0 onward.",11,"#8ba0bd"));
        return Card(s);
    }

    Control EventCard(Investigation found)
    {
        var s=new StackPanel{Spacing=6};
        s.Children.Add(Text($"Events · {found.Events.Count}",16,null,true));
        if(found.Events.Count==0)s.Children.Add(Text("No model, agent, deployment, crash or alert events in this interval.",12));
        foreach(var e in found.Events.Take(40))
        {
            bool crash=e.Title.StartsWith("Crash",StringComparison.Ordinal);
            var line=new Grid{ColumnDefinitions=new ColumnDefinitions("112,*,Auto"),ColumnSpacing=8};
            line.Children.Add(Text(At(e.Time),12,"#8ba0bd"));
            var title=Text(e.Title,12,crash?"#ff6b7a":null,crash);Grid.SetColumn(title,1);line.Children.Add(title);
            var go=Named("Focus","Focus on "+e.Title+" at "+At(e.Time),()=>InspectAt(e.Time));go.FontSize=11;go.Padding=new Thickness(8,3);Grid.SetColumn(go,2);line.Children.Add(go);
            s.Children.Add(line);
        }
        if(found.Events.Count>40)s.Children.Add(Text("Newest 40 shown. Zoom in to see the rest.",11,"#8ba0bd"));
        return Card(s);
    }

    Control LogCard()
    {
        var s=new StackPanel{Spacing=8};
        s.Children.Add(Text("Logs"+(foundLogs is {} f?$" · {f.Count}{(f.Count>=200?"+":"")}":""),16,null,true));
        var row=new WrapPanel{ItemSpacing=8,LineSpacing=6};
        for(int i=0;i<LogText.Levels.Length-1;i++)
        {
            int level=i;var b=Named(LogText.Levels[i]+" and above","Log level "+LogText.Levels[i],()=>{logLevel=level;ResetLogSearch();RenderBody();});
            b.FontSize=12;if(logLevel==i)b.Background=Selected;row.Children.Add(b);
        }
        if(fleet!=null)
        {
            var all=Named(logAllHosts?"All hosts":"This host","Toggle log hosts",()=>{logAllHosts=!logAllHosts;ResetLogSearch();RenderBody();});
            all.FontSize=12;if(logAllHosts)all.Background=Selected;row.Children.Add(all);
        }
        s.Children.Add(row);
        if(logsCached)s.Children.Add(Text("Showing only the selected host's copy on this desktop because the hub did not answer.",12,"#e8b65f"));
        if(foundLogs==null)s.Children.Add(Text(logsFailed?"Logs could not be read. The search will be retried.":"Searching…",12,"#8ba0bd"));
        else if(foundLogs.Count==0)s.Children.Add(Text(Query.Trim()==""?"No lines at this level in the interval.":$"Nothing matches “{Query.Trim()}” in this interval.",12));
        else foreach(var item in foundLogs.Take(100))
        {
            var e=item.Entry;
            var line=new Grid{ColumnDefinitions=new ColumnDefinitions("112,48,118,*,Auto"),ColumnSpacing=8};
            void Cell(Control c,int column){Grid.SetColumn(c,column);line.Children.Add(c);}
            Cell(Text(At(e.Time),12,"#8ba0bd"),0);
            Cell(Text(e.Level,11,LogText.Rank(e.Level)>=3?"#ff6b7a":e.Level=="WARN"?"#e8b65f":"#8ba0bd",true),1);
            Cell(Text((logAllHosts?item.Host+" · ":"")+e.Source,12,"#9eb1ca"),2);
            Cell(Text(e.Message+(e.Agent!=""?" · "+e.Agent:"")+(e.Model!=""?" · "+e.Model:""),12),3);
            if(e.TraceId!=""){var b=Named("Trace","Open trace "+e.TraceId,()=>OpenTrace(e.TraceId));b.FontSize=11;b.Padding=new Thickness(8,3);Cell(b,4);}
            s.Children.Add(line);
        }
        if(foundLogs?.Count>100)s.Children.Add(Text("Newest 100 shown. Search or zoom in to narrow them.",11,"#8ba0bd"));
        return Card(s);
    }

    Control TraceCard()
    {
        var s=new StackPanel{Spacing=8};
        s.Children.Add(Text("Distributed traces",16,null,true));
        var traces=investigation?.Traces??[];
        if(traces.Count==0&&openTrace=="")
            s.Children.Add(Text("No linked spans in this interval. Services that share a trace ID and export OTLP to AI Pulse appear here, across hosts.",12));
        foreach(var t in traces.Take(12))
        {
            var line=new Grid{ColumnDefinitions=new ColumnDefinitions("112,*,Auto"),ColumnSpacing=8};
            line.Children.Add(Text(At(t.StartMs/1000),12,"#8ba0bd"));
            var text=Text($"{t.Services} · {t.Spans} span{(t.Spans==1?"":"s")} here · {(t.EndMs-t.StartMs):N0} ms"+(t.Failed?" · ERROR":""),12,t.Failed?"#ff6b7a":null);Grid.SetColumn(text,1);line.Children.Add(text);
            var b=Named(openTrace==t.TraceId?"Close":"Open","Open trace "+t.TraceId,()=>OpenTrace(t.TraceId));b.FontSize=11;b.Padding=new Thickness(8,3);Grid.SetColumn(b,2);line.Children.Add(b);
            s.Children.Add(line);
        }
        if(openTrace=="")return Card(s);
        s.Children.Add(Text("Trace "+openTrace.ToLowerInvariant(),13,null,true));
        if(traceSpans==null){s.Children.Add(Text(traceFailed?"The trace could not be read. It will be retried.":"Collecting spans…",12,"#8ba0bd"));return Card(s);}
        var hosts=traceSpans.Select(x=>x.Host).Distinct().ToList();
        s.Children.Add(Text($"{traceSpans.Count} span{(traceSpans.Count==1?"":"s")} from {string.Join(", ",hosts)}."+(hosts.Count>1?" Hosts use their own clocks, so small offsets between them are expected.":"")+(traceCached?" Only this desktop's copy was available.":""),12,"#8ba0bd"));
        if(traceSpans.Count>0)s.Children.Add(TraceTree(traceSpans));
        return Card(s);
    }

    /// <summary>Depth-first order with a depth for each span. A span whose parent is missing starts its own branch.</summary>
    internal static List<(HostSpan Item,int Depth,bool Orphan)> TraceOrder(IReadOnlyList<HostSpan> spans)
    {
        var unique=spans.DistinctBy(s=>s.Span.SpanId).ToList();
        var known=unique.Select(s=>s.Span.SpanId).ToHashSet();
        var children=unique.ToLookup(s=>known.Contains(s.Span.ParentSpanId)?s.Span.ParentSpanId:"");
        var order=new List<(HostSpan,int,bool)>();var seen=new HashSet<string>();
        void Visit(HostSpan s,int depth)
        {
            if(depth>64||!seen.Add(s.Span.SpanId))return;
            order.Add((s,depth,depth==0&&s.Span.ParentSpanId!=""));
            foreach(var child in children[s.Span.SpanId].OrderBy(c=>c.Span.StartMs))Visit(child,depth+1);
        }
        foreach(var root in children[""].OrderBy(r=>r.Span.StartMs))Visit(root,0);
        foreach(var rest in unique.Where(s=>!seen.Contains(s.Span.SpanId)).ToList())Visit(rest,0); // damaged traces can contain a cycle
        return order;
    }
    Control TraceTree(List<HostSpan> spans)
    {
        long first=spans.Min(s=>s.Span.StartMs),total=Math.Max(1,spans.Max(s=>s.Span.EndMs)-first);
        string[] colors=["#5aa9ff","#59dfae","#ff9e64","#bba3ff","#e8d45f","#f78fd2"];
        var hosts=spans.Select(s=>s.Host).Distinct().ToList();
        var rows=new StackPanel{Spacing=4};
        foreach(var (item,depth,orphan) in TraceOrder(spans).Take(200))
        {
            var span=item.Span;
            var line=new Grid{ColumnDefinitions=new ColumnDefinitions("1.4*,*"),ColumnSpacing=10};
            string name=string.Join(" ",new[]{span.Source.Replace("OTLP · ",""),span.Agent,span.Model}.Where(x=>x!="").Distinct());
            var label=Text($"{name} · {span.Outcome}"+(hosts.Count>1?" · "+item.Host:"")+(orphan?" · parent not received":"")+(span.Failed?" · ERROR":""),12,span.Failed?"#ff6b7a":null);
            label.Margin=new Thickness(Math.Min(depth,12)*14,0,0,0);line.Children.Add(label);
            double before=(span.StartMs-first)/(double)total,width=Math.Max(.004,(span.EndMs-span.StartMs)/(double)total);
            var bar=new Grid{ColumnDefinitions=new ColumnDefinitions(FormattableString.Invariant($"{Math.Max(0,before):0.#####}*,{width:0.#####}*,{Math.Max(0,1-before-width):0.#####}*")),MinHeight=16};
            var fill=new Border{Background=Brush.Parse(span.Failed?"#ff6b7a":colors[hosts.IndexOf(item.Host)%colors.Length]),CornerRadius=new CornerRadius(3),Height=10,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(fill,1);bar.Children.Add(fill);Grid.SetColumn(bar,1);line.Children.Add(bar);
            ToolTip.SetTip(line,$"{item.Host}\n+{span.StartMs-first:N0} ms · {span.EndMs-span.StartMs:N0} ms\nSpan {span.SpanId}\nParent {span.ParentSpanId}");
            rows.Children.Add(line);
        }
        if(spans.Count>200)rows.Children.Add(Text("First 200 spans shown.",11,"#8ba0bd"));
        return rows;
    }

    void SaveInvestigation()
    {
        if(investigation is not {} found)return;
        try
        {
            var folder=Directory.CreateDirectory(Path.Combine(Paths.Root,"exports"));
            string file=Path.Combine(folder.FullName,"investigation-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".md");
            File.WriteAllText(file,InvestigationFindings.Report(found,service.HostName));
            investigateNotice="Saved "+file;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Paths.Log("investigation-report",e);investigateNotice="The report could not be saved. Check available space and folder access.";}
        RenderBody();
    }
}
