using System.Collections.Immutable;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AiPulse;

/// <summary>One computer in the web interface. State is live, off or waiting.</summary>
internal sealed record WebHost(string Id,string Name,string Platform,string State,long SeenAt,string Status);
/// <summary>What is known about one computer right now. Fresh is false when the readings are old and must not be shown as live.</summary>
internal sealed record WebView(WebHost Host,HostSnapshot Snapshot,bool Fresh);

/// <summary>
/// Where the web interface gets its data. Every page is built from the same three things, a history database, a current
/// snapshot and the alert state, so demo data, another AI Pulse's data and this app's own data share one path.
/// </summary>
internal abstract class WebSource : IDisposable
{
    /// <summary>attached, hub, own or demo.</summary>
    internal abstract string Mode {get;}
    internal abstract AppSettings Settings {get;}
    internal abstract IReadOnlyList<WebHost> Hosts {get;}
    internal abstract string DefaultHost {get;}
    /// <summary>True when this is the computer AI Pulse runs on, so local tools such as nvidia-smi describe it.</summary>
    internal virtual bool IsLocal(string host)=>host==DefaultHost;
    internal abstract WebView View(string host);
    /// <summary>Model calls running on this computer right now. Empty when this source cannot see them.</summary>
    internal virtual List<InFlightRequest> LiveRequests(string host)=>View(host).Snapshot.InFlight??[];
    internal abstract T Read<T>(string host,Func<Storage,T> work);
    /// <summary>For the few things a person writes into the history, such as a mark.</summary>
    internal virtual T Write<T>(string host,Func<Storage,T> work)=>Read(host,work);
    /// <summary>Why settings, rules and backups of the source cannot be changed here. Null when they can.</summary>
    internal virtual string? Locked=>null;
    internal virtual string Note=>"";
    internal virtual List<GpuProcess> GpuProcesses=>[];
    internal virtual GpuThrottle? Throttle=>null;
    internal virtual List<VllmMetrics.Server> Vllm=>[];
    /// <summary>The computers in one place, when the readings come from a hub.</summary>
    internal virtual HttpClient? Hub=>null;
    internal virtual SensorBridge? Sensors=>null;
    /// <summary>The jobs of AgentJobs that can be started from here now. Null when this source never can.</summary>
    internal virtual IReadOnlyList<string>? Startable=>null;
    internal virtual Task<string> RunJob(string job,CancellationToken ct)=>throw new WebDataException("This one runs by itself.");
    internal abstract void Start();
    /// <summary>The rules and incidents. Null when this source cannot say.</summary>
    internal abstract Task<AlertingView?> Alerting(CancellationToken ct);
    internal virtual Task<string> ChangeAlerting(AlertingChange change,CancellationToken ct)=>throw new InvalidOperationException(Locked);
    internal virtual Task<Investigation> Investigate(string host,InvestigationQuery query,CancellationToken ct)=>Task.Run(()=>Read(host,s=>s.Investigate(query,ct)),ct);
    internal virtual Task<List<HostLog>> Logs(string host,LogQuery query,CancellationToken ct)=>
        Task.Run(()=>Found(host,query,ct),ct);
    /// <summary>The newest lines of one computer or, with all, of every computer that can be read.</summary>
    protected List<HostLog> Found(string host,LogQuery query,CancellationToken ct)=>(host=="all"?Hosts.Select(h=>h.Id):[host]).SelectMany(id=>
    {
        try{return Read(id,s=>s.SearchLogs(query,ct)).Select(e=>new HostLog(id,Name(id),e));}
        catch(WebDataException)when(host=="all"){return [];}
    }).OrderByDescending(l=>l.Entry.TimeMs).Take(query.Limit).ToList();
    internal virtual Task<List<HostSpan>> Trace(string host,string trace,CancellationToken ct)=>
        Task.Run(()=>Read(host,s=>s.TraceSpans(trace,ct)).Select(s=>new HostSpan(host,Name(host),s)).ToList(),ct);
    internal virtual Task<ImmutableArray<ChartSeries>> Series(string host,long start,long end,MetricHistoryLine[] lines,CancellationToken ct)=>
        Task.Run(()=>Read(host,s=>s.ReadMetricHistory(start,end,lines,ct)),ct);
    internal string Name(string host)=>Hosts.FirstOrDefault(h=>h.Id==host)?.Name??host;
    public virtual void Dispose(){}

