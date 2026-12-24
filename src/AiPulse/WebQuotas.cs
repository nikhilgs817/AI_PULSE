namespace AiPulse;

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
    internal void Start()=>loop=Task.Run(async()=>
    {
        while(!stop.IsCancellationRequested)
        {
            try{await Refresh();}catch(Exception e){Paths.Log("web-quotas",e);}
            try{await Task.Delay(TimeSpan.FromSeconds(30),stop.Token);}catch(OperationCanceledException){break;}
        }
    });
    async Task Refresh()
    {
        var now=DateTimeOffset.UtcNow;
        if(demo)
        {
            static ProviderQuota Demo(DateTimeOffset now,double five,double hours,double week,double days)=>new(new(five,now.AddHours(hours),now),new(week,now.AddDays(days),now),now);
            lock(gate){claude=Demo(now,84,1.3,50,2.1);codex=Demo(now,32,3,63,4.2);gemini=Demo(now,5,4,0,5.4);claudeNote=codexNote=geminiNote="Demo data";foreach(var (name,q) in new[]{("Claude",claude),("ChatGPT",codex)})for(int m=50;m>=0;m-=10)forecast.Add(name+"5",q.FiveHour! with{UsedPercent=q.FiveHour!.UsedPercent-m*.12,ObservedAt=now.AddMinutes(-m)},now);}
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
                try{live=await CodexLiveQuota.Read();}catch(FileNotFoundException){nextLive=now.AddMinutes(30);}catch(Exception e){nextLive=now.AddMinutes(15);Paths.Log("web-codex",e);}
            }
            var merged=ProviderQuota.Merge(now,live,sessions);var read=MainWindow.ReadClaudeQuota(now);
            lock(gate){codex=merged;codexNote=merged.ObservedAt==null?"Appears after your next Codex answer":"";claude=ProviderQuota.Merge(now,read,claude);claudeNote=claude.ObservedAt==null?"Appears after your next Claude Code answer":"";}
        }
        if(now>=nextGemini){nextGemini=now.AddMinutes(2);geminiWeek=await GeminiQuota.Read();}
        var apps=GeminiBridge.Read();lock(gate){gemini=ProviderQuota.Merge(now,apps,new(null,geminiWeek,geminiWeek?.ObservedAt));geminiNote=gemini.ObservedAt==null?"Open Gemini in the browser that has the AI Pulse extension":"";}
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
