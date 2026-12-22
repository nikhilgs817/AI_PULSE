using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Platform;
using Avalonia.Media.Imaging;
using System.Diagnostics;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using System.Collections.Immutable;

namespace AiPulse;

// Models, Agents, History and Alerts pages.
public sealed partial class MainWindow
{
    Control ModelsPage()
    {
        var stack=new StackPanel{Spacing=18};stack.Children.Add(Heading("Models","Installed is different from loaded. Generating is confirmed only for observed requests."));stack.Children.Add(ModelsList(false));stack.Children.Add(ModelInsights());
        var inventory=new StackPanel{Spacing=12};inventory.Children.Add(Text("Installed inventory",15,null,true));inventory.Children.Add(Table(["Model","Host","Quantization","Disk size"],service.Ollama.Installed.Where(MatchesModel).Select(m=>new[]{m.Name,ModelHost(m),m.Quantization,J.Size(m.MemoryGiB)}),"2*,*,*,*"));stack.Children.Add(Card(inventory));
        stack.Children.Add(Text("Recent observed requests",16,null,true));stack.Children.Add(Table(["Model","Input","Output","Decode tok/s","Duration","Outcome"],service.Store.UsageSince(J.Now-86400).Where(u=>u.Source=="Ollama").Take(100).Select(u=>new[]{u.Model,u.Status!="Completed"?"—":J.Count(u.Input),u.Status!="Completed"?"—":J.Count(u.Output),u.DecodeRate?.ToString("0.0")??"—",u.DurationMs.HasValue?$"{u.DurationMs/1000:0.0}s":"—",u.Status}),"2*,*,*,*,*,2*"));return stack;
    }
    Control ModelsList(bool inventory)
    {
        var stack=new StackPanel{Spacing=12};stack.Children.Add(Text("Loaded models · "+service.Ollama.Models.Count(MatchesModel),16,null,true));
        foreach(var status in service.Ollama.Status)stack.Children.Add(Text(status.Key+"  ·  "+status.Value,11,status.Value=="Connected"?"#59dfae":"#e8b65f"));
        if(service.Ollama.Status.ContainsKey(Ollama.DirectIpv6Host))
            stack.Children.Add(Text("A separate Ollama instance is reachable on IPv6. Its direct requests bypass AI Pulse token capture.",12,"#e8b65f"));
        if(service.Ollama.Models.Count(MatchesModel)>0)
        {
            var largest=service.Store.LargestPrompt(J.Now-86400);
            string Context(ModelInfo m)=>m.Context<=0?"—":largest.TryGetValue(m.Name,out long peak)&&peak>0?$"{J.Count(m.Context)}\nlargest prompt {Math.Min(999,100.0*peak/m.Context):0}%":J.Count(m.Context);
            stack.Children.Add(Table(["Model / host","State","Model memory","GPU-reported","Context · 24 h peak use"],service.Ollama.Models.Where(MatchesModel).Select(m=>new[]{m.Name+"\n"+ModelHost(m),m.State,J.Size(m.MemoryGiB),J.Size(m.GpuGiB),Context(m)}),"2.2*,*,*,*,1.2*"));
        }
        else stack.Children.Add(Text("Ollama has not reported any resident models.",13,"#8da1bd"));
        var runners=service.OllamaRunners;
        if(runners.Count>0)
        {
            stack.Children.Add(Text("Ollama runner processes",14,null,true));
            stack.Children.Add(Text("Runner memory can rise during loading, before Ollama reports a resident model.",12,"#8da1bd"));
            stack.Children.Add(Table(["Process","PID","Working set"],runners.Select(r=>new[]{r.Name,r.Id.ToString(),J.Size(r.MemoryMiB/1024)}),"2*,*,*"));
        }
        if(inventory){stack.Children.Add(Text("Installed inventory",15,null,true));stack.Children.Add(Table(["Model","Host","Quantization","Disk size"],service.Ollama.Installed.Where(MatchesModel).Select(m=>new[]{m.Name,ModelHost(m),m.Quantization,J.Size(m.MemoryGiB)}),"2*,*,*,*"));}
        return Card(stack);
    }
    Control AgentsPage()
    {
        var stack=new StackPanel{Spacing=16};stack.Children.Add(Heading("Agents","Live app resources and retained session activity"));stack.Children.Add(AgentActivity());
        stack.Children.Add(AgentResourcePanel(service.AgentApps,service.ProcessSampleTime,service.UnreadableProcesses));
        long now=ScopeEnd;
        var spawns=ScopeSpawns(ScopeStart(J.DayStart(DateTimeOffset.FromUnixTimeSeconds(now),TimeZoneInfo.Local)),now);
        stack.Children.Add(Metric(linkedRange?"Agent spawns · range":"Agent spawns today",spawns.Count==0?"—":spawns.Sum(s=>s.Count).ToString("N0"),
            spawns.Count==0?"No matching agent starts reported. Coverage requires supported agent metadata or a lifecycle exporter.":string.Join(" · ",spawns.Select(s=>$"{s.Source} {s.Count:N0}"))));
        stack.Children.Add(Text("Session activity & tokens",16,null,true));
        stack.Children.Add(Text(service.AgentStatus,12,"#8ba0bd"));
        stack.Children.Add(Message("Metadata only","Input/output/cache tokens are read from supported local session records. Prompts, replies and tool output are not stored. Quiet sessions are not assumed completed."));
        var sessions=service.Store.Sessions(service.Settings.RetentionDays,Query,ScopeStart(now-service.Settings.RetentionDays*86400L),now,scopeModel,scopeAgent);stack.Children.Add(Table(["Source / session","Model","State","Input","Output","Last activity"],sessions.Select(s=>new[]{s.Source+"\n"+s.Id[..Math.Min(12,s.Id.Length)],s.Model,J.Now-s.LastSeen>300&&s.State is "Working" or "Recent activity"?"Quiet / unknown":s.State,J.Count(s.Input),J.Count(s.Output),DateTimeOffset.FromUnixTimeSeconds(s.LastSeen).ToLocalTime().ToString("MMM d HH:mm")}),"1.5*,1.7*,1.3*,*,*,1.3*"));
        if(sessions.Count==0)stack.Children.Add(Text("No sessions match. Search includes all retained sessions; up to 100 results are shown.",13,"#8da1bd"));return stack;
    }
    int historySeconds=86400;
    HistoryLoad<HistoryPageSnapshot>? historyPageLoad;
    HistoryPageSnapshot? historyPageSnapshot;
    ImmutableArray<HistoryMetric> historyMetrics=[];
    Storage? historyPageStore;
    int historySummarySeconds;
    bool historyPageUnavailable;

