using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace AiPulse;

/// <summary>What the person chose in the new interface. Kept in its own folder, apart from the settings of the monitor.</summary>
internal sealed class WebChoices
{
    public AiChoice Ai {get;set;}=new();
    public string CopyFolder {get;set;}="";
    public int ReportDays {get;set;}=90;
    /// <summary>"Look for a new version" also counts previews.</summary>
    public bool Previews {get;set;}
    public string SweepModel {get;set;}="";
    public string EvalsModel {get;set;}="";
    public string EvalsSuite {get;set;}="";
    public string Prometheus {get;set;}="";
    /// <summary>The network adapter of the chart: auto, all or its id. Nothing yet means as the settings say.</summary>
    public string? Adapter {get;set;}
    /// <summary>Stay by the clock when the window is closed. Nothing yet means yes when this app does the recording.</summary>
    public bool? Tray {get;set;}
    public GlassChoice Glass {get;set;}=new();
    public JsonElement? Boards {get;set;}
    /// <summary>The Windows tasks on the hub. Nothing yet means they were never looked for.</summary>
    public List<string>? Tasks {get;set;}
    /// <summary>The page's own web address behind Cloudflare Access. All four, or the page answers on this computer only.</summary>
    public string? PublicHost {get;set;}
    public string? AccessTeam {get;set;}
    public string? AccessAudience {get;set;}
    public List<string>? AllowedEmails {get;set;}
}

/// <summary>Turns the data source into what the pages show, and carries out what their buttons ask for.</summary>
internal sealed partial class WebApi : IDisposable
{
    readonly WebSource data;
    readonly string sourceRoot,choicesFile=Path.Combine(Paths.Root,"web.json");
    readonly WebChoices choices;
    readonly WebQuotas quotas;
    readonly WebAi ai=new();
    readonly JobHub jobs;
    readonly LabSessions labs=new(Paths.Root);
    readonly WebDisk disk;
    readonly CancellationTokenSource stop=new();
    readonly ConcurrentDictionary<string,(long Until,Task<object> Value)> cache=new();
    internal string Mode=>data.Mode;
    /// <summary>Who may come in through the web address. Null keeps the page on this computer.</summary>
    internal CfAccess? Access {get;set;}
    internal long LastRequest=J.Now;
    internal event Action? StopRequested;
    /// <summary>Stay by the clock when the window is closed.</summary>
    internal bool TrayOn=>choices.Tray??(Owner&&!Demo);
    bool Demo=>data.Mode=="demo";
    bool Owner=>data.Locked==null;

    /// <summary>Set when this runs on a server, behind its own sign-in.</summary>
    internal WebServer? Server {get;}
    /// <summary>A report, export or pairing file this app made. Null for anything else.</summary>
    internal string? Made(string name)=>Path.GetFileName(name)==name&&Path.Combine(Exports,name) is var file&&File.Exists(file)?file:null;

    internal WebApi(WebSource data,string sourceRoot,WebServer? server=null)
    {
        this.data=data;this.sourceRoot=sourceRoot;Server=server;
        try{choices=File.Exists(choicesFile)?FleetFiles.Read<WebChoices>(choicesFile):new();}
        catch(Exception e)when(e is JsonException or InvalidDataException){Paths.Log("web-choices",e);File.Move(choicesFile,choicesFile+".damaged",true);choices=new();}
        Access=Demo||server!=null?null:CfAccess.From(choices);if(Access==null&&!string.IsNullOrWhiteSpace(choices.PublicHost))Paths.Log("web-address",new InvalidDataException("The web address stays closed. web.json needs PublicHost, AccessTeam, AccessAudience and AllowedEmails."));
        quotas=new(Demo,()=>data.Settings.ReadAgentUsage);disk=new(Demo,data.Settings,sourceRoot);jobs=new(Paths.Root,Jobs());if(Demo)tasks=new DemoTasks();
    }
    internal void Start(){quotas.Start();ListTasks();jobs.Start();}
    /// <summary>Writes down that this start finished a restart or put a copy back.</summary>
    internal void Came(string job,string text)=>jobs.Record(job,new(J.Now,true,text,0));
    void Save(){lock(choices)FleetFiles.Write(choicesFile,choices);}
    async Task<object> Cached(string key,int seconds,Func<Task<object>> make)
    {
        if(cache.TryGetValue(key,out var hit)&&hit.Until>J.Now)return await hit.Value;
        if(cache.Count>200)foreach(var old in cache.Where(c=>c.Value.Until<=J.Now).Select(c=>c.Key).ToList())cache.TryRemove(old,out _);
        var task=make();cache[key]=(J.Now+seconds,task);
        try{return await task;}catch{cache.TryRemove(key,out _);throw;}
    }
    static object? Series(IEnumerable<MetricPoint> points)=>points.Select(p=>new[]{p.Time,Math.Round(p.Average,3),Math.Round(p.Maximum,3)}).ToList();

