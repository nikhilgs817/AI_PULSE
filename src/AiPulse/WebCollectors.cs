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
            if(!data.Settings.ReadAgentUsage&&names[0] is "Claude Code" or "Codex" or AntigravityUsage.Source)return new(0,true,"Off in the settings",0);
            bool broken=s.State.State is "Read errors" or "Error" or "Storage error" or "Disconnected" or "Degraded" or "Invalid export";
            return new(Demo?J.Now:s.State.Checked,!broken,broken?s.State.Detail:s.Today>0?$"{s.Today:N0} tokens today":names[0]=="OTLP receiver"?"Listening":"Working, no tokens yet today",0);
        }
        JobInfo Count(string id,string name,string about,long late,params string[] names)=>new(id,Collecting,name,about,never,Nothing){Always=true,Late=Demo?0:late,RunBy=()=>Counted(names)};
        yield return Count("tokens-claude","Count Claude Code tokens","From its session files on this computer, every few seconds. Prompts and answers are not kept.",900,"Claude Code");
        yield return Count("tokens-codex","Count Codex tokens","From its session files on this computer, every few seconds.",900,"Codex");
        yield return Count("tokens-antigravity","Count Antigravity tokens",Owner?"From the conversations it saves on this computer. Only counts, models and times are read.":"From the conversations it saves on this computer. It starts once this version does the collecting.",900,AntigravityUsage.Source);
        yield return Count("tokens-ollama","Count Ollama tokens","Requests that go through the relay or the gateway. Requests that go around them can't be counted.",900,"Persistent Ollama capture","Ollama gateway","Ollama") with{Check=CanRepair,Button="Repair",Work=Repair};
        yield return Count("tokens-tools","Receive counts from other tools","Tools that send OpenTelemetry to AI Pulse report their own tokens.",0,"OTLP receiver");
        foreach(var feed in quotas.Feeds())
            yield return new(feed.Id,Collecting,feed.Name,feed.About,never,_=>quotas.Check(feed.Id)){Always=true,Check=true,Button="Read now",Late=feed.Late,RunBy=()=>quotas.Feeds().First(f=>f.Id==feed.Id) is var f&&f.At==0&&!f.Ok?null:new(f.At,f.Ok,f.Text,0)};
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