    /// <summary>Reads a file another program may be writing. Null when it is missing or not readable now.</summary>
    protected static T? Peek<T>(string file) where T:class
    {
        try
        {
            if(!File.Exists(file))return null;
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            return JsonSerializer.Deserialize<T>(stream,FleetFiles.Json);
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException){return null;}
    }

    internal static WebSource Create(string sourceRoot,bool demo,bool server=false)
    {
        if(demo)return new DemoSource();
        if(Path.GetFullPath(sourceRoot)!=Path.GetFullPath(Paths.Root))
        {
            var settings=Peek<AppSettings>(Path.Combine(sourceRoot,"settings.json"));
            if(settings is {FleetDashboard:true,FleetConnectionFile:{} file}&&Peek<FleetConnection>(file) is {} connection)return new HubSource(sourceRoot,settings,connection);
            if(File.Exists(Path.Combine(sourceRoot,"data","pulse.db")))return new AttachedSource(sourceRoot,settings??new());
        }
        var mine=Paths.Load();
        if(mine is {FleetDashboard:true,FleetConnectionFile:{} own}&&Peek<FleetConnection>(own) is {} saved)return new HubSource(Paths.Root,mine,saved,owner:true,server);
        return new OwnSource();
    }
}

/// <summary>Readings this program takes itself, for the parts the other AI Pulse keeps only in memory. Nothing here is stored.</summary>
internal sealed class LiveProbe : IDisposable
{
    readonly CancellationTokenSource stop=new();
    readonly List<Task> loops=[];
    readonly Hardware light=new(useDriverMetrics:false,windowsSensorsInline:false);
    readonly VllmMetrics vllm=new();
    readonly Storage scratch=new(Path.Combine(Paths.Root,"data","scratch.db"),7);
    readonly Func<AppSettings> settings;
    readonly bool models;
    Hardware? full;
    internal Ollama Ollama {get;}=new();
    internal List<Reading> Readings {get;private set;}=[];
    internal long SampledAt {get;private set;}
    internal List<ProcessInfo> Processes=>light.Processes;
    internal List<AgentResource> Apps=>light.AgentApps;
    internal List<HardwareItem> Inventory=>light.Inventory;
    internal DateTime ProcessTime=>light.ProcessSampleTime;
    internal int Unreadable=>light.UnreadableProcesses;
    internal string Cpu=>light.CpuName;
    internal string Gpu=>full?.GpuName??light.GpuName;
    internal List<GpuProcess> GpuProcesses {get;private set;}=[];
    internal GpuThrottle? Throttle {get;private set;}
    internal List<VllmMetrics.Server> Vllm=>vllm.Servers;
    /// <summary>Set while the other AI Pulse is closed: then this program reads the sensors too.</summary>
    internal volatile bool NeedSensors;
    internal LiveProbe(Func<AppSettings> settings,bool models){this.settings=settings;this.models=models;}
    internal void Start()
    {
        Loop(2,ct=>
        {
            var rows=light.Sample();
            if(NeedSensors){full??=new Hardware();var deep=full.Sample();rows=[..deep,..rows.Where(r=>deep.All(d=>d.Id!=r.Id))];}
            Readings=rows.DistinctBy(r=>r.Id).ToList();SampledAt=J.Now;return Task.CompletedTask;
        });
        Loop(10,async ct=>{var (p,t)=await GpuDetails.ReadAsync(ct);GpuProcesses=p??[];Throttle=t;});
        if(!models)return;
        Loop(4,ct=>Ollama.Poll(settings(),ct));
        Loop(4,ct=>settings().VllmEndpoints is {Count:>0} urls?vllm.Poll(urls.ToArray(),scratch,ct):Task.CompletedTask);
        Loop(3600,_=>{scratch.Retain(J.Now);return Task.CompletedTask;});
    }
    void Loop(int seconds,Func<CancellationToken,Task> work)=>loops.Add(Task.Run(async()=>
    {
        while(!stop.IsCancellationRequested)
        {
            try{await work(stop.Token);}
            catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
            catch(Exception e){Paths.Log("web-probe",e);}
            try{await Task.Delay(TimeSpan.FromSeconds(seconds),stop.Token);}catch(OperationCanceledException){break;}
        }
    }));
    public void Dispose(){stop.Cancel();try{Task.WaitAll([..loops],4000);}catch(AggregateException){}full?.Dispose();light.Dispose();Ollama.Dispose();vllm.Dispose();scratch.Dispose();}
}

