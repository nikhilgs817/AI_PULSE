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
/// <summary>One piece of a job that never stops, such as one of the readers.</summary>
internal sealed record JobPart(string Name,long Last,bool Ok,string Text);
/// <summary>A file a clean-up would take now. Held means it leaves the hold folder for good.</summary>
internal sealed record JobFile(string Name,long Bytes,long At,bool Held);
/// <summary>One thing AI Pulse can do, by itself or when a person asks.</summary>
internal sealed record JobInfo(string Id,string Group,string Name,string About,JobSchedule Default,Func<CancellationToken,Task<string>> Work)
{
    /// <summary>It deletes files, so the person approves the rule once before it may run by itself.</summary>
    internal bool NeedsApproval {get;init;}
    internal bool OnByDefault {get;init;}
    /// <summary>Destroys something that can't be brought back with one click. The page asks for a press and hold.</summary>
    internal bool Hold {get;init;}
    /// <summary>The job belongs to the other AI Pulse for now. This is what is known about its last run. A time of 0 means the time is not known.</summary>
    internal Func<JobRun?>? RunBy {get;init;}
    internal string Button {get;init;}="Run now";
    /// <summary>When the button says something else depending on how things are.</summary>
    internal Func<string>? ButtonNow {get;init;}
    /// <summary>For a job of the other AI Pulse: after this many seconds without a run it was missed.</summary>
    internal long Late {get;init;}
    /// <summary>It works all the time and has no schedule.</summary>
    internal bool Always {get;init;}
    /// <summary>What a job that works all the time is made of.</summary>
    internal Func<IReadOnlyList<JobPart>>? Parts {get;init;}
    /// <summary>What a clean-up would take if it ran now. Nothing is touched.</summary>
    internal Func<IReadOnlyList<JobFile>>? Preview {get;init;}
    /// <summary>It runs by itself, and a person can also start it now.</summary>
    internal bool Check {get;init;}
    /// <summary>Another scheduler owns this job, so its switch is turned there. The two never both start it.</summary>
    internal Func<bool>? IsOn {get;init;}
    internal Action<bool>? Turn {get;init;}
    /// <summary>When a job of another scheduler runs, in words and as a time.</summary>
    internal Func<(string Text,long Next)>? Plan {get;init;}
    /// <summary>A person added it, so it can be taken off the list again.</summary>
    internal bool Added {get;init;}
    /// <summary>The button runs this other job.</summary>
    internal string? Runs {get;init;}
    /// <summary>The button opens this part of the page first, because the job needs a choice.</summary>
    internal Func<string?>? Opens {get;init;}
}

