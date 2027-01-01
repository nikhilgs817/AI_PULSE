using AiPulse;
using Xunit;

public class GpuAndBudgetTests
{
    [Fact]
    public void ParsesComputeProcesses()
    {
        var list = GpuDetails.ParseProcesses("""
            1234, /usr/bin/ollama, 5120
            99, C:\Program Files\Python\python.exe, [N/A]
            garbage line
            """);
        Assert.Equal(2, list.Count);
        Assert.Equal(new GpuProcess(1234, "ollama", 5120), list[0]);
        Assert.Equal("python.exe", list[1].Name);
        Assert.Null(list[1].MemoryMiB);
    }

    [Fact]
    public void ThrottleIgnoresIdleAndNamesRealReasons()
    {
        Assert.False(GpuDetails.ParseThrottle("0x0000000000000001")!.Active);
        var hot = GpuDetails.ParseThrottle("0x0000000000000044\n")!;
        Assert.True(hot.Active);
        Assert.Equal("power cap, thermal (hardware)", hot.Reasons);
        Assert.Null(GpuDetails.ParseThrottle("[Not Supported]"));
    }

    [Fact]
    public void BudgetsAreOffAtZero()
    {
        Assert.False(Budgets.Tokens(5_000_000, 0).Over);
        Assert.True(Budgets.Tokens(1_000_000, 1_000_000).Over);
        Assert.False(Budgets.Cost(2.5, 3).Over);
        Assert.True(Budgets.Cost(3.01, 3).Over);
        var day = Budgets.StartOfLocalDay(new DateTimeOffset(2026, 11, 25, 15, 30, 0, TimeSpan.FromHours(5.5)));
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.FromHours(5.5)).ToUnixTimeSeconds(), day);
    }

    static Dictionary<string,double?> Memory(double own,double ram,double shared)=>new(){["gpu.local.total"]=own,["ram.total"]=ram,["gpu.shared.total"]=shared};

    [Theory]
    [InlineData("AMD Radeon(TM) 8060S Graphics",1.8,126,63)]
    [InlineData("AMD Radeon(TM) 890M Graphics",4,60,30)]
    [InlineData("AMD Radeon 780M Graphics",4,60,30)]
    [InlineData("Intel(R) Arc(TM) 140V GPU (16GB)",4,31,18)]
    [InlineData("card0 GPU",0.5,62,31)]
    public void BuiltInGraphicsUseTheComputersMemory(string gpu,double own,double ram,double shared)
    {
        var v=Memory(own,ram,shared);
        Assert.True(GpuCapacity.SharesMemory(v,gpu));
        Assert.Equal(own+ram,GpuCapacity.ForModels(v,gpu));
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070",12)]
    [InlineData("AMD Radeon RX 7900 XTX",24)]
    [InlineData("AMD Radeon RX 7600S",8)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics",16)]
    public void ACardWithItsOwnMemoryKeepsItsLimit(string gpu,double own)
    {
        var v=Memory(own,64,32);
        Assert.False(GpuCapacity.SharesMemory(v,gpu));
        Assert.Equal(own,GpuCapacity.ForModels(v,gpu));
    }

    [Fact]
    public void UnknownGraphicsMemoryGivesNoLimit()=>Assert.Null(GpuCapacity.ForModels(new Dictionary<string,double?>{["ram.total"]=64},"AMD Radeon(TM) 8060S Graphics"));
}
