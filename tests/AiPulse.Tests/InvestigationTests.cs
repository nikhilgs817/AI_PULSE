using System.Text.Json;
using System.Text.Json.Nodes;
using Google.Protobuf;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Resource.V1;
using Xunit;

namespace AiPulse.Tests;

public sealed class InvestigationTests : IDisposable
{
    readonly string dir=Path.Combine(Path.GetTempPath(),"pulse5-"+Guid.NewGuid().ToString("N"));
    Storage Db(string name,bool replication=true)=>new(Path.Combine(dir,name+".db"),replication:replication);
    public void Dispose(){if(Directory.Exists(dir))Directory.Delete(dir,true);}
    static readonly string TraceId=new('A',32);

    // Thirty quiet minutes with a three-minute GPU burst, one minute per sample.
    static long Burst(Storage db,double quiet=10,double busy=95)
    {
        long start=J.Now/60*60-1800;
        for(int i=0;i<30;i++)db.Sample(start+i*60,[new("gpu.load","GPU","GPU","%",i is >=15 and <18?busy:quiet,"t"),new("cpu.load","CPU","CPU","%",20,"t")]);
        return start+15*60;
    }

    [Fact]
    public void SpikeIsFoundAndSteadyLoadIsNot()
    {
        using var db=Db("spike");long at=Burst(db);
        var result=db.Investigate(new(at-900,at+900,at+60));
        var spike=Assert.Single(result.Spikes);
        Assert.Equal(("gpu.load",at,at+180,95d,10d),(spike.Metric,spike.Start,spike.End,spike.Value,spike.Baseline));
        Assert.Equal(spike,result.Focus);
        MetricPoint[] steady=Enumerable.Range(0,30).Select(i=>new MetricPoint(i*60,97+i%2,97,99)).ToArray();
        Assert.Empty(SpikeFinder.Find("gpu.load","GPU","%",steady,20,60));
        Assert.Empty(SpikeFinder.Find("gpu.load","GPU","%",steady[..3],20,60));
    }

    [Fact]
    public void ModelLoadOnAnIntegratedGpuIsASharedMemorySpike()
    {
        using var db=Db("shared");long start=J.Now/60*60-1800;
        for(int i=0;i<30;i++)db.Sample(start+i*60,[new("gpu.local","GPU","GPU","GiB",1.5,"t"),new("gpu.shared","GPU","GPU","GiB",i is >=15 and <18?9:2,"t")]);
        var spike=Assert.Single(db.Investigate(new(start,start+1800)).Spikes);
        Assert.Equal(("gpu.shared","GPU shared memory",9d),(spike.Metric,spike.Label,spike.Value));
    }

    [Fact]
    public async Task ServiceDatabaseWorksWhileItsIntegrityIsChecked()
    {
        string file=Path.Combine(dir,"deferred.db");
        using(var db=new Storage(file,durable:true))
            for(int i=0;i<400;i++)db.PutUsage(new("id-"+i,"Ollama","m-"+new string('x',400),"s",J.Now,1,1,0,0,0,null,null,"Completed"));
        long limit=Storage.DeferredCheckBytes;Storage.DeferredCheckBytes=0;
        try
        {
            using(var healthy=new Storage(file,durable:true))
            {
                Assert.Equal(400,healthy.Totals(0).Input);
                await healthy.IntegrityChecked;
                Assert.Equal(400,healthy.Totals(0).Input);
            }
            // Damage a page in the middle: the open succeeds, then the check stops all use of the file.
            using(var stream=File.OpenWrite(file)){stream.Position=stream.Length/4096/2*4096;stream.Write(Enumerable.Repeat((byte)0xEE,4096).ToArray());}
            using var broken=new Storage(file,durable:true);
            await broken.IntegrityChecked;
            Assert.Throws<InvalidDataException>(()=>broken.PutUsage(new("new","Ollama","m","s",J.Now,1,1,0,0,0,null,null,"Completed")));
            // A desktop database is still checked before it opens, so recovery can be offered.
            Assert.ThrowsAny<Exception>(()=>new Storage(file));
        }
        finally{Storage.DeferredCheckBytes=limit;}
    }

