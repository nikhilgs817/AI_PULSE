using System.Collections.Concurrent;

namespace AiPulse;

public sealed partial class MonitorService : IDisposable
{
    public AppSettings Settings {get;}
    public Storage Store {get;}
    public Hardware Hardware {get;private set;}=null!;
    public Ollama Ollama {get;}=new();
    public OllamaServerLog ServerLog {get;}=new();
    public ModelResidency Residency {get;}=new();
    public VllmMetrics Vllm {get;}=new();
    public AgentUsage Agents {get;}
    public Gateway Gateway {get;}
    public TelemetryReceiver Telemetry {get;}
    public UsageRelayClient Relay {get;}
    readonly LogCollector logs;
    public SensorBridge SensorBridge {get;}=new();
    public List<Reading> Readings {get;private set;}=[];
    public long LastSample{get;private set;}
    public string Health{get;private set;}="Starting";
    public sealed record CollectorStatus(string Name,long LastCompleted,long NextAttempt,string? LastError);
    readonly ConcurrentDictionary<string,CollectorStatus> collectors=new();
    public IReadOnlyList<CollectorStatus> CollectorHealth=>IsRemote?RemoteSnapshot?.Collectors??[]:collectors.Values.OrderBy(s=>s.Name).ToArray();
    readonly CancellationTokenSource stop=new();
    readonly List<Task> workers=[];
    Task<string?>? backupTask;
    readonly object lifetime=new();
    bool started,disposed;
    volatile Hardware.WindowsSample? windowsSample;
    internal Func<IWindowsSensors> OpenWindowsSensors {get;init;}=WindowsSensorFactory.Create;
    readonly Dictionary<string,long> breaches=[];
    public bool IsRemote {get;}
    /// <summary>False when the Automation Hub schedules clean-up and backups, so nothing runs twice.</summary>
    internal bool OwnsMaintenance {get;init;}=true;
    public bool RemoteLive {get;private set;}
    public bool Fresh=>LastSample>0&&(IsRemote?RemoteLive&&Environment.TickCount64-remoteReceived<15000:Math.Abs(J.Now-LastSample)<=8);
    public HostSnapshot? RemoteSnapshot {get;private set;}
    public string HostName=>RemoteSnapshot?.Name??Environment.MachineName;
    public string HostPlatform=>RemoteSnapshot?.Platform??(OperatingSystem.IsWindows()?"Windows":"Ubuntu / Linux");
    public string CpuName=>RemoteSnapshot?.Cpu??Hardware?.CpuName??"CPU";
    public string GpuName=>RemoteSnapshot?.Gpu??Hardware?.GpuName??"GPU";
    public int LogicalProcessors=>RemoteSnapshot?.LogicalProcessors??Environment.ProcessorCount;
    public List<HardwareItem> Inventory=>RemoteSnapshot?.Inventory??Hardware?.Inventory??[];
    /// <summary>Processes holding NVIDIA GPU memory, from nvidia-smi every 10 seconds. Empty when unavailable or remote.</summary>
    public List<GpuProcess> GpuProcesses { get; private set; } = [];
    /// <summary>Current NVIDIA clock throttle reasons, or null when nvidia-smi is unavailable.</summary>
    public GpuThrottle? GpuThrottle { get; private set; }
    readonly int? relayPort;
    public List<ProcessInfo> Processes=>RemoteSnapshot?.Processes??Hardware?.Processes??[];
    public List<AgentResource> AgentApps=>RemoteSnapshot?.AgentApps??Hardware?.AgentApps??[];
    public List<AgentProcess> OllamaRunners=>
        DateTime.UtcNow-ProcessSampleTime<=TimeSpan.FromSeconds(15)?AgentResources.OllamaRunners(AgentApps):[];
    public DateTime ProcessSampleTime=>IsRemote&&!RemoteLive?default:RemoteSnapshot?.ProcessSampleTime??Hardware?.ProcessSampleTime??default;
    public int UnreadableProcesses=>RemoteSnapshot?.UnreadableProcesses??Hardware?.UnreadableProcesses??0;
    public string AgentStatus=>!Settings.ReadAgentUsage?"Local usage import disabled":RemoteSnapshot?.AgentStatus??Agents.Status;
    public string GatewayStatus=>RemoteSnapshot?.GatewayStatus??Gateway.Status;
    public MonitorService(AppSettings settings,string? database=null,bool replication=false,bool remote=false,string? metadataUserSid=null,bool checkLater=false)
    {
        Settings=settings;IsRemote=remote;Store=new(database??Paths.Database,settings.RetentionDays,replication,checkLater:remote||checkLater);
        Agents=new(Store,settings.UsageRoots,OperatingSystem.IsWindows()&&System.Security.Principal.WindowsIdentity.GetCurrent().IsSystem?new MetadataAccess(metadataUserSid??""):null);
        Store.LogRetentionDays=settings.LogRetentionDays;
        logs=new(Store,OperatingSystem.IsWindows()&&System.Security.Principal.WindowsIdentity.GetCurrent().IsSystem?new MetadataAccess(metadataUserSid??""):null,metadataUserSid);
        relayPort=remote?null:UsageRelay.ConfiguredPort();
        Relay=new(Store);
        Gateway=new(Store,Ollama,settings,relayPort:relayPort,relay:Relay);
        Telemetry=new(Store,settings.TelemetryPort);
    }
    long remoteReceived;
    public void ApplySnapshot(HostSnapshot snapshot,bool live)
    {
        remoteReceived=Environment.TickCount64;RemoteLive=live;RemoteSnapshot=snapshot;Readings=live?snapshot.Readings: snapshot.Readings.Select(r=>r with{Value=null}).ToList();LastSample=snapshot.SampledAt;Health=snapshot.Health;
        Ollama.ApplySnapshot(live?snapshot.Models:[],snapshot.Installed,live?snapshot.ModelStatus: new(){[snapshot.Name]="Offline / stale"},live?snapshot.ActiveRequests:null);
        Settings.ReadAgentUsage=snapshot.ReadAgentUsage;Settings.RetentionDays=snapshot.RetentionDays;Store.RetentionDays=snapshot.RetentionDays;Settings.LastBackup=snapshot.LastBackup;Settings.LastBackupError=snapshot.BackupError;
    }
    public HostSnapshot Snapshot()
    {
        var q=Store.QueueInfo();return new(){Jobs=AgentJobs.All.Where(j=>Settings.ReadAgentUsage||AgentJobs.SourceOf(j)==null).ToList(),Done=Finished,Collectors=CollectorHealth.ToList(),Name=HostName,Platform=HostPlatform,Cpu=CpuName,Gpu=GpuName,LogicalProcessors=LogicalProcessors,SampledAt=LastSample,Health=Health,AgentStatus=AgentStatus,GatewayStatus=GatewayStatus,ReadAgentUsage=Settings.ReadAgentUsage,RetentionDays=Settings.RetentionDays,LastBackup=Settings.LastBackup,BackupError=Settings.LastBackupError,Readings=Readings,Inventory=Inventory,Processes=Processes,AgentApps=AgentApps,ProcessSampleTime=ProcessSampleTime,UnreadableProcesses=UnreadableProcesses,Models=Ollama.Models,Installed=Ollama.Installed,ModelStatus=Ollama.Status,ActiveRequests=Ollama.Active.ToDictionary(),InFlight=LiveInFlight(),QueueCount=q.Count,QueueBytes=q.Bytes};
    }
    List<InFlightRequest> LiveInFlight()=>IsRemote?(RemoteSnapshot?.InFlight??[]):Gateway.InFlight.Values.Concat(Relay.InFlight).OrderBy(r=>r.StartMs).Take(50).ToList();
    internal List<InFlightRequest> CurrentInFlight()=>LiveInFlight();
    public void Start()
    {
        lock(lifetime)
        {
            if(IsRemote||started||disposed)return;
            started=true;
            Hardware=new Hardware(useDriverMetrics:false,windowsSensorsInline:false);
            var ct=stop.Token;
            StartPoll("collector",2,SampleHardware);
            if(OperatingSystem.IsWindows())
            {
                // Native drivers can stall. This reader owns its handles and only publishes readings in memory.
                // Shutdown can leave it to finish without leaving a database writer behind.
                _=Task.Run(async()=>
                {
                    try
                    {
                        var reader=new Hardware(useDriverMetrics:true,windowsSensorsInline:true,openWindowsSensors:OpenWindowsSensors);
                        try{await Poll("windows-sensors",2,token=>
                        {
                            var readings=reader.SampleWindows(token);
                            if(ReopenSensors(readings.Readings.Any(r=>r.Id=="cpu.temperature"&&r.Value!=null)))
                            {
                                reader.Dispose();reader=new Hardware(useDriverMetrics:true,windowsSensorsInline:true,openWindowsSensors:OpenWindowsSensors);
                                readings=reader.SampleWindows(token);
                            }
                            token.ThrowIfCancellationRequested();
                            windowsSample=readings;
                            return Task.CompletedTask;
                        },ct);}
                        finally{reader.Dispose();}
                    }
                    catch(Exception e){Paths.Log("windows-sensors",e);}
                });
            }
            RunPoll("ollama-gateway",60,Gateway.Start);
            RunPoll("otlp-receiver",60,Telemetry.Start);
            RunPoll("relay-poll",8,Relay.Poll);
            RunPoll("model-discovery",4,async token=>
            {
                await Ollama.Poll(Settings,token,relayPort,Relay.Runtime);
                token.ThrowIfCancellationRequested();
                long now=J.Now;Residency.Observe(Ollama.Models,Ollama.Status,now);foreach(var change in Residency.Since(now))
                    Store.RecordOperation(new(change.Time,$"{change.Kind} · {change.Model} · {change.Host}",change.Model));
                Residency.Report(Store,Ollama.Models,now);
            });
            RunPoll("vllm-metrics",4,token=>Settings.VllmEndpoints.Count==0?Task.CompletedTask:Vllm.Poll(Settings.VllmEndpoints.ToArray(),Store,token));
            RunPoll("gpu-details",10,async token=>
            {
                var (processes,throttle)=await GpuDetails.ReadAsync(token);GpuProcesses=processes??[];GpuThrottle=throttle;
            });
            long logReport=0;
            StartPoll("ollama-server-log",4,token=>
            {
                ServerLog.Poll(token);
                if(J.Now-logReport>=30){ServerLog.Report(Store,J.Now);logReport=J.Now;}
            });
            StartPoll("agent-import",8,token=>{if(Settings.ReadAgentUsage)Agents.Poll(token);});
            if(Settings.CollectLogs)StartPoll("log-collector",6,logs.Poll);
            StartPoll("watchdog",10,token=>
            {
                foreach(var c in CollectorHealth.Where(c=>c.Name!="watchdog"))
                    CheckCoverage("worker-"+c.Name,c.Name,c.LastError!=null||J.Now>c.NextAttempt+60);
                foreach(var source in Store.SourceStates())
                {
                    bool disabled=!Settings.ReadAgentUsage&&source.Source is "Claude Code" or "Codex" or AntigravityUsage.Source;
                    if(disabled&&source.State!="Not configured")
                        Store.SourceState(source.Source,"Not configured","Local usage import disabled for this host.");
                    CheckCoverage("source-"+J.Hash(source.Source),source.Source,!disabled&&(MainWindow.Classify(source,J.Now) is MainWindow.Health.Broken or MainWindow.Health.Stale));
                }
                foreach(var endpoint in Ollama.Status)
                    CheckCoverage("discovery-"+J.Hash(endpoint.Key),"Ollama · "+endpoint.Key,endpoint.Value!="Connected");
                CheckCoverage("hardware-sample","Hardware sampling",!Fresh);
            },initialDelay:20);
            if(OwnsMaintenance)StartPoll("maintenance",3600,token=>{Store.Retain(J.Now);EnsureBackup();},initialDelay:5);
            if(Settings.MetricsPilotPort is >0 and <=65535)
                workers.Add(Task.Run(()=>MetricsPilot.Run(this,Settings.MetricsPilotPort,ct)));

            void RunPoll(string name,int interval,Func<CancellationToken,Task> work,int initialDelay=0)=>
                workers.Add(Task.Run(()=>Poll(name,interval,work,ct,initialDelay)));
            void StartPoll(string name,int interval,Action<CancellationToken> work,int initialDelay=0)=>
                RunPoll(name,interval,token=>{work(token);return Task.CompletedTask;},initialDelay);
        }
    }
    internal static int RetryDelay(int interval,int failures)=>failures==0?interval:Math.Min(120,2<<Math.Clamp(failures-1,0,6));
    async Task Poll(string name,int interval,Func<CancellationToken,Task> work,CancellationToken ct,int initialDelay=0)
    {
        int failures=0;
        var status=new CollectorStatus(name,0,J.Now+initialDelay,null);
        collectors[name]=status;
        try
        {
            if(initialDelay>0)await Task.Delay(TimeSpan.FromSeconds(initialDelay),ct);
            while(!ct.IsCancellationRequested)
            {
                try
                {
                    using var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    if(name is not ("ollama-gateway" or "otlp-receiver" or "maintenance"))
                        attempt.CancelAfter(TimeSpan.FromSeconds(Math.Max(30,interval*6)));
                    await work(attempt.Token);
                    attempt.Token.ThrowIfCancellationRequested();
                    failures=0;
                    status=status with{LastCompleted=J.Now,LastError=null};
                }
                catch(OperationCanceledException)when(ct.IsCancellationRequested){break;}
                catch(Exception e)
                {
                    if(name=="collector")Health="Collector error · check diagnostics";
                    failures=Math.Min(7,failures+1);
                    status=status with{LastError=e is OperationCanceledException?"Timeout":e.GetType().Name};Paths.Log(name,e);
                }
                int delay=RetryDelay(interval,failures);
                status=status with{NextAttempt=J.Now+delay};
                collectors[name]=status;
                await Task.Delay(TimeSpan.FromSeconds(delay),ct);
            }
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){}
    }
    void SampleHardware(CancellationToken ct)
    {
        var raw=Hardware.Sample(windowsSample,ct);
        if(J.Now-SensorBridge.LastSeen<8)
        {
            var deeper=SensorBridge.Readings.Where(r=>r.Value.HasValue).ToList();
            raw.RemoveAll(r=>deeper.Any(d=>d.Id==r.Id));raw.AddRange(deeper);
        }
        var rows=raw.DistinctBy(r=>r.Id).ToList();
        ct.ThrowIfCancellationRequested();
        long sampled=J.Now;if(LastSample>0&&sampled-LastSample>10)Store.RecordOperation(new(sampled,$"Capture gap · {sampled-LastSample}s between hardware samples"));Store.Sample(sampled,[..rows,..Storage.WorkloadReadings(Ollama.Models,AgentApps)]);Readings=rows;LastSample=sampled;Health=Hardware.Status;
        CheckAlerts();
    }
    public double? Value(string id)=>Readings.FirstOrDefault(r=>r.Id==id)?.Value;
    readonly Dictionary<string,bool> coverage=[];
    void CheckCoverage(string key,string source,bool issue)
    {
        if(!coverage.TryGetValue(key,out var previous))
            previous=Store.Alerts().Any(a=>a.Key==key&&a.Active);
        if(previous!=issue)Store.Alert(key,"Telemetry · "+source,issue?"Missing, stale or interrupted. Inspect collector diagnostics.":"Reporting resumed.",issue);
        coverage[key]=issue;
    }
    long budgetChecked;
    void CheckAlerts()
    {
        void Sustained(string key,string title,string detail,bool bad,int seconds=30)
        {
            if(bad){if(!breaches.ContainsKey(key))breaches[key]=J.Now;if(J.Now-breaches[key]>=seconds)Store.Alert(key,title,detail,true);}
            else{breaches.Remove(key);Store.Alert(key,title,detail,false);}
        }
        Sustained("gpu-temperature","GPU temperature elevated","Above your configured "+Settings.TemperatureWarning+" °C threshold for 30 seconds.",Value("gpu.temperature")>=Settings.TemperatureWarning);
        Sustained("cpu-temperature","CPU temperature elevated","Above your configured "+Settings.TemperatureWarning+" °C threshold for 30 seconds.",Value("cpu.temperature")>=Settings.TemperatureWarning);
        Sustained("memory","Memory pressure","Less than 5% of physical memory remains available.",Value("ram.load")>95);
        if(GpuThrottle is {} throttle)Sustained("gpu-throttle","GPU clocks throttled","NVIDIA reports: "+throttle.Reasons+". Sustained for 60 seconds.",throttle.Active,60);
        if(J.Now-budgetChecked>=30)
        {
            budgetChecked=J.Now;long today=Budgets.StartOfLocalDay(DateTimeOffset.Now);
            var tokens=Budgets.Tokens(Settings.DailyTokenBudget>0?Store.TokensSince(today):0,Settings.DailyTokenBudget);Store.Alert("budget-tokens","Daily token budget reached",tokens.Detail,tokens.Over);
            var cost=Budgets.Cost(Settings.DailyCostBudgetUsd>0?Store.ClaudeCostSince(today):0,Settings.DailyCostBudgetUsd);Store.Alert("budget-cost","Daily Claude Code cost budget reached",cost.Detail,cost.Over);
        }
        var drive=new DriveInfo(Path.GetPathRoot(Paths.Root)!);Sustained("storage","Monitoring storage running low","Less than 5 GiB free on the data drive.",drive.AvailableFreeSpace<5L*1024*1024*1024);
    }
    void EnsureBackup()
    {
        if(DateTimeOffset.TryParse(Settings.LastBackup,out var last)&&last.UtcDateTime.Date==DateTime.UtcNow.Date)return;
        _=BackupNow(); // BackupNow retains the task; sampling continues while compression runs.
    }
    public Task<string?> BackupNow()
    {
        lock(lifetime)
        {
            if(disposed)return Task.FromResult<string?>(null);
            if(backupTask is {IsCompleted:false})return backupTask;
            return backupTask=Task.Run(()=>
            {
                try{var file=Store.Backup(Paths.Backups(Settings),Settings.BackupPolicy,stop.Token);stop.Token.ThrowIfCancellationRequested();Settings.LastBackup=DateTimeOffset.UtcNow.ToString("O");Settings.LastBackupError=null;Paths.Save(Settings);Store.Alert("backup","Backup failure","",false);return (string?)file;}
                catch(OperationCanceledException)when(stop.IsCancellationRequested){return null;}
                catch(Exception e){if(stop.IsCancellationRequested)return null;Paths.Log("backup",e);Settings.LastBackupError="Backup failed: "+e.GetType().Name;Paths.Save(Settings);Store.Alert("backup","Backup failure",Settings.LastBackupError,true);return null;}
            });
        }
    }
    public string Export()
    {
        var file=Path.Combine(Paths.Root,"exports","usage-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv");
        Store.ExportUsage(file,J.Now-Settings.RetentionDays*86400L);
        return file;
    }
    public void Dispose()
    {
        Task[] pending;
        lock(lifetime)
        {
            if(disposed)return;
            disposed=true;
            pending=backupTask==null?workers.ToArray():[..workers,backupTask];
        }
        stop.Cancel();
        try{Task.WhenAll(pending).GetAwaiter().GetResult();}catch(Exception e){Paths.Log("collector-stop",e);}
        try{Task.Run(()=>Task.WhenAll(Gateway.DisposeAsync().AsTask(),Telemetry.DisposeAsync().AsTask())).GetAwaiter().GetResult();}
        catch(Exception e){Paths.Log("listener-stop",e);}
        Relay.Dispose();
        SensorBridge.Dispose();Hardware?.Dispose();Ollama.Dispose();Vllm.Dispose();Store.Dispose();stop.Dispose();
    }
}
