using System.Globalization;
using System.Text.Json;

namespace AiPulse;

internal static class ClusterMetrics
{
    internal sealed record Metric(string Key, string Label, string Unit, string Expression);
    internal sealed record Sample(double Value, long Timestamp);
    internal sealed record Series(IReadOnlyDictionary<string, string> Labels, IReadOnlyList<Sample> Points);
    internal sealed record Batch(string Name, IReadOnlyList<Series> Series, string? Error);

    internal static readonly Metric[] Node =
    [
        new("ready", "Readiness", "", "max by (node) (kube_node_status_condition{condition=\"Ready\",status=\"true\"})"),
        new("cpu", "CPU used", "cores", "sum by (instance) (1 - rate(node_cpu_seconds_total{mode=\"idle\"}[5m]))"),
        new("cpu_capacity", "CPU capacity", "cores", "max by (node) (kube_node_status_capacity{resource=\"cpu\"})"),
        new("memory", "Memory used", "GiB", "(node_memory_MemTotal_bytes - node_memory_MemAvailable_bytes) / 1073741824"),
        new("memory_capacity", "Memory capacity", "GiB", "max by (node) (kube_node_status_capacity{resource=\"memory\"}) / 1073741824"),
    ];
    internal static readonly Metric[] Workload =
    [
        new("ready", "Pod readiness", "", "max by (namespace,pod) (kube_pod_status_ready{condition=\"true\"})"),
        new("deployment", "Deployment generation", "", "max by (namespace,deployment) (kube_deployment_metadata_generation)"),
        new("crash", "Crash loop", "", "max by (namespace,pod,container) (kube_pod_container_status_waiting_reason{reason=\"CrashLoopBackOff\"})"),
        new("restarts", "Container restarts", "", "max by (namespace,pod,container) (kube_pod_container_status_restarts_total)"),
        new("cpu", "Container CPU", "cores", "sum by (namespace,pod,container) (rate(container_cpu_usage_seconds_total{container!=\"\",container!=\"POD\",pod!=\"\"}[5m]))"),
        new("memory", "Container working set", "GiB", "max by (namespace,pod,container) (container_memory_working_set_bytes{container!=\"\",container!=\"POD\",pod!=\"\"}) / 1073741824"),
    ];
    internal static readonly Metric[] Gpu =
    [
        new("nvidia_load", "NVIDIA GPU utilization", "%", "DCGM_FI_DEV_GPU_UTIL >= 0 <= 100"),
        new("nvidia_temp", "NVIDIA GPU temperature", "°C", "DCGM_FI_DEV_GPU_TEMP >= 0 <= 150"),
        new("nvidia_memory", "NVIDIA VRAM used", "GiB", "(DCGM_FI_DEV_FB_USED >= 0 < 10000000) / 1024"),
        new("amd_load", "AMD GPU graphics activity", "%", "GPU_GFX_ACTIVITY >= 0 <= 100"),
        new("amd_temp", "AMD GPU edge temperature", "°C", "GPU_EDGE_TEMPERATURE >= 0 <= 150"),
        new("amd_memory", "AMD VRAM used", "GiB", "(GPU_USED_VRAM >= 0 < 10000000) / 1073.741824"),
    ];

    static readonly HttpClient Client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = 4 * 1024 * 1024,
    };

    internal static bool TryEndpoint(string input, out Uri endpoint)
    {
        endpoint = null!;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 ||
            uri.Fragment.Length > 0 || (uri.Scheme != "https" && (uri.Scheme != "http" || !uri.IsLoopback))) return false;
        endpoint = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
        return true;
    }

    internal static string Group(IEnumerable<Metric> metrics) => string.Join(" or ", metrics.Select(metric =>
        $"label_replace(({metric.Expression}), \"aipulse_metric\", \"{metric.Key}\", \"__name__\", \".*\")"));

    internal static async Task<Batch> Query(Uri url, string name, string expression, long now, int seconds, CancellationToken stop)
    {
        int step = Math.Max(60, seconds / 360);
        var args = new Dictionary<string, string>
        {
            ["query"] = expression,
            ["timeout"] = "6s",
            ["lookback_delta"] = "2m",
            ["limit"] = "250",
        };
        if (seconds > 0)
        {
            args["start"] = (now - seconds).ToString(CultureInfo.InvariantCulture);
            args["end"] = now.ToString(CultureInfo.InvariantCulture);
            args["step"] = step.ToString(CultureInfo.InvariantCulture);
        }
        try
        {
            using var body = new FormUrlEncodedContent(args);
            using var response = await Client.PostAsync(new Uri(url, seconds == 0 ? "api/v1/query" : "api/v1/query_range"), body, stop).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new(name, [], $"Prometheus returned HTTP {(int)response.StatusCode}.");
            return new(name, Parse(await response.Content.ReadAsStringAsync(stop).ConfigureAwait(false), seconds == 0 ? "vector" : "matrix"), null);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return new(name, [], "Prometheus query timed out."); }
        catch (HttpRequestException) { return new(name, [], "Could not reach Prometheus or the response was too large."); }
        catch (JsonException) { return new(name, [], "Unexpected Prometheus response."); }
    }

    internal static IReadOnlyList<Series> Parse(string json, string type)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.Str("status") != "success" || root.Get("data").Str("resultType") != type ||
            root.Get("data").Get("result") is not { ValueKind: JsonValueKind.Array } result) throw new JsonException();
        var series = new List<Series>();
        foreach (var row in result.EnumerateArray().Take(250))
        {
            if (row.Get("metric") is not { ValueKind: JsonValueKind.Object } metadata) continue;
            var labels = new Dictionary<string, string>();
            foreach (var property in metadata.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.String) labels[property.Name] = property.Value.GetString()!;
            var points = new List<Sample>();
            if (type == "vector") Add(row.Get("value"));
            else if (row.Get("values") is { ValueKind: JsonValueKind.Array } values)
                foreach (var value in values.EnumerateArray().Take(512)) Add(value);
            if (points.Count > 0) series.Add(new(labels, points));

            void Add(JsonElement value)
            {
                if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 2 ||
                    value[0].ValueKind != JsonValueKind.Number || !value[0].TryGetDouble(out double time) || time is <= 0 or >= 253402300800 ||
                    value[1].ValueKind != JsonValueKind.String || !double.TryParse(value[1].GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ||
                    !double.IsFinite(number)) return;
                points.Add(new(number, (long)time));
            }
        }
        return series;
    }
}