    [Fact]
    public async Task DashboardOpensALargeCacheBeforeItsCheckEnds()
    {
        string file=Path.Combine(dir,"cache.db");
        using(var db=new Storage(file))
            for(int i=0;i<400;i++)db.PutUsage(new("id-"+i,"Ollama","m-"+new string('x',400),"s",J.Now,1,1,0,0,0,null,null,"Completed"));
        using(var stream=File.OpenWrite(file)){stream.Position=stream.Length/4096/2*4096;stream.Write(Enumerable.Repeat((byte)0xEE,4096).ToArray());}
        long limit=Storage.DeferredCheckBytes;Storage.DeferredCheckBytes=0;
        try
        {
            // It opens although a page is damaged, so the check did not hold it up. The check then stops writing to it.
            using var cache=new MonitorService(new(){EnableGateway=false,ReadAgentUsage=false},file,remote:true);
            await cache.Store.IntegrityChecked;
            Assert.Throws<InvalidDataException>(()=>cache.Store.PutUsage(new("new","Ollama","m","s",J.Now,1,1,0,0,0,null,null,"Completed")));
        }
        finally{Storage.DeferredCheckBytes=limit;}
    }

    [Fact]
    public void HubIsReachedOverIpv4First()=>Assert.Equal(["10.0.0.7","fe80::1","2001:db8::2"],
        FleetFiles.ConnectOrder(new[]{"fe80::1","2001:db8::2","10.0.0.7"}.Select(System.Net.IPAddress.Parse).ToArray()).Select(a=>a.ToString()));

    [Fact]
    public void OneOllamaServerOnTwoAddressesIsCountedOnce()
    {
        using var ollama=new Ollama();
        Dictionary<string,string> Seen(string expiry,string name="m")
        {
            using var doc=JsonDocument.Parse($$"""{"models":[{"name":"{{name}}","expires_at":"{{expiry}}"}]}""");return Ollama.Residency(doc.RootElement);
        }
        Assert.False(ollama.SameServer("v6",Seen("03:09:15.6513715"),Seen("03:09:16.1"))); // two servers, same model
        Assert.True(ollama.SameServer("v6",Seen("03:09:15.6513715"),Seen("03:09:15.6513715")));
        Assert.True(ollama.SameServer("v6",Seen("03:09:20.1"),Seen("03:09:21.7")));        // a request ended between the two reads
        Assert.False(ollama.SameServer("v6",Seen("03:09:20.1"),Seen("03:09:20.1","other")));
        Assert.False(ollama.SameServer("v6",[],[]));
    }

    [Fact]
    public void DataGapSplitsABurst()
    {
        var points=Enumerable.Range(0,20).Select(i=>new MetricPoint(i*60,5,5,5)).ToList();
        points.Add(new(1200,90,90,91));points.Add(new(1260,90,90,93));
        points.Add(new(9000,90,90,92));
        var found=SpikeFinder.Find("cpu.load","CPU","%",points,20,60);
        Assert.Equal(new[]{(1200L,1320L,93d),(9000L,9060L,92d)},found.Select(s=>(s.Start,s.End,s.Value)));
    }

