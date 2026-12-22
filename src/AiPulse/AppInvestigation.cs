using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CcMcp;

namespace AiPulse;

/// <summary>
/// Read-only investigation tools for Command Center and AI agents. With a central dashboard they ask the hub, so every
/// paired host is available even while AI Pulse is closed. Otherwise they read this PC's own history.
/// </summary>
public static class AppInvestigation
{
    static JsonObject Text(string about) => new() { ["type"] = "string", ["description"] = about };
    static JsonObject Whole(string about) => new() { ["type"] = "integer", ["description"] = about };
    static JsonObject Schema(string[] required, params (string Name, JsonObject Type)[] fields)
    {
        var properties = new JsonObject();
        foreach (var (name, type) in fields) properties[name] = type;
        return new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()) };
    }
    const string When = "Local time such as 14:35 (today, or yesterday if that is still ahead) or 2026-12-21 14:35, or ISO 8601 with an offset.";

    public static CcServer AddTools(CcServer server) => server
        .AddTool("hosts", "The computers AI Pulse monitors, with their state and last sample.", _ => Hosts())
        .AddTool("investigate", "What happened on a host: hardware peaks, spikes, which models and agents were working, memory by model, events, crashes, traces, warnings and plain findings. Give 'at' to explain one moment, or only 'minutes' for the latest period. Overlap shows timing, not proof of cause.",
            Investigate, Schema([], ("at", Text(When)), ("minutes", Whole("Length of the interval, 5 to 44640. Default 60.")), ("host", Text("Host name or id. Default: this PC.")),
                ("model", Text("Only this model's requests.")), ("agent", Text("Only this agent or usage source."))))
        .AddTool("search_logs", "Search stored operational logs and crash records across every host, newest first. All words must match.",
            SearchLogs, Schema([], ("text", Text("Words to find in the message, source, model, agent or trace id.")), ("minutes", Whole("How far back. Default 1440.")),
                ("level", Text("Minimum level: DEBUG, INFO, WARN, ERROR or FATAL. Default WARN.")), ("host", Text("Only this host, by name or id.")), ("limit", Whole("At most this many lines, up to 500. Default 100."))))
        .AddTool("incidents", "Alert incidents, open ones first: rule, severity, host, what was happening, the likely cause if it was explained, and whether each notification went out. Also lists the rules and active maintenance windows.",
            Incidents, Schema([], ("open_only", new() { ["type"] = "boolean", ["description"] = "Only incidents that are still open." }), ("limit", Whole("At most this many, up to 100. Default 20."))))
        .AddTool("trace", "One distributed trace with the spans every host recorded for it.", Trace, Schema(["trace_id"], ("trace_id", Text("32 hexadecimal characters."))));

    static FleetConnection? Fleet(AppSettings s) => s.FleetDashboard && s.FleetConnectionFile is { } file && File.Exists(file) ? FleetFiles.Read<FleetConnection>(file) : null;

    internal static FleetConnection? Connection(AppSettings s) => Fleet(s);
    internal static bool Central(AppSettings s) => Fleet(s) != null;
    /// <summary>How fresh the Hub's own backups are, by the host that is worst off.</summary>
    internal static (string Label, string Value, string State) BackupVital(IReadOnlyCollection<HostSummary> hosts, DateTimeOffset now)
    {
        const string label = "Last backup";
        if (hosts.FirstOrDefault(h => h.BackupError is { Length: > 0 }) is { } failed) return (label, "failed for " + failed.Name, "warn");
        if (hosts.Count == 0 || hosts.Any(h => h.LastBackup == null)) return (label, hosts.Count == 0 ? "no hosts yet" : "not reported · update the Hub to 7.0.1", "warn");
        long oldest = hosts.Min(h => h.LastBackup!.Value);
        if (oldest == 0) return (label, "none yet", "warn");
        var at = DateTimeOffset.FromUnixTimeSeconds(oldest);
        return (label, $"{at.ToLocalTime():MMM d, h:mm tt}{(hosts.Min(h => h.BackupCopies) is { } n ? n == 1 ? " · 1 copy" : $" · {n} copies" : "")}", now - at < TimeSpan.FromDays(2) ? "ok" : "warn");
    }
    static T Hub<T>(FleetConnection connection, Func<HttpClient, Task<HttpResponseMessage>> send, int seconds = 20)
    {
        try
        {
            using var client = FleetFiles.Client(connection);
            client.Timeout = TimeSpan.FromSeconds(seconds);
            using var response = Task.Run(() => send(client)).GetAwaiter().GetResult();
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) throw new CcToolException("The hub doesn't know that request. Update the AI Pulse hub service to 5.0 or later.");
            if (!response.IsSuccessStatusCode) throw new CcToolException($"The AI Pulse hub refused the request ({(int)response.StatusCode}).");
            return Task.Run(() => response.Content.ReadFromJsonAsync<T>()).GetAwaiter().GetResult() ?? throw new CcToolException("The AI Pulse hub sent an empty answer.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { throw new CcToolException("The AI Pulse hub isn't answering. Check that the AIPULSEHub service is running."); }
    }
    static T Local<T>(AppSettings s, Func<Storage, T> work)
    {
        if (!File.Exists(Paths.Database)) throw new CcToolException("AI Pulse has no history on this PC yet.");
        try { using var store = Storage.OpenReadOnly(Paths.Database, s.RetentionDays); return work(store); }
        catch (InvalidOperationException e) { throw new CcToolException(e.Message); }
        catch (Microsoft.Data.Sqlite.SqliteException) { throw new CcToolException("AI Pulse's history can't be read right now. Try again shortly."); }
    }

    static List<HostSummary> HubHosts(FleetConnection hub, int seconds = 20) => Hub<List<HostSummary>>(hub, c => c.GetAsync("/fleet/v1/hosts"), seconds).Where(h => h.Status != "Revoked").ToList();
    static HostSummary Find(FleetConnection hub, string name)
    {
        var hosts = HubHosts(hub);
        if (name == "") name = hosts.Any(h => h.Name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) ? Environment.MachineName : hosts.Count == 1 ? hosts[0].Id : "";
        var found = hosts.Where(h => h.Id == name || h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count == 1 ? found[0] : throw new CcToolException((found.Count > 1 ? "Several hosts share that name; use an id. " : "Say which host. ") + "Hosts: " + string.Join(", ", hosts.Select(h => $"{h.Name} ({h.Id})")));
    }

    static string Arg(JsonObject a, string key) => a[key] is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToJsonString()).Trim() : "";
    static int Number(JsonObject a, string key, int fallback, int min, int max)
    {
        string text = Arg(a, key);
        if (text == "") return fallback;
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max ? n : throw new CcToolException($"{key} must be a whole number from {min} to {max}.");
    }

    /// <summary>Unix seconds for a time the user or an agent typed. A bare clock time is the most recent one.</summary>
    internal static long ParseTime(string text, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.NoCurrentDateDefault, out var parsed)) throw new CcToolException("Couldn't read that time. " + When);
        if (parsed.Kind != DateTimeKind.Unspecified) return new DateTimeOffset(parsed).ToUnixTimeSeconds();
        long Unix(DateTime d) => new DateTimeOffset(d, zone.GetUtcOffset(d)).ToUnixTimeSeconds();
        if (parsed.Year > 1) return Unix(parsed);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date + parsed.TimeOfDay;
        return Unix(today) <= now.ToUnixTimeSeconds() ? Unix(today) : Unix(today.AddDays(-1));
    }
    static string Stamp(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz");

    static object Hosts()
    {
        var s = Paths.Load();
        if (Fleet(s) is { } hub) return new { hosts = HubHosts(hub).Select(h => new { id = h.Id, name = h.Name, platform = h.Platform, state = h.Status, last_sample = h.SampledAt > 0 ? Stamp(h.SampledAt) : null, waiting_to_upload = h.QueueCount }) };
        return new { hosts = new[] { new { id = "local", name = Environment.MachineName, platform = OperatingSystem.IsWindows() ? "Windows" : "Ubuntu / Linux", state = "Local history" } } };
    }

    static object Investigate(JsonObject a)
    {
        var s = Paths.Load();
        long now = J.Now;
        int minutes = Number(a, "minutes", 60, 5, 44640);
        long? at = Arg(a, "at") is { Length: > 0 } text ? ParseTime(text, DateTimeOffset.UtcNow, TimeZoneInfo.Local) : null;
        if (at > now) throw new CcToolException("That time is still ahead.");
        long end = at is long t ? Math.Min(now, t + minutes * 30L) : now;
        var query = new InvestigationQuery(end - minutes * 60L, end, at, "", Arg(a, "model"), Arg(a, "agent"));
        string host = Environment.MachineName;
        Investigation found;
        if (Fleet(s) is { } hub)
        {
            var target = Find(hub, Arg(a, "host"));
            host = target.Name;
            found = Hub<Investigation>(hub, c => c.PostAsJsonAsync("/fleet/v1/investigate/" + target.Id, query));
        }
        else found = Local(s, store => store.Investigate(query));
        return new
        {
            host, start = Stamp(found.Start), end = Stamp(found.End), attributed_from = Stamp(found.From), attributed_to = Stamp(found.To),
            findings = found.Findings,
            metrics = found.Metrics.Select(m => new { metric = m.Label, unit = m.Unit, average = Math.Round(m.Average, 1), peak = Math.Round(m.Peak, 1), peak_at = Stamp(m.PeakAt) }),
            spikes = found.Spikes.Select(p => new { metric = p.Label, unit = p.Unit, value = Math.Round(p.Value, 1), typical = Math.Round(p.Baseline, 1), start = Stamp(p.Start), peak = Stamp(p.Peak), end = Stamp(p.End), explained = p == found.Focus }),
            workloads = found.Workloads.Select(w => new { model = w.Model, agent = w.Agent, source = w.Source, requests = w.Requests, failed = w.Failed, busy_seconds = Math.Round(w.BusySeconds, 1), overlap_percent = Math.Round(w.Overlap * 100), input_tokens = w.Input, output_tokens = w.Output }),
            resources = found.Resources.Select(r => new { kind = r.Kind, name = r.Name, gpu_gib = Round(r.GpuGiB), memory_gib = Round(r.MemoryGiB), cpu_percent = Round(r.Cpu) }),
            events = found.Events.Take(50).Select(e => new { time = Stamp(e.Time), title = e.Title, model = e.Model, agent = e.Agent }),
            traces = found.Traces.Select(x => new { trace_id = x.TraceId, start = Stamp(x.StartMs / 1000), milliseconds = x.EndMs - x.StartMs, spans = x.Spans, services = x.Services, failed = x.Failed }),
            logs = found.Logs.Take(30).Select(l => Line("", l))
        };
        static double? Round(double? v) => v is double d ? Math.Round(d, 1) : null;
    }
    static object Line(string host, LogEntry l) => new { time = Stamp(l.Time), host, level = l.Level, source = l.Source, message = l.Message, model = l.Model, agent = l.Agent, trace_id = l.TraceId };

    static object SearchLogs(JsonObject a)
    {
        var s = Paths.Load();
        string level = Arg(a, "level") is { Length: > 0 } wanted ? wanted.ToUpperInvariant() : "WARN";
        if (LogText.Rank(level) < 0) throw new CcToolException("level must be one of " + string.Join(", ", LogText.Levels) + ".");
        long now = J.Now;
        int limit = Number(a, "limit", 100, 1, 500);
        var query = new LogQuery(now - Number(a, "minutes", 1440, 1, 525600) * 60L, now, Arg(a, "text"), level, Limit: limit);
        if (query.Text.Length > 500) throw new CcToolException("text is too long.");
        List<HostLog> rows;
        if (Fleet(s) is { } hub)
        {
            if (Arg(a, "host") is { Length: > 0 } name) query = query with { Host = Find(hub, name).Id };
            rows = Hub<List<HostLog>>(hub, c => c.PostAsJsonAsync("/fleet/v1/logs", query));
        }
        else rows = Local(s, store => store.SearchLogs(query)).Select(e => new HostLog("", Environment.MachineName, e)).ToList();
        return new { count = rows.Count, more = rows.Count >= limit, lines = rows.Select(r => Line(r.Host, r.Entry)) };
    }

    static AlertingView Alerting(AppSettings s, int seconds = 20)
    {
        if (Fleet(s) is { } hub) return Hub<AlertingView>(hub, c => c.GetAsync("/fleet/v1/alerting"), seconds);
        // Without a hub the desktop app owns these files; reading them changes nothing.
        T Load<T>(string file, T empty) { file = Path.Combine(Paths.Root, file); return File.Exists(file) ? FleetFiles.Read<T>(file) : empty; }
        try
        {
            var config = Load("alerting.json", new AlertingView([], [], [], [], [], false));
            var incidents = Load("incidents.json", new List<AlertIncident>());
            return config with { Incidents = incidents.OrderByDescending(i => i.End == 0).ThenByDescending(i => i.Start).Take(100).ToList(), States = [] };
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { throw new CcToolException("The alert files can't be read right now. Try again shortly."); }
    }
    static object Incidents(JsonObject a)
    {
        var view = Alerting(Paths.Load());
        bool open = a["open_only"] is JsonValue v && v.TryGetValue<bool>(out var only) && only;
        long now = J.Now;
        return new
        {
            open = view.Incidents.Count(i => i.End == 0),
            runs_in = view.Service ? "Hub service" : "AI Pulse desktop, while it is open",
            incidents = view.Incidents.Where(i => !open || i.End == 0).Take(Number(a, "limit", 20, 1, 100)).Select(i => new
            {
                id = i.Id, severity = i.Severity, rule = i.Rule, host = i.Host, condition = i.Summary, started = Stamp(i.Start), ended = i.End == 0 ? null : Stamp(i.End),
                evidence = i.Evidence, likely_cause = i.Explanation, explained_by = i.ExplainedBy, not_notified_because = i.Held,
                notifications = i.Deliveries.Select(d => new { channel = d.Channel, kind = d.Kind, status = d.Status })
            }),
            rules = view.Rules.Select(r => new { name = r.Name, severity = r.Severity, on = r.Enabled, condition = AlertRules.Describe(r) }),
            maintenance_now = view.Windows.Where(w => AlertRules.Covers(w, now)).Select(w => w.Name)
        };
    }

    static object Trace(JsonObject a)
    {
        string id = Arg(a, "trace_id").ToUpperInvariant();
        if (!Storage.ValidId(id, 32)) throw new CcToolException("trace_id must be 32 hexadecimal characters.");
        var s = Paths.Load();
        var spans = Fleet(s) is { } hub ? Hub<List<HostSpan>>(hub, c => c.GetAsync("/fleet/v1/trace/" + id))
            : Local(s, store => store.TraceSpans(id)).Select(x => new HostSpan("", Environment.MachineName, x)).ToList();
        long first = spans.Count == 0 ? 0 : spans.Min(x => x.Span.StartMs);
        return new
        {
            trace_id = id, spans = MainWindow.TraceOrder(spans).Select(x => new
            {
                depth = x.Depth, host = x.Item.Host, service = x.Item.Span.Source, kind = x.Item.Span.Outcome, agent = x.Item.Span.Agent, model = x.Item.Span.Model,
                offset_ms = x.Item.Span.StartMs - first, milliseconds = x.Item.Span.EndMs - x.Item.Span.StartMs, failed = x.Item.Span.Failed, span_id = x.Item.Span.SpanId, parent_span_id = x.Item.Span.ParentSpanId
            })
        };
    }

    /// <summary>Whether monitoring itself is working, and what broke in the last day. Never fails the status call.</summary>
    public static void Vitals(AppSettings s, List<(string, string, string)> vitals)
    {
        if (Fleet(s) is not { } hub)
        {
            try { Add(Alerting(s)); } catch (CcToolException) { }
            return;
        }
        void Add(AlertingView view)
        {
            var open = view.Incidents.Where(i => i.End == 0).ToList();
            vitals.Add(("Open incidents", open.Count == 0 ? "none" : $"{open.Count} · {open[0].Rule}", open.Count == 0 ? "ok" : "warn"));
        }
        try
        {
            var hosts = HubHosts(hub, 4);
            vitals.Add(BackupVital(hosts, DateTimeOffset.UtcNow));
            int live = hosts.Count(h => h.Status == "Live");
            vitals.Add(("Hosts reporting", $"{live} of {hosts.Count}", live == hosts.Count && live > 0 ? "ok" : "warn"));
            long now = J.Now;
            var errors = Hub<List<HostLog>>(hub, c => c.PostAsJsonAsync("/fleet/v1/logs", new LogQuery(now - 86400, now, Level: "FATAL", Limit: 100)), 4);
            vitals.Add(("Crashes, 24 h", errors.Count == 0 ? "none" : $"{errors.Count} · last {DateTimeOffset.FromUnixTimeSeconds(errors[0].Entry.Time).ToLocalTime():MMM d, h:mm tt}", errors.Count == 0 ? "ok" : "warn"));
            Add(Alerting(s, 4));
        }
        catch (CcToolException e) { vitals.Add(("Monitoring hub", e.Message.StartsWith("The hub doesn't", StringComparison.Ordinal) ? "needs an update" : "not answering", "warn")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { vitals.Add(("Monitoring hub", "connection file unreadable", "warn")); }
    }
}
