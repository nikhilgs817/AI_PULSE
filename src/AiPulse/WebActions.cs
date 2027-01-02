using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiPulse;

/// <summary>Everything a button does. An action that belongs to the other AI Pulse is refused with the reason.</summary>
internal sealed partial class WebApi
{
    sealed record TestState(string Kind,string Model,bool Running,string Progress,SweepResult? Sweep,object? Evals,string? Error,string? Report);
    TestState? test;
    CancellationTokenSource? testing;
    readonly HttpClient local=new(new SocketsHttpHandler{AllowAutoRedirect=false,UseProxy=false}){Timeout=TimeSpan.FromMinutes(5)};
    static readonly JsonSerializerOptions Web=new(JsonSerializerDefaults.Web);
    string BackupFolder=>Owner?Paths.Backups(data.Settings):Path.Combine(Paths.Root,"backups");
    void MustOwn(){if(!Owner)throw new WebDataException(data.Locked!);}
    static object Said(string text)=>new{text};

    /// <summary>Opens the dashboard again, for when its window was closed while the glass window was open.</summary>
    internal Action? OpenDashboard;
    /// <summary>Shows the glass window for one computer. It asks for the same readings as the pages.</summary>
    internal void Glass(string host="",string id="",bool warm=false)
    {
        if(host=="")host=data.DefaultHost;
        async Task<JsonElement> Read(){LastRequest=J.Now;return JsonSerializer.SerializeToElement(await Task.Run(()=>Now(host,host,"","",stop.Token)),Web);}
        async Task Home(){if(await Task.Run(SmallWindow.Return))await Task.Delay(220);else OpenDashboard?.Invoke();}
        GlassWindow Make()=>new(Read,choices.Glass,Save,()=>Tray.GrowBack(Home));
        if(warm){Tray.WarmGlass(host,Make);return;}
        var page=id!=""&&SmallWindow.Place(id) is {} p?DashboardPicture.Take(new(p.Left,p.Top,p.Width,p.Height)):null;
        Tray.ShowGlass(host,Make,page,id==""?null:async()=>{if(await Task.Run(()=>SmallWindow.Hide(id)))await Task.Delay(35);});
    }

