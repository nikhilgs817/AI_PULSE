using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Xunit;

namespace AiPulse.Tests;

public sealed class AlertingTests : IDisposable
{
    readonly string dir=Path.Combine(Path.GetTempPath(),"pulse6-"+Guid.NewGuid().ToString("N"));
    readonly Storage store;
    readonly long t0=J.Now-600;
    double? gpu=10,temperature=50,ram=40;bool live=true,known=true;
    public AlertingTests(){Directory.CreateDirectory(dir);store=new(Path.Combine(dir,"host.db"));}
    public void Dispose(){store.Dispose();Directory.Delete(dir,true);}
    sealed class Vault:ISecretStore
    {
        internal readonly Dictionary<string,string> All=[];
        public string? Read(string name){lock(All)return All.GetValueOrDefault(name);}
        public void Write(string name,string value){lock(All)All[name]=value;}
        public void Delete(string name){lock(All)All.Remove(name);}
    }
    /// <summary>A loopback server that records request paths and bodies and answers with the queued status codes, then 200.</summary>
    sealed class Receiver:IDisposable
    {
        readonly HttpListener listener=new();
        internal readonly List<(string Path,JsonElement Body)> Got=[];
        internal readonly Queue<int> Answers=new();
        internal readonly string Url;
        internal Receiver()
        {
            using(var probe=new TcpListener(IPAddress.Loopback,0)){probe.Start();Url=$"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";}
            listener.Prefixes.Add(Url+"/");listener.Start();_=Run();
        }
        async Task Run()
        {
            while(listener.IsListening)
                try
                {
                    var c=await listener.GetContextAsync();using var doc=await JsonDocument.ParseAsync(c.Request.InputStream);
                    lock(Got){Got.Add((c.Request.Url!.AbsolutePath,doc.RootElement.Clone()));c.Response.StatusCode=Answers.TryDequeue(out int code)?code:200;}
                    c.Response.Close();
                }
                catch(Exception e)when(e is HttpListenerException or ObjectDisposedException or InvalidOperationException){return;}
        }
        public void Dispose()=>listener.Close();
    }
    List<AlertHost> Hosts(string id="h1")=>[new(id,"PC-"+id,live,known,[new("gpu.load","","","%",gpu,""),new("gpu.temperature","","","",temperature,""),new("ram.load","","","%",ram,"")],()=>store)];
    static AlertDefinition Rule(AlertCondition[] first,AlertCondition[]? second=null)=>new(){Id="r1",Name="Test rule",Groups=second==null?[[..first]]:[[..first],[..second]],ClearSeconds=0,CooldownSeconds=0};
    void Run(AlertEngine e,long from,long to){for(long t=from;t<=to;t+=2){e.Tick(Hosts(),t);Settle(e);}}
    static void Settle(AlertEngine e){while(e.Work.Keys.ToArray() is {Length:>0} tasks)Task.WaitAll(tasks,TimeSpan.FromSeconds(20));}
    static AlertIncident[] Incidents(AlertEngine e)=>[..e.View(false).Incidents.OrderBy(i=>i.Start)];

    [Fact]
    public async Task AndNeedsEveryConditionAndOrNeedsOneGroup()
    {
        using var e=new AlertEngine(dir,new Vault());
        await e.Apply(new("rule",Rule:Rule([new("gpu.load","Above",90,10),new("gpu.temperature","Above",80,4)],[new("ram.load","Above",95,0)])));
        gpu=99;Run(e,t0,t0+30);Assert.Empty(Incidents(e));                        // one half of the AND
        temperature=85;Run(e,t0+32,t0+34);Assert.Empty(Incidents(e));             // the second half has its own duration
        Run(e,t0+36,t0+40);var first=Assert.Single(Incidents(e));
        Assert.Contains("gpu.load above 90 for 10 s (now 99) and gpu.temperature above 80",first.Summary);
        ram=97;gpu=10;temperature=50;Run(e,t0+42,t0+50);Assert.Equal(0,Assert.Single(Incidents(e)).End); // the other group took over: still one incident
        ram=40;Run(e,t0+52,t0+54);Assert.Equal(t0+52,Assert.Single(Incidents(e)).End);
    }

