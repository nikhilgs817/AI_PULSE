using System.Collections.Concurrent;

namespace AiPulse;

public sealed class MonitorService : IDisposable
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
    public SensorBridge SensorBridge {get;}=new();
    public List<Reading> Readings {get;private set;}=[];
    public long LastSample{get;private set;}
    public string Health{get;private set;}="Starting";
    public sealed record CollectorStatus(string Name,long LastCompleted,long NextAttempt,string? LastError);
    readonly ConcurrentDictionary<string,CollectorStatus> collectors=new();
    public IReadOnlyList<CollectorStatus> CollectorHealth=>collectors.Values.OrderBy(s=>s.Name).ToArray();
    readonly CancellationTokenSource stop=new();
    readonly List<Task> workers=[];
    Task<string?>? backupTask;
    readonly object lifetime=new();
    bool started,disposed;
    volatile Hardware.WindowsSample? windowsSample;
    internal Func<IWindowsSensors> OpenWindowsSensors {get;init;}=WindowsSensorFactory.Create;
    readonly Dictionary<string,long> breaches=[];
    public bool IsRemote {get;}
    public bool RemoteLive {get;private set;}
    public bool Fresh=>LastSample>0&&(IsRemote?RemoteLive:Math.Abs(J.Now-LastSample)<=8);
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
    public string AgentStatus=>RemoteSnapshot?.AgentStatus??Agents.Status;
    public string GatewayStatus=>RemoteSnapshot?.GatewayStatus??Gateway.Status;
    public MonitorService(AppSettings settings,string? database=null,bool replication=false,bool remote=false,string? metadataUserSid=null)
    {
        Settings=settings;IsRemote=remote;Store=new(database??Paths.Database,settings.RetentionDays,replication);
        Agents=new(Store,settings.UsageRoots,OperatingSystem.IsWindows()&&System.Security.Principal.WindowsIdentity.GetCurrent().IsSystem?new MetadataAccess(metadataUserSid??""):null);
        relayPort=remote?null:UsageRelay.ConfiguredPort();
        Relay=new(Store);
        Gateway=new(Store,Ollama,settings,relayPort:relayPort,relay:Relay);
        Telemetry=new(Store,settings.TelemetryPort);
    }
    public void ApplySnapshot(HostSnapshot snapshot,bool live)
    {
        RemoteLive=live;RemoteSnapshot=snapshot;Readings=live?snapshot.Readings: snapshot.Readings.Select(r=>r with{Value=null}).ToList();LastSample=snapshot.SampledAt;Health=snapshot.Health;
        Ollama.ApplySnapshot(live?snapshot.Models:[],snapshot.Installed,live?snapshot.ModelStatus: new(){[snapshot.Name]="Offline / stale"},live?snapshot.ActiveRequests:null);
        Settings.ReadAgentUsage=snapshot.ReadAgentUsage;Settings.RetentionDays=snapshot.RetentionDays;Store.RetentionDays=snapshot.RetentionDays;Settings.LastBackup=snapshot.LastBackup;Settings.LastBackupError=snapshot.BackupError;
    }
    public HostSnapshot Snapshot()
    {
        var q=Store.QueueInfo();return new(){Name=HostName,Platform=HostPlatform,Cpu=CpuName,Gpu=GpuName,LogicalProcessors=LogicalProcessors,SampledAt=LastSample,Health=Health,AgentStatus=AgentStatus,GatewayStatus=GatewayStatus,ReadAgentUsage=Settings.ReadAgentUsage,RetentionDays=Settings.RetentionDays,LastBackup=Settings.LastBackup,BackupError=Settings.LastBackupError,Readings=Readings,Inventory=Inventory,Processes=Processes,AgentApps=AgentApps,ProcessSampleTime=ProcessSampleTime,UnreadableProcesses=UnreadableProcesses,Models=Ollama.Models,Installed=Ollama.Installed,ModelStatus=Ollama.Status,ActiveRequests=Ollama.Active.ToDictionary(),QueueCount=q.Count,QueueBytes=q.Bytes};
    }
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
                        using var reader=new Hardware(useDriverMetrics:true,windowsSensorsInline:true,openWindowsSensors:OpenWindowsSensors);
                        await Poll("windows-sensors",2,token=>
                        {
                            var readings=reader.SampleWindows(token);
                            token.ThrowIfCancellationRequested();
                            windowsSample=readings;
                            return Task.CompletedTask;
                        },ct);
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
                long now=J.Now;Residency.Observe(Ollama.Models,Ollama.Status,now);Residency.Report(Store,Ollama.Models,now);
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
            StartPoll("maintenance",3600,token=>{Store.Retain(J.Now);EnsureBackup();},initialDelay:5);
            if(Settings.MetricsPilotPort is >0 and <=65535)
                workers.Add(Task.Run(()=>MetricsPilot.Run(this,Settings.MetricsPilotPort,ct)));

            void RunPoll(string name,int interval,Func<CancellationToken,Task> work,int initialDelay=0)=>
                workers.Add(Task.Run(()=>Poll(name,interval,work,ct,initialDelay)));
            void StartPoll(string name,int interval,Action<CancellationToken> work,int initialDelay=0)=>
                RunPoll(name,interval,token=>{work(token);return Task.CompletedTask;},initialDelay);
        }
    }
    async Task Poll(string name,int interval,Func<CancellationToken,Task> work,CancellationToken ct,int initialDelay=0)
    {
        var status=new CollectorStatus(name,0,J.Now+initialDelay,null);
        collectors[name]=status;
        try
        {
            if(initialDelay>0)await Task.Delay(TimeSpan.FromSeconds(initialDelay),ct);
            while(!ct.IsCancellationRequested)
            {
                try
                {
                    await work(ct);
                    status=status with{LastCompleted=J.Now};
                }
                catch(OperationCanceledException)when(ct.IsCancellationRequested){break;}
                catch(Exception e)
                {
                    if(name=="collector")Health="Collector error · check diagnostics";
                    status=status with{LastError=e.GetType().Name};Paths.Log(name,e);
                }
                status=status with{NextAttempt=J.Now+interval};
                collectors[name]=status;
                await Task.Delay(TimeSpan.FromSeconds(interval),ct);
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
        long sampled=J.Now;Store.Sample(sampled,rows);Readings=rows;LastSample=sampled;Health=Hardware.Status;
        CheckAlerts();
    }
    public double? Value(string id)=>Readings.FirstOrDefault(r=>r.Id==id)?.Value;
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
