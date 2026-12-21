using Xunit;

namespace AiPulse.Tests;

public sealed class OperationsTests : IDisposable
{
    readonly string dir=Path.Combine(Path.GetTempPath(),"pulse4-"+Guid.NewGuid().ToString("N"));
    Storage Db(string name)=>new(Path.Combine(dir,name+".db"),replication:true);
    public void Dispose(){if(Directory.Exists(dir))Directory.Delete(dir,true);}

    [Fact]
    public void SlightFilesystemClockSkewKeepsObservedSessionInCurrentWindow()
    {
        using var db=Db("heartbeat");
        var folder=Directory.CreateDirectory(Path.Combine(dir,"sessions"));
        string file=Path.Combine(folder.FullName,"rollout-now.jsonl");
        File.WriteAllText(file,"{\"type\":\"session_meta\",\"payload\":{\"id\":\"new-session\"}}\n");
        File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(5));
        new AgentUsage(db,[folder.FullName]).Poll();
        Assert.Equal(1,db.CompactActivity(J.Now-300,J.Now).ActiveAgents);
    }

    [Fact]
    public void QuietAndDisabledSourcesDoNotProduceOutages()
    {
        long now=J.Now;
        Assert.Equal(MainWindow.Health.Waiting,MainWindow.Classify(new("Codex","No recent records","",now,now-7200),now));
        Assert.Equal(MainWindow.Health.Unavailable,MainWindow.Classify(new("Claude Code","Not configured","",now-3600,0),now));
        Assert.Equal(MainWindow.Health.Waiting,MainWindow.Classify(new("Ollama coverage","Idle","",now,0),now));
        Assert.Equal(MainWindow.Health.Stale,MainWindow.Classify(new("Ollama coverage","Gaps","",now,now),now));
        Assert.Equal(MainWindow.Health.Stale,MainWindow.Classify(new("Ollama coverage","Idle","",now-300,0),now));
    }

    [Fact]
    public void ScopeUsesTraceIdentityTimeAndModelAcrossViews()
    {
        using var db=Db("scope");
        long t=J.Now-100;
        void Add(string id,string agent,string model,long time)
        {
            db.PutUsage(new(id,"Ollama",model,"",time,12,8,0,0,0,null,null,"Completed"));
            db.PutTrace(new(id,"Ollama",model,agent,"run",time*1000,time*1000+12,null,null,null,null,12,8,200,"Completed"));
        }
        Add("one","coder","alpha",t);
        Add("two","coder","alpha",t+10);
        Add("three","writer","alpha",t);
        Add("four","coder","beta",t);
        Assert.Equal(20,Assert.Single(db.TokenBreakdown(t,t+5,"alpha","coder")).Total);
        Assert.Equal(12,db.ReadHistoryPage(t,t+5,default,"alpha","coder").Input);
        Assert.Equal(36,db.ReadHistoryPage(t,t+5,default).Input);
        Assert.Equal("one",Assert.Single(db.UsageSince(t,"Ollama",5,t+5,"alpha","coder")).Id);
        Assert.Contains("coder",db.FilterValues(false));
        Assert.Contains("alpha",db.FilterValues(true));
        db.ExportUsage(Path.Combine(dir,"tokens.csv"),t,t+5,"alpha","coder");
        Assert.Equal(2,File.ReadAllLines(Path.Combine(dir,"tokens.csv")).Length);
    }

    [Fact]
    public void EventsSurviveOfflineReplayAndBaseline()
    {
        using var sender=Db("sender");using var hub=Db("hub");using var client=Db("client");
        long t=J.Now-5;
        sender.RecordOperation(new(t,"Deployment","alpha"));
        sender.RecordOperation(new(t,"Deployment","alpha"));
        sender.RecordOperation(new(t,"Crash","beta"));
        sender.RecordAgentSpawn("Codex","start",t);
        var events=sender.Events();
        Assert.Equal(2,events.Count(e=>e.Kind=="operation"));
        foreach(var e in events)Storage.ValidateEvent(e);
        hub.ApplyBatch("agent",events,true);hub.ApplyBatch("agent",events,true);
        var page=hub.Baseline(new());
        Assert.True(page.Complete);
        client.ApplyBatch("hub",page.Events,false);
        Assert.Equal(3,client.Journal(t,J.Now).Count);
        Assert.Equal("Deployment",Assert.Single(client.Journal(t,J.Now,"alpha")).Title);
        client.Alert("test","Memory","",true);client.Alert("test","Memory","",true);client.Alert("test","Memory","",false);
        Assert.Equal(2,client.Journal(t,J.Now).Count(e=>e.Title.Contains("Memory")));
        client.Retain(J.Now+91*86400);
        Assert.Empty(client.Journal(t,J.Now));
    }

    [Fact]
    public void RuleDoesNotRecoverOnUnknownOrBridgeAnOutage()
    {
        var r=new AlertRule("id","local","gpu.load","Above",80,10,"Dashboard",true);
        var state=new RuleState();
        Assert.Null(state.Observe(r,10,90));
        Assert.Null(state.Observe(r,40,90));
        Assert.True(state.Observe(r,50,90));
        Assert.Null(state.Observe(r,60,null));
        Assert.Null(state.Observe(r,70,90));
        Assert.False(state.Observe(r,80,80));
        Assert.Null(state.Observe(r,81,70));
        var missing=r with{Condition="Missing",Seconds=0};
        Assert.True(state.Observe(missing,83,null));
        Assert.False(state.Observe(missing,84,0));
        Assert.True(state.Observe(r with{Condition="Below",Seconds=0},86,20));
        Assert.Equal(120,MonitorService.RetryDelay(8,8));
        Assert.Equal(8,MonitorService.RetryDelay(8,0));
    }

    [Fact]
    public void ResidencyDistinguishesDisconnectReplacementAndUnload()
    {
        var history=new ModelResidency();
        var m=new ModelInfo("runtime","alpha","Loaded",1,1,"",4096,"one");
        Dictionary<string,string> status=new(){{"runtime","Connected"}};
        long now=J.Now;
        history.Observe([],status,now);
        history.Observe([m],status,now+1);
        history.Observe([],new Dictionary<string,string>{{"runtime","Unavailable"}},now+2);
        history.Observe([m with{Digest="two"}],status,now+3);
        history.Observe([],status,now+4);
        Assert.Equal(new[]{"Loaded","Deployment","Unloaded"},history.Since(now).Select(e=>e.Kind));
    }
}
