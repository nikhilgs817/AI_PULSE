using System;
using System.Text.Json;
using AiPulse;
using Xunit;

public class SharedLimitsTests
{
    [Fact]
    public void SelectSourceAndExpireEachWindow()
    {
        var now=DateTimeOffset.UtcNow;
        var json=JsonSerializer.Serialize(new {Schema=1,Source="Claude web",
            FiveHour=new {UsedPercent=0,ObservedAt=now,ResetsAt=(DateTimeOffset?)null},
            Weekly=new {UsedPercent=26,ObservedAt=now.AddMinutes(-10),ResetsAt=now.AddDays(1)}});
        var result=GeminiBridge.ParseShared(json,true,now);
        Assert.Equal(100,result.Quota.FiveHour!.RemainingPercent);
        Assert.Equal(74,result.Quota.Weekly!.RemainingPercent);
        Assert.Null(GeminiBridge.ParseShared(json,false,now).Quota.Weekly);
        Assert.Null(GeminiBridge.ParseShared(json,true,now.AddMinutes(6)).Quota.Weekly);
        Assert.Null(GeminiBridge.ParseShared(json,true,now.AddMinutes(16)).Quota.FiveHour);
        Assert.Null(GeminiBridge.ParseShared(json,true,now.AddSeconds(-1)).Quota.FiveHour);
        var codex=json.Replace("Claude web","Codex");
        Assert.Null(GeminiBridge.ParseShared(codex,false,now).Quota.FiveHour);
        Assert.Equal(74,GeminiBridge.ParseShared(codex,false,now).Quota.Weekly!.RemainingPercent);
    }
}