    [Fact]
    public void AttributionUsesTheUnionOfOverlappingRequestTimes()
    {
        using var db=Db("attribution");long at=Burst(db);
        void Call(string id,string model,string agent,long from,long to,int status=200)=>
            db.PutTrace(new(id,"Ollama",model,agent,"run",from*1000,to*1000,null,null,null,null,100,50,status,status==200?"Completed":"Error"));
        Call("one","big","coder",at,at+100);
        Call("two","big","coder",at+50,at+150);          // parallel: must not add up to 200 s
        Call("three","small","writer",at-60,at+30,500);  // only 30 s inside the spike
        Call("early","big","coder",at-600,at-500);       // outside the spike
        db.PutUsage(new("one","Ollama","big","",at+100,100,50,0,0,0,100000,null,"Completed")); // same request as its trace
        db.PutUsage(new("tool","Codex","gpt","s",at+20,7,3,0,0,0,null,null,"Reported"));
        var result=db.Investigate(new(at-900,at+900,at+60));
        var big=result.Workloads[0];
        Assert.Equal(("big","coder",2,150d,200L,100L),(big.Model,big.Agent,big.Requests,big.BusySeconds,big.Input,big.Output));
        Assert.Equal(150d/180,big.Overlap,3);
        var small=result.Workloads[1];
        Assert.Equal(("small",1,1,30d),(small.Model,small.Requests,small.Failed,small.BusySeconds));
        Assert.Equal(("gpt",0d,10L),(result.Workloads[2].Model,result.Workloads[2].BusySeconds,result.Workloads[2].Input+result.Workloads[2].Output));
        Assert.Contains(result.Findings,f=>f.StartsWith("Most likely workload: big for coder"));
        Assert.Equal("small",Assert.Single(db.Investigate(new(at-900,at+900,at+60,Agent:"writer")).Workloads).Model);
    }

    [Fact]
    public void FindingsAdmitWhenNothingExplainsTheSpike()
    {
        using var db=Db("unexplained");long at=Burst(db);
        var findings=db.Investigate(new(at-900,at+900,at)).Findings;
        Assert.Contains(findings,f=>f.StartsWith("No recorded model request overlapped the spike"));
        Assert.DoesNotContain(findings,f=>f.Contains("likely"));
        Assert.Contains(db.Investigate(new(at-86400,at-80000)).Findings,f=>f.StartsWith("No hardware samples"));
        Assert.Throws<InvalidDataException>(()=>db.Investigate(new(at,at)));
        Assert.Throws<InvalidDataException>(()=>db.Investigate(new(at-40*86400,at)));
    }

    [Fact]
    public void ModelAndAppConsumptionIsAttributedLater()
    {
        using var db=Db("resources");long t=J.Now/60*60-600;
        var readings=Storage.WorkloadReadings([new("a","llama","Loaded",12,10,"",0,""),new("b","llama","Loaded",3,2,"",0,"")],[new("Codex",[new(1,0,"codex",1,12,2048)])]).ToList();
        for(int i=0;i<3;i++)db.Sample(t+i*60,readings);
        var found=db.Investigate(new(t-60,t+300));
        Assert.Equal(new ResourceShare("Model","llama",12,15,null),found.Resources[0]);
        Assert.Equal(new ResourceShare("App","Codex",null,2,12),found.Resources[1]);
        Assert.Contains("llama held 12.0 GiB of GPU memory.",found.Findings);
        Assert.Contains("| Metric |",InvestigationFindings.Report(found,"pc"));
    }

    [Theory]
    [InlineData("Authorization: Bearer abcdefgh12345678","abcdefgh")]
    [InlineData("api_key=sk-proj-ABCDEFGHIJKLMNOP","ABCDEFGH")]
    [InlineData("connect https://nik:hunter22@host/x","hunter22")]
    [InlineData("{\"password\": \"p a s s\"}","p a s s")]
    [InlineData("found ghp_abcdefghijklmnopqrstuvwxyz0123","abcdefghij")]
    public void CredentialsAreRemoved(string line,string secret)=>Assert.DoesNotContain(secret,LogText.Clean(line));

    [Fact]
    public void OrdinaryTextSurvivesCleaning()
    {
        Assert.Equal("prompt tokens=5000 limit=4096 truncated",LogText.Clean("prompt tokens=5000 limit=4096\ntruncated"));
        Assert.Equal(LogText.MaxMessage,LogText.Clean(new string('x',5000)).Length);
        Assert.Equal("ERROR",LogText.Severity(17,null));Assert.Equal("WARN",LogText.Severity(0,"warning"));
    }

