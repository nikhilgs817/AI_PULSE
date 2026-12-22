using System.Text.Json;
using Xunit;

namespace AiPulse.Tests;

public sealed class DashboardTests
{
    static readonly string[] known=["utilization","models","GPU UTILIZATION"];
    static string File(string widgets,string name="Lab",int version=1,string format=DashboardFiles.Format)=>
        $$"""{"format":"{{format}}","version":{{version}},"dashboards":[{"name":{{JsonSerializer.Serialize(name)}},"seconds":3600,"widgets":[{{widgets}}]}]}""";

    [Fact]
    public void ExportedDashboardsComeBackTheSame()
    {
        var board=new Dashboard{Id="a",Name="GPU · lab",Seconds=21600,Widgets=[new("utilization",4,3),new("metric:gpu.shared"),new("chart:cpu.load",2),new("custom:1",1,2)]};
        string text=DashboardFiles.Export([board],[new("custom:1","gpu.temperature","Heat")]);
        var (back,skipped)=DashboardFiles.Import(text,known,[]);
        var one=Assert.Single(back);
        Assert.Equal((0,"GPU · lab",21600),(skipped,one.Name,one.Seconds));
        Assert.Equal([new("utilization",4,3),new("metric:gpu.shared"),new("chart:cpu.load",2),new("metric:gpu.temperature",1,2)],one.Widgets);
        Assert.NotEqual("a",one.Id);
        Assert.DoesNotContain("custom:",text);
    }

    [Fact]
    public void ImportNeverReplacesAndLeavesOutWhatItDoesNotKnow()
    {
        var (back,skipped)=DashboardFiles.Import(File("""{"widget":"models","width":99,"height":-5},{"widget":"future"},{"widget":"models"},{"widget":"metric:"},{"widget":null},null,{"widget":"chart:a\nb"}"""),known,["lab","Lab (2)"]);
        Assert.Equal("Lab (3)",back[0].Name);
        Assert.Equal(new DashboardWidget("models",4,0),Assert.Single(back[0].Widgets));
        Assert.Equal(6,skipped);
        Assert.Equal("Dashboard",DashboardFiles.Import(File("","\u0007 "),known,[]).Dashboards[0].Name);
        Assert.Equal(60,DashboardFiles.Import(File("",new string('x',500)),known,[]).Dashboards[0].Name.Length);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"dashboards":[]}""")]
    [InlineData("""{"format":"aipulse-dashboards","version":1,"dashboards":[]}""")]
    [InlineData("""{"format":"aipulse-dashboards","version":1,"dashboards":[null]}""")]
    [InlineData("""{"format":"aipulse-dashboards","version":1,"dashboards":[{"name":"x"}]}""")]
    [InlineData("""{"format":"aipulse-dashboards","version":1,"dashboards":[{"name":"x","widgets":"many"}]}""")]
    public void UnusableFilesAreExplained(string text)=>Assert.NotEmpty(Assert.Throws<InvalidDataException>(()=>DashboardFiles.Import(text,known,[])).Message);

    [Fact]
    public void NewerAndOversizedFilesAreRefused()
    {
        Assert.Contains("newer version",Assert.Throws<InvalidDataException>(()=>DashboardFiles.Import(File("",version:2),known,[])).Message);
        Assert.Contains("1 MB",Assert.Throws<InvalidDataException>(()=>DashboardFiles.Import(new string(' ',DashboardFiles.MaxBytes+1),known,[])).Message);
        string many=string.Join(",",Enumerable.Range(0,65).Select(i=>$$"""{"widget":"metric:m{{i}}"}"""));
        Assert.Contains("64 widgets",Assert.Throws<InvalidDataException>(()=>DashboardFiles.Import(File(many),known,[])).Message);
    }

    [Fact]
    public void TemplatesCoverTheRoadmapAndRepeatedUseGetsItsOwnName()
    {
        Assert.Equal(["AI workstation","Ollama inference","vLLM inference","Kubernetes and K3s","GPU performance","Agent orchestration","Tokens and cost","Subscription usage","Infrastructure health"],DashboardFiles.Templates.Select(t=>t.Name));
        Assert.All(DashboardFiles.Templates,t=>Assert.Equal(t.Widgets.Length,t.Widgets.Select(w=>w.Widget).Distinct().Count()));
        Assert.Equal("GPU performance (2)",DashboardFiles.Create(DashboardFiles.Templates[4],["GPU performance"]).Name);
    }

    [Fact]
    public void DashboardsSurviveSettingsReload()
    {
        var settings=new AppSettings{Dashboards=[DashboardFiles.Create(DashboardFiles.Templates[0],[])],ActiveDashboard="x"};
        var back=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(settings.Dashboards[0].Widgets,back.Dashboards[0].Widgets);
        Assert.Empty(JsonSerializer.Deserialize<AppSettings>("{}")!.Dashboards);
    }
}
