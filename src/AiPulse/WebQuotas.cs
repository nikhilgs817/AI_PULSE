namespace AiPulse;

/// <summary>What one reader of plan limits did last. At is when it ran, which can be later than the reading it found.</summary>
internal sealed record LimitFeed(string Id,string Name,string About,long At,bool Ok,string Text,long Late);

/// <summary>
/// What is left of the AI plans. It reads the files and tools that already hold the figures: Claude Code's status line,
/// Codex, the browser extension for Gemini, or Command Center's shared copy. It never asks Claude's usage address itself.
/// </summary>
internal sealed class WebQuotas(bool demo,Func<bool> allowed) : IDisposable
{
    readonly CancellationTokenSource stop=new();
    readonly QuotaForecast forecast=new();
    readonly object gate=new();
    Task? loop;
    ProviderQuota codex=new(null,null,null),claude=new(null,null,null),gemini=new(null,null,null);
    string codexNote="",claudeNote="",geminiNote="";
    DateTimeOffset nextLive,nextGemini;
    ProviderQuota? live;QuotaWindow? geminiWeek;
    long readClaude,readCodex,readGemini,readAgy;bool agyFound;string codexError="";
    readonly SemaphoreSlim one=new(1,1);
    internal void Start()=>loop=Task.Run(async()=>
    {
        while(!stop.IsCancellationRequested)
        {
            try{await Refresh();}catch(Exception e){Paths.Log("web-quotas",e);}
            try{await Task.Delay(TimeSpan.FromSeconds(30),stop.Token);}catch(OperationCanceledException){break;}
        }
    });
    async Task Refresh(){await one.WaitAsync(stop.Token);try{await ReadAll();}finally{one.Release();}}
    /// <summary>Reads one plan now instead of at its next time, and says what came out.</summary>
    internal async Task<string> Check(string id)
    {
        if(!demo&&!allowed())throw new WebDataException("Reading usage is off in the settings.");
        if(id=="limits-codex")nextLive=default;if(id is "limits-gemini" or "limits-antigravity")nextGemini=default;
        await Refresh();var feed=Feeds().First(f=>f.Id==id);return feed.Ok?feed.Text:throw new WebDataException(feed.Text);
    }
    /// <summary>Every reader of plan limits, with its last run and what it found.</summary>
    internal List<LimitFeed> Feeds()
    {
        var now=DateTimeOffset.UtcNow;bool shared=!demo&&GeminiBridge.SharedProviders;
        string Left(ProviderQuota q)
        {
            string W(string name,QuotaWindow? w)=>w==null||!ProviderQuota.NotReset(w,now)?"":$"{name} {w.RemainingPercent:0}% left";
            string text=string.Join(", ",new[]{W("5 hours",q.FiveHour),W("week",q.Weekly)}.Where(x=>x!=""));
            return text==""?"":ProviderQuota.IsLastReported(q.FiveHour??q.Weekly!,now)?text+", an older reading":text;
        }
        lock(gate)
        {
            // Off is a choice, not a failure.
            if(!demo&&!allowed())return Names.Select(n=>new LimitFeed(n.Id,n.Name,n.About,0,true,"Off in the settings",0)).ToList();
            LimitFeed Feed(int i,long at,ProviderQuota q,string empty,long late,bool ok=true){string left=Left(q);return new(Names[i].Id,Names[i].Name,Names[i].About,at,ok,left==""||!ok?empty:left,late);}
            // Command Center and the browser extension write a file each time they run, so the file's time is their last run.
            return
            [
                Feed(0,shared?GeminiBridge.Written("claude"):readClaude,claude,"Ran, no reading yet. Open Claude Code, or a browser with the extension",shared?1200:0),
                Feed(1,shared?GeminiBridge.Written("chatgpt"):readCodex,codex,codexError!=""?codexError:"Ran, no reading yet. It appears after your next Codex answer",shared?1200:0,shared||codexError==""),
                Feed(2,demo?readGemini:GeminiBridge.Written("gemini"),apps,"No reading yet. Keep a browser with the extension open and signed in to Google",1200),
                Feed(3,readAgy,new(null,geminiWeek,geminiWeek?.ObservedAt),demo||agyFound?"The agy tool gave no limit. Sign in with agy login":"The Antigravity tool agy is not on this computer",0,demo||!agyFound||geminiWeek!=null)
            ];
        }
    }
    ProviderQuota apps=new(null,null,null);
    static readonly (string Id,string Name,string About)[] Names=
    [
        ("limits-claude","Read Claude's 5-hour and weekly limit","From Claude Code's status line, or the browser extension every 5 minutes. Never from Claude's own usage address."),
        ("limits-codex","Read ChatGPT and Codex limits","Every 2 minutes, from the Codex tool or Command Center."),
        ("limits-gemini","Read Gemini's 5-hour and weekly limit","The browser extension reads your Gemini usage page every 5 minutes while the browser is open."),
        ("limits-antigravity","Read Antigravity's weekly limit","Asks the agy tool every 2 minutes.")
    ];
    async Task ReadAll()
    {
        var now=DateTimeOffset.UtcNow;
        if(demo)
        {
            static ProviderQuota Demo(DateTimeOffset now,double five,double hours,double week,double days)=>new(new(five,now.AddHours(hours),now),new(week,now.AddDays(days),now),now);
            lock(gate){claude=Demo(now,84,1.3,50,2.1);codex=Demo(now,32,3,63,4.2);gemini=Demo(now,5,4,0,5.4);apps=gemini;geminiWeek=new(22,now.AddDays(4.4),now);readClaude=readCodex=readGemini=readAgy=now.ToUnixTimeSeconds();claudeNote=codexNote=geminiNote="Demo data";foreach(var (name,q) in new[]{("Claude",claude),("ChatGPT",codex)})for(int m=50;m>=0;m-=10)forecast.Add(name+"5",q.FiveHour! with{UsedPercent=q.FiveHour!.UsedPercent-m*.12,ObservedAt=now.AddMinutes(-m)},now);}
            return;
        }
        if(!allowed()){lock(gate){codex=claude=gemini=new(null,null,null);codexNote=claudeNote=geminiNote="Reading usage is off in the settings";}return;}
        if(GeminiBridge.SharedProviders)
        {
            var (c,cs)=GeminiBridge.ReadShared(true,now);var (o,os)=GeminiBridge.ReadShared(false,now);lock(gate){claude=c;claudeNote=cs;codex=o;codexNote=os;}
        }
        else
        {
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);var codexHome=Environment.GetEnvironmentVariable("CODEX_HOME");if(string.IsNullOrWhiteSpace(codexHome))codexHome=Path.Combine(home,".codex");
            ProviderQuota? sessions=null;
            try{sessions=CodexQuotaReader.Read(codexHome,now);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
            if(now>=nextLive)
            {
                nextLive=now.AddMinutes(2);
                try{live=await CodexLiveQuota.Read();codexError="";}catch(FileNotFoundException){nextLive=now.AddMinutes(30);codexError="";}catch(Exception e){nextLive=now.AddMinutes(15);codexError="Codex gave no answer, tries again in 15 minutes";Paths.Log("web-codex",e);}
            }
            var merged=ProviderQuota.Merge(now,live,sessions);var read=MainWindow.ReadClaudeQuota(now);
            lock(gate){readClaude=readCodex=now.ToUnixTimeSeconds();codex=merged;codexNote=merged.ObservedAt==null?"Appears after your next Codex answer":"";claude=ProviderQuota.Merge(now,read,claude);claudeNote=claude.ObservedAt==null?"Appears after your next Claude Code answer":"";}
        }
        if(now>=nextGemini){nextGemini=now.AddMinutes(2);var week=await GeminiQuota.Read();lock(gate){geminiWeek=week;agyFound=GeminiQuota.Tool()!=null;readAgy=agyFound?now.ToUnixTimeSeconds():0;}}
        var read1=GeminiBridge.Read();lock(gate){apps=read1;gemini=ProviderQuota.Merge(now,apps,new(null,geminiWeek,geminiWeek?.ObservedAt));geminiNote=gemini.ObservedAt==null?"Open Gemini in the browser that has the AI Pulse extension":"";}
        lock(gate)foreach(var (name,q) in new[]{("Claude",claude),("ChatGPT",codex),("Gemini",gemini)}){forecast.Add(name+"5",q.FiveHour,now);forecast.Add(name+"7",q.Weekly,now);}
    }
    internal object View()
    {
        var now=DateTimeOffset.UtcNow;
        object? Window(string key,QuotaWindow? w)=>w==null||!ProviderQuota.NotReset(w,now)?null:new{left=Math.Round(w.RemainingPercent),resets=w.ResetsAt?.ToUnixTimeSeconds(),seen=w.ObservedAt?.ToUnixTimeSeconds(),old=ProviderQuota.IsLastReported(w,now),pace=forecast.Project(key,now)?.Describe(now)};
        lock(gate)return new[]{("Claude",claude,claudeNote),("ChatGPT",codex,codexNote),("Gemini",gemini,geminiNote)}.Select(x=>new{name=x.Item1,five=Window(x.Item1+"5",x.Item2.FiveHour),week=Window(x.Item1+"7",x.Item2.Weekly),note=x.Item3}).ToList();
    }
    public void Dispose(){stop.Cancel();try{loop?.Wait(1500);}catch(AggregateException){}}
}