/// <summary>
/// Runs beside another AI Pulse on this computer and shows the same recorded data. It opens the database for each read and
/// closes it again, so the other program can still back up, restore and compact it.
/// </summary>
internal sealed class AttachedSource : WebSource
{
    const string Host="local";
    readonly string root;
    readonly LiveProbe probe;
    readonly CancellationTokenSource stop=new();
    AppSettings settings;
    (long Time,List<Reading> Rows) newest=(0,[]);
    Task? loop;
    readonly HttpClient relayHttp=new(new SocketsHttpHandler{AllowAutoRedirect=false,UseProxy=false}){Timeout=TimeSpan.FromSeconds(2),MaxResponseContentBufferSize=64*1024};
    List<InFlightRequest> flight=[];
    internal AttachedSource(string root,AppSettings settings){this.root=root;this.settings=settings;probe=new(()=>this.settings,models:true);}
    internal override string Mode=>"attached";
    internal override AppSettings Settings=>settings;
    internal override string DefaultHost=>Host;
    bool OtherRuns=>Math.Abs(J.Now-newest.Time)<=8;
    internal override string? Locked=>"This works after the switch. Until then your current AI Pulse keeps its own settings, rules and backups.";
    internal override string Note=>OtherRuns?"":"Your current AI Pulse is closed. Live readings come from this window, and nothing new is recorded.";
    internal override List<GpuProcess> GpuProcesses=>probe.GpuProcesses;
    internal override GpuThrottle? Throttle=>probe.Throttle;
    internal override List<VllmMetrics.Server> Vllm=>probe.Vllm;
    internal override IReadOnlyList<WebHost> Hosts=>[new(Host,Environment.MachineName,OperatingSystem.IsWindows()?"Windows":"Linux",OtherRuns||probe.SampledAt>0?"live":"waiting",Math.Max(newest.Time,probe.SampledAt),"")];
    internal override void Start()
    {
        probe.Start();
        loop=Task.Run(async()=>
        {
            while(!stop.IsCancellationRequested)
            {
                try{settings=Peek<AppSettings>(Path.Combine(root,"settings.json"))??settings;newest=Read(Host,s=>s.LatestReadings());flight=ReadRelayFlight();}
                catch(Exception e)when(e is SqliteException or InvalidOperationException or IOException){Paths.Log("web-latest",e);}
                probe.NeedSensors=!OtherRuns;
                try{await Task.Delay(2000,stop.Token);}catch(OperationCanceledException){break;}
            }
        });
    }
    internal override T Read<T>(string host,Func<Storage,T> work){using var store=Storage.OpenReadOnly(Path.Combine(root,"data","pulse.db"),settings.RetentionDays);return work(store);}
    internal override WebView View(string host)
    {
        bool other=OtherRuns;var rows=other?newest.Rows:probe.Readings;
        string gpu=rows.FirstOrDefault(r=>r.Id is "gpu.local.total" or "gpu.local" or "gpu.load"&&r.Device is not ("" or "GPU"))?.Device??probe.Gpu,
            cpu=rows.FirstOrDefault(r=>r.Id=="cpu.load"&&r.Device is not ("" or "CPU"))?.Device??probe.Cpu;
        return new(Hosts[0],new HostSnapshot
        {
            Name=Environment.MachineName,Cpu=cpu,Gpu=gpu,SampledAt=other?newest.Time:probe.SampledAt,Health=other?"Reading the same data as your current AI Pulse":Note,ReadAgentUsage=settings.ReadAgentUsage,RetentionDays=settings.RetentionDays,
            LastBackup=settings.LastBackup,BackupError=settings.LastBackupError,Readings=rows,Inventory=probe.Inventory,Processes=probe.Processes,AgentApps=probe.Apps,ProcessSampleTime=probe.ProcessTime,UnreadableProcesses=probe.Unreadable,
            Models=probe.Ollama.Models,Installed=probe.Ollama.Installed,ModelStatus=probe.Ollama.Status,InFlight=flight
        },other||J.Now-probe.SampledAt<=8);
    }
    internal override List<InFlightRequest> LiveRequests(string host)=>flight;
    List<InFlightRequest> ReadRelayFlight()
    {
        var config=Peek<UsageRelayConfig>(Path.Combine(root,"usage-relay.json"));
        if(config==null||config.ListenPort is <1024 or >65535||config.ReadKey.Length!=64)return [];
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,"http://127.0.0.1:"+config.ListenPort+"/aipulse/metadata");
            request.Headers.TryAddWithoutValidation(OllamaRuntimeProbe.ReadKeyHeader,config.ReadKey);
            using var response=relayHttp.Send(request);
            if(!response.IsSuccessStatusCode||!response.Headers.TryGetValues(UsageRelay.InFlightHeader,out var flightHeader))return [];
            return JsonSerializer.Deserialize<List<InFlightRequest>>(flightHeader.First())?.Where(r=>AgentLabel.Clean(r.Agent)==r.Agent||r.Agent=="").Take(50).ToList()??[];
        }
        catch(Exception e)when(e is HttpRequestException or TaskCanceledException or JsonException or IOException){return [];}
    }
    internal override Task<AlertingView?> Alerting(CancellationToken ct)=>Task.FromResult<AlertingView?>(StoredAlerts(root));
    /// <summary>The rules and incidents another AI Pulse saved. Its secrets are never read.</summary>
    internal static AlertingView StoredAlerts(string root)
    {
        var rules=Peek<AlertFile>(Path.Combine(root,"alerting.json"))??new();var incidents=Peek<List<AlertIncident>>(Path.Combine(root,"incidents.json"))??[];
        return new(rules.Rules,rules.Channels,rules.Windows,incidents.OrderByDescending(i=>i.End==0).ThenByDescending(i=>i.Start).Take(100).ToList(),
            incidents.Where(i=>i.End==0).Select(i=>new AlertRuleStatus(i.RuleId,i.HostId,"Firing",true)).ToList(),false);
    }
    sealed class AlertFile{public List<AlertDefinition> Rules {get;set;}=[];public List<AlertChannel> Channels {get;set;}=[];public List<SilenceWindow> Windows {get;set;}=[];}
    public override void Dispose(){stop.Cancel();try{loop?.Wait(3000);}catch(AggregateException){}probe.Dispose();relayHttp.Dispose();}
}

