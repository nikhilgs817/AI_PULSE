using Xunit;

namespace AiPulse.Tests;

public sealed class ClusterMetricsTests
{
    [Fact]
    public void InstantSamplesPreserveWorkloadIdentityAndZero()
    {
        const string response = """
            {"status":"success","data":{"resultType":"vector","result":[
              {"metric":{"namespace":"inference","pod":"vllm-1","container":"vllm","aipulse_metric":"restarts"},"value":[1795910400.42,"0"]},
              {"metric":{"namespace":"inference","pod":"vllm-2"},"value":[1795910401,"NaN"]},
              {"metric":{"namespace":"inference","pod":"vllm-3"},"value":[1795910402,"+Inf"]}
            ]}}
            """;
        var series = Assert.Single(ClusterMetrics.Parse(response, "vector"));
        Assert.Equal("inference", series.Labels["namespace"]);
        Assert.Equal("vllm-1", series.Labels["pod"]);
        Assert.Equal("vllm", series.Labels["container"]);
        Assert.Equal(new ClusterMetrics.Sample(0, 1795910400), Assert.Single(series.Points));
    }

    [Fact]
    public void RangeSamplesKeepGapsAndRejectErrorResponses()
    {
        const string response = """
            {"status":"success","data":{"resultType":"matrix","result":[
              {"metric":{},"values":[[1795910400,"1.5"],[1795910460,"NaN"],[1795910520,"2.0"]]}
            ]}}
            """;
        var points = Assert.Single(ClusterMetrics.Parse(response, "matrix")).Points;
        Assert.Equal(new ClusterMetrics.Sample(1.5, 1795910400), points[0]);
        Assert.Equal(new ClusterMetrics.Sample(2, 1795910520), points[1]);
        Assert.Throws<System.Text.Json.JsonException>(() => ClusterMetrics.Parse("{\"status\":\"error\"}", "vector"));
    }

    [Theory]
    [InlineData("http://127.0.0.1:9090", true)]
    [InlineData("https://metrics.example.com/prometheus", true)]
    [InlineData("http://metrics.example.com", false)]
    [InlineData("https://user@metrics.example.com", false)]
    [InlineData("https://metrics.example.com/?token=secret", false)]
    public void EndpointRequiresHttpsOrLocalTunnelAndAcceptsNoUrlCredentials(string text, bool valid)
    {
        Assert.Equal(valid, ClusterMetrics.TryEndpoint(text, out var endpoint));
        if (valid) Assert.EndsWith("/", endpoint!.AbsoluteUri);
    }
}