    internal List<JsonElement> JobList()=>[..JsonSerializer.SerializeToElement(jobs.View(),Web).EnumerateArray()];
    internal async Task<object> Do(string action,JsonElement body,CancellationToken ct)
    {
        string S(string key)=>body.Str(key);string host=S("host");if(!data.Hosts.Any(h=>h.Id==host))host=data.DefaultHost;
        switch(action)
        {
            case "window" when S("state")=="glass":
                if(!Tray.Ready)return new{own=false,glass=false};
                if(!SmallWindow.Allowed(S("id")))throw new InvalidDataException("This window is not known.");await Task.Run(()=>Glass(host,S("id")),ct);return new{own=false,glass=true};
            case "window" when S("state")=="meet":
                if(Tray.Ready&&OperatingSystem.IsWindows())Glass(host,warm:true);
                return new{own=Tray.Ready&&await Task.Run(()=>SmallWindow.Meet(S("id")),ct)};
            case "window" when S("state")=="glass-off":Tray.CloseGlass();return new{own=false,glass=false};
            case "window":
                var size=S("state") switch{"compact"=>SmallWindow.Change.Compact,"size"=>SmallWindow.Change.Size,"full"=>SmallWindow.Change.Full,_=>throw new InvalidDataException("Choose compact, size or full.")};
                int Pixels(string key)=>(int)Math.Clamp(body.Num(key),-8000,8000);
                return new{own=await Task.Run(()=>SmallWindow.Apply(S("id"),size,Pixels("dx"),Pixels("dy")),ct)};
            case "ask":return await Ask(host,S("question"),ct);
            case "alert":
                MustOwn();var change=body.Get("change").Deserialize<AlertingChange>(Web)??throw new InvalidDataException("Nothing to change");
                return Said(await data.ChangeAlerting(change,ct));
            case "replay":
                var rule=body.Get("rule").Deserialize<AlertDefinition>(Web)??throw new InvalidDataException("Nothing to check");long end=J.Now;
                var (fired,minutes)=await Task.Run(()=>data.Read(host,s=>AlertRules.Replay(rule,s,end-7*86400,end)),ct);
                return Said(minutes==0?"There are no recordings of this reading yet.":$"In the last 7 days this would have fired {fired} time{(fired==1?"":"s")}.");
            case "explain":
            {
                var incident=(await data.Alerting(ct))?.Incidents.FirstOrDefault(i=>i.Id==S("id"))??throw new WebDataException("This alert is no longer there.");
                string facts=string.Join("\n",new[]{$"Rule: {incident.Rule}",$"Computer: {incident.Host}",$"Condition: {incident.Summary}"}.Concat(incident.Evidence));
                var (text,by)=Demo?("The coding model has kept the GPU busy for 14 minutes, so heat is the expected result. It should cool down within about 8 minutes of the last request. If it happens often, a lower power limit or more airflow helps.","Demo answer, no AI was asked"):await ai.Ask(choices.Ai,data.Settings.OllamaUrl,facts,"What most likely caused this alert, and what can I check?",ct);
                if(Owner)await data.ChangeAlerting(new("explain",incident.Id,Text:text,By:by.Length>100?by[..100]:by),ct);
                return new{text,by};
            }
            case "job-run":
                if(S("id")=="restart"){_=Task.Delay(400,CancellationToken.None).ContinueWith(_=>Restart());return Said("Restarting");}
                _=jobs.Run(S("id"));return Said("Started");
            case "job-set":jobs.Set(S("id"),body.Get("on").ValueKind is JsonValueKind.True or JsonValueKind.False?body.Get("on").GetBoolean():null,body.Get("schedule").ValueKind==JsonValueKind.Object?body.Get("schedule").Deserialize<JobSchedule>(Web):null,body.Get("approve").ValueKind==JsonValueKind.True);return Said("Saved");
            case "task-add":case "task-remove":return await Task.Run(()=>ChooseTask(S("path"),action=="task-add"),ct);
            case "hub":
                if(S("copyFolder") is {} folder&&body.Get("copyFolder").ValueKind==JsonValueKind.String){if(folder!=""&&!Path.IsPathFullyQualified(folder))throw new InvalidDataException("Enter the whole path of the folder, for example D:\\Backups.");choices.CopyFolder=folder.Trim();}
                if(body.Num("reportDays") is >0 and var days)choices.ReportDays=(int)Math.Clamp(days,7,365);
                Save();return Said("Saved");
            case "restore":
            {
                MustOwn();if(data is HubSource)throw new WebDataException("The hub keeps the history of every computer. Put a copy back on the hub itself, the guide shows how.");string? chosen=S("path").Trim() is {Length:>0} other?(Demo?throw new WebDataException("The demo only knows its own copies."):Path.IsPathFullyQualified(other)&&File.Exists(other)?other:throw new WebDataException("This file was not found. Enter the whole path, for example D:\\Backups\\pulse.db.")):Storage.BackupFiles(BackupFolder).Select(b=>b.File).FirstOrDefault(f=>Path.GetFileName(f)==S("file"));
                if(chosen==null)throw new WebDataException("This backup is no longer there.");
                await Task.Run(()=>Storage.VerifyBackup(chosen),ct);
                if(Demo){jobs.Record("restore",new(J.Now,true,"Checked. The demo keeps its own data",0));return Said("The backup was checked and is good. The demo keeps its own data.");}
                // The database must be closed first, so a fresh start of this program puts the copy in place.
                File.WriteAllText(Path.Combine(Paths.Root,"restore-next.txt"),chosen);_=Task.Delay(400,CancellationToken.None).ContinueWith(_=>Restart());return Said("The backup is good. AI Pulse is restarting with it.");
            }
            case "scan":disk.Scan(S("root"));return Said("Looking");
            case "scan-stop":disk.Cancel();return Said("Stopped");
            case "show-folder":disk.Show(S("root"),S("path"),OpenFolder,OpenPage);return Said("Opened");
            case "drive-disconnect":MustOwn();await disk.Disconnect();return Said("Google Drive is disconnected");
            case "delete":return Said(await disk.Delete(S("root"),S("path"),ct));
            case "sweep":Choose("sweep",S("model"),"");_=jobs.Run("sweep");return Said("Started");
            case "evals":Choose("evals",S("model"),S("suite"));_=jobs.Run("evals");return Said("Started");
            case "test-stop":testing?.Cancel();return Said("Stopped");
            case "lab-start":if(labs.All().Any(l=>l.EndMs==null))throw new WebDataException("A lab is already recording.");labs.Start(S("name").Length>120?S("name")[..120]:S("name"),DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());return Said("Recording");
            case "lab-stop":return new{text="Report saved",file=Path.GetFileName((await Task.Run(()=>labs.Stop(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),l=>LabReport(host,l)),ct))?.Report??"")};
            case "lab-report":return new{text="Report saved",file=Path.GetFileName(await Task.Run(()=>LabReport(host,Lab(S("id"))),ct))};
            case "lab-compare":
            {
                var pair=new[]{Lab(S("a")),Lab(S("b"))}.OrderBy(l=>l.StartMs).ToArray();
                return new{text="Comparison saved",file=Path.GetFileName(await Task.Run(()=>Write($"compare-{Slug(pair[1].Name)}-vs-{Slug(pair[0].Name)}-{DateTime.Now:yyyyMMdd-HHmm}.md",LabComparison.Build(Stats(host,pair[0]),Stats(host,pair[1]))),ct))};
            }
            case "export":
            {
                var (since,until,_,_)=Period(S("period")=="" ?"30d":S("period"),data.Settings.RetentionDays);string file=Path.Combine(Exports,$"usage-{Slug(data.Name(host))}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
                await Task.Run(()=>data.Read(host,s=>{s.ExportUsage(file,since,until,S("model"),S("agent"));return 0;}),ct);return new{text="Saved",file=Path.GetFileName(file)};
            }
            case "save-report":
            {
                long now=J.Now,from=body.Num("from"),to=Math.Min(now,body.Num("to")),focus=body.Num("focus");var found=await data.Investigate(host,new(from,to,focus==0?null:focus),ct);
                return new{text="Report saved",file=Path.GetFileName(Write($"investigation-{Slug(data.Name(host))}-{DateTime.Now:yyyyMMdd-HHmmss}.md",InvestigationFindings.Report(found,data.Name(host))))};
            }
            case "open-folder":OpenFolder(S("which") switch{"data"=>Paths.Root,"evals"=>Evals.Folder,_=>Exports});return Said("Opened");
            case "boards":if(body.Get("boards").GetRawText().Length>200_000)throw new InvalidDataException("Too many boards");choices.Boards=body.Get("boards").Clone();Save();return Said("Saved");
            case "ai":
            {
                var next=body.Get("ai").Deserialize<AiChoice>(Web)??new();if(next.Kind is not ("none" or "local" or "key" or "bridge")||!WebAi.Providers.Contains(next.Provider)||next.Model.Length>200||next.LocalModel.Length>200)throw new InvalidDataException("Unknown choice");
                choices.Ai=next;Save();return Said("Saved");
            }
            case "ai-key":if(S("key")=="")WebAi.ForgetKey(S("provider"));else WebAi.SaveKey(S("provider"),S("key"));return Said(S("key")==""?"The key is removed":"The key is in the computer's password store");
            case "ai-models":return new{models=await ai.Models(S("provider"),ct)};
            case "ai-test":
            {
                if(Demo)return Said("Demo mode doesn't ask an AI. This is where the answer time would be.");
                var clock=System.Diagnostics.Stopwatch.StartNew();var (_,by)=await ai.Ask(choices.Ai,data.Settings.OllamaUrl,"GPU: 10%","Answer with the word ready.",ct);return Said($"{by} answered in {clock.Elapsed.TotalSeconds:0.0} s");
            }
            case "monitor":MustOwn();Configure(body.Get("settings"));return Said("Saved. Some changes start after a restart.");
            case "mark":
            {
                MustOwn();string kind=S("kind"),text=S("text").ReplaceLineEndings(" ").Trim();if(kind is not ("Deployment" or "Crash" or "Maintenance" or "Note")||text.Length is 0 or >160)throw new InvalidDataException("Write a few words, up to 160 letters.");
                data.Write(host,s=>{s.RecordOperation(new(J.Now,kind+" · "+text),false);return 0;});return Said("Marked");
            }
            case "sensors":MustOwn();if(!WindowsHere)throw new WebDataException("Deep sensors are for Windows. Linux gives these readings by itself.");_=jobs.Run("deep-sensors");return Said(data is OwnSource&&!SensorBridge.Allowed?"Windows asks for your permission":"Opening them again");
            case "drive-connect":MustOwn();await disk.Connect(OpenPage,ct);return Said("Google Drive is connected");
            case "phone-link":case "phone-revoke":
            {
                if(data is not HubSource hub)throw new WebDataException("A phone link needs the hub.");bool create=action=="phone-link";if(create&&Server?.HubUrl=="")_=Server.ForComputers(hub.Connection);
                using var answer=await hub.Client.PostAsync("/fleet/v1/mobile/"+(create?"enable":"revoke"),null,ct);if(!answer.IsSuccessStatusCode)throw new WebDataException("The hub refused. Check its version.");
                return create?new{link=(Server?.ForComputers(hub.Connection).Url??hub.Connection.Url.TrimEnd('/'))+"/mobile#key="+await answer.Content.ReadAsStringAsync(ct)}:Said("The phone link no longer works");
            }
            case "pair":
            {
                if(data is not HubSource hub)throw new WebDataException("Adding a computer needs the hub.");string name=S("name").Trim();if(name.Length is 0 or >100)throw new InvalidDataException("Give the computer a name.");
                var to=Server?.ForComputers(hub.Connection)??new(){Url=hub.Connection.Url,CertificateSha256=hub.Connection.CertificateSha256,NetworkType=hub.Connection.NetworkType};
                using var answer=await hub.Client.PostAsJsonAsync("/fleet/v1/pair",new{},ct);if(!answer.IsSuccessStatusCode)throw new WebDataException("The hub refused. Check its version.");
                var ticket=await answer.Content.ReadFromJsonAsync<PairingTicket>(ct)??throw new WebDataException("The hub gave no code.");string file=Path.Combine(Exports,"host-agent-pairing-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json");
                FleetFiles.Write(file,new HostAgentConfig{Name=name,PairingCode=ticket.Code,Connection=to});
                return new{text="The pairing file is ready",file=Path.GetFileName(file)};
            }
            case "adapter":
                if(S("id") is not ("auto" or "all") and var nic&&!NetworkMetrics.From(data.View(host).Snapshot.Readings).Any(n=>n.Id==nic))throw new WebDataException("This adapter is no longer there.");
                choices.Adapter=S("id");Save();return Said("Saved");
            case "tray":choices.Tray=body.Get("on").ValueKind==JsonValueKind.True;Save();return Said("Saved");
            case "model-pull":return PullModel(S("model"));
            case "model-pull-stop":pulling?.Cancel();return Said("Stopped");
            case "capture-repair":return Said(await Repair(ct));
            case "drive-client":return SaveDriveClient(S("id"),S("secret"));
            case "restart":_=Task.Delay(400,CancellationToken.None).ContinueWith(_=>Restart());return Said("Restarting");
            case "hub-create":case "hub-use":case "hub-connect":case "hub-alone":case "agent-install":case "service-remove":return await Fleet(action,body,ct);
            case "claude-connect":MustOwn();if(!Demo)ClaudeStatusLineSetup.Connect(ClaudeStatusLineSetup.SettingsPath(),Environment.ProcessPath!,true);return Said("Connected to Claude Code");
            case "stop":_=Task.Delay(300,CancellationToken.None).ContinueWith(_=>StopRequested?.Invoke());return Said("Closed");
            default:throw new InvalidDataException("Unknown action");
        }
    }