/// <summary>
/// Shows a hub's computers. Live state, charts, logs and alerts come from the hub. Tokens and sessions come from the copy
/// the other AI Pulse keeps of each computer, opened read-only, so both programs count from the same rows.
/// </summary>
internal sealed class HubSource : WebSource
{
    /// <summary>Set when this app looks after the connection itself. It then keeps the copy of each computer's history up to date.</summary>
    readonly FleetDashboard? sync;
    /// <summary>A server only collects: its own hardware is not one of the computers.</summary>
    readonly bool server;
    long turnAt;
    readonly string cache;
    readonly AppSettings settings;
    readonly HttpClient client;
    readonly FleetConnection connection;
    readonly LiveProbe probe;
    readonly CancellationTokenSource stop=new();
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,(HostSnapshot Data,long Seen,bool Live)> states=new();
    Task? loop;
    List<HostSummary> hosts=[];
    long contact;
    internal HubSource(string root,AppSettings settings,FleetConnection connection,bool owner=false,bool server=false)
    {
        this.server=server;
        this.settings=settings;this.connection=connection;client=FleetFiles.Client(connection);client.Timeout=TimeSpan.FromSeconds(20);
        cache=Path.Combine(root,"fleet-cache",J.Hash(connection.Url)[..16]);hosts=Peek<List<HostSummary>>(Path.Combine(cache,"hosts.json"))??[];
        probe=new(()=>settings,models:false);if(owner)sync=new(connection){SelectedHost=settings.SelectedHostId??""};
    }
    internal override string Mode=>"hub";
    internal override AppSettings Settings=>settings;
    internal bool Connected=>J.Now-contact<15;
    internal HttpClient Client=>client;
    internal override HttpClient Hub=>client;
    internal FleetConnection Connection=>connection;
    internal override string? Locked=>sync!=null?null:"This works after the switch. Until then your current AI Pulse and its hub keep their own settings, rules and backups.";
    internal override string Note=>Connected?"":"The hub isn't answering. These are the last readings this computer kept.";
    internal override string DefaultHost=>Hosts.FirstOrDefault(h=>h.Id==settings.SelectedHostId)?.Id??Hosts.FirstOrDefault(h=>IsLocal(h.Id))?.Id??Hosts.FirstOrDefault()?.Id??"";
    internal override bool IsLocal(string host)=>string.Equals(Name(host),Environment.MachineName,StringComparison.OrdinalIgnoreCase);
    internal override IReadOnlyList<WebHost> Hosts=>hosts.Where(h=>h.Status!="Revoked").Select(h=>new WebHost(h.Id,h.Name,h.Platform,!Connected?"waiting":h.Status=="Live"?"live":"off",Math.Max(h.SampledAt,h.ReceivedAt),h.Status)).ToList();
    internal override List<GpuProcess> GpuProcesses=>probe.GpuProcesses;
    internal override GpuThrottle? Throttle=>probe.Throttle;
    internal override void Start()
    {
        if(!server)probe.Start();sync?.Start();
        loop=Task.Run(async()=>
        {
            while(!stop.IsCancellationRequested)
            {
                try
                {
                    NextHost();
                    hosts=await client.GetFromJsonAsync<List<HostSummary>>("/fleet/v1/hosts",stop.Token)??[];contact=J.Now;
                    await Parallel.ForEachAsync(hosts.Where(h=>h.Status!="Revoked"),new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=stop.Token},async(h,ct)=>
                    {
                        // A computer that is off changes nothing, so ask for it once.
                        if(h.Status!="Live"&&states.TryGetValue(h.Id,out var known)){states[h.Id]=(known.Data,known.Seen,false);return;}
                        try{if(await client.GetFromJsonAsync<HostView>("/fleet/v1/state/"+h.Id,ct) is {Snapshot:{} snapshot} view)states[h.Id]=(snapshot,J.Now,view.Host.Status=="Live");}
                        catch(Exception e)when(e is HttpRequestException or JsonException||e is TaskCanceledException&&!ct.IsCancellationRequested){}
                    });
                }
                catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
                catch(Exception e){Paths.Log("web-hub",e);}
                try{await Task.Delay(2000,stop.Token);}catch(OperationCanceledException){break;}
            }
        });
    }
    /// <summary>The history of one computer is copied at a time. The next one follows when this one is complete, or after five minutes.</summary>
    void NextHost()
    {
        if(sync==null)return;long now=J.Now;var ids=sync.Hosts.Where(h=>h.Status!="Revoked").Select(h=>h.Id).ToList();if(ids.Count==0)return;
        int at=ids.IndexOf(sync.SelectedHost);if(at>=0&&now-turnAt<(sync.CatchingUp?300:6))return;
        sync.SelectedHost=ids[(at+1)%ids.Count];turnAt=now;
    }
    internal override T Write<T>(string host,Func<Storage,T> work)=>sync==null?throw new WebDataException(Locked!):work(sync.HostStore(Checked(host)));
    internal override async Task<string> ChangeAlerting(AlertingChange change,CancellationToken ct)
    {
        if(sync==null)throw new InvalidOperationException(Locked);
        try{return(await sync.ChangeAlerting(change,ct)).Message;}catch(HttpRequestException){throw new WebDataException("The hub didn't answer. Nothing was changed.");}
    }
    internal override IReadOnlyList<string>? Startable=>sync==null?null:states.TryGetValue(DefaultHost,out var s)?s.Data.Jobs:[];
    internal override async Task<string> RunJob(string job,CancellationToken ct)
    {
        string host=DefaultHost,name=Name(host);AgentTask task;
        try
        {
            using var sent=await client.PostAsJsonAsync("/fleet/v1/run/"+Checked(host),new AgentTaskAsk(job),ct);
            if(!sent.IsSuccessStatusCode)throw new WebDataException(sent.StatusCode==System.Net.HttpStatusCode.NotFound?"The hub is an older version. Update it, then try again.":$"{name} can't do this now.");
            task=await sent.Content.ReadFromJsonAsync<AgentTask>(ct)??throw new WebDataException("The hub gave no answer.");
        }
        catch(HttpRequestException){throw new WebDataException("The hub didn't answer.");}
        for(long from=J.Now;J.Now-from<600;)
        {
            await Task.Delay(1000,ct);
            if(!states.TryGetValue(host,out var state))continue;
            if(state.Data.Done.FirstOrDefault(d=>d.Id==task.Id) is {} done)return done.Ok?done.Text:throw new WebDataException(done.Text);
            if(!state.Live&&J.Now-from>60)throw new WebDataException($"{name} stopped answering. It does this once it is back.");
        }
        return $"Started on {name}, and still running after 10 minutes";
    }
    string Checked(string id)=>Guid.TryParseExact(id,"N",out _)?id:throw new InvalidDataException("Unknown computer");
    internal override T Read<T>(string host,Func<Storage,T> work)
    {
        if(host=="")throw new WebDataException("No computer reports to this AI Pulse yet.");
        string file=Path.Combine(cache,Checked(host),"pulse.db");
        if(!File.Exists(file))throw new WebDataException(sync!=null?"The history of this computer is still being copied from the hub.":"Your current AI Pulse has not copied this computer's history yet. Open it there once and choose this computer.");
        using var store=Storage.OpenReadOnly(file,settings.RetentionDays);return work(store);
    }
    internal override WebView View(string host)
    {
        // A new server has no computer yet: its page and its jobs still work.
        if(host==""&&Hosts.Count==0)return new(new("","","","waiting",0,""),new HostSnapshot(),false);
        var known=Hosts.FirstOrDefault(h=>h.Id==host)??throw new InvalidDataException("Unknown computer");
        if(states.TryGetValue(host,out var state))return new(known,state.Data,state.Live&&Connected&&J.Now-state.Seen<15);
        HostSnapshot? cached=null;
        try{string text=Read(host,s=>s.SyncState("last-snapshot"));if(text!="")cached=JsonSerializer.Deserialize<HostSnapshot>(text);}catch(Exception e)when(e is WebDataException or SqliteException or JsonException or InvalidOperationException){}
        return new(known,cached??new HostSnapshot{Name=known.Name,Platform=known.Platform},false);
    }
    async Task<T> Ask<T>(Func<Task<HttpResponseMessage>> send,Func<T> fallback) where T:class
    {
        try{using var response=await send();if(response.IsSuccessStatusCode&&await response.Content.ReadFromJsonAsync<T>() is {} value)return value;}
        catch(Exception e)when(e is HttpRequestException or TaskCanceledException or JsonException){Paths.Log("web-hub-ask",e);}
        return fallback();
    }
    internal override Task<Investigation> Investigate(string host,InvestigationQuery query,CancellationToken ct)=>
        Ask(()=>client.PostAsJsonAsync("/fleet/v1/investigate/"+Checked(host),query,ct),()=>Read(host,s=>s.Investigate(query,ct)));
    internal override Task<List<HostLog>> Logs(string host,LogQuery query,CancellationToken ct)=>
        Ask(()=>client.PostAsJsonAsync("/fleet/v1/logs",query with{Host=host=="all"?"":host},ct),()=>Found(host,query,ct));
    internal override Task<List<HostSpan>> Trace(string host,string trace,CancellationToken ct)=>
        Ask(()=>client.GetAsync("/fleet/v1/trace/"+trace,ct),()=>Read(host,s=>s.TraceSpans(trace,ct)).Select(s=>new HostSpan(host,Name(host),s)).ToList());
    internal override async Task<ImmutableArray<ChartSeries>> Series(string host,long start,long end,MetricHistoryLine[] lines,CancellationToken ct)=>
        (await Ask(()=>client.PostAsJsonAsync("/fleet/v1/history/"+Checked(host),new FleetHistoryQuery(start,end,lines),ct),()=>new FleetHistoryResult("",Read(host,s=>s.ReadMetricHistory(start,end,lines,ct))))).Series;
    internal override async Task<AlertingView?> Alerting(CancellationToken ct)
    {
        try{using var response=await client.GetAsync("/fleet/v1/alerting",ct);return response.IsSuccessStatusCode?await response.Content.ReadFromJsonAsync<AlertingView>(ct):null;}
        catch(Exception e)when(e is HttpRequestException or TaskCanceledException or JsonException){return null;}
    }
    public override void Dispose(){stop.Cancel();try{loop?.Wait(3000);}catch(AggregateException){}sync?.Dispose();probe.Dispose();client.Dispose();}
}

