using Avalonia.Controls;
using Avalonia.Layout;

namespace AiPulse;

public sealed partial class MainWindow
{
    sealed record ClusterSnapshot(Uri Url, int Range, long Time, IReadOnlyList<ClusterMetrics.Batch> Values);
    static readonly (int Seconds, string Label)[] ClusterRanges =
        [(3600, "1 hour"), (21600, "6 hours"), (86400, "24 hours"), (7 * 86400, "7 days"), (90 * 86400, "90 days")];
    ClusterSnapshot? clusterSnapshot;
    Task? clusterRefresh;
    int clusterRange = 86400;
    (long Start,long End)? clusterZoom;
    string ClusterPrefix(Uri url)=>"[Cluster "+J.Hash(url.ToString())[..8]+"] ";
    void ClusterMarkers(Uri url,ClusterMetrics.Batch workload,long time)
    {
        if(workload.Error!=null)return;
        foreach(var series in workload.Series)
        {
            var labels=series.Labels;
            var key=labels.GetValueOrDefault("aipulse_metric");
            if(key is not ("deployment" or "crash" or "restarts")||series.Points.Count==0)continue;
            string target=string.Join("/",new[]{"namespace","deployment","pod","container"}.Select(n=>labels.GetValueOrDefault(n)).Where(v=>!string.IsNullOrWhiteSpace(v)));
            var store=localService.Store;
            var id="kube:"+J.Hash(url+"|"+key+"|"+target);
            double current=series.Points[^1].Value;
            bool known=double.TryParse(store.SyncState(id),System.Globalization.CultureInfo.InvariantCulture,out var previous);
            if(known&&previous==current)continue;
            if((known&&current>previous)||(key=="crash"&&current>0))
                store.RecordOperation(new(time,ClusterPrefix(url)+(key switch{"deployment"=>"Deployment revision","crash"=>"Crash loop",_=>"Container restart"})+" · "+target),false);
            store.SyncState(id,current.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    Control ClusterPage()
    {
        var stack = new StackPanel { Spacing = 12 };
        stack.Children.Add(Heading("Cluster", "K3s and Kubernetes telemetry from Prometheus"));
        var source = localService.Settings.ClusterPrometheusUrl;
        if (!ClusterMetrics.TryEndpoint(source, out var url))
        {
            stack.Children.Add(Message("Connect Prometheus", "Enter your cluster's Prometheus URL in Settings. Localhost port-forwarding and HTTPS are supported."));
            stack.Children.Add(OpenPage("Open Settings", "Settings"));
            return stack;
        }

        long now = J.Now;
        var data = clusterSnapshot;
        bool isCurrent = data is not null && data.Url == url && now - data.Time <= 90;
        RefreshCluster(url, now);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toolbar.Children.Add(Text("CPU graph range", 12, "#8ea3c0"));
        var picker = new ComboBox { ItemsSource = ClusterRanges.Select(range => range.Label).ToArray(),
            SelectedIndex = Array.FindIndex(ClusterRanges, range => range.Seconds == clusterRange), Width = 110 };
        Avalonia.Automation.AutomationProperties.SetName(picker, "Cluster CPU graph range");
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0 || ClusterRanges[picker.SelectedIndex].Seconds == clusterRange) return;
            clusterZoom=null;clusterRange = ClusterRanges[picker.SelectedIndex].Seconds;
            RenderBody();
        };
        toolbar.Children.Add(picker);
        stack.Children.Add(toolbar);

        if (!isCurrent)
        {
            stack.Children.Add(Text("Waiting for current cluster measurements…", 12, "#8da1bd"));
            return stack;
        }
        stack.Children.Add(Text($"Queried {DateTimeOffset.FromUnixTimeSeconds(data!.Time).ToLocalTime():MMM d, HH:mm:ss}", 11, "#8ea3c0"));
        if (data.Range == clusterRange)
        {
            var history = data.Values[3];
            if (history.Series.Count > 0)
            {
                var points = history.Series[0].Points.Select(p => new MetricPoint(p.Timestamp, p.Value, p.Value, p.Value)).ToList();
                stack.Children.Add(Card(new StackPanel { Spacing = 6, Children = {
                    Text("Cluster CPU used", 14, null, true),
                    new TrendChart { Height = 180, Unit = "cores", MaxValue = null, WindowStart = clusterZoom?.Start??data.Time - data.Range, WindowEnd = clusterZoom?.End??data.Time,
                        SelectWindow=(a,b)=>{clusterZoom=a<b?(a,b):null;RenderBody();},
                        Events=localService.Store.Journal(data.Time-data.Range,data.Time).Where(e=>e.Title.StartsWith(ClusterPrefix(url))).Select(e=>new ChartEvent(e.Time,e.Title)).ToArray(),
                        ExpectedIntervalSeconds = Math.Max(60, data.Range / 360), Series = [new("CPU", points.Where(p=>clusterZoom==null||p.Time>=clusterZoom.Value.Start&&p.Time<=clusterZoom.Value.End).ToList(), "#40d5ed")] },
                } }));
            }
            else stack.Children.Add(Message("Cluster CPU history", history.Error ?? "No historical samples in this range. Retention is managed by Prometheus."));
        }
        else stack.Children.Add(Text("Loading the selected range…", 12, "#8da1bd"));
        stack.Children.Add(ClusterTable(data.Values[0], ClusterMetrics.Node));
        stack.Children.Add(ClusterTable(data.Values[1], ClusterMetrics.Workload));
        stack.Children.Add(ClusterTable(data.Values[2], ClusterMetrics.Gpu));
        return stack;
    }

    void RefreshCluster(Uri url, long now)
    {
        var data = clusterSnapshot;
        if (clusterRefresh is not { IsCompleted: false } && (data is null || data.Url != url || data.Range != clusterRange || now - data.Time >= 30))
            clusterRefresh = LoadCluster(url, clusterRange, now);
    }

    async Task LoadCluster(Uri url, int range, long now)
    {
        var values = await Task.WhenAll(
            ClusterMetrics.Query(url, "Nodes", ClusterMetrics.Group(ClusterMetrics.Node), now, 0, CancellationToken.None),
            ClusterMetrics.Query(url, "Pods and containers", ClusterMetrics.Group(ClusterMetrics.Workload), now, 0, CancellationToken.None),
            ClusterMetrics.Query(url, "GPU devices", ClusterMetrics.Group(ClusterMetrics.Gpu), now, 0, CancellationToken.None),
            ClusterMetrics.Query(url, "Cluster CPU history", $"sum({ClusterMetrics.Node[1].Expression})", now, range, CancellationToken.None));
        try{ClusterMarkers(url,values[1],now);}catch(Exception ex){Paths.Log("cluster-events",ex);}
        clusterSnapshot = new(url, range, now, values);
        // Schedule after this task completes so a queued range can start on the next render.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (page is "Cluster" or "Dashboards" && !localService.Settings.Compact) RenderBody(); });
    }

    Control ClusterTable(ClusterMetrics.Batch batch, ClusterMetrics.Metric[] catalog)
    {
        if (batch.Series.Count == 0) return Message(batch.Name, batch.Error ?? "No current samples from the required exporters.");
        var metrics = catalog.ToDictionary(metric => metric.Key);
        var rows = new List<string[]>();
        foreach (var series in batch.Series)
        {
            var labels = series.Labels;
            if(labels.GetValueOrDefault("aipulse_metric")=="crash"&&series.Points[0].Value==0)continue;
            if (!labels.TryGetValue("aipulse_metric", out var metricKey) || !metrics.TryGetValue(metricKey, out var metric)) continue;
            string instance = labels.GetValueOrDefault("node") ?? labels.GetValueOrDefault("Hostname") ?? labels.GetValueOrDefault("instance") ?? "";
            string pod = string.Join(" / ", new[] { labels.GetValueOrDefault("namespace"), labels.GetValueOrDefault("deployment"), labels.GetValueOrDefault("pod"), labels.GetValueOrDefault("container") }.Where(s => !string.IsNullOrWhiteSpace(s)));
            string gpu = labels.GetValueOrDefault("UUID") ?? labels.GetValueOrDefault("gpu_id") ?? labels.GetValueOrDefault("gpu") ?? "";
            var target = string.Join(" · ", new[] { instance, pod, gpu }.Where(s => s.Length > 0));
            var sample = series.Points[0];
            string value = metric.Key == "ready" ? sample.Value > 0 ? "Ready" : "Not ready" : $"{sample.Value:0.##} {metric.Unit}".TrimEnd();
            rows.Add([target.Length > 0 ? target : "Cluster", metric.Label, value]);
        }
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(Text(batch.Name, 14, null, true));
        content.Children.Add(Table(["Target", "Measurement", "Value"], rows.OrderBy(row => row[0]).ThenBy(row => row[1]), "2*,*,*"));
        if (batch.Series.Count == 250) content.Children.Add(Text("Showing the first 250 series for this section.", 11, "#8da1bd"));
        return Card(content);
    }
}