    [Fact]
    public void LogsAreDeduplicatedSearchedLimitedAndAgedOut()
    {
        using var db=Db("logs");long now=J.Now*1000;
        var line=new LogEntry(now-5000,"ERROR","api","Connection refused by 100% of hosts","llama","coder",TraceId);
        Assert.True(db.PutLog(line));Assert.False(db.PutLog(line));
        Assert.True(db.PutLog(new(now-4000,"INFO","worker","Started")));
        Assert.False(db.PutLog(new(now-20*86400_000L,"ERROR","api","Too old")));
        LogQuery Q(string text="",string level="",string source="",string trace="")=>new(J.Now-60,J.Now,text,level,source,trace);
        Assert.Equal(2,db.SearchLogs(Q()).Count);
        Assert.Equal(line,Assert.Single(db.SearchLogs(Q("REFUSED coder"))));
        Assert.Single(db.SearchLogs(Q("100% of")));Assert.Empty(db.SearchLogs(Q("refused writer")));
        Assert.Single(db.SearchLogs(Q(level:"WARN")));Assert.Single(db.SearchLogs(Q(source:"worker")));
        Assert.Single(db.SearchLogs(Q(trace:TraceId.ToLowerInvariant())));Assert.Single(db.SearchLogs(Q("aaaaaaaa")));
        Assert.False(db.PutLog(new(now-2000,"INFO","worker","Started")));
        Assert.True(db.PutLog(line with{TimeMs=now-3000}));
        Assert.True(db.PutLog(new(now+57_000,"INFO","worker","Started")));
        long minute=J.Now/60*60*1000-60_000;
        int stored=Enumerable.Range(0,Storage.LogLinesPerMinute+50).Count(i=>db.PutLog(new(minute+i,"ERROR","loop","line "+i)));
        Assert.Equal(Storage.LogLinesPerMinute,stored);
        Assert.Contains(db.SearchLogs(new(0,J.Now,"rest of this minute")),l=>l.Source=="loop");
        db.Retain(J.Now+15*86400);
        Assert.Empty(db.SearchLogs(Q()));
    }

    [Fact]
    public void LogsReplicateOnceAndSurviveBaseline()
    {
        using var agent=Db("agent");using var hub=Db("hub");using var desktop=Db("desktop",false);
        agent.PutLog(new(J.Now*1000-100,"FATAL","Windows","ollama.exe crashed"));agent.PutLog(new(J.Now*1000-50,"WARN","Ollama","slow"));
        var events=agent.Events();
        Assert.Equal(2,events.Count(e=>e.Kind=="log"));foreach(var e in events)Storage.ValidateEvent(e);
        hub.ApplyBatch("agent",events,true);hub.ApplyBatch("agent",events,true);
        var page=hub.Baseline(new());Assert.True(page.Complete);
        desktop.ApplyBatch("hub",page.Events,false);
        Assert.Equal(agent.SearchLogs(new(0,J.Now)),desktop.SearchLogs(new(0,J.Now)));
        Assert.Throws<InvalidDataException>(()=>Storage.ValidateEvent(new(1,"log",JsonSerializer.Serialize(new LogEntry(J.Now*1000,"LOUD","x","y")))));
        Assert.Throws<InvalidDataException>(()=>Storage.ValidateEvent(new(1,"log",JsonSerializer.Serialize(new LogEntry(J.Now*1000,"INFO","x",new string('y',2000))))));
        desktop.ResetReplica();Assert.Empty(desktop.SearchLogs(new(0,J.Now)));
    }