    [Fact]
    public async Task GapsAndMissingReadingsNeitherFireNorClear()
    {
        using var e=new AlertEngine(dir,new Vault());
        await e.Apply(new("rule",Rule:Rule([new("gpu.load","Above",90,30)])));
        gpu=99;Run(e,t0,t0+20);Run(e,t0+100,t0+120);Assert.Empty(Incidents(e));   // sleep in between restarts the duration
        Run(e,t0+122,t0+134);Assert.Single(Incidents(e));
        gpu=null;Run(e,t0+136,t0+160);Assert.Equal(0,Incidents(e)[0].End);
        Assert.Equal("Firing · data missing",Assert.Single(e.View(false).States).Status);
        live=false;Run(e,t0+162,t0+180);Assert.Equal(0,Incidents(e)[0].End);
        live=true;gpu=5;Run(e,t0+182,t0+184);Assert.NotEqual(0,Incidents(e)[0].End);
    }

    [Fact]
    public async Task HostOfflineFiresButNotBeforeItsFirstContactIsDue()
    {
        using var e=new AlertEngine(dir,new Vault());
        await e.Apply(new("rule",Rule:Rule([new(AlertEngine.HeartbeatMetric,"Missing",0,10)])));
        live=false;known=false;Run(e,t0,t0+40);Assert.Empty(Incidents(e));
        known=true;Run(e,t0+42,t0+52);Assert.Single(Incidents(e));
        live=true;Run(e,t0+54,t0+54);Assert.NotEqual(0,Incidents(e)[0].End);
    }

    [Fact]
    public async Task CrashesAndErrorsInLogsCanFire()
    {
        using var e=new AlertEngine(dir,new Vault());
        await e.Apply(new("rule",Rule:Rule([new(AlertEngine.CrashesMetric,"Above",0,0)])));
        long now=J.Now;e.Tick(Hosts(),now-2);Assert.Empty(Incidents(e));
        store.PutLog(new(now*1000-500,"FATAL","Windows","ollama.exe crashed"));
        e.Tick(Hosts(),now);Settle(e);Assert.Single(Incidents(e));
    }

    [Fact]
    public async Task ClearTimeAndCooldownStopFlappingButALastingProblemStillNotifies()
    {
        using var receiver=new Receiver();using var e=new AlertEngine(dir,new Vault(),new AlertSender(receiver.Url));
        await e.Apply(new("channel",Channel:new("tg","Phone","Telegram",new(){["chat"]="42"}),Secret:"1:abc"));
        await e.Apply(new("rule",Rule:Rule([new("gpu.load","Above",90,0)]) with{ClearSeconds=10,CooldownSeconds=60,Channels=["tg"]}));
        gpu=99;Run(e,t0,t0+4);Assert.Single(receiver.Got);
        gpu=5;Run(e,t0+6,t0+10);gpu=99;Run(e,t0+12,t0+14);Assert.Single(Incidents(e)); // a dip shorter than the clear time
        gpu=5;Run(e,t0+16,t0+28);Assert.Equal(2,receiver.Got.Count);                     // recovery
        gpu=99;Run(e,t0+30,t0+50);Assert.Equal(2,receiver.Got.Count);
        Assert.StartsWith("Cooldown",Incidents(e)[1].Held);
        Run(e,t0+52,t0+70);Assert.Equal(3,receiver.Got.Count);Assert.Equal("",Incidents(e)[1].Held);
        Assert.Contains("Recovered: Test rule on PC-h1",receiver.Got[1].Body.GetProperty("text").GetString());
    }

