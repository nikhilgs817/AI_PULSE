using System.Text.Json;

namespace AiPulse;

/// <summary>When a job runs. Every is hour, day, week, month (on the first) or never. Day is 0 for Sunday. Time is minutes after midnight, local time.</summary>
internal sealed record JobSchedule(string Every,int Day=0,int Time=120)
{
    /// <summary>The latest moment at or before now when the job was due.</summary>
    internal DateTimeOffset? Due(DateTimeOffset now)
    {
        if(Every=="hour")return new DateTimeOffset(now.Year,now.Month,now.Day,now.Hour,0,0,now.Offset);
        if(Every=="month"){var date=new DateTime(now.Year,now.Month,1).AddMinutes(Math.Clamp(Time,0,1439));if(date>now.DateTime)date=date.AddMonths(-1);return new DateTimeOffset(date,TimeZoneInfo.Local.GetUtcOffset(date));}
        if(Every is not ("day" or "week"))return null;
        for(int back=0;back<8;back++)
        {
            var date=now.Date.AddDays(-back).AddMinutes(Math.Clamp(Time,0,1439));var at=new DateTimeOffset(date,TimeZoneInfo.Local.GetUtcOffset(date));
            if(at<=now&&(Every=="day"||(int)at.DayOfWeek==Day))return at;
        }
        return null;
    }
    internal DateTimeOffset? Next(DateTimeOffset now)=>Due(now) is not {} last?null:Every=="hour"?last.AddHours(1):Every=="day"?last.AddDays(1):Every=="month"?last.AddMonths(1):last.AddDays(7);
}
internal sealed record JobRun(long At,bool Ok,string Text,double Seconds);
internal sealed class JobState
{
    public bool On {get;set;}
    public bool Approved {get;set;}
    public JobSchedule? Schedule {get;set;}
    public List<JobRun> Runs {get;set;}=[];
}
/// <summary>One thing AI Pulse can do by itself.</summary>
internal sealed record JobInfo(string Id,string Group,string Name,string About,JobSchedule Default,Func<CancellationToken,Task<string>> Work)
{
    /// <summary>It deletes files, so the person approves the rule once before it may run by itself.</summary>
    internal bool NeedsApproval {get;init;}
    internal bool OnByDefault {get;init;}
    /// <summary>Destroys something that can't be brought back with one click. The page asks for a press and hold.</summary>
    internal bool Hold {get;init;}
    /// <summary>The job belongs to the other AI Pulse for now. This is what is known about its last run.</summary>
    internal Func<JobRun?>? RunBy {get;init;}
    internal string Button {get;init;}="Run now";
}

/// <summary>
/// The Automation Hub: the only schedule for everything this app does by itself. A job never runs twice at once, a missed
/// time is caught up once, and every run is kept with its result.
/// </summary>
internal sealed class JobHub : IDisposable
{
    const int KeptRuns=50;
    readonly string file;
    readonly object gate=new();
    readonly Dictionary<string,JobState> states;
    readonly HashSet<string> running=[];
    readonly CancellationTokenSource stop=new();
    readonly List<Task> work=[];
    internal IReadOnlyList<JobInfo> Jobs {get;}
    internal JobHub(string root,IReadOnlyList<JobInfo> jobs)
    {
        Jobs=jobs;file=Path.Combine(root,"automation.json");
        try{states=File.Exists(file)?FleetFiles.Read<Dictionary<string,JobState>>(file):[];}
        catch(Exception e)when(e is JsonException or InvalidDataException){Paths.Log("automation",e);File.Move(file,file+".damaged",true);states=[];}
        foreach(var job in jobs)if(!states.ContainsKey(job.Id))states[job.Id]=new(){On=job.OnByDefault,Approved=!job.NeedsApproval};
    }
    internal void Start()=>work.Add(Task.Run(async()=>
    {
        while(!stop.IsCancellationRequested)
        {
            foreach(var job in DueNow(DateTimeOffset.Now))_=Run(job.Id);
            try{await Task.Delay(20_000,stop.Token);}catch(OperationCanceledException){break;}
        }
    }));
    internal List<JobInfo> DueNow(DateTimeOffset now)
    {
        lock(gate)return Jobs.Where(j=>j.RunBy==null&&states[j.Id] is {On:true,Approved:true} s&&!running.Contains(j.Id)&&
            (s.Schedule??j.Default).Due(now) is {} due&&due.ToUnixTimeSeconds()>(s.Runs.LastOrDefault()?.At??0)).ToList();
    }
    internal Task<JobRun> Run(string id)
    {
        var job=Jobs.FirstOrDefault(j=>j.Id==id)??throw new InvalidDataException("Unknown job");
        lock(gate)
        {
            if(job.NeedsApproval&&!states[id].Approved)throw new InvalidDataException("Approve this rule first.");
            if(!running.Add(id))throw new InvalidDataException("This job is already running.");
            var task=Task.Run(async()=>
            {
                long at=J.Now;var clock=System.Diagnostics.Stopwatch.StartNew();JobRun run;
                try{run=new(at,true,await job.Work(stop.Token),clock.Elapsed.TotalSeconds);}
                catch(Exception e)
                {
                    if(e is not (WebDataException or OperationCanceledException))Paths.Log("job-"+id,e);
                    run=new(at,false,e switch{WebDataException=>e.Message,OperationCanceledException=>"Stopped before it finished",UnauthorizedAccessException=>"This account may not write there",IOException=>"A file or drive could not be used",_=>"Failed: "+e.GetType().Name},clock.Elapsed.TotalSeconds);
                }
                lock(gate){states[id].Runs.Add(run);if(states[id].Runs.Count>KeptRuns)states[id].Runs.RemoveRange(0,states[id].Runs.Count-KeptRuns);running.Remove(id);Save();}
                return run;
            });
            work.RemoveAll(t=>t.IsCompleted);work.Add(task);return task;
        }
    }
    internal void Set(string id,bool? on,JobSchedule? schedule,bool approve)
    {
        var job=Jobs.FirstOrDefault(j=>j.Id==id&&j.RunBy==null)??throw new InvalidDataException("This job is run by your current AI Pulse.");
        if(schedule!=null&&(schedule.Every is not ("hour" or "day" or "week" or "month" or "never")||schedule.Day is <0 or >6||schedule.Time is <0 or >1439))throw new InvalidDataException("Choose how often and a time.");
        lock(gate)
        {
            var s=states[id];if(approve){s.Approved=true;s.On=true;}
            if(on==true&&!s.Approved)throw new InvalidDataException("Approve this rule first.");
            if(on is bool value)s.On=value;if(schedule!=null)s.Schedule=schedule;
            Save();
        }
    }
    void Save()=>FleetFiles.Write(file,states);
    internal object View()
    {
        var now=DateTimeOffset.Now;
        lock(gate)return Jobs.Select(j=>
        {
            var s=states[j.Id];var schedule=s.Schedule??j.Default;var other=j.RunBy?.Invoke();var runs=j.RunBy==null?s.Runs.ToList():other==null?[]:[other];
            return new{j.Id,j.Group,j.Name,j.About,j.Hold,j.Button,External=j.RunBy!=null,s.On,s.Approved,Schedule=schedule,Next=j.RunBy==null&&s.On&&s.Approved?schedule.Next(now)?.ToUnixTimeSeconds():null,Running=running.Contains(j.Id),Runs=runs.TakeLast(20).Reverse()};
        }).ToList();
    }
    /// <summary>Jobs that wait for the person: a rule to approve, or a last run that failed.</summary>
    internal int NeedsYou{get{lock(gate)return Jobs.Count(j=>j.RunBy==null&&(j.NeedsApproval&&!states[j.Id].Approved||states[j.Id].Runs.LastOrDefault() is {Ok:false})||j.RunBy?.Invoke() is {Ok:false});}}
    public void Dispose(){stop.Cancel();Task[] pending;lock(gate)pending=[..work];try{Task.WaitAll(pending,8000);}catch(AggregateException){}}