    [Fact]
    public void OtlpLogBodiesNeedAnExplicitOptIn()
    {
        using var db=Db("otlp");var receiver=new TelemetryReceiver(db,0);
        static KeyValue A(string k,string v)=>new(){Key=k,Value=new(){StringValue=v}};
        ExportLogsServiceRequest Export(bool optIn,string body,string name="")
        {
            var resource=new Resource();resource.Attributes.Add(A("service.name","phoenix-api"));if(optIn)resource.Attributes.Add(A("aipulse.logs","store"));
            var record=new LogRecord{TimeUnixNano=(ulong)J.Now*1_000_000_000,SeverityNumber=SeverityNumber.Error,Body=new(){StringValue=body},EventName=name,TraceId=ByteString.CopyFrom(Convert.FromHexString(TraceId))};
            var scope=new ScopeLogs();scope.LogRecords.Add(record);var logs=new ResourceLogs{Resource=resource};logs.ScopeLogs.Add(scope);
            var request=new ExportLogsServiceRequest();request.ResourceLogs.Add(logs);return request;
        }
        receiver.Process(Export(false,"private text"));
        receiver.Process(Export(true,"my prompt","claude_code.user_prompt"));
        receiver.Process(Export(true,"my prompt","gen_ai.client.inference.operation.details"));
        Assert.Empty(db.SearchLogs(new(0,J.Now)));
        receiver.Process(Export(true,"order failed token=abc123secret"));
        var line=Assert.Single(db.SearchLogs(new(0,J.Now)));
        Assert.Equal(("ERROR","phoenix-api","order failed token=[redacted]",TraceId),(line.Level,line.Source,line.Message,line.TraceId));
    }

    [Fact]
    public void OllamaLogKeepsFailuresWithoutOtherFields()
    {
        var warn=LogCollector.ParseOllama("time=2026-12-21T02:11:12.123-05:00 level=WARN source=runner.go:122 msg=\"truncating input prompt\" limit=4096 prompt=\"my private words\"",0)!;
        Assert.Equal(("WARN","truncating input prompt · runner.go:122"),(warn.Level,warn.Message));
        Assert.Null(LogCollector.ParseOllama("time=2026-12-21T02:11:12.123-05:00 level=INFO source=x.go:1 msg=\"loaded\"",0));
        Assert.Equal("FATAL",LogCollector.ParseOllama("time=2026-12-21T02:11:12.123-05:00 level=ERROR source=sched.go:9 msg=\"llama runner process has terminated\" error=\"exit status 2\"",0)!.Level);
        var http=LogCollector.ParseOllama("[GIN] 2026/12/21 - 02:11:12 | 500 |  2.51s |  127.0.0.1 | POST     \"/api/chat\"",0)!;
        Assert.Equal("HTTP 500 · POST /api/chat · 2.51s",http.Message);
        Assert.Null(LogCollector.ParseOllama("[GIN] 2026/12/21 - 02:11:12 | 200 |  2.51s |  127.0.0.1 | POST     \"/api/chat\"",0));
        Assert.Null(LogCollector.ParseOllama("panic: boom",0));Assert.Equal(5,LogCollector.ParseOllama("panic: boom",5)!.TimeMs);
        Assert.Equal("ERROR",LogCollector.ParseApp("2026-12-21T07:16:25.1234567+00:00 backup: IOException (0x80070020)",0)!.Level);
        Assert.Null(LogCollector.ParseApp("not a log line",0));
    }

    [Fact]
    public void TailReadsOnlyNewCompleteLinesAndRecordsCrashes()
    {
        using var db=Db("tail");Directory.CreateDirectory(dir);string file=Path.Combine(dir,"server.log");
        string Line(string msg,string level="ERROR")=>$"time={DateTimeOffset.Now:yyyy-MM-ddTHH:mm:ss.fffzzz} level={level} source=a.go:1 msg=\"{msg}\"";
        var collector=new LogCollector(db,null);
        void Poll()=>collector.Tail(file,"Ollama",LogCollector.ParseOllama,null,default);
        Poll();
        File.WriteAllText(file,Line("first")+"\n"+Line("half")[..20]);Poll();
        Assert.Equal("first · a.go:1",Assert.Single(db.SearchLogs(new(0,J.Now+5))).Message);
        File.WriteAllText(file,Line("rotated")+"\npanic: out of memory\n");Poll();Poll();
        Assert.Equal(3,db.SearchLogs(new(0,J.Now+5)).Count);
        Assert.Equal("Crash · Ollama",Assert.Single(db.Journal(0,J.Now+5)).Title);
    }