    [Fact]
    public async Task MaintenanceMutesUntilItEndsAndQuietIncidentsEndQuietly()
    {
        using var receiver=new Receiver();var vault=new Vault();using var e=new AlertEngine(dir,vault,new AlertSender(receiver.Url));
        await e.Apply(new("channel",Channel:new("hook","Hook","Webhook",[]),Secret:"https://example.com/hook"));vault.All["AIPulse:alert-channel:hook"]=receiver.Url+"/hook"; // only HTTPS can be saved
        await e.Apply(new("rule",Rule:Rule([new("gpu.load","Above",90,0)]) with{Channels=["hook"]}));
        await e.Apply(new("window",Window:new("w1","Training","h1",t0,t0+60)));
        gpu=99;Run(e,t0,t0+10);gpu=5;Run(e,t0+12,t0+14);Assert.Empty(receiver.Got);
        Assert.Equal("Maintenance · Training",Assert.Single(Incidents(e)).Held);
        gpu=99;Run(e,t0+20,t0+58);Assert.Empty(receiver.Got);
        Run(e,t0+60,t0+64);var body=Assert.Single(receiver.Got).Body;
        Assert.Equal(("Firing","PC-h1"),(body.GetProperty("state").GetString(),body.GetProperty("host").GetString()));
    }

    [Theory]
    [InlineData("2026-12-22T22:30:00Z",true)]  // Tuesday, inside
    [InlineData("2026-12-23T01:59:00Z",true)]  // past midnight, still Tuesday's window
    [InlineData("2026-12-23T02:00:00Z",false)]
    [InlineData("2026-12-23T22:30:00Z",false)] // Wednesday is not listed
    [InlineData("2026-12-22T01:00:00Z",false)] // Monday's window does not exist
    public void WeeklyWindowRunsPastMidnight(string at,bool covered)=>
        Assert.Equal(covered,AlertRules.Covers(new("w","n","",0,0,1<<2,22*60,240,"UTC"),DateTimeOffset.Parse(at).ToUnixTimeSeconds()));

    [Fact]
    public async Task FailedDeliveryRetriesAndARefusalDoesNot()
    {
        using var receiver=new Receiver();var vault=new Vault();using var e=new AlertEngine(dir,vault,new AlertSender(receiver.Url));
        await e.Apply(new("channel",Channel:new("d","Discord","Discord",[]),Secret:"https://discord.com/api/webhooks/1/x"));vault.All["AIPulse:alert-channel:d"]=receiver.Url+"/api/webhooks/1/x";
        await e.Apply(new("rule",Rule:Rule([new("gpu.load","Above",90,0)]) with{Channels=["d"],NotifyRecovery=false}));
        receiver.Answers.Enqueue(503);gpu=99;long now=J.Now;
        e.Tick(Hosts(),now);Settle(e);e.Tick(Hosts(),now+2);Settle(e);
        var d=Assert.Single(Incidents(e)[0].Deliveries);Assert.Equal(("Retrying",1),(d.Status,d.Attempts));
        e.Tick(Hosts(),d.NextAt);Settle(e);Assert.Equal(("Delivered",2),(Incidents(e)[0].Deliveries[0].Status,Incidents(e)[0].Deliveries[0].Attempts));
        Assert.Empty(receiver.Got[0].Body.GetProperty("allowed_mentions").GetProperty("parse").EnumerateArray());
        receiver.Answers.Enqueue(404);
        Assert.Equal("Failed · refused (404). Check the address or token",await e.Apply(new("test","d")));
        Assert.Equal("Delivered",await e.Apply(new("test","d")));
    }