    /// <summary>
    /// Moves files AI Pulse wrote itself into a hold folder and deletes what has been held for a week. Until then a person
    /// can take a file back out of the hold folder.
    /// </summary>
    internal static string Tidy(string folder,Func<string,bool> ours,Func<IEnumerable<FileInfo>,IEnumerable<FileInfo>> old,DateTime utcNow)
    {
        if(!Directory.Exists(folder))return "Nothing to clean up";
        var held=new DirectoryInfo(Path.Combine(folder,"on-hold"));int moved=0,removed=0;
        if(held.Exists)foreach(var f in held.GetFiles().Where(f=>ours(f.Name)&&f.LastWriteTimeUtc<utcNow.AddDays(-7))){f.Delete();removed++;}
        foreach(var f in old(new DirectoryInfo(folder).GetFiles().Where(f=>ours(f.Name))).ToList())
        {
            held.Create();string to=Path.Combine(held.FullName,f.Name);File.Move(f.FullName,to,true);
            File.SetLastWriteTimeUtc(to,utcNow);moved++; // its date there is the day the hold began
        }
        return moved+removed==0?"Nothing to clean up":$"{moved} put on hold for 7 days, {removed} deleted";
    }
    /// <summary>Reports and exports older than the limit, by the names AI Pulse gives them.</summary>
    internal static string CleanReports(string exports,int days,DateTime utcNow)=>Tidy(exports,n=>(n.EndsWith(".md",StringComparison.Ordinal)||n.EndsWith(".csv",StringComparison.Ordinal))&&new[]{"lab-","compare-","usage-","sweep-","evals-","investigation-"}.Any(p=>n.StartsWith(p,StringComparison.Ordinal)),
        files=>files.Where(f=>f.LastWriteTimeUtc<utcNow.AddDays(-days)),utcNow);
    /// <summary>Saved answers of the question sets beyond the newest 20, alert files older than a year, and damaged settings older than a month.</summary>
    internal static string CleanLeftovers(string root,DateTime utcNow)
    {
        string[] done=[Tidy(Path.Combine(root,"evals","results"),n=>n.EndsWith(".json",StringComparison.Ordinal)&&n.Contains("--",StringComparison.Ordinal),files=>files.OrderByDescending(f=>f.LastWriteTimeUtc).Skip(20),utcNow),
            Tidy(Path.Combine(root,"exports"),n=>n.StartsWith("alerts-",StringComparison.Ordinal)&&n.EndsWith(".jsonl",StringComparison.Ordinal),files=>files.Where(f=>f.LastWriteTimeUtc<utcNow.AddMonths(-12)),utcNow),
            Tidy(root,n=>n.StartsWith("settings.json.invalid-",StringComparison.Ordinal),files=>files.Where(f=>f.LastWriteTimeUtc<utcNow.AddDays(-30)),utcNow)];
        string[] names=["test answers","alert files","damaged settings"];
        return string.Join(". ",done.Zip(names).Where(x=>x.First!="Nothing to clean up").Select(x=>$"{x.Second}: {x.First}")) is {Length:>0} text?char.ToUpperInvariant(text[0])+text[1..]:"Nothing to clean up";
    }
}
