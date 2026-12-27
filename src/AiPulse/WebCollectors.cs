namespace AiPulse;

/// <summary>The jobs that collect tokens and plan limits, and the Windows tasks a person puts on the hub.</summary>
internal sealed partial class WebApi
{
    const string Collecting="Collecting tokens and limits",Scripts="Your scripts from Windows";
    ITaskList tasks=new WindowsTasks();
    long counted;Dictionary<string,(UsageSourceState State,long Today)> sources=[];
    Dictionary<string,(UsageSourceState State,long Today)> Sources()
    {
        lock(choices)
        {
            if(J.Now-counted<15)return sources;
            try{sources=data.Read(data.DefaultHost,s=>{var today=s.TokenBreakdown(Budgets.StartOfLocalDay(DateTimeOffset.Now)).Where(b=>!b.Instrumented).GroupBy(b=>b.Source).ToDictionary(g=>g.Key,g=>g.Sum(b=>b.Total));return s.SourceStates().ToDictionary(x=>x.Source,x=>(x,today.GetValueOrDefault(x.Source)));});}
            catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException){}
            counted=J.Now;return sources;
        }
    }
    IEnumerable<JobInfo> Collectors()
    {
        var never=new JobSchedule("never");static Task<string> Nothing(CancellationToken _)=>throw new WebDataException("This one runs by itself.");
        JobRun? Counted(params string[] names)
        {
            var known=Sources();var s=names.Where(known.ContainsKey).Select(n=>known[n]).FirstOrDefault(x=>MainWindow.Classify(x.State,J.Now)!=MainWindow.Health.Unavailable);
            if(s.State==null)return null;
            if(!CountsTokens&&names[0] is "Claude Code" or "Codex" or AntigravityUsage.Source)return new(0,true,"Off in the settings",0);
            bool broken=s.State.State is "Read errors" or "Error" or "Storage error" or "Disconnected" or "Degraded" or "Invalid export";
            return new(Demo?J.Now:s.State.Checked,!broken,broken?s.State.Detail:s.Today>0?$"{s.Today:N0} tokens today":names[0]=="OTLP receiver"?"Listening":"Working, no tokens yet today",0);
        }
        // A counter that is off offers to be turned on. One that is on can be run at any moment.
        JobInfo Mine(string id,string name,string about,params string[] names)
        {
            bool can=Demo||data.Startable!=null;var row=Count(id,name,about,900,names);
            if(!can)return row;
            return row with{Check=true,ButtonNow=()=>CountsTokens?"Run now":"Turn on",Work=ct=>CountsTokens?CountNow(id,ct):TurnOnCounting(id,ct)};
        }
        JobInfo Count(string id,string name,string about,long late,params string[] names)=>new(id,Collecting,name,about,never,Nothing){Always=true,Late=Demo?0:late,RunBy=()=>Counted(names)};
        yield return Mine(AgentJobs.Claude,"Count Claude Code tokens","From its session files on this computer, every few seconds. Run now goes through all of them. Prompts and answers are not kept.","Claude Code");
        yield return Mine(AgentJobs.Codex,"Count Codex tokens","From its session files on this computer, every few seconds.","Codex");
        yield return Mine(AgentJobs.Antigravity,"Count Antigravity tokens",Owner?"From the conversations it saves on this computer. Only counts, models and times are read.":"From the conversations it saves on this computer. It starts once this version does the collecting.",AntigravityUsage.Source);
        yield return Count("tokens-ollama","Count Ollama tokens","Requests that go through the relay or the gateway. Requests that go around them can't be counted.",900,"Persistent Ollama capture","Ollama gateway","Ollama") with{Check=CanRepair,Button="Repair",Work=Repair};
        yield return Count("tokens-tools","Receive counts from other tools","Tools that send OpenTelemetry to AI Pulse report their own tokens. Check now tests that it listens.",0,"OTLP receiver") with{Check=true,Button="Check now",Work=CheckReceiver};
        foreach(var feed in quotas.Feeds())
            yield return new(feed.Id,Collecting,feed.Name,feed.About,never,_=>quotas.Check(feed.Id)){Always=true,Check=true,Button="Read now",Late=feed.Late,RunBy=()=>quotas.Feeds().First(f=>f.Id==feed.Id) is var f&&f.At==0&&!f.Ok?null:new(f.At,f.Ok,f.Text,0)};
    }
    /// <summary>In a hub the computer itself says whether it counts, because the service there has its own settings.</summary>
    bool CountsTokens=>data is HubSource&&data.View(data.DefaultHost) is {Snapshot.SampledAt:>0} v?v.Snapshot.ReadAgentUsage:data.Settings.ReadAgentUsage;
    async Task<string> CountNow(string job,CancellationToken ct)
    {
        if(Demo){await Task.Delay(1500,ct);return "38 sessions checked, 2 had new tokens (demo)";}
        MayStart(job);
        try{return await data.RunJob(job,ct);}finally{lock(choices)counted=0;}
    }
    void MayStart(string job)
    {
        if(data.Startable?.Contains(job)==true)return;
        throw new WebDataException(data is HubSource?"The AI Pulse service on this computer is older or not answering. Update it under Settings, Computers.":data.Locked??"This is off in the settings.");
    }
    async Task<string> TurnOnCounting(string job,CancellationToken ct)
    {
        MustOwn();
        if(data is HubSource)
        {
            await FleetInstaller.AskUsage(Paths.Root,ct);
            for(int wait=0;wait<60&&!CountsTokens;wait++)await Task.Delay(1000,ct);
            if(!CountsTokens)throw new WebDataException("The service was told to count, but hasn't answered yet. Try again in a minute.");
        }
        else{data.Settings.ReadAgentUsage=true;Paths.Save(data.Settings);}
        return await CountNow(job,ct);
    }
    async Task<string> CheckReceiver(CancellationToken ct)
    {
        if(Demo){await Task.Delay(700,ct);return "Listening (demo)";}
        int port=data.Settings.TelemetryPort;using var client=new System.Net.Sockets.TcpClient();using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);limit.CancelAfter(3000);
        try{await client.ConnectAsync(System.Net.IPAddress.Loopback,port,limit.Token);}
        catch(Exception e)when(e is System.Net.Sockets.SocketException or OperationCanceledException){throw new WebDataException($"Nothing listens on port {port}. Restart AI Pulse, then check again.");}
        return $"Listening on port {port}, for this computer only";
    }
    async Task<string> CheckRules(CancellationToken ct)
    {
        if(Demo)await Task.Delay(700,ct);
        var alerting=await data.Alerting(ct)??throw new WebDataException(data.Hub!=null?"The hub didn't answer.":data.Locked??"The rules could not be read.");
        if(!data.View(data.DefaultHost).Fresh)throw new WebDataException("No new readings to check. Look at Read the sensors.");
        int open=alerting.Incidents.Count(i=>i.End==0),rules=alerting.Rules.Count(r=>r.Enabled);
        return $"{rules} rule{(rules==1?"":"s")} checked, {(open==0?"no problem open":open+" problem"+(open==1?"":"s")+" open")}";
    }

    // ---------- the deep sensors ----------
    bool WindowsHere=>data.View(data.DefaultHost).Snapshot.Platform=="Windows";
    /// <summary>What stands between this computer and its CPU temperature: "" when nothing does.</summary>
    string DeepSensors(HostSnapshot s)
    {
        if(s.Platform!="Windows"||s.SampledAt==0||s.Readings.Any(r=>r.Id=="cpu.temperature"&&r.Value!=null))return "";
        if(data is HubSource)return "The service on this computer opens them again by itself. Press Try now if you don't want to wait.";
        if(!Owner)return "Turn them on in your current AI Pulse.";
        if(!SensorBridge.DriverInstalled)return "They need the free PawnIO driver from pawnio.eu.";
        return SensorBridge.Allowed?"AI Pulse opens them again by itself within a minute.":"Windows asks for your permission once. After that they start by themselves.";
    }
    JobInfo DeepSensorsJob()
    {
        return new("deep-sensors","Working all the time","Keep the deep sensors on",data is HubSource?"CPU temperature and power. When they go missing, the service opens them again. Windows doesn't ask you.":"CPU temperature and power. Windows asks for your permission once. After that they start by themselves, and are opened again when they go missing.",new("never"),RepairSensors)
        {
            Always=true,Check=Demo||data.Startable!=null,ButtonNow=()=>data is OwnSource&&OperatingSystem.IsWindows()&&!SensorBridge.Allowed?"Allow":"Run now",RunBy=()=>
            {
                var s=data.View(data.DefaultHost).Snapshot;if(s.SampledAt==0)return null;
                if(s.Platform!="Windows")return new(0,true,"Not needed on Linux",0);
                return s.Readings.FirstOrDefault(r=>r.Id=="cpu.temperature")?.Value is {} t?new(s.SampledAt,true,$"Working, CPU {t:0} °C",0):new(s.SampledAt,false,"No CPU temperature",0);
            }
        };
    }
    async Task<string> RepairSensors(CancellationToken ct)
    {
        if(Demo){await Task.Delay(1500,ct);return "Working, CPU 61 °C (demo)";}
        if(data is OwnSource&&OperatingSystem.IsWindows()&&SensorBridge.DriverInstalled&&!SensorBridge.Allowed)await SensorPermission.Ask(ct);
        MayStart(AgentJobs.Sensors);try{return await data.RunJob(AgentJobs.Sensors,ct);}finally{jobs.Refresh();}
    }
    static string TaskId(string path)=>"task-"+J.Hash(path)[..12];
    /// <summary>Puts the chosen Windows tasks on the hub. The first time, those that belong to AI tools are chosen.</summary>
    void ListTasks()
    {
        List<WindowsTask> all;try{all=tasks.All();}catch(WebDataException){return;}
        if(choices.Tasks==null){if(all.Count==0)return;choices.Tasks=all.Where(t=>t.ForAi).Select(t=>t.Path).ToList();Save();}
        jobs.SetAdded(choices.Tasks.Select(path=>
        {
            WindowsTask? Now()=>tasks.All().FirstOrDefault(t=>t.Path==path);var task=all.FirstOrDefault(t=>t.Path==path);string name=task?.Name??path.Split('\\')[^1];
            return new JobInfo(TaskId(path),Scripts,name,task==null?"This task is no longer in Windows Task Scheduler.":(task.About!=""?task.About.TrimEnd('.')+". ":"")+(task.Program!=""?"Runs "+task.Program+".":""),new("never"),ct=>RunTask(path,ct))
            {
                Added=true,Check=true,RunBy=()=>Now()?.Run(),IsOn=()=>Now()?.On==true,Turn=on=>tasks.Turn(path,on),Plan=()=>Now() is {} t?(t.On?t.Plan:"Off",t.Next):("Not found",0)
            };
        }).ToList());
    }
    async Task<string> RunTask(string path,CancellationToken ct)
    {
        long from=J.Now;tasks.Start(path);
        for(int wait=0;wait<600;wait++)
        {
            await Task.Delay(Demo?1500:1000,ct);
            // A fresh look each few seconds is enough, the list is kept for ten.
            var t=tasks.All().FirstOrDefault(t=>t.Path==path)??throw new WebDataException("The task is no longer there.");
            if(t.Running||t.Last<from-2)continue;
            return t.Run() is {} run?run.Ok?run.Text:throw new WebDataException(run.Text):"Started";
        }
        return "Started, and still running after 10 minutes";
    }
    object TaskList()=>new{windows=Demo||OperatingSystem.IsWindows(),tasks=tasks.All().Select(t=>new{t.Path,t.Name,t.Program,t.Plan,t.On,added=choices.Tasks?.Contains(t.Path)==true}).OrderByDescending(t=>t.added).ThenBy(t=>t.Name)};
    object ChooseTask(string path,bool add)
    {
        choices.Tasks??=[];
        if(add){if(!tasks.All().Any(t=>t.Path==path))throw new WebDataException("This task is no longer there.");if(!choices.Tasks.Contains(path))choices.Tasks.Add(path);}
        else choices.Tasks.Remove(path);
        Save();ListTasks();return Said(add?"It is on the hub now":"Taken off the hub. The task itself stays in Windows");
    }
}