    [Fact]
    public async Task SecretsStayInTheVaultAndIncidentsSurviveARestart()
    {
        var vault=new Vault();const string token="123456:SECRETTOKEN";
        using(var receiver=new Receiver())
        {
            using(var e=new AlertEngine(dir,vault,new AlertSender(receiver.Url)))
            {
                await e.Apply(new("channel",Channel:new("tg","Phone","Telegram",new(){["chat"]="42",["token"]="dropped"}),Secret:token));
                await e.Apply(new("rule",Rule:Rule([new("gpu.load","Above",90,0)]) with{Channels=["tg"]}));
                gpu=99;Run(e,t0,t0+4);Assert.Equal("/bot"+token+"/sendMessage",Assert.Single(receiver.Got).Path);
                Assert.True(Assert.Single(e.View(false).Channels).HasSecret);
                Assert.DoesNotContain("SECRETTOKEN",JsonSerializer.Serialize(e.View(false)));
            }
            Assert.All(Directory.GetFiles(dir,"*.json"),f=>Assert.DoesNotContain("SECRETTOKEN",File.ReadAllText(f)));
            using(var again=new AlertEngine(dir,vault,new AlertSender(receiver.Url)))
            {
                Run(again,t0+30,t0+40);Assert.Single(Incidents(again));Assert.Single(receiver.Got); // not a second alert for the same problem
                gpu=5;Run(again,t0+42,t0+44);Assert.Equal(2,receiver.Got.Count);
                await again.Apply(new("channel-delete","tg"));Assert.Empty(vault.All);Assert.Empty(again.View(false).Rules[0].Channels);
            }
        }
    }