    internal async Task<object> Get(string page,IQueryCollection q,CancellationToken ct)
    {
        string S(string key,string or="")=>q[key].FirstOrDefault() is {Length:>0 and <=600} v?v:or;
        long N(string key,long or)=>long.TryParse(q[key].FirstOrDefault(),out long v)?v:or;
        string host=S("host",data.DefaultHost);if(host!="all"&&!data.Hosts.Any(h=>h.Id==host))host=data.DefaultHost;
        string one=host=="all"?data.DefaultHost:host;long now=J.Now;
        return page switch
        {
            "now"=>await Now(host,one,S("model"),S("agent"),ct),
            "filters"=>await Cached("filters "+host,20,()=>Task.Run(()=>Filters(host))),
            "computers"=>await Task.Run(Computers,ct),
            "lanes"=>await Cached($"lanes {one} {N("sec",3600)} {N("to",0)} {S("model")} {S("agent")}",25,()=>Lanes(one,Math.Clamp(N("sec",3600),300,Storage.MaxInvestigation-60),N("to",0),S("model"),S("agent"))),
            "plot"=>await Cached($"plot {one} {q["ids"].FirstOrDefault()} {N("sec",3600)} {N("to",0)}",8,()=>Plot(one,q["ids"].FirstOrDefault()??"",Math.Clamp(N("sec",3600),300,365*86400L),N("to",0))),
            "held"=>await Cached($"held {one} {N("sec",3600)} {N("to",0)}",15,()=>Held(one,Math.Clamp(N("sec",3600),300,31*86400L),N("to",0))),
            "marks"=>await Marks(one,Math.Clamp(N("sec",3600),300,365*86400L),N("to",0),ct),
            "work"=>await Cached($"work {one} {N("sec",3600)} {N("to",0)} {S("model")} {S("agent")}",15,()=>Task.Run(()=>Work(one,Math.Clamp(N("sec",3600),300,365*86400L),N("to",0),S("model"),S("agent")))),
            "series"=>await SensorSeries(one,S("id"),Math.Clamp(N("sec",3600),300,365*86400L),N("to",0),ct),
            "at"=>await At(one,Math.Max(1,N("from",now-3600)),Math.Min(now,N("to",now)),N("focus",0),S("metric"),S("model"),S("agent"),ct),
            "logs"=>await data.Logs(host,new(Math.Max(1,N("from",now-86400)),Math.Min(now,N("to",now)),S("text"),S("level"),S("source"),Limit:(int)Math.Clamp(N("limit",200),1,500)),ct),
            "trace"=>await data.Trace(one,S("id"),ct),
            "hardware"=>await Task.Run(()=>HardwarePage(one),ct),
            "cluster"=>await Cluster(S("url",choices.Prometheus!=""?choices.Prometheus:data.Settings.ClusterPrometheusUrl),(int)Math.Clamp(N("sec",3600),300,7*86400),ct),
            "models"=>await Cached($"models {one} {S("model")} {S("agent")}",1,()=>Task.Run(()=>ModelsPage(one,S("model"),S("agent")))),
            "agents"=>await Cached($"agents {one} {N("days",1)} {S("q")} {S("model")} {S("agent")}",1,()=>Task.Run(()=>AgentsPage(one,(int)N("days",1),S("q"),S("model"),S("agent")))),
            "labs"=>LabsPage(one),
            "usage"=>await Cached($"usage {host} {S("period","24h")} {S("source")} {S("model")} {S("agent")}",8,()=>Task.Run(()=>UsagePage(host,S("period","24h"),S("source"),S("model"),S("agent")))),
            "alerts"=>await AlertsPage(one,ct),
            "storage"=>disk.View(S("root"),q["path"].FirstOrDefault()??""),
            "automation-review"=>new{id=S("id",""),files=jobs.Preview(S("id",""))},
            "automation"=>new{jobs=jobs.View(),backups=Backups(),data.Mode,data.Locked,choices.CopyFolder,choices.ReportDays,exports=Exports,restore=Owner&&Server==null,waiting=jobs.NeedsYou,folder=BackupFolder},
            "tasks"=>await Task.Run(TaskList,ct),
            "settings"=>SettingsPage(),
            "compare"=>await Task.Run(()=>Compare(one),ct),
            // The boards of the other AI Pulse are offered too, so nobody has to build theirs again.
            "boards"=>new{boards=choices.Boards,old=data.Settings.Dashboards.Select(d=>new{d.Name,widgets=d.Widgets.Select(w=>new{id=w.Widget,w.Width})})},
            "report"=>Report(S("file")),
            _=>throw new InvalidDataException("Unknown page")
        };
    }

