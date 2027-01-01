using System.Text.Json;

namespace AiPulse;

/// <summary>
/// Invented computers with an invented day behind them. The history is written with the same calls the collectors use, so the
/// demo runs through the real database, charts, investigation and alert rules. The folder is new each time and removed at the end.
/// </summary>
internal sealed class DemoSource : WebSource
{
    internal sealed record Machine(string Id,string Name,string Platform,string Cpu,int Cores,string Gpu,double Vram,double Ram,(double From,double To,double Load)[] Busy,double BaseVram,double BaseRam);
    sealed class MemorySecrets : ISecretStore
    {
        readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> all=new();
        public string? Read(string name)=>all.GetValueOrDefault(name);
        public void Write(string name,string value)=>all[name]=value;
        public void Delete(string name)=>all.TryRemove(name,out _);
    }
    const string Coder="qwen3-coder:30b",Embed="nomic-embed-text",Small="llama3.2:3b";
    // Busy spells in minutes before the start: from, to, GPU load.
    internal static readonly Machine[] Machines=
    [
        new("workstation","workstation","Windows","Demo CPU, 16 cores",32,"Demo RTX, 24 GB",24,64,[(-14,1e9,87),(-43,-36,97),(-170,-150,72),(-232,-205,88),(-655,-600,80),(-940,-905,93)],1.6,21),
        new("mini-server","mini-server","Linux","Demo CPU, 8 cores",16,"Demo Radeon, 16 GB",16,32,[(-28,-20,46),(-300,-260,52)],3.9,11),
        new("lab-node","lab-node-02","Linux","Demo CPU, 6 cores",12,"Demo RTX, 12 GB",12,32,[(-420,-380,64)],.8,9)
    ];
    readonly Dictionary<string,Storage> stores=[];
    readonly AlertEngine alerts;
    readonly CancellationTokenSource stop=new();
    readonly long origin=J.Now;
    readonly long flightStart=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-12_000;
    readonly AppSettings settings=new(){OllamaUrl="http://127.0.0.1:11434",DailyTokenBudget=6_000_000,DailyCostBudgetUsd=10,TemperatureWarning=90,VllmEndpoints=[]};
    Task? loop,older;
    internal override string Mode=>"demo";
    internal override AppSettings Settings=>settings;
    internal override string DefaultHost=>"workstation";
    internal override List<GpuProcess> GpuProcesses=>[new(4120,"ollama.exe",Held(Machines[0],Minute(J.Now))*18.6*1024+620),new(2210,"browser.exe",410)];
    internal override GpuThrottle? Throttle=>new(false,"none",0);
    internal DemoSource()
    {
        AlertIncident Past(string id,string rule,string name,string host,double from,double to,string summary,string severity,params string[] evidence)=>new(){Id=id,RuleId=rule,Rule=name,HostId=host,Host=Machines.First(m=>m.Id==host).Name,Severity=severity,Start=origin+(long)(from*60),End=to==0?0:origin+(long)(to*60),Summary=summary,Evidence=[..evidence],EvidenceReady=true,NotifiedAt=origin+(long)(from*60),
            Deliveries=severity=="Critical"?[new("discord","Team chat","Alert","Delivered",1,0,origin+(long)(from*60)+2)]:[]};
        FleetFiles.Write(Path.Combine(Paths.Root,"incidents.json"),new List<AlertIncident>
        {
            Past("demo-1","gpu-hot","GPU too hot","workstation",-11,0,"gpu.temperature above 85 for 2 min","Critical","qwen3-coder:30b has kept the GPU busy for 14 minutes, so it is the likely cause.","It holds 18.6 GiB of GPU memory."),
            Past("demo-2","host-off","Computer stopped reporting","lab-node",-114,0,"no contact for 10 min","Critical","The last reading arrived 10 minutes before."),
            Past("demo-3","gpu-hot","GPU too hot","workstation",-930,-921,"gpu.temperature above 85 for 2 min","Critical","Two agents were working at once."),
            Past("demo-4","memory-full","Memory almost full","mini-server",-3100,-3078,"ram.load above 90 for 5 min","Warning")
        });
        alerts=new(Paths.Root,new MemorySecrets(),new AlertSender(null){Silent=true});
    }
    /// <summary>An invented Kubernetes cluster in the shape of a Prometheus answer, so the Cluster page can be seen without one.</summary>
    internal static object Cluster(int seconds)
    {
        long now=J.Now;object Row(string key,double value,params (string,string)[] labels)=>new{key,labels=labels.ToDictionary(l=>l.Item1,l=>l.Item2),value=Math.Round(value,2)};
        List<object> nodes=[],pods=[],gpus=[];(string Name,double Cpu,double Memory)[] list=[("gpu-node-1",32,128),("gpu-node-2",32,128),("cpu-node-1",16,64),("cpu-node-2",16,64)];
        for(int i=0;i<list.Length;i++){var n=list[i];var l=("node",n.Name);double live=Smooth(now/60.0+i*40,i);nodes.Add(Row("ready",i==3?0:1,l));nodes.Add(Row("cpu",n.Cpu*(.22+live*.5),l));nodes.Add(Row("cpu_capacity",n.Cpu,l));nodes.Add(Row("memory",n.Memory*(.35+Noise(i,3)*.5),l));nodes.Add(Row("memory_capacity",n.Memory,l));if(i<2){gpus.Add(Row("nvidia_load",40+live*55,("Hostname",n.Name),("gpu","0")));gpus.Add(Row("nvidia_temp",55+live*24,("Hostname",n.Name),("gpu","0")));gpus.Add(Row("nvidia_memory",14+i*5,("Hostname",n.Name),("gpu","0")));}}
        (string Space,string App,int Count)[] apps=[("inference","vllm-chat",3),("inference","embedder",2),("agents","planner",4),("agents","tool-runner",5),("data","vector-db",3),("data","postgres",1),("monitoring","prometheus",2),("monitoring","collector",4),("web","gateway",3),("web","portal",2)];int k=0;
        foreach(var a in apps)for(int i=0;i<a.Count;i++,k++){var l=new[]{("namespace",a.Space),("pod",$"{a.App}-{i}"),("container",a.App)};bool bad=k==11;pods.Add(Row("ready",bad?0:1,l));if(bad)pods.Add(Row("crash",1,l));pods.Add(Row("restarts",bad?17:Math.Floor(Noise(k,5)*2.2),l));pods.Add(Row("cpu",bad?0:.05+Noise(k,6)*1.9,l));pods.Add(Row("memory",bad?0:.2+Noise(k,7)*5,l));}
        int step=Math.Max(60,seconds/360);
        return new{url="",connected=true,demo=true,names=ClusterMetrics.Node.Concat(ClusterMetrics.Workload).Concat(ClusterMetrics.Gpu).DistinctBy(m=>m.Key).ToDictionary(m=>m.Key,m=>new{m.Label,m.Unit}),groups=new[]{new{Name="Nodes",Error=(string?)null,rows=nodes},new{Name="Pods and containers",Error=(string?)null,rows=pods},new{Name="GPU devices",Error=(string?)null,rows=gpus}},
            history=Enumerable.Range(0,seconds/step).Select(i=>now-seconds+(long)i*step).Select(t=>new[]{(double)t,Math.Round(28+Smooth(t/900.0,2)*22+Smooth(t/180.0,4)*4,2)})};
    }
    double Minute(long time)=>(time-origin)/60.0;
    static bool Off(Machine m,double minute)=>m.Id=="lab-node"&&minute>-124;
    static double Noise(double n,int seed){double x=Math.Sin(n*127.1+seed*311.7)*43758.5453;return x-Math.Floor(x);}
    static double Smooth(double t,int seed){double a=Math.Floor(t),f=t-a,u=f*f*(3-2*f);return Noise(a,seed)*(1-u)+Noise(a+1,seed)*u;}
    /// <summary>When the graphics card was busy: the listed times of the last day, and a few invented ones on each day before.</summary>
    static IEnumerable<(double From,double To,double Load)> Busy(Machine m,double t)
    {
        if(t>=-1440){foreach(var b in m.Busy)yield return b;yield break;}
        int day=(int)Math.Floor(t/1440),seed=m.Name.Length;
        for(int i=0;i<4;i++){double a=day*1440+i*300+Noise(day*4+i,seed)*180;if(Noise(day*4+i,seed+2)>.3)yield return(a,a+30+Noise(day*4+i,seed+1)*100,55+Noise(day*4+i,seed+3)*33);}
    }
    static double Heat(Machine m,double t){double v=0;foreach(var (a,b,p) in Busy(m,t))if(t>a)v=Math.Max(v,p*(1-Math.Exp(-(t-a)/1.2))*(t>b?Math.Exp(-(t-b)/1.4):1));return v;}
    static double Held(Machine m,double t){double v=0;foreach(var (a,b,_) in Busy(m,t))if(t>a-.7&&t<b+5)v=Math.Max(v,Math.Min(1,(t-a+.7)/.8));return v;}
    internal List<Reading> Readings(Machine m,long time)
    {
        double t=Minute(time),n=Smooth(t*.9+5000,m.Name.Length),heat=Heat(m,t),warm=0,big=m.Id=="workstation"?18.6:m.Id=="mini-server"?.9:5.2;
        for(int i=0;i<6;i++)warm+=Heat(m,t-i*.9)/6;
        double gpu=Math.Min(99,5+n*7+heat*.95),temp=41+n*2+warm*(t<-20?.44:.505),vram=m.BaseVram+n*.1+Held(m,t)*big,cpu=Math.Min(98,9+Smooth(t*1.3+900,m.Name.Length)*9+heat*.3),ram=m.BaseRam+n*.7+Held(m,t)*(m.Id=="workstation"?9:3);
        List<Reading> rows=
        [
            new("cpu.load","CPU utilization",m.Cpu,"%",cpu,"Demo"),new("gpu.load","GPU utilization",m.Gpu,"%",gpu,"Demo"),new("gpu.temperature","GPU core",m.Gpu,"°C",temp,"Demo"),new("gpu.hotspot","GPU hot spot",m.Gpu,"°C",temp+9,"Demo"),
            new("cpu.temperature","CPU package",m.Cpu,"°C",38+cpu*.42,"Demo"),new("cpu.power","CPU package power",m.Cpu,"W",22+cpu*1.1,"Demo"),new("gpu.power","GPU power",m.Gpu,"W",28+gpu*(m.Id=="workstation"?3.6:.6),"Demo"),new("gpu.clock","GPU core clock",m.Gpu,"MHz",gpu>30?2610:480,"Demo"),new("gpu.fan","GPU fan",m.Gpu,"RPM",temp<50?0:700+temp*14,"Demo"),
            new("gpu.local","GPU local allocation",m.Gpu,"GiB",Math.Min(m.Vram,vram),"Demo"),new("gpu.local.total","GPU local capacity",m.Gpu,"GiB",m.Vram,"Demo"),new("gpu.shared","GPU shared allocation",m.Gpu,"GiB",.4+n*.1,"Demo"),new("gpu.shared.total","GPU shared capacity",m.Gpu,"GiB",m.Ram/2,"Demo"),
            new("ram.used","Physical memory used","System","GiB",ram,"Demo"),new("ram.total","Usable physical memory","System","GiB",m.Ram-.4,"Demo"),new("ram.available","Available memory","System","GiB",m.Ram-.4-ram,"Demo"),new("ram.load","Memory load","System","%",ram/(m.Ram-.4)*100,"Demo"),
            new("network.rx","Download","Network","MiB/s",.45+n*2.2+Smooth(t*.6+70,3)*.5,"Demo"),new("network.tx","Upload","Network","MiB/s",.12+n*.3+Smooth(t*.6+90,5)*.1,"Demo"),
            new("nic.lan.up","Link connected","Ethernet","",0,"Demo"),new("nic.lan.wireless","Wi-Fi interface","Ethernet","",0,"Demo"),new("nic.usb.up","Link connected","Wi-Fi 2 (USB)","",1,"Demo"),new("nic.usb.wireless","Wi-Fi interface","Wi-Fi 2 (USB)","",m.Platform=="Windows"?1:0,"Demo"),new("nic.usb.speed","Link capacity","Wi-Fi 2 (USB)","Mbps",433,"Demo"),new("nic.usb.rx","Download","Wi-Fi 2 (USB)","MiB/s",.05+Smooth(t*.6+70,3)*.5,"Demo"),new("nic.usb.tx","Upload","Wi-Fi 2 (USB)","MiB/s",.02+Smooth(t*.6+90,5)*.1,"Demo"),
            new("nic.demo.up","Link connected","Wi-Fi","",1,"Demo"),new("nic.demo.wireless","Wi-Fi interface","Wi-Fi","",m.Id=="workstation"?1:0,"Demo"),new("nic.demo.speed","Link capacity","Wi-Fi","Mbps",1201,"Demo"),new("nic.demo.rx","Download","Wi-Fi","MiB/s",.4+n*2.2,"Demo"),new("nic.demo.tx","Upload","Wi-Fi","MiB/s",.1+n*.3,"Demo")
        ];
        foreach(var (drive,size,used) in m.Platform=="Windows"?new[]{("C:\\",1860.0,744.0),("D:\\",1820.0,123.0)}:[("/",930.0,212.0)])
        {rows.Add(new($"disk.{drive}.free","Disk available",drive,"GiB",size-used,"Demo"));rows.Add(new($"disk.{drive}.size","Disk capacity",drive,"GiB",size,"Demo"));}
        return rows;
    }
    List<ModelInfo> Models(Machine m,long time)
    {
        List<ModelInfo> list=[];
        if(m.Id=="workstation"){if(Held(m,Minute(time))>.5)list.Add(new(m.Name,Coder,"Loaded",18.6,18.6,"Q4_K_M",32768,"d1"));list.Add(new(m.Name,Embed,"Loaded",.6,.6,"F16",8192,"d2"));}
        if(m.Id=="mini-server")list.Add(new(m.Name,Small,"Loaded",2.6,2.6,"Q4_K_M",8192,"d3"));
        return list;
    }
    static readonly (string Name,double Size,string Quant,long Context)[] Files=[(Coder,18.6,"Q4_K_M",262144),("llama3.3:70b",42.5,"Q4_K_M",131072),("deepseek-r1:32b",19.9,"Q4_K_M",131072),("gemma3:12b",8.1,"Q4_K_M",131072),(Embed,.6,"F16",8192)];
    List<AgentResource> Apps(Machine m,long time)
    {
        double h=Heat(m,Minute(time)),n=Smooth(Minute(time),9);int k=0;
        AgentResource App(string app,double cpu,double mib)=>new(app,[new(4000+ ++k,1,app.ToLowerInvariant(),time,cpu,mib)]);
        return m.Id=="workstation"?[App("Ollama",2+h*.18,1400+h*90),App("Claude Code",4+n*4,2150),App("Codex",2+n*3,1330)]:[App("Ollama",1+h*.2,900+h*20)];
    }
    internal override IReadOnlyList<WebHost> Hosts=>Machines.Select(m=>new WebHost(m.Id,m.Name,m.Platform,m.Id=="lab-node"?"off":"live",m.Id=="lab-node"?origin-124*60:J.Now,m.Id=="lab-node"?"Offline":"Live")).ToList();
    internal override WebView View(string host)
    {
        var m=Machines.FirstOrDefault(x=>x.Id==host)??throw new InvalidDataException("Unknown computer");bool off=m.Id=="lab-node";long at=off?origin-124*60:J.Now;
        return new(Hosts.First(h=>h.Id==host),new HostSnapshot
        {
            Collectors=[..new[]{"collector","windows-sensors","model-discovery","gpu-details","agent-import","log-collector"}.Select(c=>new MonitorService.CollectorStatus(c,at,at+8,null))],
            Name=m.Name,Platform=m.Platform,Cpu=m.Cpu,Gpu=m.Gpu,LogicalProcessors=m.Cores,SampledAt=at,Health="Demo data",AgentStatus="Demo data",GatewayStatus="Listening on 127.0.0.1:11435",ReadAgentUsage=true,LastBackup=settings.LastBackup,
            Readings=Readings(m,at),Models=off?[]:Models(m,at),Installed=m.Id=="workstation"?Files.Select(f=>new ModelInfo(m.Name,f.Name,"Installed",f.Size,null,f.Quant,f.Context,"d")).ToList():[new(m.Name,Small,"Installed",2.6,null,"Q4_K_M",131072,"d3")],
            AgentApps=off?[]:Apps(m,at),ProcessSampleTime=DateTime.UtcNow,Processes=off?[]:[..Apps(m,at).Select(a=>new ProcessInfo(a.Processes[0].Id,a.App,a.Cpu,a.MemoryMiB)),new(2210,"Browser",3.1,3690),new(811,"AI Pulse",.8,190)],
            Inventory=[new("Processor",m.Cpu,$"{m.Cores/2} cores, {m.Cores} threads"),new("Graphics",m.Gpu,$"{m.Vram:0} GB"),new("Memory","System memory",$"{m.Ram:0} GB"),new("System",m.Platform,"Demo computer")],
            ModelStatus=new(){[m.Name]=off?"Offline / stale":"Connected"},ActiveRequests=m.Id=="workstation"?new(){[Coder]=1}:[],
            InFlight=m.Id=="workstation"&&!off?[new("planner","planner-now",Coder,flightStart)]:[]
        },!off);
    }
    internal override T Read<T>(string host,Func<Storage,T> work)=>work(stores.GetValueOrDefault(host)??throw new InvalidDataException("Unknown computer"));
    internal override Task<AlertingView?> Alerting(CancellationToken ct)=>Task.FromResult<AlertingView?>(alerts.View(false));
    // A demo never sends a message to anyone.
    internal override Task<string> ChangeAlerting(AlertingChange change,CancellationToken ct)=>change.Op=="test"?Task.FromResult("Demo mode doesn't send messages. The channel is set up correctly."):alerts.Apply(change,ct);
    internal override void Start()
    {
        foreach(var m in Machines){var db=stores[m.Id]=new(Path.Combine(Paths.Root,"demo",m.Id,"pulse.db"));db.Throwaway();}
        Parallel.ForEach(Machines,m=>Seed(stores[m.Id],m));
        SeedAlerts();SeedLabs();
        // The month before the last day fills in behind the open window, newest first.
        older=Task.Run(()=>
        {
            try{for(long t=-1450;t>=-30*1440&&!stop.IsCancellationRequested;t-=10)foreach(var m in Machines)Sample(m,t);}
            catch(Exception e){Paths.Log("demo-history",e);}
        });
        loop=Task.Run(async()=>
        {
            while(!stop.IsCancellationRequested)
            {
                try
                {
                    long now=J.Now;foreach(var m in Machines.Where(m=>!Off(m,Minute(now))))stores[m.Id].Sample(now,[..Readings(m,now),..Storage.WorkloadReadings(Models(m,now),Apps(m,now))]);
                    stores["workstation"].Session("planner","Claude Code","claude-sonnet-5-5","Working",now);
                    if(alerts.HasRules)alerts.Tick(Machines.Select(m=>new AlertHost(m.Id,m.Name,m.Id!="lab-node",true,m.Id=="lab-node"?[]:Readings(m,now),()=>stores[m.Id])).ToList(),now);
                }
                catch(Exception e){Paths.Log("demo",e);}
                try{await Task.Delay(2000,stop.Token);}catch(OperationCanceledException){break;}
            }
        });
    }
    void Sample(Machine m,long minute){if(Off(m,minute))return;long at=origin+minute*60;stores[m.Id].Sample(at,[..Readings(m,at),..Storage.WorkloadReadings(Models(m,at),Apps(m,at))]);}
    void Seed(Storage db,Machine m)
    {
        // One reading a minute for six hours, then one every two minutes for the rest of the day.
        for(long t=-1440;t<0;t+=t<-360?2:1)Sample(m,t);
        if(m.Id!="workstation"){Seed(db,"Ollama",m.Id=="mini-server"?Small:Coder,"digest-writer",m,60_000,14);
            void Line(double minute,string level,string source,string text)=>db.PutLog(new((long)((origin+minute*60)*1000),level,source,text));
            if(m.Id=="mini-server"){Line(-21,"INFO","Ollama","Request finished, 4,120 tokens in 9 s");Line(-31,"WARN","Ollama","Only 1.2 GiB of GPU memory left");Line(-262,"ERROR","Ollama","Error: connection closed by the client");Line(-410,"INFO","AI Pulse","Agent sent 1,440 readings");}
            else{Line(-125,"WARN","System","The network link went down");Line(-126,"INFO","Ollama","Request finished, 2,050 tokens in 6 s");Line(-381,"ERROR","Ollama","Error: model needs more memory than is free");}
            return;}
        Seed(db,"Claude Code","claude-sonnet-5-5","planner",m,1_840_000,60);Seed(db,"Claude Code","claude-haiku-5-5","docs-writer",m,120_000,20);Seed(db,"Codex","gpt-5.2-codex","reviewer",m,920_000,34);Seed(db,"Ollama",Coder,"planner",m,610_000,26);Seed(db,"Antigravity","gemini-3-pro","ui-tester",m,430_000,22);
        long now=origin;
        db.Session("planner","Claude Code","claude-sonnet-5-5","Working",now);db.Session("reviewer","Codex","gpt-5.2-codex","Working",now-60);db.Session("docs-writer","Claude Code","claude-haiku-5-5","Idle",now-48*60);
        db.Session("ui-tester","Antigravity","gemini-3-pro","Idle",now-9*60);db.Session("refactor-api","Codex","gpt-5.2-codex","Finished",now-58*60);db.Session("test-fixer","Claude Code","claude-sonnet-5-5","Finished",now-130*60);
        foreach(var (source,detail,seen) in new[]{("Claude Code","Exact counts from its session files",120L),("Codex","Exact counts from its session files",360L),("Ollama","Requests sent through the gateway",180L),("Antigravity","Counts from 12 saved conversations",540L),("OTLP receiver","Accepted a metrics export",240L)})db.SourceState(source,"Receiving",detail,now-seen);
        db.SourceState("Copilot","Not configured","Not found on this computer");
        db.RecordAgentSpawn("Codex","reviewer",now-180);
        db.RecordAgentSpawn("Codex","reviewer-lint",now-150,"reviewer");
        db.RecordAgentSpawn("Codex","reviewer-lint-tests",now-120,"reviewer-lint");
        db.RecordAgentSpawn("Claude Code","planner:research",now-90,"planner");
        db.RecordAgentSpawn("Claude Code","planner:docs",now-70,"planner");
        for(int i=0;i<11;i++)db.RecordAgentSpawn(i%3==0?"Codex":"Claude Code","demo-"+i,now-i*2900);
        for(int i=0;i<46;i++)db.RecordClaudeCost(new("cost-"+i,now-i*1700,i%4==0?"claude-haiku-5-5":"claude-sonnet-5-5","planner","prompt-"+i/3,.05+Noise(i,4)*.16));
        void Log(double minute,string level,string source,string text,string model="")=>db.PutLog(new((long)((now+minute*60)*1000),level,source,text,model));
        void Event(double minute,string title,string model="")=>db.RecordOperation(new((long)(now+minute*60),title,model));
        foreach(var (a,b,_) in m.Busy){Event(a-.7,$"Loaded · {Coder} · {m.Name}",Coder);if(b<0)Event(b+5,$"Unloaded · {Coder} · {m.Name}",Coder);}
        Log(-3,"INFO","Ollama","Request finished, 38,410 tokens in 41 s",Coder);Log(-14,"INFO","Ollama","Loading model into GPU memory",Coder);Log(-37,"INFO","Ollama","Started again after a crash");Log(-38,"FATAL","Windows","ollama.exe stopped working");
        Log(-38.2,"ERROR","Ollama","Error: runner process ended unexpectedly",Coder);Log(-39,"ERROR","Ollama","Error: request cancelled, connection closed",Coder);Log(-150,"INFO","AI Pulse","Load test finished",Coder);Log(-205,"INFO","AI Pulse","Lab saved");Log(-600,"INFO","AI Pulse","Backup checked, 212 MB");
        // One agent run that crosses three services, for the trace view.
        const string trace="4BF92F3577B34DA6A3CE929D0E0E4736";long s=(now-9*60)*1000;
        void Span(string id,string parent,string source,string agent,long from,long to,string model="",long input=0,long output=0)=>db.PutTrace(new(id,"OTLP · "+source,model,agent,trace,s+from,s+to,null,null,null,null,input,output,200,"Completed",id,parent));
        Span("00f067aa0ba902b7","","agent-runner","planner",0,48_000);Span("00f067aa0ba902b8","00f067aa0ba902b7","tool-server","planner",1_200,5_900);Span("00f067aa0ba902b9","00f067aa0ba902b7","ollama-client","planner",6_300,47_000,Coder,36_900,1_510);
    }
    void Seed(Storage db,string source,string model,string agent,Machine m,long perDay,int requests)
    {
        bool local=source=="Ollama";int seed=(source+model+agent).Sum(c=>c);
        for(int day=0;day<30;day++)
        {
            double scale=.45+Noise(day,seed)*.9;
            for(int i=0;i<requests;i++)
            {
                double back=day*1440+(i+Noise(i+day*97,seed))/requests*1440;if(day==0&&local&&m.Id=="workstation")back=i<14?3+i*.8:36+i*24;
                if(Off(m,-back))continue;
                long at=origin-(long)(back*60),total=(long)(perDay*(day==0?1:scale)/requests*(.5+Noise(i,seed+day))),output=total/14,input=total-output,cached=local?0:(long)(input*.72);
                double seconds=8+Noise(i,seed+3)*40;string id=$"demo-{m.Id}-{seed}-{day}-{i}";bool failed=local&&day==0&&i==14;double rate=58+Noise(i,seed)*6;
                db.PutUsage(new(id,source,model,agent,at,input,output,cached,local?0:input/20,0,seconds*1000,local?rate:null,"Completed"));
                if(day<2)db.PutTrace(new(id,source,model,agent,agent+"-"+i/6,at*1000-(long)(seconds*1000),at*1000,.4+Noise(i,seed+5),.3,output/rate,i%9==0?38:0,input,failed?0:output,failed?500:200,failed?"Failed · connection closed":"Completed"));
            }
        }
    }
    void SeedAlerts()
    {
        void Rule(string id,string name,string metric,string op,double value,int seconds,string severity,params string[] to)=>alerts.Apply(new("rule",Rule:new(){Id=id,Name=name,Severity=severity,Groups=[[new(metric,op,value,seconds)]],Channels=[..to]})).GetAwaiter().GetResult();
        alerts.Apply(new("channel",Channel:new("discord","Team chat","Discord",[]),Secret:"https://discord.com/api/webhooks/000000/demo-only")).GetAwaiter().GetResult();
        Rule("gpu-hot","GPU too hot","gpu.temperature","Above",85,120,"Critical","discord");Rule("memory-full","Memory almost full","ram.load","Above",90,300,"Warning");Rule("host-off","Computer stopped reporting",AlertEngine.HeartbeatMetric,"Missing",0,600,"Critical","discord");Rule("errors","Many errors in the log",AlertEngine.ErrorsMetric,"Above",10,0,"Warning");
        alerts.Apply(new("window",Window:new("nightly","Nightly training","workstation",0,0,127,22*60,120,TimeZoneInfo.Local.Id))).GetAwaiter().GetResult();
    }
    void SeedLabs()
    {
        long now=origin*1000;LabSessions.Lab Lab(string id,string name,double from,double to)=>new(id,name,now+(long)(from*60000),now+(long)(to*60000),null);
        File.WriteAllText(Path.Combine(Paths.Root,"labs.json"),JsonSerializer.Serialize(new[]{Lab("demo-lab-1","Long prompt, run 1",-1300,-1180),Lab("demo-lab-2","Shorter prompt, run 2",-660,-590),Lab("demo-lab-3","Shorter prompt, run 3",-232,-205)}));
        Evals.EnsureSample();
        EvalRun Run(int hours,int wrong)=>new("sample",Coder,now-hours*3_600_000L,new[]{"arithmetic","capital","json","no-apology","date-format"}.Select((x,i)=>new EvalAnswer(x,i>=wrong,i>=wrong?"":"expected text is missing","",18+i*4,900+i*120)).ToList());
        Evals.Save(Run(30,2));Evals.Save(Run(4,1));
    }
    /// <summary>An invented drive for the Storage page. Deleting in the demo only removes it from this picture.</summary>
    internal static DiskNode Drive(string root)
    {
        DiskNode Add(DiskNode? parent,string name,double gib,string? label=null,bool can=true)
        {
            var node=new DiskNode{Name=name,FullPath=parent==null?name:parent.FullPath.TrimEnd('\\','/')+(root.Contains('\\')?"\\":"/")+name,Parent=parent,Size=(long)(gib*1073741824),Files=(long)(gib*14)+1,OwnFileBytes=0,Label=label,CanDelete=can,LastWriteUtc=DateTime.UtcNow.AddDays(-gib%90)};
            parent?.Children.Add(node);return node;
        }
        if(root.StartsWith('C'))
        {
            var c=Add(null,root,744);var users=Add(c,"Users",402,null,false);Add(c,"Games",173);Add(c,"Program Files",121,null,false);Add(c,"Windows",48,null,false);
            var models=Add(users,"models",188,"Ollama models");Add(users,"huggingface",96,"Hugging Face cache");Add(users,"projects",71);Add(users,"node_modules",24,"Node packages");Add(users,"pip cache",23,"Python package cache");
            Add(models,"older versions",107,"Ollama models");Add(models,"llama3.3-70b",42.5);Add(models,"deepseek-r1-32b",19.9);Add(models,"qwen3-coder-30b",18.6);return c;
        }
        var d=Add(null,root,123);Add(d,"Backups",64);Add(d,"datasets",59,"Training data");return d;
    }
    public override void Dispose(){stop.Cancel();try{Task.WaitAll([.. new[]{loop,older}.OfType<Task>()],4000);}catch(AggregateException){}alerts.Dispose();foreach(var s in stores.Values)s.Dispose();}
}