    [Fact]
    public async Task EmailIsSentThroughAMailServer()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();var received=new StringBuilder();
        var server=Task.Run(async()=>
        {
            using var client=await listener.AcceptTcpClientAsync();using var stream=client.GetStream();using var reader=new StreamReader(stream);using var writer=new StreamWriter(stream){NewLine="\r\n",AutoFlush=true};
            await writer.WriteLineAsync("220 test");bool data=false;
            while(await reader.ReadLineAsync() is {} line)
            {
                received.AppendLine(line);
                if(data){if(line=="."){data=false;await writer.WriteLineAsync("250 ok");}continue;}
                if(line=="DATA"){data=true;await writer.WriteLineAsync("354 go");}
                else if(line=="QUIT"){await writer.WriteLineAsync("221 bye");return;}
                else await writer.WriteLineAsync("250 ok");
            }
        });
        using var e=new AlertEngine(dir,new Vault(),new AlertSender("http://127.0.0.1:1"));
        await e.Apply(new("channel",Channel:new("m","Mail","Email",new(){["host"]="127.0.0.1",["port"]=((IPEndPoint)listener.LocalEndpoint).Port.ToString(),["from"]="pulse@example.com",["to"]="a@example.com, b@example.com"})));
        Assert.Equal("Delivered",await e.Apply(new("test","m")));
        Assert.Contains("RCPT TO:<b@example.com>",received.ToString());Assert.Contains("[AI Pulse] Info: Test notification",received.ToString());
    }

    [Theory]
    [InlineData("Webhook","http://example.com/x")]
    [InlineData("Webhook","https://user:pw@example.com/x")]
    [InlineData("Discord","https://example.com/api/webhooks/1/2")]
    [InlineData("Telegram","123/../x")]
    public async Task UnsafeAddressesAreRefused(string type,string secret)
    {
        using var e=new AlertEngine(dir,new Vault());
        await Assert.ThrowsAsync<InvalidDataException>(()=>e.Apply(new("channel",Channel:new("c","n",type,new(){["chat"]="1"}),Secret:secret)));
        await Assert.ThrowsAsync<InvalidDataException>(()=>e.Apply(new("rule",Rule:Rule([new("gpu.load","Above",double.NaN,0)]))));
        await Assert.ThrowsAsync<InvalidDataException>(()=>e.Apply(new("rule",Rule:Rule([new("gpu.load","Above",1,0)]) with{Channels=["gone"]})));
    }

    [Fact]
    public async Task RulesMoveToAnotherEngineWithTheirSecrets()
    {
        var vault=new Vault();var hubVault=new Vault();
        using var from=new AlertEngine(Path.Combine(dir,"desktop"),vault);using var hub=new AlertEngine(Path.Combine(dir,"hub"),hubVault);
        await from.Apply(new("channel",Channel:new("c","Hook","Webhook",[]),Secret:"https://example.com/hook"));
        await from.Apply(new("rule",Rule:Rule([new("gpu.load","Above",90,0)]) with{Host="local",Channels=["c"]}));
        await Assert.ThrowsAsync<IOException>(()=>from.MoveTo(_=>throw new IOException(),h=>h));Assert.True(from.HasRules); // nothing is lost when the hub is unreachable
        await from.MoveTo(c=>hub.Apply(c),h=>h=="local"?"h1":h);
        Assert.False(from.HasRules);Assert.Empty(vault.All);Assert.Equal("https://example.com/hook",Assert.Single(hubVault.All).Value);
        Assert.Equal("h1",Assert.Single(hub.View(true).Rules).Host);
    }

    [Fact]
    public void RulesFromBefore6KeepTheirMeaning()
    {
        var rule=AlertCenter.Convert(new("old","h1","gpu.load","Above",95,60,"JSONL file",true));
        Assert.Equal((0,0,true,false,true),(rule.ClearSeconds,rule.CooldownSeconds,rule.JsonLines,rule.InApp,rule.NotifyRecovery));
        Assert.Equal("gpu.load above 95 for 1 min",AlertRules.Describe(AlertRules.Validate(rule,[])));
    }

    [Fact]
    public void ReplayCountsPastIncidents()
    {
        long start=J.Now/60*60-7200;
        for(int i=0;i<120;i++)store.Sample(start+i*60,[new("gpu.load","","","%",i%40 is >=10 and <15?99:10,"")]);
        var rule=Rule([new("gpu.load","Above",90,120)]);
        Assert.Equal((3,120),AlertRules.Replay(rule,store,start,start+7200));
        Assert.Equal(0,AlertRules.Replay(rule with{Groups=[[new("gpu.load","Above",90,600)]]},store,start,start+7200).Fired);
    }

    [Fact]
    public async Task BridgeAnswerIsReturnedAndFailuresAreReadable()
    {
        using var listener=new HttpListener();int port;using(var probe=new TcpListener(IPAddress.Loopback,0)){probe.Start();port=((IPEndPoint)probe.LocalEndpoint).Port;}
        string url=$"http://127.0.0.1:{port}";listener.Prefixes.Add(url+"/");listener.Start();string asked="";
        var server=Task.Run(async()=>
        {
            foreach(string answer in new[]{"""{"id":"j1","status":"running"}""","""{"id":"j1","status":"ok","output":"The model load.","provider":"claude","model":"sonnet"}"""})
            {
                var c=await listener.GetContextAsync();if(c.Request.HttpMethod=="POST")asked=await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer));c.Response.Close();
            }
            var refused=await listener.GetContextAsync();refused.Response.StatusCode=401;refused.Response.Close();
        });
        string prompt=AiBridge.Prompt(new(){Rule="GPU",Host="pc",Summary="gpu.load above 90",Start=t0,Evidence=["Loaded big model"]},null);
        Assert.Equal(("The model load.","claude · sonnet"),await AiBridge.Ask(prompt,default,url,"token"));
        Assert.Contains("Loaded big model",asked);
        Assert.Contains("refused AI Pulse's token",(await Assert.ThrowsAsync<InvalidOperationException>(()=>AiBridge.Ask("x",default,url,"token"))).Message);
    }

    [Fact]
    public void WindowsCredentialManagerRoundTrip()
    {
        var secrets=new SystemSecrets(dir);string name="AIPulse:test:"+Guid.NewGuid().ToString("N");
        secrets.Write(name,"välue-1");Assert.Equal("välue-1",secrets.Read(name));
        secrets.Delete(name);Assert.Null(secrets.Read(name));
    }
}