    // ---------- questions ----------
    async Task<object> Ask(string host,string question,CancellationToken ct)
    {
        string facts=await Task.Run(()=>Facts(host),ct);
        if(Demo)return new{text="In demo mode no AI is asked. These are the facts a real answer would use:\n"+facts,by="Demo"};
        var (text,by)=await ai.Ask(choices.Ai,data.Settings.OllamaUrl,facts,question,ct);return new{text,by};
    }
    string Facts(string host)
    {
        var view=data.View(host);long now=J.Now;
        string summary=data.Read(host,s=>
        {
            long day=Budgets.StartOfLocalDay(DateTimeOffset.Now);var t=s.CompactActivity(day,now);var text=new StringBuilder(LocalAssistant.Summary(new(view.Snapshot.Name,view.Snapshot.SampledAt,view.Fresh,view.Snapshot.Readings,view.Snapshot.Models,t.OnPrem,t.Tools,t.ActiveAgents)));
            foreach(var b in s.TokenBreakdown(day).Where(b=>!b.Instrumented).Take(6))text.Append($"\n{b.Model} via {b.Source} today: {b.Records:N0} requests, {b.Total:N0} tokens");
            double cost=s.ClaudeCostSince(day);if(cost>0)text.Append($"\nClaude Code cost today: ${cost:0.00}");return text.ToString();
        });
        try{var found=data.Investigate(host,new(now-3600,now),CancellationToken.None).GetAwaiter().GetResult();summary+="\nThe last hour: "+string.Join(" ",found.Findings.Take(8));}catch(Exception e)when(e is InvalidDataException or WebDataException or Microsoft.Data.Sqlite.SqliteException){}
        return summary;
    }

