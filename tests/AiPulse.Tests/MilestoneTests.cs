using AiPulse;
using System;
using System.IO;
using Google.Protobuf;
using OpenTelemetry.Proto.Trace.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;
using Xunit;

public class MilestoneTests
{
    [Fact]
    public async System.Threading.Tasks.Task SharedSpansSurviveReplayAndBaseline()
    {
        var folder=Directory.CreateTempSubdirectory();
        try
        {
            using var db=new Storage(Path.Combine(folder.FullName,"test.db"));
            await using var receiver=new TelemetryReceiver(db,0);
            var request=new ExportTraceServiceRequest();
            var now=(ulong)J.Now*1000000000;
            foreach(var id in new[]{"1111111111111111","2222222222222222"})
            {
                var resource=new ResourceSpans();
                var scope=new ScopeSpans();
                var span=new Span{TraceId=ByteString.CopyFrom(Convert.FromHexString("12345678901234567890123456789012")),
                    SpanId=ByteString.CopyFrom(Convert.FromHexString(id)),StartTimeUnixNano=now-100000000,EndTimeUnixNano=now};
                if(id[0]=='2')span.ParentSpanId=ByteString.CopyFrom(Convert.FromHexString("1111111111111111"));
                scope.Spans.Add(span);resource.ScopeSpans.Add(scope);request.ResourceSpans.Add(resource);
            }
            receiver.Process(request);receiver.Process(request);
            Assert.Empty(db.Traces(0));
            Assert.Equal(2,db.Distributed(0).Count);
            using var mirror=new Storage(Path.Combine(folder.FullName,"copy.db"));
            mirror.ApplyBatch("test",db.Baseline(new()).Events,false);
            Assert.Contains(mirror.Distributed(0),t=>t.ParentSpanId=="1111111111111111"&&t.Run.Length==32);
        }
        finally{folder.Delete(true);}
    }
    [Theory]
    [InlineData("0",100)]
    [InlineData("0.75",25)]
    [InlineData("1",0)]
    [InlineData("-1",null)]
    [InlineData("null",null)]
    public void GeminiReadsOnlyReportedWeeklyLimits(string fraction,int? expected)
    {
        const string sample="""{"status":"SUCCESS","command":{"name":"usage","data":{"groups":[{"buckets":[{"id":"other"},{"id":"gemini-weekly","remaining_fraction":VALUE,"reset_time":"2031-12-25T15:00:00Z"}]}]}}}""";
        var json=sample.Replace("VALUE",fraction);
        var reading=GeminiQuota.Parse(json,DateTimeOffset.UnixEpoch);
        Assert.Equal((double?)expected,reading?.UsedPercent);
        Assert.Null(GeminiQuota.Parse(json,DateTimeOffset.MaxValue));
    }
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
