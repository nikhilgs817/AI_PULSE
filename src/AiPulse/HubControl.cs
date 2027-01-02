using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CcMcp;

namespace AiPulse;

/// <summary>
/// The Automation Hub's jobs for Command Center. While the new look is open it is asked directly. While it is closed the
/// list it left behind answers, so a job that was missed still shows, and nothing is started to find out. On a server this
/// runs in the same program as the page, and asks it without the sign-in in between.
/// </summary>
internal sealed class HubControl(string folder,WebApi? inside=null)
{
    internal const string ListFile="automation-list.json";
    /// <summary>The app's own folder. While a new version is only being tried, its files are in a folder beside it.</summary>
    internal static string DefaultFolder=>File.Exists(Path.Combine(Paths.Root,"web.port"))||!Directory.Exists(Beside)?Paths.Root:Beside;
    static string Beside=>Path.TrimEndingDirectorySeparator(Paths.Root)+" new look";
    static readonly HttpClient http=Client();
    static HttpClient Client(){var c=new HttpClient(new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(1)}){Timeout=TimeSpan.FromSeconds(10)};c.DefaultRequestHeaders.Add("X-AI-Pulse","1");c.DefaultRequestHeaders.Add("X-AI-Pulse-Reader","1");return c;}
    (long Until,List<JsonElement> Jobs,bool Open) seen;

    string? Address(){try{return int.TryParse(File.ReadAllText(Path.Combine(folder,"web.port")).Trim(),out int port)&&port is >0 and <=65535?$"http://127.0.0.1:{port}":null;}catch(Exception e)when(e is IOException or UnauthorizedAccessException){return null;}}
    (List<JsonElement> Jobs,bool Open) Look(bool fresh=false)
    {
        if(!fresh&&seen.Jobs!=null&&seen.Until>Environment.TickCount64)return (seen.Jobs,seen.Open);
        List<JsonElement>? jobs=null;bool open=false;
        if(inside!=null){jobs=inside.JobList();open=true;}
        else if(Address() is {} url)
            try
            {
                // Another program may have taken the port since, so it has to say that it is AI Pulse.
                if(Ask<JsonElement>(http.GetFromJsonAsync<JsonElement>(url+"/health")).Str("app")=="ai-pulse"){jobs=[..Ask(http.GetFromJsonAsync<JsonElement>(url+"/api/automation")).Get("jobs").EnumerateArray()];open=true;}
            }
            catch(Exception e)when(e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or NotSupportedException){}
        if(jobs==null)
            try{jobs=[..JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(folder,ListFile))).EnumerateArray()];}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException){jobs=[];}
        seen=(Environment.TickCount64+2000,jobs,open);return (jobs,open);
    }
    static T Ask<T>(Task<T> work)=>Task.Run(()=>work).GetAwaiter().GetResult();
    static bool Flag(JsonElement job,string key)=>job.Get(key).ValueKind==JsonValueKind.True;
    static long Time(JsonElement job,string key)=>job.Get(key).ValueKind==JsonValueKind.Number?job.Get(key).GetInt64():0;
    static string? Iso(long at)=>at>0?DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz",System.Globalization.CultureInfo.InvariantCulture):null;

    internal CcServer AddTo(CcServer server)
    {
        foreach(var job in Look().Jobs)
        {
            string id=job.Str("id");
            if(id is "" or "old-backup" or "hub-copy")continue; // the same work as backup_now and copy_hub_backups
            server.AddJob("hub-"+id,job.Str("name"),(_,progress)=>Run(id,progress),about:job.Str("about"),schedule:Schedule(job),flags:Flag(job,"hold")||Flag(job,"added")?["confirm"]:[],health:()=>Health(id));
        }
        return server;
    }
    static string? Schedule(JsonElement job)
    {
        if(job.Str("plan") is {Length:>0} plan)return plan;
        if(Flag(job,"always"))return "All the time";
        var s=job.Get("schedule");string at=TimeSpan.FromMinutes(Time(s,"time")).ToString(@"hh\:mm",System.Globalization.CultureInfo.InvariantCulture);
        return s.Str("every") switch{"hour"=>"Every hour","day"=>"Every day at "+at,"week"=>$"Every {(DayOfWeek)(int)Time(s,"day")} at {at}","month"=>"On the 1st at "+at,_=>null};
    }
    internal JsonObject Health(string id)
    {
        var (jobs,open)=Look();var job=jobs.FirstOrDefault(j=>j.Str("id")==id);var known=new JsonObject();
        if(job.ValueKind!=JsonValueKind.Object)return known;
        bool always=Flag(job,"always"),external=Flag(job,"external");long next=Time(job,"next");
        if(Iso(Time(job,"lastOk")) is {} good)known["last_ok"]=good;
        if(Iso(next) is {} then)known["next_run"]=then;
        // A closed program can't start a job. What it last planned shows whether a time has passed since.
        if(open)known["missed"]=Flag(job,"missed");
        else if(next>0||Flag(job,"missed"))known["missed"]=Flag(job,"missed")||J.Now-next>=JobHub.Grace;
        if(open||!always)known["recent"]=new JsonArray([..job.Get("recent").EnumerateArray().Where(r=>Time(r,"at")>0).Take(10).Select(r=>(JsonNode)new JsonObject{["at"]=Iso(Time(r,"at")),["ok"]=Flag(r,"ok"),["text"]=r.Str("text")})]);
        known["by_hand"]=!always&&!external&&Schedule(job)==null;
        if(Flag(job,"review"))known["needs_ok"]=!Flag(job,"approved");
        return known;
    }
    object Run(string id,Action<double,string> progress)
    {
        var (jobs,open)=Look(true);var job=jobs.FirstOrDefault(j=>j.Str("id")==id);
        string? url=inside==null?Address():null;
        if(!open||inside==null&&url==null)throw new CcToolException("Open AI Pulse first. Its jobs run only while it is open.");
        if(job.ValueKind!=JsonValueKind.Object)throw new CcToolException("AI Pulse no longer has this job.");
        if((Flag(job,"always")||Flag(job,"external"))&&!Flag(job,"check"))throw new CcToolException("This runs by itself. There is nothing to start.");
        if(Flag(job,"review")&&!Flag(job,"approved"))throw new CcToolException("Open AI Pulse, press Review on this job and approve it there first.");
        if(job.Str("opens")!="")throw new CcToolException("Open AI Pulse to start this one, because it needs a choice from you.");
        progress(.1,"Started");long begun=J.Now;
        if(inside!=null)Ask(inside.Do("job-run",JsonSerializer.SerializeToElement(new{id}),CancellationToken.None));
        else using(var answer=Ask(http.PostAsJsonAsync(url+"/api/do/job-run",new{id})))
            if(!answer.IsSuccessStatusCode)throw new CcToolException(Ask(answer.Content.ReadFromJsonAsync<JsonElement>()).Str("error") is {Length:>0} why?why:"AI Pulse refused this job.");
        for(int wait=0;wait<900;wait++)
        {
            Thread.Sleep(1000);(jobs,open)=Look(true);
            if(!open)continue; // a restart closes it for a moment
            job=jobs.FirstOrDefault(j=>j.Str("id")==id);var last=job.ValueKind==JsonValueKind.Object?job.Get("recent").EnumerateArray().FirstOrDefault():default;
            if(Flag(job,"running")||last.ValueKind!=JsonValueKind.Object||Time(last,"at")<begun)continue;
            return Flag(last,"ok")?new{text=last.Str("text")}:throw new CcToolException(last.Str("text"));
        }
        throw new CcToolException("The job didn't finish within 15 minutes. Look at it in AI Pulse.");
    }
}