    // ---------- what is true right now ----------
    static double? Pick(Dictionary<string,double?> v,params string[] ids){foreach(var id in ids)if(v.GetValueOrDefault(id) is double x)return x;return null;}
    static Dictionary<string,double?> Values(WebView view)=>view.Snapshot.Readings.DistinctBy(r=>r.Id).ToDictionary(r=>r.Id,r=>view.Fresh?r.Value:null);
    static object Vitals(Dictionary<string,double?> v)=>new{gpu=Pick(v,"gpu.load","gpu.engine"),temp=Pick(v,"gpu.temperature"),vram=Pick(v,"gpu.local"),vramMax=Pick(v,"gpu.local.total"),shared=Pick(v,"gpu.shared"),cpu=Pick(v,"cpu.load"),cpuTemp=Pick(v,"cpu.temperature"),
        ram=Pick(v,"ram.used"),ramMax=Pick(v,"ram.total"),ramFree=Pick(v,"ram.available")??(Pick(v,"ram.total")-Pick(v,"ram.used")),power=Pick(v,"gpu.power"),rx=Pick(v,"network.rx"),tx=Pick(v,"network.tx")};
    static List<object> Loaded(WebView view)=>view.Snapshot.Models.OrderByDescending(m=>m.GpuGiB??m.MemoryGiB??0).Select(m=>(object)new{m.Host,m.Name,m.State,memory=m.MemoryGiB,gpu=m.GpuGiB,m.Quantization,m.Context,active=view.Snapshot.ActiveRequests.GetValueOrDefault(m.Name),cpuShare=ModelResidency.CpuShare(m)}).ToList();
    async Task<object> Now(string host,string one,string model,string agent,CancellationToken ct)
    {
        if(one=="")return new{Mode,version=WebMode.Version,note=Server==null?"The hub knows no computers yet.":"Add the first one. It sends its readings here from then on.",server=Server!=null,hosts=Array.Empty<object>()};
        var view=data.View(one);var v=Values(view);var alerting=await data.Alerting(ct);
        var open=alerting?.Incidents.Where(i=>i.End==0).ToList()??[];
        object? today=null;string? tokensError=null;
        try{today=await Cached($"today {one} {model} {agent}",10,()=>Task.Run(()=>Today(one,model,agent)));}catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException){tokensError=e is WebDataException?e.Message:"The token history could not be read just now.";}
        return new
        {
            Mode,version=WebMode.Version,server=Server!=null,data.Note,data.Locked,now=J.Now,hosts=data.Hosts,host,one,local=data.IsLocal(one),view.Fresh,at=view.Snapshot.SampledAt,view.Snapshot.Health,view.Snapshot.Cpu,view.Snapshot.Gpu,cores=view.Snapshot.LogicalProcessors,platform=view.Snapshot.Platform,
            v=Vitals(v),s=host=="all"?null:v.Where(x=>x.Value!=null).ToDictionary(x=>x.Key,x=>Math.Round(x.Value!.Value,2)),loaded=Loaded(view),modelStatus=view.Snapshot.ModelStatus,network=Networks(view),
            apps=view.Snapshot.AgentApps.Select(a=>new{name=a.App,a.Cpu,memory=a.MemoryMiB,count=a.Processes.Count}).OrderByDescending(a=>a.memory),
            limits=quotas.View(),open=open.Select(Incident),alertsKnown=alerting!=null,quiet=alerting?.Windows.Where(w=>(w.Host==""||w.Host==one)&&AlertRules.Covers(w,J.Now)).Select(w=>new{w.Id,w.Name,w.End,w.Days}),tempLimit=TempLimit(alerting,one),today,tokensError,autoExplain=Owner&&data.Settings.ExplainCriticalIncidents,lab=labs.Current is {} lab?new{lab.Name,lab.StartMs}:null,waiting=jobs.NeedsYou,test=test,
            all=data.Hosts.Select(h=>{var w=data.View(h.Id);return new{h.Id,w.Fresh,v=Vitals(Values(w)),loaded=Loaded(w),w.Snapshot.Gpu};})
        };
    }
    /// <summary>The line on the temperature lane: the strictest rule for this computer, or the warning level from the settings.</summary>
    double TempLimit(AlertingView? view,string host)=>view?.Rules.Where(r=>r.Enabled&&(r.Host==""||r.Host==host)).SelectMany(r=>r.Groups.SelectMany(g=>g)).Where(c=>c.Metric=="gpu.temperature"&&c.Operator=="Above").Select(c=>(double?)c.Threshold).Min()??data.Settings.TemperatureWarning;
    object Today(string host,string model,string agent)=>data.Read(host,s=>
    {
        long now=J.Now,start=Budgets.StartOfLocalDay(DateTimeOffset.Now);var t=s.CompactActivity(start,now,model,agent);var sum=TokenSummary.From(s.TokenBreakdown(start,null,model,agent),Counters(s,start,now,model,agent));var spawned=s.AgentSpawns(start,now).Where(x=>agent==""||x.Source==agent).ToList();
        if(model!=""||agent!=""){long mine=sum.LocalRequests??0,theirs=sum.ToolRequests??0;t=t with{Tokens=mine+theirs,OnPrem=mine,Tools=theirs};}var decode=s.LatestOllamaDecode(start,now);
        return (object)new{tokens=t.Tokens,local=t.OnPrem,tools=t.Tools,vllm=sum.VllmCounters,agents=t.ActiveAgents,spawns=spawned.Sum(x=>x.Count),spawnsBy=spawned,cost=Cost(s,start,long.MaxValue,model,agent),decode=decode is {} d?new{d.Model,d.Rate,d.Time}:null,
            failed=s.Traces(start*1000).Where(x=>Fits(x,model,agent)).Count(Storage.RequestFailed),budgetTokens=data.Settings.DailyTokenBudget,budgetCost=data.Settings.DailyCostBudgetUsd,sessions=s.Sessions(1,"",now-86400,now,model,agent).Take(8).Select(Session)};
    });
    static bool Fits(RequestTrace t,string model,string agent)=>(model==""||t.Model==model)&&(agent==""||t.Agent==agent||t.Source==agent);
    static List<TokenCounterTotal> Counters(Storage s,long since,long until,string model,string agent)=>agent!=""?[]:s.CounterTotals(since,until).Where(c=>model==""||c.Model==model).ToList();
    /// <summary>Claude Code reports its cost by model, not by agent. Null says that it isn't known.</summary>
    static double? Cost(Storage s,long since,long until,string model,string agent)=>agent is not ("" or "Claude Code")?null:model==""?s.ClaudeCostSince(since,until):s.ClaudeCostBy("model",since,500,until).Where(c=>c.Key==model).Sum(c=>c.Cost);
    static object Session(SessionInfo s)=>new{s.Id,s.Source,s.Model,s.State,seen=s.LastSeen,tokens=s.Input+s.Output,s.Cached,working=s.State is "Working" or "Recent activity"&&J.Now-s.LastSeen<=300};
    static object Incident(AlertIncident i)=>new{i.Id,i.RuleId,i.Rule,i.HostId,i.Host,i.Severity,i.Start,i.End,i.Summary,i.Evidence,i.EvidenceReady,i.Explanation,i.ExplainedBy,i.Held,i.Deliveries};

    // ---------- charts ----------
    static readonly MetricHistoryLine[] Five=[new("gpu","gpu.load","","gpu.engine"),new("temp","gpu.temperature",""),new("vram","gpu.local",""),new("cpu","cpu.load",""),new("ram","ram.used","")];
    async Task<object> Lanes(string host,long seconds,long to,string model,string agent)
    {
        long end=to<=0?J.Now:Math.Clamp(to,1,J.Now),start=Math.Max(0,end-seconds);var ct=stop.Token;
        var lines=data.Series(host,start,end,Five,ct);var found=data.Investigate(host,new(start,end,Model:model,Agent:agent),ct);
        List<string> ids;
        try{ids=data.Read(host,s=>s.WorkloadModels(start));}catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException){ids=[];}
        ids=ids.Union(data.View(host).Snapshot.Models.Select(m=>m.Name)).Distinct().Take(12).ToList();
        var held=ids.Count==0?[]:await data.Series(host,start,end,ids.Select(n=>new MetricHistoryLine(n,Storage.ModelGpu+n,"",Storage.ModelMemory+n)).ToArray(),ct);
        long step=Storage.HistoryBucket(start,end);var spans=new List<object>();
        foreach(var s in held)
        {
            long from=0,last=0;double most=0;
            void Close(){if(from!=0)spans.Add(new{model=s.Name,from=Math.Max(start,from),to=Math.Min(end,last+step),peak=Math.Round(most,1)});from=0;most=0;}
            foreach(var p in s.Points.Where(p=>p.Maximum>0)){if(from!=0&&p.Time-last>step*2.5)Close();if(from==0)from=p.Time;last=p.Time;most=Math.Max(most,p.Maximum);}
            Close();
        }
        var investigation=await found;
        return new{start,end,step,lines=(await lines).ToDictionary(l=>l.Name,l=>Series(l.Points)),spans,spikes=investigation.Spikes.OrderByDescending(s=>s.Peak).Take(60),investigation.Metrics};
    }
    async Task<object> SensorSeries(string host,string id,long seconds,long to,CancellationToken ct)
    {
        if(id.Length is 0 or >512)throw new InvalidDataException("Choose a sensor.");
        long end=to<=0?J.Now:Math.Clamp(to,1,J.Now);var lines=await data.Series(host,end-seconds,end,[new("x",id,"",id=="gpu.load"?"gpu.engine":null)],ct);
        return new{start=end-seconds,end,points=lines.Length==0?new List<object>():Series(lines[0].Points)};
    }
    /// <summary>Several readings on one time axis, each point as time, average, highest and lowest. One request fills a whole chart or a table of small lines.</summary>
    async Task<object> Plot(string host,string ids,long seconds,long to)
    {
        var wanted=ids.Split(',',StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).Distinct().ToArray();
        if(wanted.Length is 0 or >60||wanted.Any(i=>i.Length>512))throw new InvalidDataException("Choose between 1 and 60 readings.");
        long end=to<=0?J.Now:Math.Clamp(to,1,J.Now),start=Math.Max(0,end-seconds);
        var lines=await data.Series(host,start,end,wanted.Select(i=>new MetricHistoryLine(i,i,"",i=="gpu.load"?"gpu.engine":null)).ToArray(),stop.Token);
        return new{start,end,step=Storage.HistoryBucket(start,end),series=lines.ToDictionary(l=>l.Name,l=>l.Points.Select(p=>new[]{p.Time,Math.Round(p.Average,2),Math.Round(p.Maximum,2),Math.Round(p.Minimum,2)}))};
    }
    /// <summary>Graphics memory by model, so a chart shows which model filled the card.</summary>
    async Task<object> Held(string host,long seconds,long to)
    {
        long end=to<=0?J.Now:Math.Clamp(to,1,J.Now),start=Math.Max(0,end-seconds);
        var ids=data.Read(host,s=>s.WorkloadModels(start)).Union(data.View(host).Snapshot.Models.Select(m=>m.Name)).Distinct().Take(12).ToArray();
        var lines=ids.Length==0?[]:await data.Series(host,start,end,ids.Select(n=>new MetricHistoryLine(n,Storage.ModelGpu+n,"",Storage.ModelMemory+n)).ToArray(),stop.Token);
        return new{start,end,step=Storage.HistoryBucket(start,end),series=lines.Where(l=>l.Points.Any(p=>p.Maximum>0)).ToDictionary(l=>l.Name,l=>Series(l.Points))};
    }
    /// <summary>What the charts mark: recorded events, and the times an alert was open.</summary>
    async Task<object> Marks(string host,long seconds,long to,CancellationToken ct)
    {
        long end=to<=0?J.Now:Math.Clamp(to,1,J.Now),start=Math.Max(0,end-seconds);var alerting=await data.Alerting(ct);
        var events=await Task.Run(()=>data.Read(host,s=>s.Journal(start,end)),ct);
        return new{events=events.OrderBy(e=>e.Time).Select(e=>new{e.Time,e.Title}),problems=alerting?.Incidents.Where(i=>i.HostId==host&&i.Start<=end&&(i.End==0||i.End>=start)).Select(i=>new{i.Id,i.Rule,i.Severity,i.Start,i.End,i.Summary,metric=alerting.Rules.FirstOrDefault(r=>r.Id==i.RuleId)?.Groups.SelectMany(g=>g).FirstOrDefault()?.Metric}),
            limits=alerting?.Rules.Where(r=>r.Enabled&&(r.Host==""||r.Host==host)).SelectMany(r=>r.Groups.SelectMany(g=>g).Where(c=>c.Operator!="Missing").Select(c=>new{r.Name,r.Severity,c.Metric,c.Operator,c.Threshold,c.Seconds}))};
    }
    /// <summary>Tokens and requests over time: tokens by source and by model, and how fast and how well the requests were answered.</summary>
    object Work(string host,long seconds,long to,string model,string agent)
    {
        long end=to<=0?J.Now:Math.Clamp(to,1,J.Now),start=Math.Max(0,end-seconds);
        int step=seconds switch{<=1800=>60,<=7200=>300,<=6*3600=>900,<=2*86400=>3600,<=8*86400=>6*3600,<=120*86400=>86400,_=>7*86400};long offset=(long)DateTimeOffset.Now.Offset.TotalSeconds;
        var (rows,traces)=data.Read(host,s=>(s.UsageSplit(start,end,step,offset,model,agent),s.Traces(start*1000,end*1000).Where(t=>Fits(t,model,agent)).ToList()));
        var calls=traces.Where(t=>t.Outcome!="Agent run").GroupBy(t=>(t.EndMs/1000+offset)/step*step-offset).OrderBy(g=>g.Key).Select(g=>new{at=g.Key,requests=g.Count(),failed=g.Count(Storage.RequestFailed),ttft=LabMath.Percentile(g.Select(t=>t.TtftSeconds),50),ttft95=LabMath.Percentile(g.Select(t=>t.TtftSeconds),95),rate=LabMath.Percentile(g.Select(t=>t.GenerateRate),50),
            models=g.GroupBy(t=>t.Model).ToDictionary(m=>m.Key,m=>m.Count())});
        return new{start,end,step,first=(start+offset)/step*step-offset,tokens=rows.Select(r=>new{r.At,r.Source,r.Model,r.Input,r.Output}),calls};
    }
    async Task<object> At(string host,long from,long to,long focus,string metric,string model,string agent,CancellationToken ct)
    {
        var found=await data.Investigate(host,new(from,to,focus==0?null:focus,metric,model,agent),ct);
        var values=focus==0?null:(await data.Series(host,Math.Max(1,focus-90),Math.Min(J.Now,focus+90),Five,ct)).Where(l=>l.Points.Count>0).ToDictionary(l=>l.Name,l=>Math.Round(l.Points.MinBy(p=>Math.Abs(p.Time-focus))!.Average,1));
        return new{found.From,found.To,found.Focus,found.Findings,found.Metrics,found.Workloads,found.Resources,found.Events,found.Traces,logs=found.Logs.Take(100),requests=found.Requests.Take(200),values,report=InvestigationFindings.Report(found,data.Name(host))};
    }

    // ---------- pages ----------
    object HardwarePage(string host)
    {
        var view=data.View(host);var rows=view.Snapshot.Readings;var v=Values(view);bool local=data.IsLocal(host);
        List<object> sensors;
        // Sensors that were seen before but give nothing now are listed too, so a missing one is noticed.
        var known=rows.Select(r=>r.Id).ToHashSet();
        try{sensors=data.Read(host,s=>s.ReadHistoryPage(J.Now-86400,J.Now,CancellationToken.None).Metrics).Where(m=>!known.Contains(m.Id)&&!m.Id.StartsWith("workload.",StringComparison.Ordinal)&&m.HasSamples).Select(m=>(object)new{m.Id,m.Name,m.Device,m.Unit,value=(double?)null,source="No reading now"}).ToList();}
        catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException){sensors=[];}
        return new
        {
            view.Fresh,view.Snapshot.Cpu,view.Snapshot.Gpu,view.Snapshot.Health,v=Vitals(v),
            disks=rows.Where(r=>r.Id.StartsWith("disk.",StringComparison.Ordinal)&&r.Id.EndsWith(".size",StringComparison.Ordinal)).Select(r=>new{name=r.Device,size=r.Value,free=v.GetValueOrDefault(r.Id[..^5]+".free")}),
            networks=NetworkMetrics.From(view.Fresh?rows:[]).Select(n=>new{n.Id,n.Name,n.Wireless,n.Connected,n.LinkMbps,down=n.DownloadMiBs*NetworkMetrics.MiBToMegabits,up=n.UploadMiBs*NetworkMetrics.MiBToMegabits}),
            processes=view.Snapshot.Processes.OrderByDescending(p=>p.MemoryMiB).Take(200).Select(p=>new{p.Id,p.Name,p.Cpu,memory=p.MemoryMiB}),processesAt=view.Snapshot.ProcessSampleTime==default?0:new DateTimeOffset(view.Snapshot.ProcessSampleTime,TimeSpan.Zero).ToUnixTimeSeconds(),view.Snapshot.UnreadableProcesses,
            apps=view.Snapshot.AgentApps.Select(a=>new{name=a.App,a.Cpu,memory=a.MemoryMiB,count=a.Processes.Count}),inventory=view.Snapshot.Inventory,
            gpuProcesses=local?data.GpuProcesses.Select(p=>new{p.Pid,p.Name,memory=p.MemoryMiB}):null,throttle=local&&data.Throttle is {} t?new{t.Active,t.Reasons}:null,
            deep=DeepSensors(view.Snapshot),deepButton=data.Startable==null||!data.IsLocal(host)?null:data is OwnSource&&!SensorBridge.Allowed?"Allow":"Try now",
            sensors=rows.Where(r=>!r.Id.StartsWith("workload.",StringComparison.Ordinal)).OrderBy(r=>r.Device).ThenBy(r=>r.Name).Select(r=>(object)new{r.Id,r.Name,r.Device,r.Unit,value=v.GetValueOrDefault(r.Id),r.Source}).Concat(sensors)
        };
    }
    async Task<object> Cluster(string url,int seconds,CancellationToken ct)
    {
        if(Demo&&url=="")return DemoSource.Cluster(seconds);
        if(url=="")return new{url,connected=false};
        if(!ClusterMetrics.TryEndpoint(url,out var address))throw new InvalidDataException("Use an https address, or http on this computer, without a user name.");
        long now=J.Now;
        var all=await Task.WhenAll(ClusterMetrics.Query(address,"Nodes",ClusterMetrics.Group(ClusterMetrics.Node),now,0,ct),ClusterMetrics.Query(address,"Pods and containers",ClusterMetrics.Group(ClusterMetrics.Workload),now,0,ct),
            ClusterMetrics.Query(address,"GPU devices",ClusterMetrics.Group(ClusterMetrics.Gpu),now,0,ct),ClusterMetrics.Query(address,"Cluster CPU history",$"sum({ClusterMetrics.Node[1].Expression})",now,seconds,ct));
        if(all.All(b=>b.Error!=null))throw new WebDataException(all[0].Error!);
        if(choices.Prometheus!=url){choices.Prometheus=url;Save();}
        var names=ClusterMetrics.Node.Concat(ClusterMetrics.Workload).Concat(ClusterMetrics.Gpu).DistinctBy(m=>m.Key).ToDictionary(m=>m.Key,m=>new{m.Label,m.Unit});
        return new{url,connected=true,names,groups=all.Take(3).Select(b=>new{b.Name,b.Error,rows=b.Series.Select(s=>new{key=s.Labels.GetValueOrDefault("aipulse_metric"),labels=s.Labels.Where(l=>l.Key!="aipulse_metric").ToDictionary(),value=s.Points.LastOrDefault()?.Value})}),history=all[3].Series.FirstOrDefault()?.Points.Select(p=>new[]{p.Timestamp,p.Value})};
    }
    object ModelsPage(string host,string model,string agent)
    {
        var view=data.View(host);long now=J.Now;
        var (traces,events,largest,rates,used)=data.Read(host,s=>(s.Traces((now-86400)*1000).Where(t=>Fits(t,model,agent)).ToList(),s.Journal(now-86400,now,limit:200),s.LargestPrompt(now-86400),s.UsageSince(now-86400,"Ollama"),s.TokenBreakdown(now-30*86400).GroupBy(b=>b.Model).ToDictionary(g=>g.Key,g=>g.Sum(b=>b.Total))));
        var calls=traces.Where(t=>t.Outcome!="Agent run").ToList();
        double? Middle(IEnumerable<double?> x,double p=50)=>LabMath.Percentile(x,p);
        return new
        {
            view.Fresh,loaded=Loaded(view),installed=view.Snapshot.Installed.OrderByDescending(m=>m.MemoryGiB).Select(m=>new{m.Host,m.Name,size=m.MemoryGiB,m.Quantization,m.Context,tokens30=used.GetValueOrDefault(m.Name),last=rates.FirstOrDefault(u=>u.Model==m.Name)?.Time}),status=view.Snapshot.ModelStatus,
            stats=calls.GroupBy(t=>t.Model).Select(g=>new{model=g.Key,requests=g.Count(),failed=g.Count(Storage.RequestFailed),ttft=Middle(g.Select(t=>t.TtftSeconds)),ttft95=Middle(g.Select(t=>t.TtftSeconds),95),rate=Middle(g.Select(t=>t.GenerateRate))??Middle(rates.Where(u=>u.Model==g.Key).Select(u=>u.DecodeRate)),prompt=Middle(g.Select(t=>t.PromptRate)),largest=largest.GetValueOrDefault(g.Key),load=g.Max(t=>t.LoadSeconds)}).OrderByDescending(x=>x.requests),
            requests=calls.OrderByDescending(t=>t.EndMs).Take(60).Select(t=>new{t.Id,t.Source,t.Model,t.Agent,start=t.StartMs,end=t.EndMs,ttft=t.TtftSeconds,rate=t.GenerateRate,load=t.LoadSeconds,input=t.PromptTokens,output=t.OutputTokens,status=t.HttpStatus,t.Outcome,failed=Storage.RequestFailed(t)}),
            // How full the context of each loaded model was at its last request.
            context=view.Snapshot.Models.Where(m=>m.Context>0).Select(m=>{var last=calls.Where(t=>t.Model==m.Name||t.Model+":latest"==m.Name).MaxBy(t=>t.EndMs);return new{m.Name,m.Host,size=m.Context,used=last==null?(long?)null:last.PromptTokens+last.OutputTokens,at=last?.EndMs/1000,cut=last!=null&&last.PromptTokens>=m.Context*.98};}),
            events=events.Where(e=>model==""||e.Model==""||e.Model==model).OrderByDescending(e=>e.Time).Take(60),vllm=data.IsLocal(host)?data.Vllm:null,gpuTotal=GpuCapacity.ForModels(Values(view),view.Snapshot.Gpu),gpuSharesMemory=GpuCapacity.SharesMemory(Values(view),view.Snapshot.Gpu),
            inFlight=LiveCalls(host,model,agent),nowMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
    }
    List<object> LiveCalls(string host,string model,string agent)
    {
        long nowMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return data.LiveRequests(host).Where(r=>(model==""||r.Model==model)&&(agent==""||r.Agent==agent)).OrderBy(r=>r.StartMs)
            .Select(r=>(object)new{agent=r.Agent,run=r.Run,model=r.Model,start=r.StartMs,elapsedMs=Math.Max(0,nowMs-r.StartMs)}).ToList();
    }
    object AgentsPage(string host,int days,string search,string model,string agent)
    {
        var view=data.View(host);long now=J.Now,since=now-Math.Clamp(days,1,90)*86400L;
        var (sessions,traces,distributed,spawns,spawnRows)=data.Read(host,s=>(s.Sessions(1,search,since,now,model,agent),s.Traces((now-6*3600)*1000).Where(t=>Fits(t,model,agent)).ToList(),s.Distributed((now-86400)*1000),s.AgentSpawns(Budgets.StartOfLocalDay(DateTimeOffset.Now),now).Where(x=>agent==""||x.Source==agent).ToList(),s.AgentSpawnRows(since,now).Where(x=>agent==""||x.Source==agent).ToList()));
        // Requests of one agent less than two minutes apart are one stretch of work.
        var work=traces.Where(t=>t.Agent!=""||t.Source!="").GroupBy(t=>t.Agent!=""?t.Agent:t.Source).Select(g=>
        {
            var spans=new List<long[]>();foreach(var t in g.OrderBy(t=>t.StartMs))if(spans.Count>0&&t.StartMs-spans[^1][1]<120_000)spans[^1][1]=Math.Max(spans[^1][1],t.EndMs);else spans.Add([t.StartMs,t.EndMs]);
            return new{name=g.Key,app=g.First().Source,requests=g.Count(),tokens=g.Sum(t=>t.PromptTokens+t.OutputTokens),failed=g.Count(Storage.RequestFailed),spans};
        }).OrderByDescending(g=>g.spans[^1][1]).Take(12);
        return new{sessions=sessions.Select(Session),work,from=(now-6*3600)*1000,to=now*1000,spawns,spawnTree=AgentSpawnTree.Order(spawnRows).Take(200).Select(n=>new{n.Id,n.Source,n.Time,n.ParentId,n.Parent,n.Identity,n.Depth,n.Synthetic,label=n.Synthetic?(n.Parent!=""?n.Parent:n.Identity!=""?n.Identity:n.ParentId):n.Identity!=""?n.Identity:n.Source}),
            inFlight=LiveCalls(host,model,agent),nowMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            runs=distributed.GroupBy(t=>t.Run).Where(g=>g.Any(t=>(model==""||t.Model==model))&&g.Any(t=>agent==""||t.Agent==agent)).Select(g=>new{id=g.Key,name=g.OrderBy(t=>t.StartMs).First().Agent,services=g.Select(t=>t.Source.Replace("OTLP · ","")).Distinct(),start=g.Min(t=>t.StartMs),end=g.Max(t=>t.EndMs),spans=g.Count(),failed=g.Any(Storage.RequestFailed)}).OrderByDescending(r=>r.start).Take(30),
            apps=view.Snapshot.AgentApps.Select(a=>new{name=a.App,a.Cpu,memory=a.MemoryMiB,count=a.Processes.Count}).OrderByDescending(a=>a.memory),view.Snapshot.AgentStatus};
    }
    /// <summary>A named period, or "custom:from:to" in Unix seconds.</summary>
    internal static (long Since,long Until,int Step,string Unit) Period(string period,int retention)
    {
        long now=J.Now,today=Budgets.StartOfLocalDay(DateTimeOffset.Now);
        if(period.Split(':') is ["custom",var a,var b])
        {
            if(!long.TryParse(a,out long from)||!long.TryParse(b,out long to)||from<0||to<=from||from>=now)throw new InvalidDataException("Choose a start before the end, and not in the future.");
            to=Math.Min(to,now);return to-from<=2*86400?(from,to,3600,"hour"):to-from<=120*86400L?(from,to,86400,"day"):(from,to,7*86400,"week");
        }
        var (since,step,unit)=period switch{"today"=>(today,3600,"hour"),"24h"=>(now-86400,3600,"hour"),"7d"=>(now-7*86400,86400,"day"),"30d"=>(now-30*86400,86400,"day"),"90d"=>(now-90*86400,86400,"day"),"180d"=>(now-180*86400,7*86400,"week"),"365d"=>(now-365*86400L,7*86400,"week"),"all"=>(now-retention*86400L,retention>120?7*86400:86400,retention>120?"week":"day"),_=>throw new InvalidDataException("Unknown period")};
        return (since,now,step,unit);
    }
    object UsagePage(string host,string period,string source,string model,string agent)
    {
        var (since,until,step,unit)=Period(period,data.Settings.RetentionDays);long now=J.Now;var missing=new List<string>();
        var rows=new List<TokenBreakdown>();var counters=new List<TokenCounterTotal>();var buckets=new Dictionary<long,long[]>();var split=new List<(long At,string Source,string Model,long Input,long Output)>();var states=new List<UsageSourceState>();double? cost=null;List<CostGroup> byModel=[],byPrompt=[];var spawns=new List<AgentSpawnCount>();
        foreach(var id in host=="all"?data.Hosts.Select(h=>h.Id).ToList():[host])
            try
            {
                data.Read(id,s=>
                {
                    rows.AddRange(s.TokenBreakdown(since,until,model,agent));counters.AddRange(Counters(s,since,until,model,agent));states.AddRange(s.SourceStates());if(Cost(s,since,until,model,agent) is {} spent)cost=(cost??0)+spent;spawns.AddRange(s.AgentSpawns(since,until).Where(x=>agent==""||x.Source==agent));
                    if(agent is "" or "Claude Code"){byModel.AddRange(s.ClaudeCostBy("model",since,until:until).Where(c=>model==""||c.Key==model));if(model=="")byPrompt.AddRange(s.ClaudeCostBy("prompt",since,until:until));}
                    split.AddRange(s.UsageSplit(since,until,step,(long)DateTimeOffset.Now.Offset.TotalSeconds,model,agent));
                    foreach(var (at,input,output) in s.UsageBuckets(since,until,step,(long)DateTimeOffset.Now.Offset.TotalSeconds,source,model,agent)){if(!buckets.TryGetValue(at,out var b))buckets[at]=b=new long[2];b[0]+=input;b[1]+=output;}
                    return 0;
                });
            }
            catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException){missing.Add(data.Name(id));}
        rows=rows.GroupBy(r=>(r.Source,r.Model)).Select(g=>new TokenBreakdown(g.Key.Source,g.Key.Model,g.Sum(r=>r.Input),g.Sum(r=>r.Output),g.Sum(r=>r.Cached),g.Sum(r=>r.CacheWrite),g.Sum(r=>r.Reasoning),g.Sum(r=>r.Uncached),g.Sum(r=>r.Records),g.Sum(r=>r.Incomplete))).OrderByDescending(r=>r.Total).ToList();
        var summary=TokenSummary.From(rows,counters);long offset=(long)DateTimeOffset.Now.Offset.TotalSeconds;var bars=new List<object>();
        for(long t=(since+offset)/step*step-offset;t<until;t+=step){var b=buckets.GetValueOrDefault(t);bars.Add(new{at=t,input=b?[0]??0,output=b?[1]??0});}
        object Row(TokenBreakdown r)=>new{r.Source,r.Model,r.Input,r.Output,r.Cached,r.CacheWrite,r.Reasoning,r.Uncached,r.Records,r.Incomplete,r.Total,kind=r.Instrumented?"traces":r.OnPrem?"local":"tools"};
        var measured=rows.Where(r=>!r.Instrumented).ToList();
        return new{since,until,unit,step,bars,split=split.GroupBy(r=>(r.At,r.Source,r.Model)).Select(g=>new{g.Key.At,g.Key.Source,g.Key.Model,input=g.Sum(r=>r.Input),output=g.Sum(r=>r.Output)}),missing,total=measured.Sum(r=>r.Total),input=measured.Sum(r=>r.Input),output=measured.Sum(r=>r.Output),cached=measured.Sum(r=>r.Cached),requests=measured.Sum(r=>r.Records),local=summary.LocalRequests,tools=summary.ToolRequests,vllm=summary.VllmCounters,rows=rows.Select(Row),
            sources=measured.GroupBy(r=>r.Source).Select(g=>new{name=g.Key,total=g.Sum(r=>r.Total),records=g.Sum(r=>r.Records),incomplete=g.Sum(r=>r.Incomplete)}).OrderByDescending(s=>s.total),counters=counters.GroupBy(c=>(c.Instance,c.Model)).Select(g=>new{g.Key.Instance,g.Key.Model,input=g.Where(c=>c.Kind=="input").Sum(c=>c.Tokens),output=g.Where(c=>c.Kind=="output").Sum(c=>c.Tokens)}),
            cost,costByModel=Join(byModel),costByPrompt=Join(byPrompt),spawns=spawns.GroupBy(s=>s.Source).Select(g=>new{source=g.Key,count=g.Sum(x=>x.Count)}),coverage=states.OrderBy(s=>s.Source).Select(s=>new{s.Source,s.State,s.Detail,seen=s.LastObserved,health=MainWindow.Classify(s,now).ToString()}),coverageText=MainWindow.CoverageSummary(states.Select(s=>MainWindow.Classify(s,now))),
            canRepair=CanRepair,repaired,budgetTokens=data.Settings.DailyTokenBudget,budgetCost=data.Settings.DailyCostBudgetUsd,claude=Demo?"Connected":ClaudeStatusLineSetup.Inspect(ClaudeStatusLineSetup.SettingsPath()).ToString()};
        static IEnumerable<object> Join(List<CostGroup> g)=>g.GroupBy(c=>c.Key).Select(x=>new{key=x.Key,cost=x.Sum(c=>c.Cost),requests=x.Sum(c=>c.Requests),seen=x.Max(c=>c.LastSeen)}).OrderByDescending(x=>x.cost).Take(10);
    }
    async Task<object> AlertsPage(string host,CancellationToken ct)
    {
        var view=await data.Alerting(ct);List<AlertInfo> warnings=[];
        try{warnings=data.Read(host,s=>s.Alerts());}catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException){}
        long now=J.Now;
        return new
        {
            known=view!=null,locked=data.Locked,runsIn=data.Mode=="hub"?"the hub, also while AI Pulse is closed":Owner?"this app":"your current AI Pulse",
            rules=view?.Rules.Select(r=>new{r.Id,r.Name,r.Host,r.Severity,r.Enabled,r.Groups,r.NotifyRecovery,r.ClearSeconds,r.CooldownSeconds,r.InApp,r.JsonLines,r.Channels,text=AlertRules.Describe(r),states=view.States.Where(s=>s.RuleId==r.Id).Select(s=>new{host=data.Name(s.HostId),s.Status,s.Firing})}),
            channels=view?.Channels.Select(c=>new{c.Id,c.Name,c.Type,c.Options,c.HasSecret,last=view.Incidents.SelectMany(i=>i.Deliveries).Where(d=>d.ChannelId==c.Id).OrderByDescending(d=>d.At).Select(d=>new{d.Status,d.At,d.Kind}).FirstOrDefault()}),
            windows=view?.Windows.Select(w=>new{w.Id,w.Name,w.Host,hostName=w.Host==""?"All computers":data.Name(w.Host),w.Start,w.End,w.Days,w.StartMinute,w.Minutes,w.TimeZone,text=AlertRules.Describe(w),active=AlertRules.Covers(w,now)}),
            incidents=view?.Incidents.Select(Incident),warnings,types=AlertSender.Types,templates=MainWindow.RuleTemplates.Select(t=>new{t.Name,t.Severity,t.Groups}),severities=AlertEngine.Severities,zone=TimeZoneInfo.Local.Id,
            metrics=data.View(host).Snapshot.Readings.Where(r=>r.Unit!=""&&!r.Id.StartsWith("workload.",StringComparison.Ordinal)).OrderBy(r=>r.Name).Select(r=>new{r.Id,name=r.Name,r.Device,r.Unit,r.Value}).Concat([new{Id=AlertEngine.HeartbeatMetric,name="Contact with the computer",Device="",Unit="",Value=(double?)null},new{Id=AlertEngine.ErrorsMetric,name="Error lines in 5 minutes",Device="Log",Unit="",Value=(double?)null},new{Id=AlertEngine.CrashesMetric,name="Crashes in 5 minutes",Device="Log",Unit="",Value=(double?)null}])
        };
    }
    object SettingsPage()
    {
        var s=data.Settings;
        return new{data.Mode,data.Locked,server=Server!=null,version=WebMode.Version,ai=choices.Ai,small=SmallModels(),pull,tray=TrayOn,canTray=Demo||OperatingSystem.IsWindows(),keys=WebAi.Providers.ToDictionary(p=>p,WebAi.HasKey),driveClient=data.Settings.DriveClientId,canSaveKeys=OperatingSystem.IsWindows(),bridge=AiBridge.Connected,localModels=data.Hosts.Any(h=>data.IsLocal(h.Id))?data.View(data.Hosts.First(h=>data.IsLocal(h.Id)).Id).Snapshot.Installed.Where(m=>!m.Name.Contains("embed",StringComparison.OrdinalIgnoreCase)).Select(m=>m.Name).Distinct():[],hosts=data.Hosts,
            monitor=new{s.RetentionDays,s.LogRetentionDays,s.CollectLogs,s.ReadAgentUsage,s.EnableGateway,s.GatewayPort,s.TelemetryPort,s.OllamaUrl,s.VllmEndpoints,s.RemoteEndpoints,s.DailyTokenBudget,s.DailyCostBudgetUsd,s.TemperatureWarning,s.StartAtLogin,s.MetricsPilotPort,s.UsageRoots,backupNow=BackupFolder,s.BackupDailyCopies,s.BackupWeeklyCopies,s.BackupBudgetMiB,s.WifiInterfaceId,s.RequestSensorsAtLaunch,s.ExplainCriticalIncidents,backupFolder=s.BackupDirectory??""},
            hub=data.Hub!=null||Demo,readers=data.View(data.DefaultHost).Snapshot.Collectors.Select(c=>new{c.Name,ok=J.Now<=c.NextAttempt+60&&c.LastError==null,last=c.LastCompleted}),folder=Paths.Root,source=Owner?"":sourceRoot};
    }
    public void Dispose(){stop.Cancel();jobs.Dispose();quotas.Dispose();disk.Dispose();ai.Dispose();testing?.Cancel();}
}

