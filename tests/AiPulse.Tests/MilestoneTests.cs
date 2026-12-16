using AiPulse;
using Xunit;

public class MilestoneTests
{
    [Fact]
    public void PlotTimeClampsToAxis()
    {
        Assert.Equal(100,TrendChart.At(-10,164,100,300));
        Assert.Equal(200,TrendChart.At(98,164,100,300));
        Assert.Equal(300,TrendChart.At(190,164,100,300));
    }
    [Fact]
    public void MissingCollectorsNeverLookHealthy()
    {
        Assert.Equal("No source reports",MainWindow.CoverageSummary([]));
        Assert.Contains("1 unavailable",MainWindow.CoverageSummary([MainWindow.Health.Unavailable]));
        Assert.Equal(MainWindow.Health.Stale, MainWindow.Classify(new("Persistent Ollama capture","Connected","",1,1),200));
    }
}