    [Fact]
    public void WindowsRecordsBecomeCrashesOnlyForRelevantPrograms()
    {
        long now=J.Now*1000;
        var crash=WindowsEvents.Describe(new(now,"Application Error",1000,["ollama.exe","0.9.1","0","ntdll.dll","10","0","c0000005"]))!.Value;
        Assert.Equal(("Crash · ollama.exe","ollama.exe 0.9.1 crashed · module ntdll.dll · exception c0000005"),(crash.Operation,crash.Log.Message));
        Assert.Null(WindowsEvents.Describe(new(now,"Application Error",1000,["game.exe","1","0","x.dll"])));
        var net=WindowsEvents.Describe(new(now,".NET Runtime",1026,["Application: AiPulse.exe\nCoreCLR\nException Info: System.IO.IOException: C:\\Users\\me\\secret.txt\n at X"]))!.Value;
        Assert.Equal(("","AiPulse.exe ended on an unhandled exception · System.IO.IOException"),(net.Operation,net.Log.Message));
        Assert.Equal("Crash · GPU driver reset",WindowsEvents.Describe(new(now,"Display",4101,["amdkmdag"]))!.Value.Operation);
        Assert.Null(WindowsEvents.Describe(new(now,"Something",1,[])));
    }

    [Fact]
    public void TraceOrderHandlesHostsMissingParentsAndCycles()
    {
        HostSpan S(string host,char id,char parent,long start)=>new(host,host,new(host+id,"OTLP · "+host,"","",TraceId,start,start+10,null,null,null,null,0,0,0,"Service span",new(id,16),parent=='-'?"":new(parent,16)));
        var order=MainWindow.TraceOrder([S("b",'2','1',20),S("a",'1','-',10),S("b",'3','2',30),S("c",'4','9',5),S("d",'5','6',1),S("d",'6','5',2)]);
        Assert.Equal(new[]{('4',0,true),('1',0,false),('2',1,false),('3',2,false),('5',0,true),('6',1,false)},order.Select(o=>(o.Item.Span.SpanId[0],o.Depth,o.Orphan)));
    }

    [Fact]
    public void ReadOnlyAccessNeverCreatesOrChangesADatabase()
    {
        string file=Path.Combine(dir,"live.db");
        Assert.ThrowsAny<Exception>(()=>Storage.OpenReadOnly(file,90));Assert.False(File.Exists(file));
        using var live=new Storage(file);long at=Burst(live);
        using var reader=Storage.OpenReadOnly(file,90);
        Assert.Single(reader.Investigate(new(at-900,at+900,at)).Spikes);
        Assert.ThrowsAny<Exception>(()=>reader.Sample(J.Now,[new("x","x","x","%",1,"x")]));
    }

    [Fact]
    public void TypedTimesUseTheMostRecentMatch()
    {
        var zone=TimeZoneInfo.CreateCustomTimeZone("t",TimeSpan.FromHours(-5),"t","t");
        var now=new DateTimeOffset(2026,12,22,2,30,0,TimeSpan.FromHours(-5));
        long At(int d,int h,int m)=>new DateTimeOffset(2026,12,d,h,m,0,TimeSpan.FromHours(-5)).ToUnixTimeSeconds();
        Assert.Equal(At(22,1,15),AppInvestigation.ParseTime("01:15",now,zone));
        Assert.Equal(At(21,14,35),AppInvestigation.ParseTime("2:35 PM",now,zone));
        Assert.Equal(At(20,9,0),AppInvestigation.ParseTime("2026-12-20 09:00",now,zone));
        Assert.Equal(At(20,9,0),AppInvestigation.ParseTime("2026-12-20T14:00:00Z",now,zone));
        Assert.Throws<CcMcp.CcToolException>(()=>AppInvestigation.ParseTime("soon",now,zone));
    }
}
