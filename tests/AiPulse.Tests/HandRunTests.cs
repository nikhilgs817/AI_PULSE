using System.Net;
using System.Net.Sockets;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AiPulse.Tests;

/// <summary>The jobs that run by themselves can also be started by hand, here and on a computer behind a hub.</summary>
public sealed class HandRunTests : IDisposable
{
    readonly string root=Directory.CreateTempSubdirectory("ap-hand").FullName;
    public void Dispose(){SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
    string Sessions=>Path.Combine(root,"home",".claude","projects");
    void Session(int number,int answers)
    {
        Directory.CreateDirectory(Sessions);
        File.WriteAllLines(Path.Combine(Sessions,$"s{number}.jsonl"),Enumerable.Range(0,answers).Select(i=>
            $$$"""{"type":"assistant","sessionId":"s{{{number}}}","timestamp":"{{{DateTime.UtcNow.AddMinutes(-i-1):O}}}","requestId":"r{{{number}}}-{{{i}}}","message":{"id":"m{{{number}}}-{{{i}}}","model":"claude-test","usage":{"input_tokens":10,"output_tokens":5} } }"""));
    }

    [Fact]
    public void CountingByHandReadsEverySessionOnce()
    {
        for(int i=0;i<30;i++)Session(i,2);
        using var db=new Storage(Path.Combine(root,"pulse.db"));var usage=new AgentUsage(db,[Sessions]);
        Assert.Equal((30,30),usage.CountAll("Claude Code",default));
        long Total()=>db.TokenBreakdown(J.Now-86400).Sum(b=>b.Total);
        Assert.Equal(30*2*15,Total());
        Assert.Equal(0,usage.CountAll("Claude Code",default).News);
        Session(3,3);Assert.Equal(1,usage.CountAll("Claude Code",default).News);
        Assert.Equal(30*2*15+15,Total());
        Assert.Equal(0,usage.CountAll("Codex",default).Files);
        Assert.Equal(0,usage.CountAll(AntigravityUsage.Source,default).Files);
    }

    [Fact]
    public async Task AHubCanAskAComputerToCountNow()
    {
        for(int i=0;i<12;i++)Session(i,2);
        string hubRoot=Path.Combine(root,"hub"),agentRoot=Path.Combine(root,"agent"),app=Path.Combine(root,"app");
        Paths.Initialize(["--data-dir",app]);
        var connection=FleetFiles.InitializeHub(hubRoot);int port;using(var l=new TcpListener(IPAddress.Loopback,0)){l.Start();port=((IPEndPoint)l.LocalEndpoint).Port;}
        var hubConfig=FleetFiles.Read<HubConfig>(Path.Combine(hubRoot,"hub.json"));hubConfig.Port=port;hubConfig.ListenAddress="127.0.0.1";FleetFiles.Write(Path.Combine(hubRoot,"hub.json"),hubConfig);
        connection.Url="https://localhost:"+port;
        using var stop=new CancellationTokenSource();using var hub=new FleetHub(hubRoot);var running=hub.Run(stop.Token);
        var config=new HostAgentConfig{Name="laptop",PairingCode=hub.Pair().Code,Connection=new(){Url=connection.Url,CertificateSha256=connection.CertificateSha256}};
        string file=Path.Combine(agentRoot,"agent.json");FleetFiles.Write(file,config);
        using var monitor=new MonitorService(new(){EnableGateway=false,TelemetryPort=0,CollectLogs=false,UsageRoots=[Sessions]},Path.Combine(agentRoot,"pulse.db"),replication:true);
        var agent=new FleetAgent(monitor,config,file).Run(stop.Token);
        try
        {
            using var window=new HubSource(app,new AppSettings(),connection,owner:true);window.Start();
            for(int i=0;i<200&&window.Startable is not {Count:>0};i++)await Task.Delay(100);
            Assert.Contains(AgentJobs.Claude,window.Startable!);
            string said=await window.RunJob(AgentJobs.Claude,default).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.StartsWith("12 sessions checked",said);Assert.EndsWith("tokens today",said);
            await Assert.ThrowsAsync<WebDataException>(()=>window.RunJob("format-disk",default));
            Assert.Throws<InvalidDataException>(()=>hub.Ask(config.HostId,"format-disk"));
            // Only the person's window may ask, not another computer that reports to the hub.
            using var other=FleetFiles.Client(config.Connection);
            using var refused=await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(other,"/fleet/v1/run/"+config.HostId,new{job=AgentJobs.Claude});
            Assert.Equal(HttpStatusCode.Unauthorized,refused.StatusCode);
        }
        finally{stop.Cancel();try{await Task.WhenAll(running,agent);}catch(OperationCanceledException){}}
    }

    [Fact]
    public void OpeningAiPulseShowsTheNewInterfaceAndToolsStayTools()
    {
        foreach(string[] args in new string[][]{[],["--data-dir","x"],["--data-dir","x","--after","12"],["--no-window","--port","1"]})Assert.True(WebMode.Opens(args));
        foreach(string[] args in new string[][]{["--classic"],["--classic","--data-dir","x"],["--data-dir"],["--mcp"],["--ui-test","--data-dir","x"],["--data-dir","x","--exit-after","3"],["--agent","--data-dir","x"]})Assert.False(WebMode.Wanted(args));
    }

    [Fact]
    public void TheSensorTaskRunsOnlyTheHelper()
    {
        var task=XDocument.Parse(SensorPermission.Xml(@"C:\Program Files\A & B\AiPulse.exe"));XNamespace x=task.Root!.Name.Namespace;
        Assert.Equal(@"C:\Program Files\A & B\AiPulse.exe",task.Descendants(x+"Command").Single().Value);
        Assert.Equal("S-1-5-18",task.Descendants(x+"UserId").Single().Value);Assert.Empty(task.Descendants(x+"Triggers"));
        Assert.StartsWith("--sensor-helper ",task.Descendants(x+"Arguments").Single().Value);
        // The helper refuses anything that isn't a pipe of this app.
        foreach(string pipe in new[]{"other","ai-pulse-sensors-1",@"ai-pulse-sensors-..\..\x"})Assert.Equal(1,SensorBridge.Run(["--sensor-helper","--pipe",pipe,"--parent",Environment.ProcessId.ToString()]));
    }

    [Fact]
    public void AServiceCanBeToldWhoseSessionsToCount()
    {
        string file=Path.Combine(root,"agent.json");FleetFiles.Write(file,new HostAgentConfig{Name="laptop",HostId="h"});
        string sid=OperatingSystem.IsWindows()?System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value:"S-1-5-21-1-2-3-1001";
        var reader=UsageReader.From([..new UsageReader(sid,[Sessions]).Arguments()])!;reader.Save(file);
        var saved=FleetFiles.Read<HostAgentConfig>(file);Assert.Equal((sid,"h","laptop"),(saved.WindowsUserSid,saved.HostId,saved.Name));Assert.Equal([Sessions],saved.UsageRoots);
        Assert.Null(UsageReader.From(["--allow-usage"]));Assert.Throws<ArgumentException>(()=>UsageReader.From(["--usage-user",sid,"--usage-root","relative"]));
    }
}
