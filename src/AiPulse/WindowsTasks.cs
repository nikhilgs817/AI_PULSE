using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace AiPulse;

/// <summary>A task of Windows Task Scheduler. State 3 is ready, 4 is running.</summary>
internal sealed record WindowsTask(string Path,string Name,string About,string Program,bool On,int State,long Last,int Result,long Next,string Plan)
{
    internal bool Running=>State==4;
    /// <summary>Tasks that look like they belong to AI tools are put on the hub the first time.</summary>
    internal bool ForAi=>Regex.IsMatch(Name+" "+Program,@"\b(ai ?pulse|ollama|claude|codex|gemini|antigravity|agy|ccusage|vllm|llama|tokens?)\b",RegexOptions.IgnoreCase);
    internal JobRun? Run()=>Last<=0||Result==267011?null:Result switch
    {
        0=>new(Last,true,"Worked",0),
        267009=>new(Last,true,"Running",0),
        // The task found its last start still at work, which is how a watchdog says that all is well.
        unchecked((int)0x800710E0)=>new(Last,true,"Already running",0),
        267014=>new(Last,false,"It was stopped before it finished",0),
        unchecked((int)0xC000013A)=>new(Last,false,"Its window was closed before it finished",0),
        2=>new(Last,false,"It ended with code 2, often a file that was not found",0),
        _=>new(Last,false,$"It ended with code {(Result is >0 and <100000?Result.ToString():"0x"+Result.ToString("X8"))}",0)
    };
}
internal interface ITaskList
{
    List<WindowsTask> All();
    void Start(string path);
    void Turn(string path,bool on);
}
/// <summary>Reads, starts and switches the tasks this person already has. It changes no times. The only task it makes is the one for the deep sensors, after a permission.</summary>
internal sealed class WindowsTasks : ITaskList
{
    readonly object gate=new();
    long read;List<WindowsTask> list=[];
    internal static bool Exists(string name)
    {
        try{return Service().GetFolder("\\").GetTask(name)!=null;}
        catch(Exception e)when(e is COMException or IOException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){return false;}
    }
    internal static void StartWith(string name,params string[] arguments)=>Service().GetFolder("\\").GetTask(name).Run(arguments);
    /// <summary>Makes or replaces one task. The access text says who may start it and who may change it.</summary>
    internal static void Register(string name,string xml,string access)=>Service().GetFolder("\\").RegisterTask(name,xml,6,null,null,5,access);
    internal static void Remove(string name){if(Exists(name))Service().GetFolder("\\").DeleteTask(name,0);}
    static dynamic Service()
    {
        if(!OperatingSystem.IsWindows())throw new WebDataException("Windows Task Scheduler is only on Windows.");
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;service.Connect();return service;
    }
    public List<WindowsTask> All()
    {
        if(!OperatingSystem.IsWindows())return [];
        lock(gate)
        {
            if(Environment.TickCount64-read<10_000&&read>0)return list;
            var found=new List<WindowsTask>();
            try{Folder(Service().GetFolder("\\"),found,0);}
            catch(Exception e)when(e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException){Paths.Log("windows-tasks",e);}
            read=Environment.TickCount64;return list=found;
        }
    }
    static void Folder(dynamic folder,List<WindowsTask> found,int depth)
    {
        foreach(dynamic task in folder.GetTasks(0))try{found.Add(Read(task));}catch(Exception e)when(e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException or IOException or UnauthorizedAccessException){}
        if(depth<4)foreach(dynamic sub in folder.GetFolders(0))if((string)sub.Path!="\\Microsoft")Folder(sub,found,depth+1); // Windows' own tasks stay out
    }
    static long Time(DateTime t)=>t.Year<2000?0:new DateTimeOffset(DateTime.SpecifyKind(t,DateTimeKind.Local)).ToUnixTimeSeconds();
    static WindowsTask Read(dynamic task)
    {
        dynamic made=task.Definition;string program="",about=(string?)made.RegistrationInfo.Description??"";var plans=new List<string>();
        foreach(dynamic action in made.Actions)if((int)action.Type==0){program=Script((string?)action.Path??"",(string?)action.Arguments??"");break;}
        foreach(dynamic trigger in made.Triggers)if((bool)trigger.Enabled)
        {
            int kind=(int)trigger.Type;plans.Add(Plan(kind,(string?)trigger.StartBoundary??"",(string?)trigger.Repetition.Interval??"",kind==3?(int)trigger.DaysOfWeek:0));
        }
        return new((string)task.Path,(string)task.Name,about,program,(bool)task.Enabled,(int)task.State,Time((DateTime)task.LastRunTime),(int)task.LastTaskResult,(bool)task.Enabled?Time((DateTime)task.NextRunTime):0,plans.Count==0?"Only when you ask":string.Join(", ",plans.Distinct().Take(2)));
    }
    /// <summary>The script a task starts, or its program when there is no script. Only the name, never the folder.</summary>
    internal static string Script(string program,string arguments)
    {
        static string Leaf(string p)=>p.Trim('"',' ').Split('\\','/')[^1];
        var script=Regex.Match(arguments,"\"([^\"]+\\.(?:ps1|py|js|cmd|bat|sh|vbs))\"|([^\\s\"]+\\.(?:ps1|py|js|cmd|bat|sh|vbs))(?=\\s|$)",RegexOptions.IgnoreCase);
        return Leaf(script.Success?script.Groups[1].Success?script.Groups[1].Value:script.Groups[2].Value:program);
    }
    internal static string Plan(int kind,string start,string every,int days)
    {
        string at=DateTime.TryParse(start,System.Globalization.CultureInfo.InvariantCulture,out var t)?" at "+t.ToString("HH:mm",System.Globalization.CultureInfo.InvariantCulture):"";
        if(every!="")
            try{var span=System.Xml.XmlConvert.ToTimeSpan(every);string N(double n,string word)=>n==1?"Every "+word:$"Every {n:0} {word}s";return span.TotalMinutes<60?N(span.TotalMinutes,"minute"):span.TotalHours<24?N(Math.Round(span.TotalHours),"hour"):N(Math.Round(span.TotalDays),"day");}catch(FormatException){}
        return kind switch{1=>"Once"+at,2=>"Every day"+at,3=>(days==127?"Every day":"Every "+string.Join(", ",Enumerable.Range(0,7).Where(i=>(days>>i&1)==1).Select(i=>((DayOfWeek)i).ToString())))+at,4 or 5=>"Every month"+at,6=>"When the computer is idle",8=>"When Windows starts",9=>"When you sign in",_=>"On an event"};
    }
    static dynamic Find(string path)=>Service().GetFolder("\\").GetTask(path);
    public void Start(string path)=>Try(()=>Find(path).Run(null));
    public void Turn(string path,bool on)=>Try(()=>Find(path).Enabled=on);
    void Try(Action work)
    {
        try{work();}
        catch(Exception e)when(e is UnauthorizedAccessException||e is COMException{HResult:unchecked((int)0x80070005)}){throw new WebDataException("Windows doesn't let this account change this task. Do it in Task Scheduler as administrator.");}
        catch(Exception e)when(e is COMException or FileNotFoundException){throw new WebDataException("Windows Task Scheduler refused, or the task is no longer there.");}
        finally{lock(gate)read=0;}
    }
}
/// <summary>Two invented tasks for the demo. Nothing is started.</summary>
internal sealed class DemoTasks : ITaskList
{
    readonly Dictionary<string,(bool On,long Last)> kept=new(){["\\AI Pulse relay watchdog"]=(true,0),["\\Weekly token report"]=(true,0),["\\Night backup of models"]=(true,0)};
    public List<WindowsTask> All()
    {
        long now=J.Now,five=now/300*300;var next=DateTime.Today.AddDays(((int)DayOfWeek.Wednesday-(int)DateTime.Today.DayOfWeek+7)%7).AddHours(9);if(next<=DateTime.Now)next=next.AddDays(7);long week=new DateTimeOffset(next).ToUnixTimeSeconds();
        WindowsTask T(string path,string about,string program,long last,int result,long then,string plan){var k=kept[path];return new(path,path[1..],about,program,k.On,3,Math.Max(k.Last,last),k.Last>last?0:result,k.On?then:0,plan);}
        return [T("\\AI Pulse relay watchdog","Starts the Ollama token relay again if it stopped","AiPulse.exe",five,unchecked((int)0x800710E0),five+300,"Every 5 minutes"),T("\\Weekly token report","Writes a usage report","token-report.ps1",week-7*86400,0,week,"Every Wednesday at 09:00"),T("\\Night backup of models","","copy-models.cmd",now-20*3600,2,now+4*3600,"Every day at 03:00")];
    }
    public void Start(string path)=>kept[path]=(kept[path].On,J.Now);
    public void Turn(string path,bool on)=>kept[path]=(on,kept[path].Last);
}