    void StopHistoryPage()
    {
        historyPageLoad?.Reset();
        historyPageSnapshot=null;
        historyMetrics=[];
        historyPageStore=null;
        historyPageUnavailable=false;
    }

    void LoadHistoryPage(long since,long end)
    {
        var store=service.Store;
        if(!ReferenceEquals(historyPageStore,store))StopHistoryPage();
        if(historySummarySeconds!=historySeconds)
        {
            historyPageLoad?.Reset();
            historyPageSnapshot=null;
            historyPageUnavailable=false;
        }
        historyPageStore=store;
        historySummarySeconds=historySeconds;
        historyPageLoad??=new(historyLane);
        var model=scopeModel;var agent=scopeAgent;
        historyPageLoad.Request(historySeconds<=86400?15_000:60_000,ct=>store.ReadHistoryPage(since,end,ct,model,agent),
            snapshot=>
            {
                historyPageSnapshot=snapshot;
                historyMetrics=snapshot.Metrics;
                historyPageUnavailable=false;
                Publish();
            },
            ()=>{historyPageUnavailable=true;Publish();});

        void Publish()
        {
            if(page=="History"&&!overviewDragPending&&!overviewShelfOpen&&
                !this.GetVisualDescendants().OfType<ComboBox>().Any(combo=>combo.IsDropDownOpen))RenderBody();
        }
    }