/// <summary>This app records and looks after its own data, as it does after the switch or on a new computer.</summary>
internal sealed class OwnSource : WebSource
{
    const string Host="local";
    readonly MonitorService monitor;
    readonly AlertEngine alerts;
    readonly CancellationTokenSource stop=new();
    readonly long started=J.Now;
    Task? loop;
    internal OwnSource(){monitor=new(Paths.Load(),checkLater:true){OwnsMaintenance=false};alerts=new(Paths.Root,new SystemSecrets(Paths.Root));}
    internal override string Mode=>"own";
    internal override AppSettings Settings=>monitor.Settings;
    internal override string DefaultHost=>Host;
    internal override IReadOnlyList<WebHost> Hosts=>[new(Host,monitor.HostName,monitor.HostPlatform,monitor.Fresh?"live":"waiting",monitor.LastSample,monitor.Health)];
    internal override WebView View(string host)=>new(Hosts[0],monitor.Snapshot(),monitor.Fresh);
    internal override T Read<T>(string host,Func<Storage,T> work)=>work(monitor.Store);
    internal override List<InFlightRequest> LiveRequests(string host)=>monitor.CurrentInFlight();
    internal override List<GpuProcess> GpuProcesses=>monitor.GpuProcesses;
    internal override GpuThrottle? Throttle=>monitor.GpuThrottle;
    internal override List<VllmMetrics.Server> Vllm=>monitor.Vllm.Servers;
    internal override SensorBridge Sensors=>monitor.SensorBridge;
    internal override IReadOnlyList<string> Startable=>AgentJobs.All.Where(j=>Settings.ReadAgentUsage||AgentJobs.SourceOf(j)==null).ToList();
    internal override Task<string> RunJob(string job,CancellationToken ct)=>monitor.RunJob(job,ct);
    internal override void Start()
    {
        monitor.Start();
        // Once allowed, no question comes at the start. Without the permission, only a person who chose it is asked.
        if(OperatingSystem.IsWindows()&&(SensorBridge.Allowed||Settings.RequestSensorsAtLaunch))monitor.SensorBridge.Enable();
        long sensorsTried=J.Now;
        loop=Task.Run(async()=>
        {
            while(!stop.IsCancellationRequested)
            {
                // The deep sensors come back by themselves after sleep, or when their helper ends.
                if(OperatingSystem.IsWindows()&&!monitor.SensorBridge.Connected&&J.Now-sensorsTried>=60){sensorsTried=J.Now;if(SensorBridge.DriverInstalled&&SensorBridge.Allowed)monitor.SensorBridge.Connect();}
                try{alerts.Tick([new(Host,monitor.HostName,monitor.Fresh,monitor.LastSample>0||J.Now-started>60,monitor.Readings,()=>monitor.Store)],J.Now);}
                catch(Exception e){Paths.Log("web-alerts",e);}
                try{await Task.Delay(2000,stop.Token);}catch(OperationCanceledException){break;}
            }
        });
    }
    internal override Task<AlertingView?> Alerting(CancellationToken ct)=>Task.FromResult<AlertingView?>(alerts.View(false));
    internal override Task<string> ChangeAlerting(AlertingChange change,CancellationToken ct)=>alerts.Apply(change,ct);
    public override void Dispose(){stop.Cancel();try{loop?.Wait(3000);}catch(AggregateException){}alerts.Dispose();monitor.Dispose();}
}

/// <summary>A reason the reader can act on, shown as it is.</summary>
internal sealed class WebDataException(string message) : Exception(message);

public sealed partial class Storage
{
    /// <summary>The newest sample with the names of its sensors.</summary>
    internal (long Time,List<Reading> Rows) LatestReadings()
    {
        lock(gate)
        {
            using var c=Command("SELECT m.time,s.id,s.name,s.device,s.unit,m.value,s.source FROM metrics m JOIN sensors s ON s.id=m.id WHERE m.time=(SELECT max(time) FROM metrics)");
            using var r=c.ExecuteReader();long time=0;var rows=new List<Reading>();
            while(r.Read())
            {
                time=r.GetInt64(0);string id=r.GetString(1);
                if(!id.StartsWith("workload.",StringComparison.Ordinal))rows.Add(new(id,r.GetString(2),r.GetString(3),r.GetString(4),r.GetDouble(5),r.GetString(6)));
            }
            return(time,rows);
        }
    }
}
