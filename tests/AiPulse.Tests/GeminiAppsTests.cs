using System;
using AiPulse;
using Xunit;

public class GeminiAppsTests
{
    static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 20, 13, 20, 0, DateTimeKind.Local));
    const string Panel = "Usage limits PLUS Updated 11 min ago Current usage 5% used Resets at 16:39 Weekly limit Resets on 24 Dec at 8:39 0% used";

    [Fact]
    public void UsEnglishBrowserPanel()
    {
        var now = Now.AddHours(6);
        var result = GeminiApps.Parse("Updated just now Current usage 0% used Resets at 9:39 PM Weekly limit Resets Dec 24 at 8:39 AM 1% used", now);
        Assert.Equal(100, result.FiveHour!.RemainingPercent);
        Assert.Equal(99, result.Weekly!.RemainingPercent);
        Assert.Equal(21, result.FiveHour.ResetsAt!.Value.Hour);
        Assert.Equal(24, result.Weekly.ResetsAt!.Value.Day);
    }

    [Fact]
    public void PlusPanel()
    {
        var result = GeminiApps.Parse(Panel, Now);
        var cached = System.Text.Json.JsonSerializer.Deserialize<ProviderQuota>(System.Text.Json.JsonSerializer.Serialize(result));
        Assert.Equal(result, cached);
        Assert.Null(ProviderQuota.FreshWindow(cached!.FiveHour, Now.AddMinutes(6)));
        Assert.Equal(95, result.FiveHour!.RemainingPercent);
        Assert.Equal(100, result.Weekly!.RemainingPercent);
        Assert.Equal(Now.AddMinutes(-11), result.ObservedAt);
        Assert.Null(ProviderQuota.FreshWindow(result.FiveHour, Now.AddMinutes(5)));
        Assert.Null(GeminiApps.Parse(Panel.Replace("11 min", "16 min"), Now).Weekly);
        Assert.Null(GeminiApps.Parse(Panel.Replace("5%", "105%"), Now).FiveHour);
        Assert.Null(GeminiApps.Parse(Panel.Replace("16:39", "13:15"), Now).FiveHour);
        Assert.Null(GeminiApps.Parse(Panel.Replace("11 min ago", "yesterday"), Now).Weekly);
    }

    [Fact]
    public void NewYear()
    {
        var result = GeminiApps.Parse("Updated just now Current usage Resets at 1:05 AM 20% used Weekly limit 30% used Resets on Jan 3 at 4:20 PM", Now.AddDays(11).AddHours(10));
        Assert.Equal(2027, result.FiveHour!.ResetsAt!.Value.Year);
        Assert.Equal(2027, result.Weekly!.ResetsAt!.Value.Year);
    }
}