    Control HistoryPage()
    {
        int retention=service.Settings.RetentionDays;
        historySeconds=Math.Min(historySeconds,retention*86400);
        var stack=new StackPanel{Spacing=18};

        long historyEnd=ScopeEnd,since=ScopeStart(historyEnd-historySeconds);
        LoadHistoryPage(since,historyEnd);
        var tokens=historyPageSnapshot is {} totals
            ?Metric("OBSERVED TOKENS",J.Count(totals.Input+totals.Output),$"Input {J.Count(totals.Input)} · output {J.Count(totals.Output)} · cached input {J.Count(totals.Cached)} (subset)")
            :Metric("OBSERVED TOKENS","—",historyPageUnavailable?"History is temporarily unavailable":"Loading history…");
        OverviewTile MetricGraph(string id,string label,string unit,bool optional=false) =>
            new(id,label,2,()=>MetricChart("history:"+id,label,since,historyEnd,unit,unit=="%"?100:null,
                [new(label,id,"#40d5ed")]),Optional:optional);

        var graphs=new List<OverviewTile>
        {
            new("gpu.load","GPU utilization",2,()=>MetricChart("history:gpu.load","GPU utilization",since,historyEnd,"%",100,
                [GpuUtilizationLine])),
            new("gpu.temperature","GPU temperature",2,()=>MetricChart("history:gpu.temperature","GPU temperature",since,historyEnd,"°C",null,
                TemperatureLines(includeCpu:false))),
            MetricGraph("cpu.load","CPU utilization","%"),
            MetricGraph("ram.used","System memory used","GiB")
        };
        var saved=(localService.Settings.HistoryGraphOrder??[]).ToHashSet(StringComparer.Ordinal);
        var defaultIds=graphs.Select(graph=>graph.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var metric in historyMetrics)
        {
            if(defaultIds.Contains(metric.Id)||string.IsNullOrWhiteSpace(metric.Unit)||
               !metric.HasSamples&&!saved.Contains(metric.Id))continue;
            var label=string.IsNullOrWhiteSpace(metric.Device)||metric.Name.Contains(metric.Device,StringComparison.OrdinalIgnoreCase)
                ? metric.Name : metric.Name+" · "+metric.Device;
            graphs.Add(MetricGraph(metric.Id,label,metric.Unit,optional:true));
        }
        stack.Children.Add(WidgetLayout(graphs,history:true,summary:tokens));
        var export=Btn("Export usage CSV");export.Click+=async(_,_)=>{export.IsEnabled=false;try{notice="Saved "+await Task.Run(service.Export);}catch(Exception e){Paths.Log("export",e);notice="Export failed. Check available space and folder access.";}RenderBody();};stack.Children.Add(export);if(notice!="")stack.Children.Add(Text(notice,11,"#59dfae"));return stack;
    }
    Control AlertsPage()
    {
        var stack=new StackPanel{Spacing=14};stack.Children.Add(Heading("Alerts","Rules, incidents and notifications · nothing is stopped or changed for you"));stack.Children.Add(IncidentsCard());stack.Children.Add(RulesCard());stack.Children.Add(ChannelsCard());stack.Children.Add(WindowsCard());stack.Children.Add(OperationsCard());stack.Children.Add(HealthCard());var alerts=service.Store.Alerts();foreach(var a in alerts.Where(a=>a.Active)){stack.Children.Add(Message(a.Title,a.Detail));stack.Children.Add(Named("Investigate from "+At(a.Time),"Investigate alert "+a.Title,()=>InspectAt(a.Time)));}if(!alerts.Any(a=>a.Active))stack.Children.Add(Message("No built-in checks need attention","Monitoring temperature, memory pressure, storage and backup health."));stack.Children.Add(Text("Built-in checks",15,null,true));stack.Children.Add(Table(["Check","State","Changed"],alerts.Select(a=>new[]{a.Title,a.Active?"Attention":"Clear",DateTimeOffset.FromUnixTimeSeconds(a.Time).ToLocalTime().ToString("MMM d HH:mm")}),"2*,*,*"));return stack;
    }
}
