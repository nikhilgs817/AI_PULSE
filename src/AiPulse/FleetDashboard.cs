using System.Net.Http.Json;
using System.Net;

namespace AiPulse;

public sealed class FleetDashboard : IDisposable
{
    readonly FleetConnection connection;
    readonly HttpClient chartClient;
    readonly CancellationTokenSource stop=new();
    readonly Dictionary<string,MonitorService> monitors=[];
    readonly object gate=new();
    Task? task;
    public string SelectedHost {get;set;}="";
    public List<HostSummary> Hosts {get;private set;}=[];
    public string Status {get;private set;}="Connecting to hub";
    public bool CatchingUp {get;private set;}
    public long LastContact {get;private set;}
    public FleetDashboard(FleetConnection connection)
    {
        this.connection=connection;
        chartClient=FleetFiles.Client(connection);
        try{if(File.Exists(HostCacheFile))Hosts=FleetFiles.Read<List<HostSummary>>(HostCacheFile).Select(h=>h with{Status="Unknown · hub unavailable"}).ToList();}catch{}
    }
    internal async Task<MetricHistoryResult> ReadChartHistory(string id,Storage cached,FleetHistoryQuery query,CancellationToken cancellation)
    {
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var response=await chartClient.PostAsJsonAsync("/fleet/v1/history/"+id,query,timeout.Token).ConfigureAwait(false);
            if(response.IsSuccessStatusCode)
            {
                var result=await response.Content.ReadFromJsonAsync<FleetHistoryResult>(timeout.Token).ConfigureAwait(false)??throw new InvalidDataException();
                string previous=cached.SyncState("hub-id");
                if(previous.Length>0&&previous!=result.HubId)throw new InvalidDataException("Hub identity changed");
                if(result.Series.IsDefault)throw new InvalidDataException("Missing chart series");
                return new(result.Series,"No recorded samples in this range");
            }
        }
        catch(OperationCanceledException)when(!cancellation.IsCancellationRequested){}
        catch(Exception e)when(e is HttpRequestException or System.Text.Json.JsonException or InvalidDataException){Paths.Log("fleet-chart-history",e);}
        var series=cached.ReadMetricHistory(query.Start,query.End,query.Lines,cancellation);
        return new(series,"No cached samples in this range · hub history unavailable");
    }
    /// <summary>Asks the hub, then falls back to the copy this desktop keeps of the host.</summary>
    async Task<(T Value,bool Cached)> Ask<T>(Func<HttpClient,CancellationToken,Task<T?>> remote,Func<T> cached,CancellationToken cancellation) where T:class
    {
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromSeconds(10));
            if(await remote(chartClient,timeout.Token).ConfigureAwait(false) is {} value)return(value,false);
        }
        catch(OperationCanceledException)when(!cancellation.IsCancellationRequested){}
        catch(Exception e)when(e is HttpRequestException or System.Text.Json.JsonException){Paths.Log("fleet-investigate",e);}
        return(cached(),true);
    }
    static async Task<T?> Read<T>(HttpResponseMessage response,CancellationToken ct) where T:class
    {
        using(response){response.EnsureSuccessStatusCode();return await response.Content.ReadFromJsonAsync<T>(ct).ConfigureAwait(false);}
    }
    internal Task<(Investigation Value,bool Cached)> Investigate(string id,Storage local,InvestigationQuery query,CancellationToken cancellation)=>
        Ask(async(c,ct)=>await Read<Investigation>(await c.PostAsJsonAsync("/fleet/v1/investigate/"+id,query,ct),ct),()=>local.Investigate(query,cancellation),cancellation);
    internal Task<(List<HostLog> Value,bool Cached)> SearchLogs(string id,string name,Storage local,LogQuery query,CancellationToken cancellation)=>
        Ask(async(c,ct)=>await Read<List<HostLog>>(await c.PostAsJsonAsync("/fleet/v1/logs",query,ct),ct),()=>local.SearchLogs(query,cancellation).Select(e=>new HostLog(id,name,e)).ToList(),cancellation);
    internal Task<(List<HostSpan> Value,bool Cached)> Trace(string id,string name,Storage local,string trace,CancellationToken cancellation)=>
        Ask(async(c,ct)=>await Read<List<HostSpan>>(await c.GetAsync("/fleet/v1/trace/"+trace,ct),ct),()=>local.TraceSpans(trace,cancellation).Select(s=>new HostSpan(id,name,s)).ToList(),cancellation);
    /// <summary>Null when the hub is older than 6.0 and has no alert engine.</summary>
    internal async Task<AlertingView?> Alerting(CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var response=await chartClient.GetAsync("/fleet/v1/alerting",timeout.Token).ConfigureAwait(false);
        if(response.StatusCode==System.Net.HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();return await response.Content.ReadFromJsonAsync<AlertingView>(timeout.Token).ConfigureAwait(false);
    }
    internal async Task<AlertingResult> ChangeAlerting(AlertingChange change,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var response=await chartClient.PostAsJsonAsync("/fleet/v1/alerting",change,timeout.Token).ConfigureAwait(false);
        if(response.StatusCode==System.Net.HttpStatusCode.BadRequest)
        {
            using var doc=System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            throw new InvalidDataException(doc.RootElement.Str("error","The hub refused the change."));
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AlertingResult>(timeout.Token).ConfigureAwait(false)??throw new HttpRequestException("Empty answer");
    }
    string HostCacheFile=>Path.Combine(Paths.Root,"fleet-cache",J.Hash(connection.Url)[..16],"hosts.json");
    public MonitorService? SelectedMonitor {get{lock(gate)return monitors.GetValueOrDefault(SelectedHost);}}
    public void Start(){if(SelectedHost!="")EnsureMonitor(SelectedHost);task=Task.Run(Run);}
    internal Storage HostStore(string id)=>EnsureMonitor(id).Store;
    MonitorService EnsureMonitor(string id)
    {
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException();
        lock(gate)
        {
            if(!monitors.TryGetValue(id,out var monitor))
            {
                monitor=new(new AppSettings{EnableGateway=false,ReadAgentUsage=false},Path.Combine(Paths.Root,"fleet-cache",J.Hash(connection.Url)[..16],id,"pulse.db"),remote:true);monitors[id]=monitor;
                string cached=monitor.Store.SyncState("last-snapshot");if(cached!="")try{var snapshot=System.Text.Json.JsonSerializer.Deserialize<HostSnapshot>(cached);if(snapshot!=null)monitor.ApplySnapshot(snapshot,false);}catch{}
            }
            return monitor;
        }
    }
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,(HostSnapshot Data,long Seen)> background=new();
    internal HostSnapshot? Latest(string id)
    {
        if(id==SelectedHost&&SelectedMonitor is {Fresh:true} selected)return selected.RemoteSnapshot;
        return background.TryGetValue(id,out var item)&&J.Now-item.Seen<=20?item.Data:null;
    }
    Task Run()=>Task.WhenAll(PollLive(),PollHistory(),PollOtherHosts());
    async Task PollOtherHosts()
    {
        using var client=FleetFiles.Client(connection);client.Timeout=TimeSpan.FromSeconds(6);
        while(!stop.IsCancellationRequested)
        {
            try
            {
                await Parallel.ForEachAsync(Hosts.Where(h=>h.Id!=SelectedHost&&h.Status=="Live"),
                    new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=stop.Token},async(h,ct)=>{
                        try
                        {
                            var view=await client.GetFromJsonAsync<HostView>("/fleet/v1/state/"+h.Id,ct);
                            if(view?.Snapshot is {} snapshot&&view.Host.Status=="Live")background[h.Id]=(snapshot,J.Now);
                            else background.TryRemove(h.Id,out _);
                        }
                        catch(Exception)when(!ct.IsCancellationRequested){background.TryRemove(h.Id,out _);}
                    });
                foreach(var id in background.Keys.Where(k=>!Hosts.Any(h=>h.Id==k)))background.TryRemove(id,out _);
                await Task.Delay(5000,stop.Token);
            }
            catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
        }
    }
    async Task PollLive()
    {
        using var client=FleetFiles.Client(connection);client.Timeout=TimeSpan.FromSeconds(8);
        while(!stop.IsCancellationRequested)
        {
            try
            {
                Hosts=await client.GetFromJsonAsync<List<HostSummary>>("/fleet/v1/hosts",stop.Token)??[];LastContact=J.Now;FleetFiles.Write(HostCacheFile,Hosts);
                Status=CatchingUp?"Hub connected · history syncing":"Hub connected · history current";
                string id=SelectedHost;
                if(id!=""&&!Hosts.Any(h=>h.Id==id)&&SelectedMonitor is {RemoteSnapshot:{} missing} absent)absent.ApplySnapshot(missing,false);
                if(id!=""&&Hosts.Any(h=>h.Id==id))
                {
                    var monitor=EnsureMonitor(id);var view=await client.GetFromJsonAsync<HostView>("/fleet/v1/state/"+id,stop.Token)??throw new InvalidDataException();
                    string previous=monitor.Store.SyncState("hub-id");if(previous!=""&&previous!=view.HubId)throw new InvalidDataException("Hub identity changed. Reconnect with a new profile.");
                    if(view.Snapshot==null&&monitor.RemoteSnapshot is {} cached)monitor.ApplySnapshot(cached,false);
                    if(view.Snapshot!=null){background.TryRemove(id,out _);monitor.Store.SyncState("last-snapshot",System.Text.Json.JsonSerializer.Serialize(view.Snapshot));monitor.ApplySnapshot(view.Snapshot,view.Host.Status=="Live");}
                }
            }
            catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
            catch(Exception e)
            {
                Status="Hub unavailable · cached history · "+e.GetType().Name;Hosts=Hosts.Select(h=>h with{Status="Unknown · hub unavailable"}).ToList();
                lock(gate)foreach(var m in monitors.Values)if(m.RemoteSnapshot is {} snapshot)m.ApplySnapshot(snapshot,false);
            }
            try{await Task.Delay(2000,stop.Token);}catch(OperationCanceledException){}
        }
    }
    async Task PollHistory()
    {
        using var client=FleetFiles.Client(connection);
        using var transferClient=FleetFiles.Client(connection);transferClient.Timeout=TimeSpan.FromMinutes(5);
        while(!stop.IsCancellationRequested)
        {
            try
            {
                string id=SelectedHost;
                if(id!=""&&Hosts.Any(h=>h.Id==id))
                {
                    var monitor=EnsureMonitor(id);long.TryParse(monitor.Store.SyncState("dashboard-cursor"),out long after);
                    string baseline=monitor.Store.SyncState("baseline-ticket");
                    if(baseline!="")
                    {
                        var ticket=System.Text.Json.JsonSerializer.Deserialize<BaselineTicket>(baseline)!;
                        var cursor=System.Text.Json.JsonSerializer.Deserialize<BaselineCursor>(monitor.Store.SyncState("baseline-cursor"))??new();
                        using var response=await client.PostAsJsonAsync($"/fleet/v1/baseline/{id}/{ticket.Id}/page",cursor,stop.Token);
                        if(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound){monitor.Store.SyncState("baseline-ticket","");monitor.Store.SyncState("baseline-complete","");}
                        response.EnsureSuccessStatusCode();
                        var data=await response.Content.ReadFromJsonAsync<BaselinePage>(stop.Token)??throw new InvalidDataException();
                        monitor.Store.ApplyBatch("baseline:"+ticket.Id,data.Events,false);monitor.Store.SyncState("baseline-cursor",System.Text.Json.JsonSerializer.Serialize(data.Next));CatchingUp=true;
                        if(data.Complete)
                        {
                            monitor.Store.SyncState("dashboard-cursor",ticket.JournalSequence.ToString());monitor.Store.SyncState("baseline-complete","yes");monitor.Store.SyncState("baseline-ticket","");
                            try{using var released=await client.PostAsJsonAsync($"/fleet/v1/baseline/{id}/{ticket.Id}/release",new{},stop.Token);}catch(HttpRequestException){}
                        }
                        await Task.Delay(100,stop.Token);continue;
                    }
                    var view=await client.GetFromJsonAsync<HostView>($"/fleet/v1/hosts/{id}?after={after}",stop.Token)??throw new InvalidDataException();
                    string previous=monitor.Store.SyncState("hub-id");if(previous!=""&&previous!=view.HubId)throw new InvalidDataException("Hub identity changed. Reconnect with a new profile.");
                    if(view.Snapshot!=null)monitor.Store.RetentionDays=view.Snapshot.RetentionDays;
                    if(monitor.Store.SyncState("baseline-complete")!="yes"||after+1<view.FirstSequence||after>view.LatestSequence)
                    {
                        string request=monitor.Store.SyncState("baseline-request");
                        if(!Guid.TryParseExact(request,"N",out _)){request=Guid.NewGuid().ToString("N");monitor.Store.SyncState("baseline-request",request);}
                        using var response=await transferClient.PostAsJsonAsync($"/fleet/v1/baseline/{id}?transfer={request}",new{},stop.Token);response.EnsureSuccessStatusCode();var ticket=await response.Content.ReadFromJsonAsync<BaselineTicket>(stop.Token)??throw new InvalidDataException();
                        monitor.Store.ResetReplica();monitor.Store.RetentionDays=ticket.RetentionDays;monitor.Store.SyncState("hub-id",view.HubId);monitor.Store.SyncState("baseline-ticket",System.Text.Json.JsonSerializer.Serialize(ticket));monitor.Store.SyncState("baseline-cursor",System.Text.Json.JsonSerializer.Serialize(new BaselineCursor()));CatchingUp=true;
                        continue;
                    }
                    monitor.Store.SyncState("hub-id",view.HubId);monitor.Store.ApplyBatch("dashboard",view.Events,false);
                    if(view.Events.Count>0)monitor.Store.SyncState("dashboard-cursor",view.Events.Max(e=>e.Sequence).ToString());
                    CatchingUp=view.Events.Count>0;monitor.Store.Retain(J.Now);
                    if(CatchingUp){await Task.Delay(100,stop.Token);continue;}
                }
            }
            catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
            catch(Exception e){CatchingUp=true;Paths.Log("fleet-query-history",e);}
            try{await Task.Delay(2000,stop.Token);}catch(OperationCanceledException){}
        }
    }
    public void Dispose()
        {stop.Cancel();chartClient.Dispose();try{task?.Wait(5000);}catch{}lock(gate)foreach(var m in monitors.Values)m.Dispose();stop.Dispose();}
}
