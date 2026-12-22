using Xunit;

namespace AiPulse.Tests;

public sealed class HubBackupTests
{
    static readonly DateTimeOffset Now=DateTimeOffset.UtcNow;
    static HostSummary Host(string name,double? daysAgo,string? error=null)=>
        new(name,name,"Windows","LAN",0,0,"Live",0,0,daysAgo is {} d?(d<0?0:Now.AddDays(-d).ToUnixTimeSeconds()):null,error);
    static (string Label,string Value,string State) Vital(params HostSummary[] hosts)=>AppInvestigation.BackupVital(hosts,Now);

    [Fact]
    public void ShowsTheHostThatIsWorstOff()
    {
        Assert.Equal("ok",Vital(Host("a",0.1),Host("b",1)).State);
        Assert.Equal("warn",Vital(Host("a",0.1),Host("b",5)).State);
        Assert.Equal(("Last backup","none yet","warn"),Vital(Host("a",0.1),Host("b",-1)));
        Assert.Equal(("Last backup","failed for b","warn"),Vital(Host("a",0.1),Host("b",0.1,"Backup failed: IOException")));
    }

    [Fact]
    public void AnOlderHubIsNotReportedAsBackedUp()
    {
        var old=System.Text.Json.JsonSerializer.Deserialize<HostSummary>("""{"Id":"a","Name":"a","Platform":"Windows","NetworkType":"LAN","ReceivedAt":1,"SampledAt":1,"Status":"Live","QueueCount":0,"QueueBytes":0}""")!;
        Assert.Null(old.LastBackup);
        Assert.StartsWith("not reported",Vital(old).Value);
        Assert.Equal("warn",Vital(old).State);
    }

    [Fact]
    public void OnlyFinishedBackupsCount()
    {
        string dir=Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Equal(0,Storage.NewestBackup(Path.Combine(dir,"missing")));
            File.WriteAllText(Path.Combine(dir,"pulse-20261222-010203-004-0123abcd.db.gz"),"x");
            Assert.Equal(0,Storage.NewestBackup(dir));
            File.WriteAllText(Path.Combine(dir,"pulse-20261222-010203-004-0123abcd.db.gz.sha256"),"x");
            Assert.InRange(Storage.NewestBackup(dir),Now.ToUnixTimeSeconds()-60,Now.ToUnixTimeSeconds()+60);
        }
        finally{Directory.Delete(dir,true);}
    }
}
