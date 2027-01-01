using System.Net;
using System.Text.Json;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiPulse;

public sealed class RegisteredHost
{
    public string Id {get;set;}="";
    public string InstallationId {get;set;}="";
    public string Name {get;set;}="";
    public string TokenHash {get;set;}="";
    public string NetworkType {get;set;}="Private LAN";
    public string EnrollmentHash {get;set;}="";
    public long EnrollmentExpiry {get;set;}
    public bool Revoked {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public long ReceivedAt {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public HostSnapshot? Snapshot {get;set;}
}
public sealed class HubState
{
    public List<RegisteredHost> Hosts {get;set;}=[];
    public Dictionary<string,long> PairingCodes {get;set;}=[];
}
public sealed partial class FleetHub : IDisposable
{
    readonly string root;
    readonly HubConfig config;
    readonly HubState state;
    readonly object gate=new();
    readonly Dictionary<string,Storage> stores=[];
    sealed record BaselineTransfer(string Host,string File,long LastRead,long Sequence,Storage Reader);
    readonly object baselineGate=new();
    readonly Dictionary<string,BaselineTransfer> baselines=[];
    readonly Dictionary<string,(long Start,int Count)> enrollmentRates=[];
    readonly AlertEngine alerts;
    readonly long startedAt=J.Now;
    internal AlertEngine Alerting=>alerts;
    /// <summary>Hosts as the alert engine sees them. A host is not reported missing during the hub's first minute.</summary>
    internal List<AlertHost> AlertHosts()
    {
        lock(gate)return state.Hosts.Where(h=>!h.Revoked).Select(h=>
        {
            string status=Summary(h).Status;
            return new AlertHost(h.Id,h.Name,status!="Offline",h.ReceivedAt>0||J.Now-startedAt>60,status=="Live"?h.Snapshot?.Readings??[]:[],()=>{lock(gate)return Store(h);});
        }).ToList();
    }
    public FleetHub(string root):this(root,null,null){}
    internal FleetHub(string root,ISecretStore? secrets,AlertSender? sender)
    {
        alerts=new(root,secrets??new SystemSecrets(root),sender);
        this.root=root;config=FleetFiles.Read<HubConfig>(Path.Combine(root,"hub.json"));
        state=File.Exists(Path.Combine(root,"hosts.json"))?FleetFiles.Read<HubState>(Path.Combine(root,"hosts.json")):new();
        // Heartbeats from a prior process are never trusted as a current connection.
        foreach(var host in state.Hosts)host.ReceivedAt=0;
        string transfers=Path.Combine(root,"baseline-transfers");if(Directory.Exists(transfers))foreach(var file in Directory.EnumerateFiles(transfers))
            if(Path.GetExtension(file) is ".db" or ".db-wal" or ".db-shm"&&Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out _))
                try{File.Delete(file);}catch(IOException e){Paths.Log("fleet-baseline",e);} // still held by a closing hub: the next start removes it
    }
    void Save()=>FleetFiles.Write(Path.Combine(root,"hosts.json"),state);
    Storage Store(RegisteredHost host)
    {
        if(!stores.TryGetValue(host.Id,out var store)){store=new Storage(Path.Combine(root,"hosts",host.Id,"pulse.db"),config.RetentionDays,durable:true);stores[host.Id]=store;}
        return store;
    }
    public bool IsAdmin(string token)=>token.Length>0&&FleetFiles.Matches(token,config.AdminHash);
    public RegisteredHost? AuthenticateHost(string token)
    {lock(gate)return state.Hosts.FirstOrDefault(h=>!h.Revoked&&token.Length>0&&FleetFiles.Matches(token,h.TokenHash));}
    public PairingTicket Pair()
    {
        lock(gate){long now=J.Now;foreach(var key in state.PairingCodes.Where(p=>p.Value<now).Select(p=>p.Key).ToArray())state.PairingCodes.Remove(key);
            if(state.PairingCodes.Count>=100)throw new InvalidOperationException("Too many pending pairing tickets");
            string code=FleetFiles.Secret();long expiry=now+600;state.PairingCodes[J.Hash(code)]=expiry;Save();return new(code,expiry);}
    }
    public EnrollmentResult Enroll(Enrollment request)
    {
        lock(gate)
        {
            if(request.Name.Length is <1 or >100||!Guid.TryParseExact(request.InstallationId,"N",out _)||request.NetworkType is not ("Private LAN" or "VPN" or "Internet"))throw new InvalidDataException("Invalid host identity");
            string hash=J.Hash(request.Code);
            string TokenFor(string id)=>Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(config.EnrollmentSecret),System.Text.Encoding.UTF8.GetBytes(id+":"+request.InstallationId))).ToLowerInvariant();
            var retried=state.Hosts.FirstOrDefault(h=>!h.Revoked&&h.EnrollmentHash==hash&&h.InstallationId==request.InstallationId&&h.EnrollmentExpiry>=J.Now);
            if(retried!=null)return new(retried.Id,TokenFor(retried.Id),config.HubId);
            if(!state.PairingCodes.TryGetValue(hash,out var expiry)||expiry<J.Now)throw new UnauthorizedAccessException("Pairing ticket expired or consumed");
            if(state.Hosts.Any(h=>!h.Revoked&&h.InstallationId==request.InstallationId))throw new InvalidOperationException("Installation already paired");
            string id=Guid.NewGuid().ToString("N"),token=TokenFor(id);
            state.Hosts.Add(new(){Id=id,InstallationId=request.InstallationId,Name=request.Name,NetworkType=request.NetworkType,TokenHash=J.Hash(token),EnrollmentHash=hash,EnrollmentExpiry=expiry});
            state.PairingCodes.Remove(hash);Save();return new(id,token,config.HubId);
        }
    }
    public bool Revoke(string id){lock(gate){var host=state.Hosts.FirstOrDefault(h=>h.Id==id);if(host==null)return false;host.Revoked=true;Save();return true;}}
    public static string ConnectionState(long received,long sampled,long now,long? sent=null)=>received==0||now-received>30?"Offline":sampled==0||(sent is long t ? t<sampled || t-sampled+Math.Max(0,now-received)>10 : Math.Abs(now-sampled)>10)?"Stale":"Live";
    HostSummary Summary(RegisteredHost h)=>new(h.Id,h.Name,h.Snapshot?.Platform??"Waiting",h.NetworkType,h.ReceivedAt,h.Snapshot?.SampledAt??0,h.Revoked?"Revoked":ConnectionState(h.ReceivedAt,h.Snapshot?.SampledAt??0,J.Now,h.Snapshot?.AgentSentAt),h.Snapshot?.QueueCount??0,h.Snapshot?.QueueBytes??0,BackupState(h.Id).At,BackupState(h.Id).Error,BackupState(h.Id).Copies);
    public List<HostSummary> Hosts(){lock(gate)return state.Hosts.Select(Summary).ToList();}
    public void Live(RegisteredHost host,HostSnapshot snapshot)
    {
        ValidateSnapshot(snapshot);
        lock(gate){if(host.Revoked)throw new UnauthorizedAccessException();host.Snapshot=snapshot;host.ReceivedAt=J.Now;}
    }
    public static void ValidateSnapshot(HostSnapshot s)
    {
        if(s.Collectors==null||s.Collectors.Count>64||s.Collectors.Any(c=>c==null||string.IsNullOrEmpty(c.Name)||c.Name.Length>100||c.LastError?.Length>120||c.NextAttempt is <0 or >253402300799L||c.LastCompleted is <0 or >253402300799L))throw new InvalidDataException("Invalid collectors");
        if(s.Jobs==null||s.Jobs.Count>50||s.Jobs.Any(j=>j is null or {Length:>60})||s.Done==null||s.Done.Count>50||s.Done.Any(d=>d?.Id is null or {Length:>40}||d.Text is null or {Length:>400}))throw new InvalidDataException("Invalid jobs");
        if(s.AgentSentAt is <0 or >253402300799L||s.SampledAt is <0 or >253402300799L||s.Readings.Count>5000||s.Models.Count>1000||s.Installed.Count>5000||s.Inventory.Count>5000||s.Processes.Count>1000||s.AgentApps.Sum(a=>a.Processes.Count)>10000||s.ModelStatus.Count>100||s.ActiveRequests.Count>1000||s.ActiveRequests.Values.Any(n=>n<0||n>100000)||s.LogicalProcessors is <1 or >65536)throw new InvalidDataException("Invalid snapshot bounds");
        if(s.InFlight==null||s.InFlight.Count>50||s.InFlight.Any(r=>r==null||r.StartMs<=0||r.Model is null or {Length:>512}||r.Agent is null or {Length:>80}||r.Run is null or {Length:>80}||r.Agent!=""&&AgentLabel.Clean(r.Agent)!=r.Agent||r.Run!=""&&AgentLabel.Clean(r.Run)!=r.Run||r.Model.Any(char.IsControl)))throw new InvalidDataException("Invalid in-flight requests");
        if(s.SampledAt>0)Storage.ValidateEvent(new(1,"sample",JsonSerializer.Serialize(new SamplePayload(J.Now,s.Readings))));
        // Re-serialization size also bounds nested names and arrays before persistence/querying.
        if(JsonSerializer.SerializeToUtf8Bytes(s).Length>1_500_000)throw new InvalidDataException("Snapshot too large");
    }
    public IngestAck Ingest(RegisteredHost host,IngestBatch batch)
    {
        if(batch.InstallationId!=host.InstallationId||batch.Events.Count>1000||batch.Events.Sum(e=>e.Payload.Length)>1_000_000)throw new InvalidDataException("Invalid batch");
        if(batch.Events.Any(e=>e.Sequence<=0||e.Kind is not ("sample" or "usage" or "session" or "alert" or "rollup" or "usage-source" or "usage-replacement" or "token-interval" or "agent-spawn" or "request-trace" or "operation" or "log"))||batch.Events.Select(e=>e.Sequence).Distinct().Count()!=batch.Events.Count)throw new InvalidDataException("Invalid event envelope");
        lock(gate)
        {
            if(host.Revoked)throw new UnauthorizedAccessException();
            var store=Store(host);if(batch.ResendId is {Length:>0} resend)store.ConfirmResend(resend);
            var accepted=new List<SyncEvent>();var rejected=new List<RejectedEvent>();
            foreach(var e in batch.Events)
            {
                if(store.RejectedReceipt(e.Sequence) is {} prior){rejected.Add(new(e.Sequence,prior));continue;}
                try{Storage.ValidateEvent(e);accepted.Add(e);}
                catch(InvalidDataException error){rejected.Add(new(e.Sequence,error.Message.Length==0?"Invalid telemetry":error.Message));}
                catch(Exception error)when(error is JsonException or NullReferenceException or InvalidOperationException or FormatException or OverflowException){rejected.Add(new(e.Sequence,"Invalid telemetry payload"));}
            }
            if(rejected.Count>0&&!batch.SupportsRejection)throw new InvalidDataException("Invalid telemetry payload");
            store.ApplyBatch(host.InstallationId,accepted,true,rejected);
            return new(config.HubId,accepted.Select(e=>e.Sequence).ToList(),rejected,store.PendingResend());
        }
    }
    public HostView? View(string id,long after,bool liveOnly=false)
    {
        lock(gate){var h=state.Hosts.FirstOrDefault(h=>h.Id==id);if(h==null)return null;var store=Store(h);var range=store.JournalRange();return new(config.HubId,Summary(h),h.Snapshot is {} s?s with{RetentionDays=config.RetentionDays,LastBackup=BackupState(id).At is >0 and var at?DateTimeOffset.FromUnixTimeSeconds(at).ToString("O"):null,BackupError=BackupState(id).Error}:null,liveOnly?[]:store.Events(after),range.First,range.Latest);}
    }
    internal FleetHistoryResult? MetricHistory(string hostId,FleetHistoryQuery query,CancellationToken cancellation)
    {
        if(query.Start<0||query.End<=query.Start||query.End>J.Now+300||query.End-query.Start>366*86400L||
            query.Lines is not {Length:>0 and <=8}||query.Lines.Any(l=>l is null||l.SensorId is not {Length:>0 and <=512}||
                l.FallbackId is {Length:>512}||l.Name is not {Length:<=512}||l.Color is not {Length:<=32}||l.Scale is <=0 or >1000||!double.IsFinite(l.Scale)))
            throw new InvalidDataException("Invalid chart range or series");
        Storage store;
        lock(gate)
        {
            var host=state.Hosts.FirstOrDefault(h=>h.Id==hostId);
            if(host==null)return null;
            store=Store(host);
        }
        return new(config.HubId,store.ReadMetricHistory(query.Start,query.End,query.Lines,cancellation));
    }
    List<(string Id,string Name,Storage Store)> Stores(string host="")
    {
        lock(gate)return state.Hosts.Where(h=>!h.Revoked&&(host==""||h.Id==host)).Select(h=>(h.Id,h.Name,Store(h))).ToList();
    }
    public Investigation? Investigate(string hostId,InvestigationQuery query,CancellationToken cancellation)=>
        Stores(hostId) is [var host]?host.Store.Investigate(query,cancellation):null;
    /// <summary>Newest matching lines from every paired host, or from one.</summary>
    public List<HostLog> SearchLogs(LogQuery query,CancellationToken cancellation)
    {
        if(query.Start<0||query.End<query.Start||query.Text.Length>500||query.Source.Length>LogText.MaxMessage||query.TraceId.Length>32||query.Host.Length>32||query.Level!=""&&LogText.Rank(query.Level)<0)
            throw new InvalidDataException("Invalid log search");
        return Stores(query.Host).SelectMany(h=>h.Store.SearchLogs(query,cancellation).Select(e=>new HostLog(h.Id,h.Name,e)))
            .OrderByDescending(l=>l.Entry.TimeMs).Take(Math.Clamp(query.Limit,1,1000)).ToList();
    }
    /// <summary>One trace with the spans each host recorded for it.</summary>
    public List<HostSpan> Trace(string traceId,CancellationToken cancellation)=>
        Stores().SelectMany(h=>h.Store.TraceSpans(traceId,cancellation).Select(s=>new HostSpan(h.Id,h.Name,s))).OrderBy(s=>s.Span.StartMs).Take(1000).ToList();
    public BaselineTicket BeginBaseline(string hostId,string? transfer=null)
    {
        string id=transfer??Guid.NewGuid().ToString("N");
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("Invalid history transfer ID");
        Storage store;
        lock(gate)store=Store(state.Hosts.FirstOrDefault(h=>h.Id==hostId)??throw new InvalidDataException("Unknown host"));
        lock(baselineGate)
        {
            ExpireBaselines();
            if(baselines.TryGetValue(id,out var existing))
            {
                if(existing.Host!=hostId)throw new InvalidDataException("Wrong host for history transfer");
                baselines[id]=existing with{LastRead=J.Now};
                return new(id,existing.Sequence,config.RetentionDays);
            }
            if(baselines.Values.Count(p=>p.Host==hostId)>=2)throw new InvalidOperationException("Two history transfers already active for this host");
            string file=Path.Combine(root,"baseline-transfers",id+".db");
            long sequence=store.ReplicaSnapshot(file);
            baselines[id]=new(hostId,file,J.Now,sequence,new Storage(file,config.RetentionDays));
            return new(id,sequence,config.RetentionDays);
        }
    }
    public BaselinePage ReadBaseline(string hostId,string id,BaselineCursor cursor)
    {
        lock(baselineGate)
        {
            if(!baselines.TryGetValue(id,out var source)||source.Host!=hostId||source.LastRead<J.Now-900)throw new InvalidDataException("History transfer expired");
            baselines[id]=source with{LastRead=J.Now};
            return source.Reader.Baseline(cursor);
        }
    }
    public void ReleaseBaseline(string hostId,string id)
    {
        lock(baselineGate)
        {
            if(!baselines.TryGetValue(id,out var source)||source.Host!=hostId)return;
            source.Reader.Dispose();baselines.Remove(id);
            // A file still held briefly by the OS is removed by the startup sweep of baseline-transfers instead.
            foreach(var file in new[]{source.File,source.File+"-wal",source.File+"-shm"})try{File.Delete(file);}catch(IOException e){Paths.Log("fleet-baseline",e);}
        }
    }
    void ExpireBaselines()
    {
        lock(baselineGate)foreach(var (id,source) in baselines.Where(p=>p.Value.LastRead<J.Now-900).ToArray())ReleaseBaseline(source.Host,id);
    }
    readonly Dictionary<string,DateOnly> backupDays=[];
    readonly object maintenanceGate=new();
    readonly Dictionary<string,(long At,int Copies,string? Error)> backupStates=[];
    string BackupFolder(string id)=>Path.Combine(root,"hosts",id,"backups");
    /// <summary>The central history's own backup. After a restart it comes from the files. Call under the gate.</summary>
    (long At,int Copies,string? Error) BackupState(string id)
    {
        if(backupStates.TryGetValue(id,out var known))return known;
        try{var (at,copies)=Storage.BackupSummary(BackupFolder(id));return backupStates[id]=(at,copies,null);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Paths.Log("hub-backup-state",e);return(0,0,null);}
    }
    public void Maintain()
    {
        lock(maintenanceGate)MaintainCore();
    }
    void Backup(string id,Storage store,CancellationToken ct=default)
    {
        try{BackupPolicy policy;lock(gate)policy=config.BackupPolicy;store.Backup(BackupFolder(id),policy,ct);var (at,copies)=Storage.BackupSummary(BackupFolder(id));lock(gate)backupStates[id]=(at,copies,null);}
        catch(OperationCanceledException){throw;}
        catch(Exception e){lock(gate)backupStates[id]=(BackupState(id).At,BackupState(id).Copies,"Backup failed: "+e.GetType().Name);throw;}
    }
    void MaintainCore()
    {
        List<(string Id,Storage Store)> targets;
        ExpireBaselines();
        lock(gate)targets=state.Hosts.Select(h=>(h.Id,Store(h))).ToList();
        var day=DateOnly.FromDateTime(DateTime.UtcNow);
        foreach(var (id,store) in targets)
        {
            try{store.Retain(J.Now);store.RetainJournal(J.Now);if(!backupDays.TryGetValue(id,out var last)||last!=day){Backup(id,store);backupDays[id]=day;}}
            catch(Exception e){Paths.Log("hub-host-maintenance",e);}
        }
    }
    public async Task Run(CancellationToken ct)
    {
        var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{Args=[],ContentRootPath=root});builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k=>{k.Limits.MaxRequestBodySize=2*1024*1024;k.Limits.MaxConcurrentConnections=64;k.Listen(IPAddress.Parse(config.ListenAddress),config.Port,l=>l.UseHttps(X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(root,config.CertificateFile),null)));});
        var app=builder.Build();using var slots=new SemaphoreSlim(8);
        static string Token(HttpContext c){string v=c.Request.Headers.Authorization.ToString();return v.StartsWith("Bearer ",StringComparison.Ordinal)?v[7..]:"";}
        app.Use(async(context,next)=>
        {
            if(!await slots.WaitAsync(0,ct)){context.Response.StatusCode=429;return;}
            try
            {
                if(context.Request.Path is var mp && (mp=="/mobile"||mp=="/mobile/data"))
                {
                    context.Response.Headers.CacheControl="no-store";
                    if(!HttpMethods.IsGet(context.Request.Method)||!MobileAllowed(mp=="/mobile/data",Token(context)))
                    {context.Response.StatusCode=401;return;}
                }
                else if(context.Request.Path!="/fleet/v1/enroll")
                {
                    string token=Token(context);bool admin=IsAdmin(token);var host=admin?null:AuthenticateHost(token);
                    bool ingest=context.Request.Path is var path&&(path=="/fleet/v1/live"||path=="/fleet/v1/ingest");
                    if(ingest?host==null:!admin){context.Response.StatusCode=401;return;}
                    if(host!=null)context.Items["host"]=host;
                }
                else lock(gate)
                {
                    string ip=context.Connection.RemoteIpAddress?.ToString()??"unknown";long now=J.Now;
                    foreach(var key in enrollmentRates.Where(p=>now-p.Value.Start>60).Select(p=>p.Key).ToArray())enrollmentRates.Remove(key);
                    var rate=enrollmentRates.GetValueOrDefault(ip,(now,0));if(rate.Item2>=10||enrollmentRates.Count>1024){context.Response.StatusCode=429;return;}enrollmentRates[ip]=(rate.Item1,rate.Item2+1);
                }
                await next(context);
            }
            catch(Exception e) when(e is InvalidDataException or JsonException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {if(!context.Response.HasStarted){context.Response.StatusCode=e is UnauthorizedAccessException?401:400;await context.Response.WriteAsJsonAsync(new{error="Request rejected. Check identity, schema, size and clock."},ct);}}
            finally{slots.Release();}
        });
        MapMobile(app);MapBackups(app,ct);
        app.MapPost("/fleet/v1/history/{id}",(string id,FleetHistoryQuery query,HttpContext context)=>
            MetricHistory(id,query,context.RequestAborted) is {} history?Results.Ok(history):Results.NotFound());
        app.MapPost("/fleet/v1/investigate/{id}",(string id,InvestigationQuery query,HttpContext context)=>
            Investigate(id,query,context.RequestAborted) is {} found?Results.Ok(found):Results.NotFound());
        app.MapPost("/fleet/v1/logs",(LogQuery query,HttpContext context)=>SearchLogs(query,context.RequestAborted));
        app.MapGet("/fleet/v1/trace/{trace}",(string trace,HttpContext context)=>Trace(trace,context.RequestAborted));
        app.MapGet("/fleet/v1/alerting",()=>alerts.View(true));
        app.MapPost("/fleet/v1/alerting",async(AlertingChange change,HttpContext context)=>
        {
            try{return Results.Ok(new AlertingResult(await alerts.Apply(change,context.RequestAborted),alerts.View(true)));}
            catch(InvalidDataException e){return Results.BadRequest(new{error=e.Message});} // application-authored text
        });
        app.MapPost("/fleet/v1/baseline/{id}",(string id,string? transfer)=>BeginBaseline(id,transfer));
        app.MapPost("/fleet/v1/baseline/{host}/{ticket}/page",(string host,string ticket,BaselineCursor cursor)=>ReadBaseline(host,ticket,cursor));
        app.MapPost("/fleet/v1/baseline/{host}/{ticket}/release",(string host,string ticket)=>{ReleaseBaseline(host,ticket);return Results.Ok();});
        app.MapPost("/fleet/v1/pair",()=>Pair());
        app.MapPost("/fleet/v1/enroll",(Enrollment r)=>Enroll(r));
        app.MapGet("/fleet/v1/hosts",()=>Hosts());
        app.MapGet("/fleet/v1/state/{id}",(string id)=>View(id,0,true) is {} view?Results.Ok(view):Results.NotFound());
        app.MapGet("/fleet/v1/hosts/{id}",(string id,long? after)=>View(id,Math.Max(0,after??0)) is {} view?Results.Ok(view):Results.NotFound());
        app.MapPost("/fleet/v1/revoke/{id}",(string id)=>Revoke(id)?Results.Ok():Results.NotFound());
        app.MapPost("/fleet/v1/live",(HttpContext c,HostSnapshot s)=>{var host=(RegisteredHost)c.Items["host"]!;Live(host,s);return Results.Ok(Waiting(host));});
        app.MapPost("/fleet/v1/run/{id}",(string id,AgentTaskAsk ask)=>Ask(id,ask.Job));
        app.MapPost("/fleet/v1/ingest",(HttpContext c,IngestBatch b)=>Ingest((RegisteredHost)c.Items["host"]!,b));
        using var maintenanceStop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var maintenance=Task.Run(async()=>{while(!maintenanceStop.IsCancellationRequested){try{await Task.Delay(TimeSpan.FromHours(1),maintenanceStop.Token);Maintain();}catch(OperationCanceledException){}catch(Exception e){Paths.Log("hub-maintenance",e);}}});
        var alerting=Task.Run(async()=>{while(!maintenanceStop.IsCancellationRequested){try{await Task.Delay(2000,maintenanceStop.Token);alerts.Tick(AlertHosts(),J.Now);}catch(OperationCanceledException){}catch(Exception e){Paths.Log("alert-evaluation",e);}}});
        try{await app.RunAsync(ct);}finally{await maintenanceStop.CancelAsync();await maintenance;await alerting;await backupRun;await app.DisposeAsync();}
    }
    public void Dispose(){alerts.Dispose();lock(gate)foreach(var s in stores.Values)s.Dispose();lock(baselineGate)foreach(var source in baselines.Values)source.Reader.Dispose();}
}
