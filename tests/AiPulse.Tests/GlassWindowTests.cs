using System.Text.Json;
using Xunit;

namespace AiPulse.Tests;

public sealed class GlassWindowTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    static GlassFacts Read(string json) => GlassFacts.From(JsonDocument.Parse(json).RootElement, Now);

    [Fact]
    public void ShowsTheHottestPartAndBothLimits()
    {
        long soon = Now.AddMinutes(12).ToUnixTimeSeconds();
        var f = Read("{\"fresh\":true,\"tempLimit\":85,\"v\":{\"gpu\":91.4,\"temp\":86,\"cpuTemp\":55,\"vram\":20.2,\"vramMax\":24,\"ramFree\":33.3},\"loaded\":[{},{}],\"open\":[{\"rule\":\"GPU too hot\"}],"
            + "\"today\":{\"agents\":3,\"tools\":2450000,\"local\":387000,\"vllm\":null,\"spawns\":8},\"limits\":[{\"name\":\"Claude\",\"five\":{\"left\":16,\"resets\":" + soon + "},\"week\":{\"left\":50,\"resets\":null}},{\"name\":\"Gemini\",\"five\":null,\"week\":null}]}");
        Assert.Equal(("GPU", 86d, "GPU too hot", 2, true), (f.Hottest, f.Heat, f.Problem, f.Models.Count, f.Fresh));
        Assert.Equal(new GlassLimit("Claude", 16, "12 m", 50, ""), f.Limits[0]);
        Assert.Equal(new GlassLimit("Gemini", null, "", null, ""), f.Limits[1]);
        Assert.Null(f.VllmTokens);
    }

    [Fact]
    public void ACpuThatIsHotterIsNamed() => Assert.Equal(("CPU", 70d), Read("{\"v\":{\"temp\":50,\"cpuTemp\":70}}") is var f ? (f.Hottest, f.Heat!.Value) : default);

    [Fact]
    public void WithoutReadingsNothingIsInvented()
    {
        var f = Read("{\"note\":\"The hub knows no computers yet.\"}");
        Assert.False(f.Fresh); Assert.Null(f.Gpu); Assert.Null(f.Heat); Assert.Null(f.Problem); Assert.Empty(f.Limits);
        Assert.Equal("–", GlassFacts.Count(f.AgentTokens));
    }

    [Theory]
    [InlineData(-5, "now")]
    [InlineData(0.5, "1 m")]
    [InlineData(59, "59 m")]
    [InlineData(77, "1 h 17 m")]
    [InlineData(120, "2 h")]
    [InlineData(200, "3 h")]
    public void SaysWhenALimitStartsAgain(double minutes, string text) => Assert.Equal(text, GlassFacts.When(Now.AddMinutes(minutes), Now));

    [Theory]
    [InlineData(0L, "0")]
    [InlineData(864334L, "864.3k")]
    [InlineData(2450000L, "2.45M")]
    public void CountsAreShort(long count, string text) => Assert.Equal(text, GlassFacts.Count(count));

    [Fact]
    public void NamesTheLoadedModels()
    {
        var f = Read("{\"loaded\":[{\"name\":\"coder:30b\",\"gpu\":18.6,\"active\":1},{\"name\":\"embed\",\"gpu\":null,\"active\":0}],\"today\":{\"decode\":{\"model\":\"coder:30b\",\"rate\":62.6}}}");
        Assert.Equal([new GlassModel("coder:30b", 18.6, true, 62.6), new GlassModel("embed", null, false, null)], f.Models);
    }

    [Theory]
    [InlineData("Tue 14:00", "Tue")]
    [InlineData("1 h 17 m", "1 h")]
    [InlineData("12 m", "12 m")]
    [InlineData("now", "now")]
    public void TheSmallTableShortensTheTime(string when, string text) => Assert.Equal(text, GlassFacts.Short(when));

    [Fact]
    public void TheClearEndReallyIsClear()
    {
        var clear = GlassLook.At(100, false); var frosted = GlassLook.At(0, false);
        Assert.Equal(0, clear.Blur); Assert.InRange(clear.Tint, 0, .2); Assert.InRange(frosted.Tint, .7, .85); Assert.True(frosted.Blur > 15);
    }

    [Fact]
    public void TheMoveStartsAndEndsExactlyOnBothWindows()
    {
        var page = new Avalonia.Rect(0, 0, 2560, 1400); var small = new Avalonia.Rect(2000, 20, 460, 120);
        Assert.Equal(page, GlassMove.Stage.Between(page, small, 0, false)); Assert.Equal(small, GlassMove.Stage.Between(page, small, 1, true));
        double before = page.Width;
        for (double t = .05; t < 1; t += .05) { double now = GlassMove.Stage.Between(page, small, t, false).Width; Assert.InRange(now, small.Width, before); before = now; }
    }

    [Theory]
    [InlineData("")]
    [InlineData("Inbox")]
    public void OnlyAPageWithAOneTimeNameIsPutAway(string id) => Assert.Throws<InvalidDataException>(() => SmallWindow.Hide(id));

    [Theory]
    [InlineData("")]
    [InlineData("Inbox")]
    public void OnlySuchAPageIsLookedFor(string id) { Assert.Throws<InvalidDataException>(() => SmallWindow.Meet(id)); Assert.Throws<InvalidDataException>(() => SmallWindow.Place(id)); }
}
