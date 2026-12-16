using AiPulse;
using Xunit;

public class MilestoneTests
{
    [Fact]
    public void MissingCollectorsNeverLookHealthy()
    {
        Assert.Equal("No source reports",MainWindow.CoverageSummary([]));
        Assert.Contains("1 unavailable",MainWindow.CoverageSummary([MainWindow.Health.Unavailable]));
        Assert.Equal(MainWindow.Health.Stale, MainWindow.Classify(new("Persistent Ollama capture","Connected","",1,1),200));
    }
}