public sealed partial class Storage
{
    /// <summary>Models that held memory since a time, from the recorded workload readings.</summary>
    internal List<string> WorkloadModels(long since)
    {
        lock(gate)
        {
            using var c=Command("SELECT id FROM sensors s WHERE (id LIKE 'workload.model.gpu:%' OR id LIKE 'workload.model.memory:%') AND EXISTS(SELECT 1 FROM minute_metrics m WHERE m.id=s.id AND m.time>=@p0)",since-60);
            using var r=c.ExecuteReader();var names=new List<string>();while(r.Read()){string id=r.GetString(0);names.Add(id[(id.IndexOf(':')+1)..]);}return names.Distinct().ToList();
        }
    }
    /// <summary>The same meaning of model and agent as in every total.</summary>
    const string ByAgent=" AND (@p4='' OR model=@p4) AND (@p5='' OR session=@p5 OR source=@p5 OR EXISTS(SELECT 1 FROM request_traces t WHERE t.id=usage.id AND t.agent=@p5))";
    /// <summary>Tokens per step, source and model in local time, for a stacked chart. Trace-based sources are left out, as in every total.</summary>
    internal List<(long At,string Source,string Model,long Input,long Output)> UsageSplit(long since,long until,int step,long offset,string model="",string agent="")
    {
        lock(gate)
        {
            using var c=Command("SELECT (time+@p2)/@p3*@p3-@p2,source,model,sum(input),sum(output) FROM usage WHERE time>=@p0 AND time<=@p1 AND source NOT LIKE '%OTLP%'"+ByAgent+" GROUP BY 1,2,3 ORDER BY 1",since,until,offset,(long)step,model,agent);
            using var r=c.ExecuteReader();var rows=new List<(long,string,string,long,long)>();while(r.Read())rows.Add((r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetInt64(3),r.GetInt64(4)));return rows;
        }
    }
    /// <summary>Tokens per hour, day or week in local time. Trace-based sources are left out, as in every total.</summary>
    internal List<(long At,long Input,long Output)> UsageBuckets(long since,long until,int step,long offset,string source,string model,string agent="")
    {
        lock(gate)
        {
            using var c=Command("SELECT (time+@p2)/@p3*@p3-@p2,sum(input),sum(output) FROM usage WHERE time>=@p0 AND time<=@p1 AND source NOT LIKE '%OTLP%' AND (@p6='' OR source=@p6)"+ByAgent+" GROUP BY 1 ORDER BY 1",since,until,offset,(long)step,model,agent,source);
            using var r=c.ExecuteReader();var rows=new List<(long,long,long)>();while(r.Read())rows.Add((r.GetInt64(0),r.GetInt64(1),r.GetInt64(2)));return rows;
        }
    }
}