/// <summary>
/// The Automation Hub: the only schedule for everything this app does by itself. A job never runs twice at once, a missed
/// time is caught up once, and every run is kept with its result.
/// </summary>
internal sealed class JobHub : IDisposable
{
    const int KeptRuns=50;
    /// <summary>A job is missed when its time passed this many seconds ago and it hasn't started.</summary>
    internal const int Grace=900;
    readonly string file;
    readonly object gate=new();
    readonly Dictionary<string,JobState> states;
    readonly HashSet<string> running=[];
    readonly CancellationTokenSource stop=new();
    readonly List<Task> work=[];
    internal IReadOnlyList<JobInfo> Jobs {get;private set;}
    internal JobHub(string root,IReadOnlyList<JobInfo> jobs)
    {
        Jobs=jobs;file=Path.Combine(root,"automation.json");
        try{states=File.Exists(file)?FleetFiles.Read<Dictionary<string,JobState>>(file):[];}
        catch(Exception e)when(e is JsonException or InvalidDataException){Paths.Log("automation",e);File.Move(file,file+".damaged",true);states=[];}
        foreach(var job in jobs)if(!states.ContainsKey(job.Id))states[job.Id]=new(){On=job.OnByDefault,Approved=!job.NeedsApproval};
    }
    /// <summary>The list for Command Center is written again at the next look.</summary>
    internal void Refresh(){lock(gate)listed=0;}
    /// <summary>Puts the added jobs on the list, in place of the ones added before.</summary>
    internal void SetAdded(IEnumerable<JobInfo> added)
    {
        lock(gate)
        {
            var next=Jobs.Where(j=>!j.Added).Concat(added).ToList();
            foreach(var job in next)if(!states.ContainsKey(job.Id))states[job.Id]=new(){Approved=!job.NeedsApproval};
            Jobs=next;listed=0;
        }
    }
    /// <summary>Another scheduler keeps only its last result. Each new one is written down here, so there is a history.</summary>
    internal void Watch()
    {
        foreach(var job in Jobs.Where(j=>j.Plan!=null))
        {
            JobRun? seen;try{seen=job.RunBy?.Invoke();}catch(Exception e){Paths.Log("job-watch",e);continue;}
            // A run that was started here is already written down, a few seconds earlier or later.
            if(seen is {At:>0} run)lock(gate)if(!running.Contains(job.Id)&&run.At>(states[job.Id].Runs.LastOrDefault()?.At??0)+5)Keep(job.Id,run);
        }
    }
    internal void Start()=>work.Add(Task.Run(async()=>
    {
        while(!stop.IsCancellationRequested)
        {
            foreach(var job in DueNow(DateTimeOffset.Now))_=Run(job.Id);
            Watch();Leave();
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
                lock(gate){running.Remove(id);Keep(id,run);}
                return run;
            });
            work.RemoveAll(t=>t.IsCompleted);work.Add(task);return task;
        }
    }
    /// <summary>Adds a run that finished outside the hub, such as a restart, which ends the program that began it.</summary>
    internal void Record(string id,JobRun run){lock(gate)Keep(id,run);}
    void Keep(string id,JobRun run)
    {
        if(!states.TryGetValue(id,out var s))return;
        // The last good run stays known, however many failures follow it.
        s.Runs.Add(run);while(s.Runs.Count>KeptRuns)s.Runs.RemoveAt(s.Runs[0].Ok&&s.Runs.Count(r=>r.Ok)==1?1:0);
        Save();
    }
    internal IReadOnlyList<JobFile> Preview(string id)=>(Jobs.FirstOrDefault(j=>j.Id==id)?.Preview??throw new InvalidDataException("This job takes no files."))();
    /// <summary>The runs a person sees: those kept here, and the last one of a job that runs by itself.</summary>
    static List<JobRun> Merge(JobInfo j,JobState s,JobRun? other)
    {
        if(j.RunBy==null)return s.Runs.ToList();
        if(!j.Check)return other==null?[]:[other];
        var runs=s.Runs.ToList();if(other!=null&&(runs.Count==0||other.At>runs[^1].At+5))runs.Add(other);return runs;
    }
    /// <summary>True when the time of a job passed a while ago and it has not started since. A job that works all the time is judged by its last reading.</summary>
    bool Missed(JobInfo j,JobState s,JobRun? other,DateTimeOffset now)
    {
        if(j.RunBy!=null)return j.Late>0&&other is {At:>0} o&&now.ToUnixTimeSeconds()-o.At>j.Late;
        return s is {On:true,Approved:true}&&!running.Contains(j.Id)&&(s.Schedule??j.Default).Due(now) is {} due&&(now-due).TotalSeconds>=Grace&&due.ToUnixTimeSeconds()>(s.Runs.LastOrDefault()?.At??0);
    }
    internal void Set(string id,bool? on,JobSchedule? schedule,bool approve)
    {
        var job=Jobs.FirstOrDefault(j=>j.Id==id&&(j.RunBy==null||j.Turn!=null))??throw new InvalidDataException("This job runs by itself.");
        if(job.Turn!=null){if(schedule!=null)throw new InvalidDataException("Change the times in Windows Task Scheduler.");if(on is bool turn){job.Turn(turn);lock(gate)Save();}return;}
        if(schedule!=null&&(schedule.Every is not ("hour" or "day" or "week" or "month" or "never")||schedule.Day is <0 or >6||schedule.Time is <0 or >1439))throw new InvalidDataException("Choose how often and a time.");
        lock(gate)
        {
            var s=states[id];if(approve){s.Approved=true;s.On=true;}
            if(on==true&&!s.Approved)throw new InvalidDataException("Approve this rule first.");
            if(on is bool value)s.On=value;if(schedule!=null)s.Schedule=schedule;
            Save();
        }
    }
    void Save(){FleetFiles.Write(file,states);listed=0;}
    long listed;
    /// <summary>Leaves the list for Command Center, which reads it while this program is closed.</summary>
    void Leave()
    {
        if(J.Now-listed<300)return;
        try{FleetFiles.Write(Path.Combine(Path.GetDirectoryName(file)!,HubControl.ListFile),JsonSerializer.SerializeToElement(View(),new JsonSerializerOptions(JsonSerializerDefaults.Web)));listed=J.Now;}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Paths.Log("automation-list",e);}
    }
    internal object View()
    {
        var now=DateTimeOffset.Now;
        lock(gate)return Jobs.Select(j=>
        {
            var s=states[j.Id];var schedule=s.Schedule??j.Default;var other=j.RunBy?.Invoke();var runs=Merge(j,s,other);var plan=j.Plan?.Invoke();
            var parts=j.Parts?.Invoke();
            return new{j.Id,j.Group,j.Name,j.About,j.Hold,Button=j.ButtonNow?.Invoke()??j.Button,External=j.RunBy!=null,j.Always,j.Check,j.Added,Turns=j.Turn!=null,Plan=plan?.Text,j.Runs,Opens=j.Opens?.Invoke(),Parts=parts,Review=j.Preview!=null,On=j.IsOn?.Invoke()??s.On,s.Approved,Schedule=schedule,Running=running.Contains(j.Runs??j.Id),
                // The four fields Command Center reads from every app.
                LastOk=runs.LastOrDefault(r=>r.Ok&&r.At>0)?.At,Next=plan is {Next:>0} p?p.Next:j.RunBy==null&&s.On&&s.Approved?schedule.Next(now)?.ToUnixTimeSeconds():null,Missed=Missed(j,s,other,now),Recent=runs.TakeLast(20).Reverse()};
        }).ToList();
    }
    /// <summary>Jobs that wait for the person: a rule to approve, a last run that failed, or a run that was missed.</summary>
    internal int NeedsYou
    {
        get
        {
            var now=DateTimeOffset.Now;
            lock(gate)return Jobs.Count(j=>{var s=states[j.Id];var other=j.RunBy?.Invoke();return j.NeedsApproval&&!s.Approved||Merge(j,s,other).LastOrDefault() is {Ok:false}||Missed(j,s,other,now);});
        }
    }
    public void Dispose(){stop.Cancel();Task[] pending;lock(gate)pending=[..work];try{Task.WaitAll(pending,8000);}catch(AggregateException){}listed=0;Leave();}

    /// <summary>
    /// Moves files AI Pulse wrote itself into a hold folder and deletes what has been held for a week. Until then a person
    /// can take a file back out of the hold folder.
    /// </summary>
    internal static string Tidy(string folder,Func<string,bool> ours,Func<IEnumerable<FileInfo>,IEnumerable<FileInfo>> old,DateTime utcNow)
    {
        var (hold,delete)=Plan(folder,ours,old,utcNow);string held=Path.Combine(folder,"on-hold");
        foreach(var f in delete)f.Delete();
        foreach(var f in hold)
        {
            Directory.CreateDirectory(held);string to=Path.Combine(held,f.Name);File.Move(f.FullName,to,true);
            File.SetLastWriteTimeUtc(to,utcNow); // its date there is the day the hold began
        }
        return hold.Count+delete.Count==0?"Nothing to clean up":$"{hold.Count} put on hold for 7 days, {delete.Count} deleted";
    }
    static (List<FileInfo> Hold,List<FileInfo> Delete) Plan(string folder,Func<string,bool> ours,Func<IEnumerable<FileInfo>,IEnumerable<FileInfo>> old,DateTime utcNow)
    {
        if(!Directory.Exists(folder))return ([],[]);
        var held=new DirectoryInfo(Path.Combine(folder,"on-hold"));
        return (old(new DirectoryInfo(folder).GetFiles().Where(f=>ours(f.Name))).ToList(),held.Exists?held.GetFiles().Where(f=>ours(f.Name)&&f.LastWriteTimeUtc<utcNow.AddDays(-7)).ToList():[]);
    }
    /// <summary>One set of files a clean-up looks after. The review and the clean-up use the same rule, so they can't disagree.</summary>
    sealed record Rule(string What,string Folder,Func<string,bool> Ours,Func<IEnumerable<FileInfo>,IEnumerable<FileInfo>> Old)
    {
        internal string Run(DateTime now)=>Tidy(Folder,Ours,Old,now);
        internal IEnumerable<JobFile> Look(DateTime now)
        {
            var (hold,delete)=Plan(Folder,Ours,Old,now);
            return hold.Select(f=>(f,false)).Concat(delete.Select(f=>(f,true))).Select(x=>new JobFile(x.f.Name,x.f.Length,new DateTimeOffset(x.f.LastWriteTimeUtc,TimeSpan.Zero).ToUnixTimeSeconds(),x.Item2));
        }
    }
    /// <summary>Reports and exports older than the limit, by the names AI Pulse gives them.</summary>
    static Rule Reports(string exports,int days,DateTime utcNow)=>new("reports",exports,n=>(n.EndsWith(".md",StringComparison.Ordinal)||n.EndsWith(".csv",StringComparison.Ordinal))&&new[]{"lab-","compare-","usage-","sweep-","evals-","investigation-"}.Any(p=>n.StartsWith(p,StringComparison.Ordinal)),
        files=>files.Where(f=>f.LastWriteTimeUtc<utcNow.AddDays(-days)));
    /// <summary>Saved answers of the question sets beyond the newest 20, alert files older than a year, and damaged settings older than a month.</summary>
    static Rule[] Leftovers(string root,DateTime utcNow)=>
    [
        new("test answers",Path.Combine(root,"evals","results"),n=>n.EndsWith(".json",StringComparison.Ordinal)&&n.Contains("--",StringComparison.Ordinal),files=>files.OrderByDescending(f=>f.LastWriteTimeUtc).Skip(20)),
        new("alert files",Path.Combine(root,"exports"),n=>n.StartsWith("alerts-",StringComparison.Ordinal)&&n.EndsWith(".jsonl",StringComparison.Ordinal),files=>files.Where(f=>f.LastWriteTimeUtc<utcNow.AddMonths(-12))),
        new("damaged settings",root,n=>n.StartsWith("settings.json.invalid-",StringComparison.Ordinal),files=>files.Where(f=>f.LastWriteTimeUtc<utcNow.AddDays(-30)))
    ];
    internal static string CleanReports(string exports,int days,DateTime utcNow)=>Reports(exports,days,utcNow).Run(utcNow);
    internal static IReadOnlyList<JobFile> LookAtReports(string exports,int days,DateTime utcNow)=>Reports(exports,days,utcNow).Look(utcNow).ToList();
    internal static IReadOnlyList<JobFile> LookAtLeftovers(string root,DateTime utcNow)=>Leftovers(root,utcNow).SelectMany(r=>r.Look(utcNow)).ToList();
    internal static string CleanLeftovers(string root,DateTime utcNow)=>
        string.Join(". ",Leftovers(root,utcNow).Select(r=>(r.What,Done:r.Run(utcNow))).Where(x=>x.Done!="Nothing to clean up").Select(x=>$"{x.What}: {x.Done}")) is {Length:>0} text?char.ToUpperInvariant(text[0])+text[1..]:"Nothing to clean up";
}
