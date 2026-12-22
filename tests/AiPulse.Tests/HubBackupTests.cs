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
    public void SaysHowManyCopiesThereAre()
    {
        Assert.EndsWith(" · 1 copy",Vital(Host("a",0.1) with{BackupCopies=5},Host("b",0.1) with{BackupCopies=1}).Value);
        Assert.EndsWith(" · 5 copies",Vital(Host("a",0.1) with{BackupCopies=5}).Value);
        Assert.DoesNotContain("cop",Vital(Host("a",0.1)).Value);
    }

    [Fact]
    public void AHubFileFromBeforeKeepsEveryCopyOfAFourGigabyteHistory()
    {
        var hub=System.Text.Json.JsonSerializer.Deserialize<HubConfig>("""{"RetentionDays":90}""")!;
        Assert.Equal(new BackupPolicy(3,4,4096),hub.BackupPolicy);
        var monday=new DateTime(2026,12,21,12,0,0,DateTimeKind.Utc);
        var daily=Enumerable.Range(0,28).Select(d=>new BackupEntry("b"+d,479L*1024*1024,monday.AddDays(2-d))).ToList();
        Assert.Equal(6,Storage.SelectBackups(daily,hub.BackupPolicy).Count); // 3 days and 4 weeks; today is also this week's
        Assert.Single(Storage.SelectBackups(daily,new(3,4,512)));
        Assert.Equal(65536,new HubConfig{BackupBudgetMiB=int.MaxValue}.BackupPolicy.BudgetMiB);
    }

    [Fact]
    public void OnlyFinishedBackupsCount()
    {
        string dir=Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Equal(0,Storage.BackupSummary(Path.Combine(dir,"missing")).At);
            File.WriteAllText(Path.Combine(dir,"pulse-20261222-010203-004-0123abcd.db.gz"),"x");
            Assert.Equal(0,Storage.BackupSummary(dir).At);
            File.WriteAllText(Path.Combine(dir,"pulse-20261222-010203-004-0123abcd.db.gz.sha256"),"x");
            Assert.InRange(Storage.BackupSummary(dir).At,Now.ToUnixTimeSeconds()-60,Now.ToUnixTimeSeconds()+60);
        }
        finally{Directory.Delete(dir,true);}
    }
}
