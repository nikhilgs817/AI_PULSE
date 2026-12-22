using System.Text.Json;
using Xunit;

namespace AiPulse.Tests;

public sealed class HubRestoreTests : IDisposable
{
    readonly string dir=Directory.CreateTempSubdirectory().FullName;
    public void Dispose()=>Directory.Delete(dir,true);
    static long Now=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    static Usage Tokens(string id,long time)=>new(id,"Ollama","m","s",time,1,1,0,0,0,null,null,"Completed");

    [Fact]
    public void AnAcceptedResendSurvivesARestartAndIsTakenOnce()
    {
        string file=Path.Combine(dir,"agent.db");long now=Now;var request=new ResendRequest(Guid.NewGuid().ToString("N"),now-600);
        using(var agent=new Storage(file,replication:true))
        {
            for(int i=0;i<2500;i++)agent.PutUsage(Tokens("u"+i,now-300));
            agent.PutUsage(Tokens("older",now-5000));agent.Acknowledge(Enumerable.Range(1,2501).Select(i=>(long)i));
            Assert.False(agent.QueueResend());
            agent.AcceptResend(request);Assert.True(agent.QueueResend());Assert.Equal(1000,agent.QueueInfo().Count);
        }
        using(var agent=new Storage(file,replication:true))
        {
            Assert.Equal(request.Id,agent.AcceptedResend());
            agent.AcceptResend(request); // the Hub repeats it until it is confirmed
            while(agent.QueueResend()){}
            Assert.Equal(2500,agent.QueueInfo().Count);
            Assert.DoesNotContain(agent.Events(0),e=>e.Payload.Contains("\"older\""));
        }
    }

    [Fact]
    public void TheMinuteStillBeingFilledIsNotResent()
    {
        long minute=Now/60*60;using var agent=new Storage(Path.Combine(dir,"minute.db"),replication:true);
        agent.Sample(minute-60,[new("cpu.load","CPU","d","%",10,"t")]);agent.Sample(minute,[new("cpu.load","CPU","d","%",90,"t")]);
        agent.Acknowledge([1,2]);agent.AcceptResend(new(Guid.NewGuid().ToString("N"),minute-120));while(agent.QueueResend()){}
        // If the clock passed into the next minute meanwhile, the second one is finished too.
        var sent=agent.Events().Where(e=>e.Kind=="rollup").Select(e=>JsonSerializer.Deserialize<RollupPayload>(e.Payload)!.Time).ToList();
        Assert.Contains(minute-60,sent);if(Now/60*60==minute)Assert.DoesNotContain(minute,sent);
    }

    [Fact]
    public void AMalformedRequestIsRefused()
    {
        using var agent=new Storage(Path.Combine(dir,"bad.db"),replication:true);
        Assert.Throws<InvalidDataException>(()=>agent.AcceptResend(new("nonsense",1)));
        Assert.Throws<InvalidDataException>(()=>agent.AcceptResend(new(Guid.NewGuid().ToString("N"),Now+86400)));
        Assert.Equal("",agent.AcceptedResend());
    }

    [Fact]
    public void AnOrdinaryBackupIsNotAHubHistory()
    {
        string plain=Path.Combine(dir,"plain.db");using(var store=new Storage(plain))store.PutUsage(Tokens("a",Now));
        Assert.ThrowsAny<Exception>(()=>Storage.MarkRestored(plain,Guid.NewGuid().ToString("N"),false));
    }

    [Theory]
    [InlineData("pulse-20261222-183410-093-c308e313.db.gz",true)]
    [InlineData("pulse-20261222-183410-093-c308e313.db.gz.partial",false)]
    [InlineData("../pulse-20261222-183410-093-c308e313.db.gz",false)]
    [InlineData("hub.json",false)]
    public void OnlyBackupNamesAreCopied(string name,bool accepted)=>Assert.Equal(accepted,Storage.IsBackupName(name));

    [Fact]
    public void AComputerNameCannotLeaveTheSecondFolder()
    {
        var host=new HubBackupHost(new string('a',32),@"..\..\evil:/name",0,null,null,[]);
        string folder=HubBackups.HostFolder(dir,host);
        Assert.Equal(dir,Path.GetDirectoryName(folder));Assert.DoesNotContain("..",Path.GetFileName(folder));
    }
}