    // ---------- labs and tests ----------
    string Exports{get{string f=Path.Combine(Paths.Root,"exports");Directory.CreateDirectory(f);return f;}}
    string Write(string name,string text){string file=Path.Combine(Exports,name);File.WriteAllText(file,text);return file;}
    static string Slug(string s){s=Regex.Replace(s.ToLowerInvariant(),"[^a-z0-9]+","-").Trim('-');return s.Length==0?"report":s.Length>60?s[..60]:s;}
    /// <summary>Labs recorded here, and those of the other AI Pulse, which are only read.</summary>
    List<(LabSessions.Lab Lab,bool Mine)> AllLabs()
    {
        var mine=labs.All().Select(l=>(l,true));if(Owner)return mine.ToList();
        return mine.Concat(new LabSessions(sourceRoot).All().Where(l=>l.EndMs!=null).Select(l=>(l,false))).ToList();
    }
    LabSessions.Lab Lab(string id)=>AllLabs().Select(l=>l.Lab).FirstOrDefault(l=>l.Id==id&&l.EndMs!=null)??throw new WebDataException("This lab is no longer there.");
    (List<Usage> Usage,List<RequestTrace> Traces,Dictionary<string,MetricPoint?> Peaks) LabData(string host,LabSessions.Lab lab)=>data.Read(host,s=>
    {
        long start=lab.StartMs/1000,end=(lab.EndMs??DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())/1000;var peaks=new Dictionary<string,MetricPoint?>();
        foreach(var id in new[]{"gpu.local","gpu.load","cpu.load","ram.used","gpu.temperature","gpu.power"}){var p=s.History(id,start,end);peaks[id]=p.Count==0?null:new(end,p.Average(x=>x.Average),p.Min(x=>x.Minimum),p.Max(x=>x.Maximum));}
        return(s.UsageSince(start,until:end),s.Traces(lab.StartMs,lab.EndMs??long.MaxValue),peaks);
    });
    LabStats Stats(string host,LabSessions.Lab lab){var (usage,traces,peaks)=LabData(host,lab);return LabStats.From(lab,usage,traces,peaks,labs.Prices());}
    string LabReport(string host,LabSessions.Lab lab)
    {
        var (usage,traces,peaks)=LabData(host,lab);long start=lab.StartMs/1000,end=(lab.EndMs??DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())/1000;
        var (events,counters)=data.Read(host,s=>(s.Journal(start,end),s.CounterTotals(start,end).Where(c=>c.Source=="vLLM counters").ToList()));
        // The journal keeps loads as "Kind · model · computer".
        var residency=events.Select(e=>(e,Parts:e.Title.Split(" · "))).Where(x=>x.Parts.Length>=3&&x.Parts[0] is "Loaded" or "Unloaded" or "Evicted" or "Deployment").Select(x=>new ModelResidency.Event(x.e.Time,x.Parts[^1],x.e.Model,x.Parts[0],null,null)).ToList();
        return Write($"lab-{Slug(data.Name(host))}-{DateTimeOffset.FromUnixTimeMilliseconds(lab.StartMs).ToLocalTime():yyyyMMdd-HHmm}-{Slug(lab.Name)}.md",LabSessions.Build(lab,usage,traces,peaks,residency,counters,labs.Prices()));
    }
    object LabsPage(string host)
    {
        Evals.EnsureSample();
        return new
        {
            current=labs.Current is {} c?new{c.Name,c.StartMs}:null,suites=Evals.Suites(),test,folder=Exports,
            labs=AllLabs().Where(l=>l.Lab.EndMs!=null).OrderByDescending(l=>l.Lab.StartMs).Take(40).Select(l=>{LabStats? s=null;try{s=Stats(host,l.Lab);}catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException){}
                return new{l.Lab.Id,l.Lab.Name,start=l.Lab.StartMs,end=l.Lab.EndMs,l.Mine,tokens=s?.Tokens,requests=s?.Requests,errors=s?.Errors,ttft=s?.MedianTtft,rate=s?.MedianGenRate,cost=s?.ApiCostUsd,cache=s?.CacheHitRatio,joules=s?.JoulesPerToken,peak=s?.PeakVramGiB};}),
            results=EvalResults()
        };
    }
    static List<object> EvalResults()
    {
        string folder=Path.Combine(Evals.Folder,"results");if(!Directory.Exists(folder))return [];var runs=new List<EvalRun>();
        foreach(var f in Directory.EnumerateFiles(folder,"*.json").OrderByDescending(File.GetLastWriteTimeUtc).Take(60))try{if(JsonSerializer.Deserialize<EvalRun>(File.ReadAllText(f),FleetFiles.Json) is {} run)runs.Add(run);}catch(Exception e)when(e is JsonException or IOException){}
        return runs.GroupBy(r=>(r.Suite,r.Model)).Select(g=>{var x=g.OrderByDescending(r=>r.Time).ToList();return (object)new{suite=g.Key.Suite,model=g.Key.Model,time=x[0].Time,passed=x[0].Passed,of=x[0].Answers.Count,seconds=x[0].MeanMs/1000,before=x.Count>1?(int?)x[1].Passed:null,wrong=x[0].Answers.Where(a=>!a.Passed).Select(a=>new{a.Id,a.Why})};}).ToList();
    }
    /// <summary>Keeps what a test was last run with, so the Automation Hub can run it again with one press.</summary>
    void Choose(string kind,string model,string suite)
    {
        if(test is {Running:true})throw new WebDataException("A test is already running.");
        if(model.Length is 0 or >300)throw new WebDataException("Choose a model.");
        if(kind=="evals"&&!Evals.Suites().Contains(suite))throw new WebDataException("Choose a set of questions.");
        if(kind=="sweep")choices.SweepModel=model;else{choices.EvalsModel=model;choices.EvalsSuite=suite;}Save();
    }
    /// <summary>Runs a test and gives back its result in one line. The Tests page follows the steps.</summary>
    async Task<string> Test(string kind,string model,string suite,CancellationToken closing)
    {
        if(test is {Running:true})throw new WebDataException("A test is already running.");
        if(model=="")throw new WebDataException("Choose a model on the Tests page once.");
        string url=LocalAssistant.Endpoint(data.Settings.OllamaUrl).ToString().TrimEnd('/');
        testing=CancellationTokenSource.CreateLinkedTokenSource(closing);var ct=testing.Token;test=new(kind,model,true,"Starting",null,null,null,null);
        void Step(string text){if(test is {} t)test=t with{Progress=text};}
        try
        {
            if(kind=="sweep")
            {
                SweepResult result;
                if(Demo){var points=new List<SweepPoint>();foreach(var (n,rate,p95) in new[]{(1,62.0,1900.0),(2,118,2000),(4,201,2300),(8,209,5100)}){Step($"Testing {n} at once");await Task.Delay(700,ct);points.Add(new(n,8,0,p95*.8,p95,rate,rate/128));}result=new(model,DateTimeOffset.Now,points,LoadSweep.Knee(points));}
                else result=await LoadSweep.Run(local,url,model,LoadSweep.Levels,8,128,Step,ct);
                test=test! with{Running=false,Sweep=result,Progress=LoadSweep.Verdict(result),Report=Path.GetFileName(Write($"sweep-{Slug(model)}-{DateTime.Now:yyyyMMdd-HHmmss}.md",LoadSweep.Markdown(result)))};
            }
            else
            {
                if(!Evals.Suites().Contains(suite))throw new WebDataException("Choose a set of questions.");
                var cases=Evals.Parse(File.ReadAllText(Path.Combine(Evals.Folder,suite+".jsonl")));EvalRun run;
                if(Demo){var answers=new List<EvalAnswer>();foreach(var c in cases){Step($"Question {answers.Count+1} of {cases.Count}");await Task.Delay(400,ct);answers.Add(new(c.Id,true,"","",21,940));}run=new(suite,model,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),answers);}
                else run=await Evals.Run(local,url,model,suite,cases,256,Step,ct);
                var before=Evals.Previous(run);Evals.Save(run);
                test=test! with{Running=false,Progress=$"{run.Passed} of {run.Answers.Count} right",Evals=new{run.Passed,of=run.Answers.Count,before=before?.Passed},Report=Path.GetFileName(Write($"evals-{Slug(suite)}-{Slug(model)}-{DateTime.Now:yyyyMMdd-HHmmss}.md",Evals.Markdown(run,before)))};
            }
        return $"{model}: {test!.Progress.TrimEnd('.')}";
        }
        catch(OperationCanceledException){test=test! with{Running=false,Error="Stopped"};throw new WebDataException("Stopped");}
        catch(Exception e){Paths.Log("web-test",e);test=test! with{Running=false,Error=e is WebDataException or InvalidDataException?e.Message:"The test could not finish. Check that Ollama runs and has this model."};throw new WebDataException(test.Error!);}
    }
    object Report(string file)
    {
        if(file==""||file!=Path.GetFileName(file)||file.Contains("..",StringComparison.Ordinal))throw new InvalidDataException("Unknown report");
        string path=Path.Combine(Exports,file);if(!File.Exists(path))throw new WebDataException("This report is no longer there.");
        return new{file,text=File.ReadAllText(path)};
    }
    static void OpenPage(string url)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});
    static void OpenFolder(string folder)
    {
        if(OperatingSystem.IsWindows())System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe"){ArgumentList={folder},UseShellExecute=false});
        else throw new WebDataException("The files are in "+folder);
    }

    // ---------- jobs ----------
    List<JobInfo> Jobs()
    {
        const string always="Working all the time",safe="Looking after your data",tidy="Tidying up",self="The app itself",hand="You start these";var never=new JobSchedule("never");var s=data.Settings;var list=new List<JobInfo>();
        Task<string> Nothing(CancellationToken _)=>throw new WebDataException(data.Locked??"Start this one with its button on the page.");
        list.Add(new("readings",always,"Read the sensors",Owner?"Hardware, models, agents and logs, every few seconds. A reader that fails tries again by itself.":data.Mode=="hub"?"Done by the service on each computer.":"Done by your current AI Pulse, every two seconds.",never,Nothing){Always=true,Late=Owner?0:120,Parts=Readers,RunBy=()=>
        {
            var parts=Readers();if(parts.Count==0)return null;var bad=parts.Where(p=>!p.Ok).ToList();long at=data.View(data.DefaultHost).Snapshot.SampledAt;
            return new(at,bad.Count==0,bad.Count==0?parts.Count==1?"Working":$"All {parts.Count} are working":string.Join(", ",bad.Take(2).Select(p=>p.Name))+(bad.Count>2?$" and {bad.Count-2} more":"")+(bad.Count==1?" has stopped":" have stopped"),0);
        },Runs=Owner?"restart":null,Button="Restart"});
        list.Add(new("alert-rules",always,"Check the alert rules","Every rule is checked with each new reading. AI Pulse only tells you, it never stops a model.",never,CheckRules){Always=true,Check=true,Button="Check now",RunBy=()=>
        {
            if(data.DefaultHost=="")return null;var view=data.View(data.DefaultHost);return new(view.Snapshot.SampledAt,view.Fresh,view.Fresh?"Working":"No new readings to check",0);
        }});
        list.Add(DeepSensorsJob());
        list.AddRange(Collectors());
        bool hub=data is HubSource;
        if(Owner&&hub)
        {
            var client=data.Hub!;
            list.Add(new("backup",safe,"Back up the history","The hub copies the history of every computer by itself each day. This makes a copy now as well.",new("day",0,120),async ct=>{try{var done=await HubBackups.Run(client,ct);return $"Worked, {done.Hosts.Count} computer{(done.Hosts.Count==1?"":"s")}";}catch(InvalidDataException e){throw new WebDataException(e.Message);}catch(HttpRequestException){throw new WebDataException("The hub didn't answer.");}}){OnByDefault=true});
            list.Add(new("hub-clean",tidy,"Clean up old readings and log lines","The hub does this for every computer, by the times in its settings.",new("hour"),Nothing){RunBy=()=>data.View(data.DefaultHost) is {Fresh:true} v?new(v.Snapshot.SampledAt,true,"The hub is working",0):null});
        }
        else if(Owner)
        {
            list.Add(new("backup",safe,"Back up the history",$"Checks each copy. Keeps {s.BackupPolicy.DailyCopies} daily and {s.BackupPolicy.WeeklyCopies} weekly.",new("day",0,120),ct=>Task.Run(()=>
            {
                string file=data.Read(data.DefaultHost,x=>x.Backup(BackupFolder,data.Settings.BackupPolicy,ct));Storage.VerifyBackup(file);data.Settings.LastBackup=DateTimeOffset.UtcNow.ToString("O");data.Settings.LastBackupError=null;if(!Demo)Paths.Save(data.Settings);
                return "Worked, "+DiskScanner.Bytes(new FileInfo(file).Length);
            },ct)){OnByDefault=true});
            list.Add(new("clean",tidy,"Clean up old readings and log lines",$"Details after 7 days, summaries after {s.RetentionDays} days, log lines after {s.LogRetentionDays} days.",new("hour"),ct=>Task.Run(()=>{foreach(var h in data.Hosts)data.Read(h.Id,x=>{x.Retain(J.Now);return 0;});return "Worked";},ct)){OnByDefault=true});
        }
        else
        {
            JobRun? Backed()=>data.Mode=="hub"?HubBackup():data.Settings.LastBackupError is {Length:>0} error?new(0,false,error,0):DateTimeOffset.TryParse(data.Settings.LastBackup,out var at)?new(at.ToUnixTimeSeconds(),true,"Worked",0):null;
            list.Add(new("old-backup",safe,"Back up the history",data.Mode=="hub"?"Done by the hub for every computer.":$"Done by your current AI Pulse every day while it is open. Copy now makes an extra copy here. Keeps {s.BackupPolicy.DailyCopies} daily and {s.BackupPolicy.WeeklyCopies} weekly.",new("day",0,0),Nothing){RunBy=Backed,Late=26*3600,Runs="backup",Button="Copy now"});
            list.Add(new("backup",safe,"Make an extra copy now","Copies this computer's history into the new app's own folder and checks it. It changes nothing in your current AI Pulse.",never,ct=>Task.Run(()=>
            {
                string file=data.Read(data.DefaultHost,x=>x.Backup(BackupFolder,new BackupPolicy(1,0,512),ct));Storage.VerifyBackup(file);return "Worked, "+DiskScanner.Bytes(new FileInfo(file).Length);
            },ct)));
            list.Add(new("old-clean",tidy,"Clean up old readings and log lines",$"Done by your current AI Pulse every hour while it is open. Details after 7 days, summaries after {s.RetentionDays} days, log lines after {s.LogRetentionDays} days.",new("hour"),Nothing){RunBy=Cleaned,Late=3*3600});
            if(data.Mode=="hub"&&s.HubCopyFolder is {Length:>0})list.Add(new("hub-copy",safe,"Copy the hub's backups to a second folder","Done by your current AI Pulse while it is open.",new("day",0,0),Nothing){Late=26*3600,RunBy=()=>data.Settings.HubCopyError is {Length:>0} error?new(0,false,error,0):DateTimeOffset.TryParse(data.Settings.LastHubCopy,out var at)?new(at.ToUnixTimeSeconds(),true,"Worked",0):null});
        }
        if(Owner&&!hub)list.Add(new("shrink",hand,"Shrink old copies","Packs copies from older versions, compares each with the original, and only then removes the original. Newer copies are packed already.",never,ct=>Task.Run(()=>
        {
            var (before,after,converted)=data.Read(data.DefaultHost,x=>x.OptimizeStoredBackups(BackupFolder,data.Settings.BackupPolicy));
            return converted==0?"Nothing to shrink":$"Worked, {converted} cop{(converted==1?"y":"ies")}, {DiskScanner.Bytes(Math.Max(0,before-after))} smaller";
        },ct)){Hold=true,Button="Shrink"});
        list.Add(new("second",safe,"Copy backups to a second place","Protects you if the first drive fails. Set the folder below.",new("day",0,180),ct=>Task.Run(()=>
        {
            if(choices.CopyFolder=="")throw new WebDataException("Choose a folder for the second copy first.");
            if(Path.GetPathRoot(choices.CopyFolder) is {Length:>0} drive&&!Directory.Exists(drive))throw new WebDataException($"{drive} is not connected");
            if(Owner&&hub){Directory.CreateDirectory(choices.CopyFolder);int copied=HubBackups.Copy(data.Hub!,choices.CopyFolder,ct).GetAwaiter().GetResult();return copied==0?"Already there":$"Worked, {copied} new cop{(copied==1?"y":"ies")}";}
            var newest=Storage.BackupFiles(BackupFolder).FirstOrDefault()??throw new WebDataException("There is no backup to copy yet.");Directory.CreateDirectory(choices.CopyFolder);
            string to=Path.Combine(choices.CopyFolder,Path.GetFileName(newest.File));if(File.Exists(to)&&File.Exists(to+".sha256"))return "Already there";
            File.Copy(newest.File,to+".part",true);File.Move(to+".part",to,true);File.Copy(newest.File+".sha256",to+".sha256",true);Storage.VerifyBackup(to);Storage.PruneBackups(choices.CopyFolder,data.Settings.BackupPolicy);return "Worked, "+DiskScanner.Bytes(newest.Bytes);
        },ct)));
        list.Add(new("restore-test",safe,"Test that a copy can be put back","Opens the newest copy in a separate folder and reads it. Your history is not touched.",new("month",0,240),ct=>Task.Run<string>(()=>
        {
            // With a hub, the copies in the second folder are the ones this computer can open.
            List<BackupEntry> Copies()=>Owner&&hub?!Directory.Exists(choices.CopyFolder)?[]:Directory.EnumerateDirectories(choices.CopyFolder).SelectMany(Storage.BackupFiles).OrderByDescending(b=>b.At).ToList():Storage.BackupFiles(BackupFolder);
            var newest=Copies().FirstOrDefault();
            // On the first start both jobs are due at once, and the backup needs a moment.
            for(int wait=0;newest==null&&Owner&&!hub&&wait<120&&!ct.WaitHandle.WaitOne(1000);wait++)newest=Copies().FirstOrDefault();
            if(newest==null)throw new WebDataException(Owner&&hub?"Set a folder for the second copy first. The test opens the newest copy there.":"There is no copy to test yet. Make an extra copy first.");
            string test=Path.Combine(Paths.Root,"restore-test");if(Directory.Exists(test))Directory.Delete(test,true);Directory.CreateDirectory(test);
            try
            {
                string file=Path.Combine(test,"pulse.db");Storage.RestoreClosedDatabase(newest.File,file);int found;
                using(var copy=new Storage(file))found=copy.LatestReadings().Rows.Count;
                if(found==0)throw new WebDataException("The copy opened, but it holds no readings.");
                return $"Worked, the copy from {newest.At.ToLocalTime():MMM d} can be used";
            }
            finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();try{Directory.Delete(test,true);}catch(IOException){}}
        },ct)){OnByDefault=Owner,Button="Test now"});
        list.Add(new("leftovers",tidy,"Clean up test answers and leftovers","Keeps the newest 20 answers of your question sets, alert files for 12 months and damaged settings for 30 days. Files wait 7 days on hold first.",new("week",0,190),ct=>Task.FromResult(JobHub.CleanLeftovers(Paths.Root,DateTime.UtcNow))){NeedsApproval=true,Preview=()=>JobHub.LookAtLeftovers(Paths.Root,DateTime.UtcNow)});
        list.Add(new("sizes",tidy,"Measure what AI Pulse itself uses","So you see early when something grows.",new("week",0,200),ct=>Task.Run(()=>
        {
            var parts=new DirectoryInfo(Paths.Root).EnumerateFileSystemInfos().Select(e=>(e.Name,Size:e is FileInfo f?f.Length:e is DirectoryInfo d?d.EnumerateFiles("*",SearchOption.AllDirectories).Sum(x=>x.Length):0)).OrderByDescending(x=>x.Size).ToList();
            return $"{DiskScanner.Bytes(parts.Sum(p=>p.Size))} in all, most in {parts.FirstOrDefault().Name}";
        },ct)){OnByDefault=true,Button="Measure"});
        list.Add(new("reports",tidy,"Clean up old reports","Moves reports and exports older than the limit to a hold folder, and deletes them after 7 more days.",new("week",0,180),ct=>Task.FromResult(JobHub.CleanReports(Exports,choices.ReportDays,DateTime.UtcNow))){NeedsApproval=true,Preview=()=>JobHub.LookAtReports(Exports,choices.ReportDays,DateTime.UtcNow)});
        list.Add(new("update",self,"Look for a new version","Asks GitHub for the newest release. It installs nothing. Command Center updates the app.",new("day",0,240),async ct=>
        {
            if(Demo)return $"Version {WebMode.Version} is the newest (demo)";
            using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(20)};http.DefaultRequestHeaders.UserAgent.ParseAdd("ai-pulse");
            return await UpdateCheck.Ask(http,WebMode.Version,choices.Previews,ct);
        }){Button="Check"});
        list.Add(new("sweep",hand,"Test how many requests a model can take",choices.SweepModel==""?"Sends more and more requests together. The GPU is busy for about a minute.":$"Runs again with {choices.SweepModel}. The GPU is busy for about a minute.",never,ct=>Test("sweep",choices.SweepModel,"",ct)){Opens=()=>choices.SweepModel==""?"tests":null});
        list.Add(new("evals",hand,"Test if the answers stayed good",choices.EvalsModel==""?"Asks your own questions and compares the answers with the ones you expect.":$"Asks {choices.EvalsSuite} again with {choices.EvalsModel}.",never,ct=>Test("evals",choices.EvalsModel,choices.EvalsSuite,ct)){Opens=()=>choices.EvalsModel==""?"tests":null});
        if(Owner&&Server==null)list.Add(new("restore",hand,"Put a copy back","You choose the copy. The current history is saved first, then AI Pulse restarts.",never,Nothing){Button="Choose",Opens=()=>"copies"});
        list.Add(new("restart",hand,"Restart AI Pulse","This window reloads after a few seconds.",never,Nothing){Button="Restart"});
        list.Add(new("reset",hand,"Reset the pages","Forgets your boards, AI choice and folders on this page. Your history, rules and backups stay as they are.",never,_=>
        {
            choices.Ai=new();choices.Boards=null;choices.CopyFolder="";choices.ReportDays=90;choices.Prometheus="";Save();return Task.FromResult("Done");
        }){Hold=true,Button="Reset"});
        return list;
    }
    static readonly Dictionary<string,string> ReaderNames=new(StringComparer.Ordinal){["collector"]="Hardware",["windows-sensors"]="Windows sensors",["ollama-gateway"]="Ollama gateway",["otlp-receiver"]="Telemetry from tools",["relay-poll"]="Ollama relay",["model-discovery"]="Loaded models",["vllm-metrics"]="vLLM servers",["gpu-details"]="GPU details",
        ["ollama-server-log"]="Ollama log",["agent-import"]="Agent sessions",["log-collector"]="Logs",["watchdog"]="Check on the readers",["maintenance"]="Upkeep"};
    /// <summary>Every reader with its last reading. Another AI Pulse on this computer keeps its readers to itself, so its newest reading and its token sources are shown.</summary>
    List<JobPart> Readers()
    {
        if(data.DefaultHost=="")return [];     // a new server, before its first computer
        var view=data.View(data.DefaultHost);var s=view.Snapshot;
        if(s.Collectors.Count>0)return s.Collectors.Select(c=>new JobPart(ReaderNames.GetValueOrDefault(c.Name,c.Name),c.LastCompleted,c.LastError==null&&J.Now<=c.NextAttempt+60,c.LastError==null?J.Now<=c.NextAttempt+60?"":"No answer":"Failed, tries again")).ToList();
        var parts=new List<JobPart>{new("Hardware",s.SampledAt,view.Fresh&&data.Note=="",view.Fresh&&data.Note==""?"":"Your current AI Pulse is closed")};
        try
        {
            foreach(var source in data.Read(data.DefaultHost,x=>x.SourceStates()))
                if(MainWindow.Classify(source,J.Now) is var state&&state!=MainWindow.Health.Unavailable)parts.Add(new(source.Source,source.LastObserved,state!=MainWindow.Health.Broken&&(state!=MainWindow.Health.Stale||data.Note!=""),source.State));
        }
        catch(Microsoft.Data.Sqlite.SqliteException e){Paths.Log("web-readers",e);}
        return parts;
    }
    /// <summary>The other AI Pulse writes no date when it cleans up. Its oldest detailed reading is seven days older than its last clean-up.</summary>
    JobRun? Cleaned()
    {
        long oldest;try{oldest=data.Read(data.DefaultHost,x=>x.OldestDetail());}catch(Microsoft.Data.Sqlite.SqliteException){return null;}
        if(oldest==0)return null;long at=oldest+7*86400;
        return at>=J.Now?new(0,true,"Nothing is old enough yet",0):new(at,true,"Worked",0);
    }
    (long At,JobRun? Run) hubBackup;
    JobRun? HubBackup()
    {
        if(data is not HubSource hub)return null;
        if(J.Now-hubBackup.At>60)
        {
            hubBackup=(J.Now,hubBackup.Run);
            _=Task.Run(async()=>{try{var view=await HubBackups.View(hub.Client);var bad=view.Hosts.FirstOrDefault(h=>h.Error is {Length:>0});hubBackup=(J.Now,view.Hosts.Count==0?null:new(view.Hosts.Min(h=>h.LastBackup),bad==null,bad==null?$"Worked, {view.Hosts.Sum(h=>h.Files.Count)} copies for {view.Hosts.Count} computers":"Failed for "+bad.Name,0));}catch(Exception e){Paths.Log("web-hub-backups",e);}});
        }
        return hubBackup.Run;
    }
    object Backups()=>Storage.BackupFiles(BackupFolder).Select(b=>new{file=Path.GetFileName(b.File),b.Bytes,at=new DateTimeOffset(b.At,TimeSpan.Zero).ToUnixTimeSeconds()}).ToList();
    void Restart()
    {
        // On a server the container starts the program again.
        if(Server!=null){StopRequested?.Invoke();return;}
        var start=new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
        // Run through "dotnet AiPulse.dll", the program itself is the first argument.
        if(Path.GetFileNameWithoutExtension(Environment.ProcessPath)=="dotnet")start.ArgumentList.Add(typeof(WebApi).Assembly.Location);
        var given=Program.Arguments.ToList();int after=given.IndexOf("--after");if(after>=0)given.RemoveRange(after,2);
        foreach(var a in given)start.ArgumentList.Add(a);
        if(given.Count==0&&(Demo||!Owner||Paths.Root!=Path.GetFullPath(Paths.DefaultRoot)))start.ArgumentList.Add(Demo?"--demo":"--web");
        start.ArgumentList.Add("--after");start.ArgumentList.Add(Environment.ProcessId.ToString());
        System.Diagnostics.Process.Start(start);StopRequested?.Invoke();
    }
    /// <summary>One Ollama server per line, written as "Name | address".</summary>
    internal static List<Endpoint> Servers(string text)
    {
        var list=new List<Endpoint>();
        foreach(var line in text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var parts=line.Split('|',2,StringSplitOptions.TrimEntries);if(parts.Length!=2||parts[0]=="")throw new InvalidDataException("Write each server as Name | address, for example mini-server | http://192.0.2.10:11434.");
            if(parts[0]=="This PC"||list.Any(e=>e.Name==parts[0]))throw new InvalidDataException("Give each server its own name.");list.Add(new(parts[0],Ollama.Validate(parts[1])));
        }
        return list;
    }
    void Configure(JsonElement change)
    {
        var s=data.Settings;
        foreach(var p in change.EnumerateObject())switch(p.Name)
        {
            case "retentionDays":s.RetentionDays=Math.Clamp(p.Value.GetInt32(),7,365);break;
            case "logRetentionDays":s.LogRetentionDays=Math.Clamp(p.Value.GetInt32(),1,365);break;
            case "collectLogs":s.CollectLogs=p.Value.GetBoolean();break;
            case "readAgentUsage":s.ReadAgentUsage=p.Value.GetBoolean();break;
            case "enableGateway":s.EnableGateway=p.Value.GetBoolean();break;
            case "dailyTokenBudget":s.DailyTokenBudget=Math.Clamp(p.Value.GetInt64(),0,1_000_000_000_000);break;
            case "dailyCostBudgetUsd":s.DailyCostBudgetUsd=Math.Clamp(p.Value.GetDouble(),0,100_000);break;
            case "temperatureWarning":s.TemperatureWarning=Math.Clamp(p.Value.GetDouble(),40,120);break;
            case "ollamaUrl":s.OllamaUrl=Ollama.Validate(p.Value.GetString()??"");break;
            case "startAtLogin":s.StartAtLogin=p.Value.GetBoolean();if(!Demo)Startup.Configure(s.StartAtLogin);break;
            case "remoteEndpoints":s.RemoteEndpoints=Servers(p.Value.GetString()??"");break;
            case "vllmEndpoints":s.VllmEndpoints=(p.Value.GetString()??"").Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(Ollama.Validate).Distinct().ToList();break;
            case "gatewayPort":s.GatewayPort=Math.Clamp(p.Value.GetInt32(),1024,65535);break;
            case "backupDailyCopies":s.BackupDailyCopies=Math.Clamp(p.Value.GetInt32(),1,14);break;
            case "backupWeeklyCopies":s.BackupWeeklyCopies=Math.Clamp(p.Value.GetInt32(),0,12);break;
            case "backupBudgetMiB":s.BackupBudgetMiB=Math.Clamp(p.Value.GetInt32(),64,1_000_000);s.BackupBudgetMiB=s.BackupPolicy.BudgetMiB;break;
            case "usageRoots":s.UsageRoots=Folders(p.Value.GetString()??"");break;
            case "backupFolder":if(!Demo)s.BackupDirectory=BackupPlace(p.Value.GetString()??"");break;
            case "requestSensorsAtLaunch":s.RequestSensorsAtLaunch=p.Value.GetBoolean();break;
            case "explainCriticalIncidents":s.ExplainCriticalIncidents=p.Value.GetBoolean();break;
            default:throw new InvalidDataException("Unknown setting");
        }
        if(!Demo)Paths.Save(s);cache.Clear();
    }

    // ---------- old and new, side by side ----------
    /// <summary>The figures the current AI Pulse shows, computed with its own rules and read from its own data, with where to find each one.</summary>
    object Compare(string host)
    {
        var view=data.View(host);var v=Values(view);long now=J.Now,day=Budgets.StartOfLocalDay(DateTimeOffset.Now);var rows=new List<object>();
        void Row(string page,string label,string value,string here)=>rows.Add(new{page,label,value,here});
        static string F(double? x,string unit,int digits=1)=>x is double d?d.ToString(digits==0?"0":"0.0")+unit:"–";
        Row("Overview","GPU load",F(Pick(v,"gpu.load","gpu.engine"),"%",0),"Overview, GPU");Row("Overview","GPU temperature",F(Pick(v,"gpu.temperature")," °C",0),"Overview, Temperature");
        Row("Overview","GPU memory used",F(Pick(v,"gpu.local")," GiB")+" of "+F(Pick(v,"gpu.local.total")," GiB"),"Overview, GPU memory");Row("Overview","CPU load",F(Pick(v,"cpu.load"),"%",0),"Overview, CPU");
        Row("Overview","Memory used",F(Pick(v,"ram.used")," GiB")+" of "+F(Pick(v,"ram.total")," GiB"),"Overview, Memory");
        Row("Models","Loaded models",view.Snapshot.Models.Count.ToString(),"Models, Loaded now");Row("Models","Installed models",view.Snapshot.Installed.Count.ToString(),"Models, On this computer");
        try
        {
            data.Read(host,s=>
            {
                var t=s.CompactActivity(day,now);var sum=TokenSummary.From(s.TokenBreakdown(day),s.CounterTotals(day,now));
                Row("Token","Local model tokens today",sum.LocalRequests is {} l?J.Count(l):"–","Usage, Today, Local models");Row("Token","Agent and tool tokens today",sum.ToolRequests is {} a?J.Count(a):"–","Usage, Today, Agents and tools");Row("Token","vLLM counters today",sum.VllmCounters is {} c?J.Count(c):"–","Usage, Today, Server counters");
                Row("Token","Claude Code cost today","$"+s.ClaudeCostSince(day).ToString("0.00"),"Usage, Today, Claude Code cost");Row("Compact window","Active agents",t.ActiveAgents.ToString(),"Agents");Row("Compact window","Agents started today",s.AgentSpawns(day,now).Sum(x=>x.Count).ToString(),"Agents");
                Row("Agents","Sessions in 24 hours",s.Sessions(start:now-86400,end:now).Count.ToString(),"Agents, Sessions");Row("Models","Requests in 24 hours",s.Traces((now-86400)*1000).Count(t=>t.Outcome!="Agent run").ToString("N0"),"Models, Speed by model");
                Row("History","Token coverage",MainWindow.CoverageSummary(s.SourceStates().Select(x=>MainWindow.Classify(x,now))),"Usage, Is everything counted?");return 0;
            });
        }
        catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException){Row("Token","Tokens, sessions and requests",e is WebDataException?e.Message:"Not readable just now","");}
        var alerting=data.Alerting(CancellationToken.None).GetAwaiter().GetResult();
        Row("Alerts","Rules",alerting==null?"–":alerting.Rules.Count.ToString(),"Alerts, Rules");Row("Alerts","Open alerts",alerting==null?"–":alerting.Incidents.Count(i=>i.End==0).ToString(),"Alerts, Open now");
        return new{at=now,host=data.Name(host),rows,data.Mode};
    }
}
