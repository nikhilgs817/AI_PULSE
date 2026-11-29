using System.Text.Json;

namespace AiPulse;
public static partial class SelfTests
{
    public static int Run()
    {
        var results=new List<string>();var root=Path.Combine(Paths.Root,"test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        void Check(bool condition,string name){if(!condition)throw new Exception("FAILED: "+name);results.Add("PASS: "+name);}
        try
        {
            UsageFrameworkTests.Run(root,Check);
            SubscriptionQuotaTests.Run(root,Check);
            CaptureReliabilityTests.Run(root,Check);
            MonitoringFeatureTests.Run(root,Check);
            CoreChecks(root,Check);
            File.WriteAllLines(Path.Combine(Paths.Root,"self-test-results.txt"),results);return 0;
        }
        catch(Exception e){results.Add(e.ToString());File.WriteAllLines(Path.Combine(Paths.Root,"self-test-results.txt"),results);return 1;}
    }

    /// <summary>Checks that are not yet in their own suite. The xUnit project runs every suite separately.</summary>
    internal static void CoreChecks(string root,Action<bool,string> check)
    {
            check(NetworkMetrics.IsFilterAdapter("Wi-Fi-QoS Packet Scheduler-0000","")&&NetworkMetrics.IsFilterAdapter("x","Card-WFP Native MAC Layer LightWeight Filter-0000")&&!NetworkMetrics.IsFilterAdapter("Wi-Fi","MediaTek Wi-Fi 7")&&!NetworkMetrics.IsFilterAdapter("wlan0","Wireless"),"Wi-Fi filter-driver aliases are excluded without excluding real Windows/Linux adapters");
        check(NetworkMetrics.Rate(1048576,0,1)==1&&NetworkMetrics.Rate(0,1048576,1)==null&&NetworkMetrics.Rate(1048576,0,0)==null&&Math.Abs(NetworkMetrics.MiBToMegabits-8*1048576/1e6)<1e-10,"Network rates use elapsed counter deltas, handle reconnect/reset and distinguish MiB/s from Mbps");
        var interfaces=NetworkMetrics.From([new("nic.one.up","","Wi-Fi","",1,"test"),new("nic.one.wireless","","Wi-Fi","",1,"test"),new("nic.one.speed","","Wi-Fi","Mbps",600,"test"),new("nic.one.rx","","Wi-Fi","MiB/s",1,"test"),new("nic.two.up","","Ethernet","",1,"test"),new("nic.two.wireless","","Ethernet","",0,"test")]);
        check(interfaces.Count==2&&interfaces.Single(n=>n.Wireless).LinkMbps==600&&interfaces.Single(n=>n.Wireless).DownloadMiBs==1&&interfaces.Single(n=>!n.Wireless).DownloadMiBs==null,"Interface identity keeps Wi-Fi link capacity separate from actual traffic and unknown counters");
        var chartZone=TimeZoneInfo.CreateCustomTimeZone("chart-offset",TimeSpan.FromHours(-5),"test","test");long chartAt=DateTimeOffset.Parse("2026-10-20T02:30:00Z").ToUnixTimeSeconds();
        check(TrendChart.TimeLabel(chartAt,chartZone).Contains("19")&&TrendChart.TimeLabel(chartAt,chartZone).Contains("21:30")&&TrendChart.TimeLabel(chartAt,TimeZoneInfo.Utc).Contains("20")&&TrendChart.TimeLabel(chartAt,TimeZoneInfo.Utc).Contains("02:30"),"Chart ticks include the observation's date and 24-hour time in the selected timezone across midnight");
        var ticks=TrendChart.TimeTicks(chartAt,chartAt+3*86400,5);check(ticks.Length==5&&ticks[0]==chartAt&&ticks[^1]==chartAt+3*86400&&ticks.Distinct().Count()==5,"Multi-day chart axes span the requested range with intermediate dated ticks");
        check(!TrendChart.IsGap(0,60,60)&&TrendChart.IsGap(0,600,60)&&!TrendChart.IsGap(0,300,300)&&Storage.HistoryBucket(0,86400)==60&&Storage.HistoryBucket(0,2*86400)==300&&Storage.HistoryBucket(0,8*86400)==3600,"Charts break missing periods using the expected aggregation interval, including sparse data and multi-day history");
        var processFixture=new List<AgentProcess>{new(1,0,"Codex",10,2,100),new(2,1,"node",11,3,50),new(3,2,"helper",12,1,20),new(4,1,"ollama",13,4,300),new(5,4,"runner",14,5,400),new(6,0,"unrelated-codex-tool",10,90,900),new(7,8,"cycle",20,1,1),new(8,7,"cycle",20,1,1),new(9,1,"old-child",9,1,5)};
        processFixture.Add(processFixture[1]);
        var resources=AgentResources.Group(processFixture);
        check(resources.Count==2&&resources.Single(r=>r.App=="Codex").Cpu==6&&resources.Single(r=>r.App=="Codex").MemoryMiB==170&&resources.Single(r=>r.App=="Ollama").Cpu==9,"Process trees assign descendants once, prefer nearest named app, reject unrelated names, cycles and reused parent IDs");
        check(AgentResources.Group(Enumerable.Range(1,120).Select(i=>new AgentProcess(i,i==1?0:1,i==1?"claude":"helper",i,0,1))).Single().Processes.Count==120,"Agent resource totals include every readable process beyond the top-25 sensor table");
        check(AgentResources.CpuDelta(10,8,(10,4),2,4)==50&&AgentResources.CpuDelta(11,8,(10,4),2,4)==null&&AgentResources.CpuDelta(10,8,null,2,4)==null&&AgentResources.CpuDelta(10,3,(10,4),2,4)==null,"Process CPU uses host capacity and warms up for first samples, PID reuse and reset counters");
        check(AgentResources.Group([new(1,0,"claude",10,null,20)]).Single().Cpu==null,"Unknown CPU samples remain unavailable instead of reporting false idle");
        var runners=AgentResources.OllamaRunners(AgentResources.Group([
            new(10,0,"ollama",10,null,25),new(11,10,"llama-server.exe",11,null,24576),
            new(12,0,"llama-server",12,null,8192)]));
        check(runners.Single().Id==11&&runners[0].MemoryMiB==24576,"Ollama runner working set includes only recognized child processes");
        var localOllama=new AppSettings();
        check(Ollama.DirectIpv6Endpoint(localOllama,11434)?.AbsoluteUri=="http://[::1]:11434/"&&
            Ollama.DirectIpv6Endpoint(localOllama,null)==null,"IPv6 discovery is limited to the configured local relay port");
        localOllama.RemoteEndpoints.Add(new("Ollama IPv6","http://[::1]:11434/"));
        check(Ollama.DirectIpv6Endpoint(localOllama,11434)==null,"An explicitly configured IPv6 endpoint is not polled twice");
        check(AgentResources.Parents().GetValueOrDefault(Environment.ProcessId)>0,"Native process discovery finds this process's parent on the current OS");
        check(J.SensorValue(-316368.19,"%")==null&&J.SensorValue(101,"%")==null&&J.SensorValue(double.NaN,"°C")==null&&J.SensorValue(32,"°C")==32&&J.SensorValue(0,"%")==0,"Impossible sensor values are unavailable; valid idle and temperature readings survive");
        using(var assistantMonitor=new MonitorService(new(){EnableGateway=false,ReadAgentUsage=true},Path.Combine(root,"assistant-summary.db"),remote:true))
        using(var localAssistant=new LocalAssistant())
        {
            long now=J.Now;assistantMonitor.Store.PutUsage(new("local","Ollama","m","",now,10,2,0,0,0,null,null,"Completed"));assistantMonitor.Store.PutUsage(new("tool","Codex","m","s",now,20,3,0,0,0,null,null,"Reported"));
            var facts=LocalAssistant.Capture(assistantMonitor);var reply=localAssistant.Ask(new(){Enabled=false},facts,"Summarize",CancellationToken.None).GetAwaiter().GetResult();
            check(reply.Model==""&&reply.Input==0&&reply.Output==0&&facts.LocalTokensToday==12&&facts.ToolTokensToday==23&&facts.ActiveAgents==null&&reply.Facts.Contains("do not add them"),"AI-off summary makes no inference and keeps overlapping token sources and unavailable agent counts explicit");
        }
        check(LocalAssistant.Profiles.All(p=>p.Developer is "Google" or "Microsoft")&&!new AssistantSettings().Enabled,"Optional assistant defaults off and offers only the approved model publishers");
        try{LocalAssistant.Endpoint("https://example.com/");check(false,"Assistant rejects remote endpoint");}catch(ArgumentException){check(true,"Assistant rejects remote inference endpoints");}
        try{LocalAssistant.Profile("unapproved:model");check(false,"Assistant rejects unapproved model");}catch(ArgumentException){check(true,"Assistant rejects unapproved model identifiers");}
        using(var db=new Storage(Path.Combine(root,"test.db")))
        {
            var now=J.Now;db.Sample(now,[new("cpu","CPU","test","%",20,"test")]);db.Sample(now,[new("cpu","CPU","test","%",99,"test")]);db.Sample(now+1,[new("cpu","CPU","test","%",40,"test")]);
            var history=db.History("cpu",now/60*60,now+1);check(history.Sum(p=>p.Average)>0&&history.Max(p=>p.Maximum)==40,"Duplicate hardware samples ignored; maxima preserved");
            long gpuMinute=now/60*60-120;
            db.Sample(gpuMinute,[new("gpu.load","GPU load","Test GPU","%",70,"test"),new("gpu.engine","GPU engine","Test GPU","%",90,"test")]);
            db.Sample(gpuMinute+60,[new("gpu.engine","GPU engine","Test GPU","%",80,"test")]);
            var gpuHistory=db.History("gpu.load",gpuMinute-60,gpuMinute+120,"gpu.engine");
            check(gpuHistory.Select(p=>p.Average).SequenceEqual(new[]{70.0,80.0}),"GPU history prefers device load and uses engine load only for missing minutes");
            var usage=new Usage("test","Ollama","test-model","s",now,100,20,50,0,5,2000,10,"Completed");db.PutUsage(usage);db.PutUsage(usage);check(db.Totals(now-1).Input==100&&db.Totals(now-1).Output==20,"Usage replay deduplicated; cache/reasoning are subsets");
            var state=new AgentUsage.ParseState{Session="codex-test",Model="test"};string fixture="""{"type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"input_tokens":100,"cached_input_tokens":60,"output_tokens":10,"reasoning_output_tokens":3}}}}""";
            using(var j=JsonDocument.Parse(fixture)){AgentUsage.Parse(j.RootElement,true,state,"test",db);AgentUsage.Parse(j.RootElement,true,state,"test",db);}check(db.Totals(now-1).Input==200,"Codex repeated cumulative counts are not double-counted");
            using(var j=JsonDocument.Parse("""{"type":"assistant","sessionId":"claude-test","requestId":"r1","message":{"id":"m1","model":"test","usage":{"input_tokens":10,"cache_read_input_tokens":50,"cache_creation_input_tokens":5,"output_tokens":12},"content":[{"text":"SECRET_PROMPT_SHOULD_NOT_PERSIST"}]}}""")){AgentUsage.Parse(j.RootElement,false,new(),"fallback",db);AgentUsage.Parse(j.RootElement,false,new(),"fallback",db);}check(db.Totals(now-1).Input==265,"Claude cached input normalized and duplicate message deduplicated");
            db.Sample(now-8*86400,[new("old","old","test","%",30,"test")]);db.Sample(now-91*86400,[new("expired","expired","test","%",30,"test")]);db.Retain(now);check(db.History("old",now-9*86400).Count>0&&db.History("expired",now-92*86400).Count==0,"90-day history retention boundary");
            var backup=db.Backup(Path.Combine(root,"backups"));Storage.VerifyBackup(backup);Storage.MaterializeBackup(backup,Path.Combine(root,"restore.db"));using var restored=new Storage(Path.Combine(root,"restore.db"));check(restored.Totals(now-1).Input==265,"Verified snapshot restores exact token totals");
            for(int i=0;i<20001;i++)db.PutUsage(new("bulk-"+i,"Test","=unsafe-formula","bulk",now,1,0,0,0,0,null,null,"Completed"));
            check(db.UsageSince(now-1,"Ollama",5).Single().Id=="test","Recent request source is filtered before display limits even with more than 20,000 other observations");
            var export=Path.Combine(root,"export.csv");db.ExportUsage(export,now-1);var lines=File.ReadLines(export);check(lines.Count()==20005&&lines.Any(l=>l.Contains("'=unsafe-formula")),"CSV exports beyond 20,000 records and escapes spreadsheet formulas");
            var split=db.TokenBreakdown(now-1);check(split.Sum(r=>r.Input)==db.Totals(now-1).Input&&split.Sum(r=>r.Records)==20004&&split.Single(r=>r.Source=="Test").Input==20001,"Token aggregates cover all records beyond the 20,000-row display limit");
            var local=split.Single(r=>r.OnPrem);var claude=split.Single(r=>r.Source=="Claude Code");check(local.Total==120&&claude.Input==65&&claude.Uncached==10&&claude.Cached==50&&claude.CacheWrite==5&&claude.Total==77,"On-prem and tool splits preserve cache subsets without double-counting totals");
        }
        using(var tokens=new Storage(Path.Combine(root,"tokens.db")))
        {
            long now=J.Now;tokens.PutUsage(new("old-token","Ollama","model","",now-3*86400,100,10,0,0,0,null,null,"Completed"));
            tokens.PutUsage(new("partial-token","Ollama","model","",now,5,2,0,0,0,null,null,"Cancelled · usage incomplete"));
            tokens.PutUsage(new("tool-token","Codex","model","session",now,10,8,3,0,4,null,null,"Reported"));
            var day=tokens.TokenBreakdown(now-86400);check(day.Single(r=>r.OnPrem).Total==7&&day.Single(r=>r.OnPrem).Incomplete==1&&tokens.TokenBreakdown(now-7*86400).Single(r=>r.OnPrem).Total==117,"Token ranges separate recent history and flag incomplete observations");
            check(day.Single(r=>!r.OnPrem).Reasoning==4&&day.Single(r=>!r.OnPrem).Total==18,"Reasoning stays a subset of output and same model names remain separated by source");
            tokens.PutUsage(new("future-token","Ollama","future-model","",now+120,900,100,0,0,0,null,null,"Completed"));
            var coverage=tokens.TokenCoverage(now);var recorded=tokens.TokenBreakdown(now-86400,now);
            check(coverage.Single(r=>r.Source=="Ollama").Tokens==117&&coverage.Single(r=>r.Source=="Ollama").LastSeen==now&&recorded.Single(r=>r.OnPrem).Total==7,"Token coverage preserves older observations while selected totals exclude future timestamps");
            check(tokens.TokenBreakdown(now+1,now+60).Count==0&&coverage.Count==2,"An empty time window stays distinct from retained usage history");
            string bounded=Path.Combine(root,"bounded-token-export.csv");tokens.ExportUsage(bounded,now-86400,now);check(File.ReadLines(bounded).Count()==3&&!File.ReadAllText(bounded).Contains("future-model"),"Token CSV uses the same bounded period as the dashboard");
        }
        check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root,"test.db"))).Contains("SECRET_PROMPT_SHOULD_NOT_PERSIST"),"Prompt bodies not persisted");
        using(var compact=new Storage(Path.Combine(root,"compact.db")))
        {
            long now=J.Now,midnight=J.DayStart(DateTimeOffset.FromUnixTimeSeconds(now),TimeZoneInfo.Local);
            compact.PutUsage(new("yesterday","Ollama","m","",midnight-1,900,100,500,0,0,null,null,"Completed"));
            compact.PutUsage(new("today","Codex","m","",midnight,100,20,60,0,5,null,null,"Reported"));
            compact.PutUsage(new("future","Ollama","m","",now+120,800,100,0,0,0,null,null,"Completed"));
            for(int i=0;i<102;i++)compact.Session("active-"+i,"Codex","m","Working",now-10);
            compact.Session("recent","Claude Code","m","Recent activity",now-20);compact.Session("complete","Codex","m","Completed",now);compact.Session("interrupted","Codex","m","Interrupted",now);compact.Session("quiet","Codex","m","Working",now-301);compact.Session("future-session","Codex","m","Working",now+60);
            var summary=compact.CompactActivity(midnight,now);
            check(summary.ActiveAgents==103,"Compact active count includes all recent sessions beyond the 100-row list and excludes quiet/completed/future sessions");
            check(summary.Tokens==120&&summary.Tools==120&&summary.OnPrem==0,"Tokens today starts at local midnight, excludes future records and does not add cache/reasoning twice");
            compact.PutUsage(new("assistant-today","AIPULSE Assistant","m","",now,5,2,0,0,0,null,null,"Completed"));var withAssistant=compact.CompactActivity(midnight,now);
            check(withAssistant.OnPrem==7&&withAssistant.Tools==120,"Optional local assistant usage has the same local/tool classification in compact and detailed totals");
            var zone=TimeZoneInfo.CreateCustomTimeZone("test-offset",TimeSpan.FromHours(-5),"test","test");
            check(J.DayStart(DateTimeOffset.Parse("2026-10-19T02:00:00Z"),zone)==DateTimeOffset.Parse("2026-10-18T05:00:00Z").ToUnixTimeSeconds(),"Local calendar-day boundary differs from UTC midnight and rolling 24 hours");
            string heartbeatRoot=Path.Combine(root,"heartbeat","sessions","2026","11","09");Directory.CreateDirectory(heartbeatRoot);
            string heartbeatFile=Path.Combine(heartbeatRoot,"rollout-test.jsonl");File.WriteAllText(heartbeatFile,"{\"timestamp\":\""+DateTimeOffset.UtcNow.ToString("O")+"\",\"type\":\"session_meta\",\"payload\":{\"id\":\"heartbeat-session\"}}\n{\"timestamp\":\""+DateTimeOffset.UtcNow.ToString("O")+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\"}}\n");
            new AgentUsage(compact,[Path.Combine(root,"heartbeat")]).Poll();
            check(compact.CompactActivity(midnight,J.Now).ActiveAgents==104,"A freshly written session is visible immediately while bounded history replay catches up");
        }
        using(var year=new Storage(Path.Combine(root,"year.db"),365))
        {
            long now=J.Now,inside=now-364*86400L,outside=now-366*86400L;
            year.Sample(inside,[new("year","Year boundary","test","%",42,"test")]);year.Sample(outside,[new("expired-year","Expired","test","%",99,"test")]);
            year.PutUsage(new("year-usage","Test","old-model","old-session",inside,321,12,0,0,0,null,null,"Reported"));year.PutUsage(new("expired-year-usage","Test","old-model","old-session",outside,999,0,0,0,0,null,null,"Reported"));
            year.Retain(now);check(year.History("year",outside).Count==1&&year.History("expired-year",outside-1).Count==0&&year.Totals(outside).Input==321,"365-day history and usage boundaries preserve in-range records only");
            var snapshot=year.Backup(Path.Combine(root,"year-backups"));Storage.VerifyBackup(snapshot);string restoredFile=Path.Combine(root,"year-restored.db");Storage.MaterializeBackup(snapshot,restoredFile);using(var restoredYear=new Storage(restoredFile,365))check(restoredYear.Totals(outside).Input==321,"Year-old usage survives verified backup and restore");
            year.Session("needle-session","Codex","historic-model","Completed",now-500);for(int i=0;i<110;i++)year.Session("newer-"+i,"Claude Code","other","Working",now-i);
            check(year.Sessions(365).All(s=>s.Id!="needle-session")&&year.Sessions(365,"HISTORIC").Single().Id=="needle-session","Agent search filters before the 100-result limit, case-insensitively");
            year.Checkpoint("fixture",100,"{}");var importer=new AgentUsage(year);importer.SetRetention(90);check(year.RetentionDays==90&&year.Checkpoint("fixture").Offset==100,"Reducing retention preserves importer checkpoints");
            importer.SetRetention(365);check(year.Checkpoint("fixture").Offset==0,"Increasing retention schedules a deduplicated agent re-import");
            year.RetentionDays=90;year.Retain(now);check(year.Totals(outside).Input==0&&year.History("year",outside).Count==0,"Reducing retention cleans older hardware and usage records");
            year.RetentionDays=500;check(year.RetentionDays==365&&new AppSettings().RetentionDays==90,"Retention caps at one year and shipping default stays 90 days");
        }
        RunBackupChecks(root,check);
        try{Ollama.Validate("file:///etc/passwd");check(false,"Invalid endpoint rejection");}catch(InvalidOperationException){check(true,"Invalid endpoint rejected");}
    }
}
