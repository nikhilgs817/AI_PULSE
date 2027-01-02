// CcMcp.cs: the Command Center standard (cc/1) for a C# desktop app (.NET 6 or later), in one file, no packages.
//
// Command Center starts "App.exe --mcp" and talks MCP over stdin/stdout (one JSON message per line). The app
// registers its settings, jobs, logs, status and own tools; this file answers the nine cc_* tools from them.
// Command Center starts a fresh process for each call, so job runs are saved to a small file (runsFile): a job
// keeps running after its call returns (the process waits for it before exiting) and any later process can report
// its progress. Settings are the app's own file; the app passes read and write functions. Secrets come back only as
// {"set": true|false}. Fields and jobs flagged "confirm", or "market_hours" while US markets are open, need confirm.
//
// Usage (in Main, before the app takes its single-instance lock):
//     if (args.Contains("--mcp")) return AppControl.Build().ServeStdio();
//
// The original lives in github.com/nikhilgs817/command-center kits/; each app keeps a copy.
#nullable enable
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CcMcp;

public sealed class CcToolException(string message) : Exception(message);

public sealed record CcField(string Key, string Label, string Type = "text", object? Default = null, string Help = "",
    string[]? Options = null, double? Min = null, double? Max = null, string[]? Flags = null)
{
    public string[] AllFlags => Flags ?? [];
}

public sealed record CcGroup(string Id, string Label, CcField[] Fields);

public sealed record CcStatus(string State, string Message, IReadOnlyList<(string Label, string Value, string State)>? Vitals = null);

public sealed record CcWriteResult(bool Restart = false, IReadOnlyDictionary<string, string>? Errors = null);

public sealed class CcServer
{
    public const string Protocol = "cc/1", KitVersion = "1.2.0";
    static readonly string[] McpVersions = ["2025-06-18", "2025-03-26", "2024-11-05"];
    static readonly string[] Types = ["text", "number", "switch", "choice", "secret", "path", "time", "list"];
    static readonly string[] KnownFlags = ["read_only", "restart", "confirm", "market_hours"];
    static readonly string[] CcTools = ["cc_info", "cc_status", "cc_settings_schema", "cc_settings_get", "cc_settings_set",
        "cc_jobs", "cc_job_run", "cc_job_status", "cc_logs"];

    readonly string id, name, version, runsFile;
    readonly DateTimeOffset started = DateTimeOffset.UtcNow;
    readonly List<CcGroup> groups = [];
    Func<IDictionary<string, object?>>? read;
    Func<IDictionary<string, object?>, CcWriteResult>? write;
    readonly Dictionary<string, Job> jobs = [];
    readonly Dictionary<string, string> logs = [];
    Func<CcStatus>? status;
    readonly Dictionary<string, Tool> tools = [];
    readonly ConcurrentDictionary<string, Thread> running = new();
    readonly object runsGate = new();
    public Action<string, string>? Audit;

    sealed record Job(string Id, string Label, string About, string? Schedule, string[] Flags, CcField[] Args,
        Func<JsonObject, Action<double, string>, object?> Run, Func<JsonObject>? Health);
    sealed record Tool(string Name, string Description, JsonObject Schema, bool ReadOnly, Func<JsonObject, object?> Run);

    /// <param name="runsFile">Where job runs are kept between processes, such as the app's logs folder.</param>
    public CcServer(string id, string name, string version, string runsFile)
    {
        this.id = id; this.name = name; this.version = version; this.runsFile = runsFile;
    }

    // ------------------------------------------------------------------ registration

    public CcServer AddSettings(IEnumerable<CcGroup> settings, Func<IDictionary<string, object?>> reader,
        Func<IDictionary<string, object?>, CcWriteResult> writer)
    {
        foreach (var g in settings)
        {
            foreach (var f in g.Fields)
            {
                if (!Types.Contains(f.Type)) throw new ArgumentException($"{f.Key}: unknown type {f.Type}");
                var bad = f.AllFlags.Except(KnownFlags).ToArray();
                if (bad.Length > 0) throw new ArgumentException($"{f.Key}: unknown flags {string.Join(",", bad)}");
            }
            groups.Add(g);
        }
        read = reader; write = writer;
        return this;
    }

    /// <summary>run(arguments, progress) runs on its own thread; progress(0..1, message). Its return value is the
    /// run's result; an exception fails the run with its message.
    /// health() tells what a schedule did: {"last_ok": time, "next_run": time, "missed": bool, "recent": [{"at", "ok",
    /// "text"}], "by_hand": bool, "due": time, "needs_ok": bool}, times in ISO 8601 with their offset, newest run first.
    /// Leave out what the app doesn't know. by_hand is otherwise true for a job without a schedule.</summary>
    public CcServer AddJob(string jobId, string label, Func<JsonObject, Action<double, string>, object?> run,
        string about = "", string? schedule = null, string[]? flags = null, CcField[]? args = null,
        Func<JsonObject>? health = null)
    {
        jobs[jobId] = new Job(jobId, label, about, schedule, flags ?? [], args ?? [], run, health);
        return this;
    }

    public CcServer AddLog(string source, string path) { logs[source] = path; return this; }

    public CcServer SetStatus(Func<CcStatus> fn) { status = fn; return this; }

    public CcServer AddTool(string toolName, string description, Func<JsonObject, object?> run, JsonObject? schema = null,
        bool readOnly = true)
    {
        if (toolName.StartsWith("cc_", StringComparison.Ordinal)) throw new ArgumentException("cc_ names are the standard's");
        tools[toolName] = new Tool(toolName, description, schema ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() }, readOnly, run);
        return this;
    }

    // ------------------------------------------------------------------ the cc_* tools

    IEnumerable<CcField> Fields => groups.SelectMany(g => g.Fields);

    JsonObject Info() => new()
    {
        ["id"] = id, ["name"] = name, ["version"] = version, ["protocol"] = Protocol, ["kit"] = KitVersion,
        ["tools"] = Arr(CcTools.Where(t => groups.Count > 0 || !t.StartsWith("cc_settings", StringComparison.Ordinal))),
        ["own_tools"] = Arr(tools.Keys.Order())
    };

    JsonObject Status()
    {
        var s = status?.Invoke() ?? new CcStatus("ok", "Running.");
        var vitals = new JsonArray();
        foreach (var v in s.Vitals ?? []) vitals.Add(new JsonObject { ["label"] = v.Label, ["value"] = v.Value, ["state"] = v.State });
        return new JsonObject
        {
            ["state"] = s.State is "ok" or "warn" or "down" ? s.State : "warn", ["message"] = s.Message, ["vitals"] = vitals,
            ["since"] = started.ToString("O"),
            ["running_jobs"] = Arr(LoadRuns().Where(r => (string?)r["state"] == "running").Select(r => (string)r["job"]!).Distinct())
        };
    }

    JsonObject Schema()
    {
        var gs = new JsonArray();
        foreach (var g in groups)
        {
            var fs = new JsonArray();
            foreach (var f in g.Fields)
            {
                var o = new JsonObject { ["key"] = f.Key, ["label"] = f.Label, ["type"] = f.Type, ["flags"] = Arr(f.AllFlags) };
                if (f.Help.Length > 0) o["help"] = f.Help;
                if (f.Options is not null) o["options"] = Arr(f.Options);
                if (f.Min is not null) o["min"] = f.Min;
                if (f.Max is not null) o["max"] = f.Max;
                if (f.Default is not null && f.Type != "secret") o["default"] = JsonSerializer.SerializeToNode(f.Default);
                fs.Add(o);
            }
            gs.Add(new JsonObject { ["id"] = g.Id, ["label"] = g.Label, ["fields"] = fs });
        }
        return new JsonObject { ["groups"] = gs };
    }

    JsonObject SettingsGet()
    {
        if (read is null) throw new CcToolException($"{name} has no settings here.");
        var current = read();
        var values = new JsonObject();
        foreach (var f in Fields)
        {
            current.TryGetValue(f.Key, out var v);
            v ??= f.Default;
            values[f.Key] = f.Type == "secret"
                ? new JsonObject { ["set"] = v is string s ? s.Length > 0 : v is not null }
                : JsonSerializer.SerializeToNode(v);
        }
        return new JsonObject { ["values"] = values };
    }

    JsonObject SettingsSet(JsonObject a)
    {
        if (write is null) throw new CcToolException($"{name} has no settings here.");
        if (a["changes"] is not JsonObject changes || changes.Count == 0) throw new CcToolException("changes must be an object of key: value");
        bool confirm = a["confirm"]?.GetValue<bool>() ?? false;
        var byKey = Fields.ToDictionary(f => f.Key);
        var ok = new Dictionary<string, object?>();
        var errors = new Dictionary<string, string>();
        var needs = new List<string>();
        foreach (var (key, node) in changes)
        {
            if (!byKey.TryGetValue(key, out var f)) { errors[key] = "not a setting"; continue; }
            if (f.AllFlags.Contains("read_only")) { errors[key] = "read-only here"; continue; }
            try { ok[key] = Coerce(f, node); }
            catch (FormatException e) { errors[key] = e.Message; continue; }
            if (f.AllFlags.Contains("confirm") || (f.AllFlags.Contains("market_hours") && MarketOpen(DateTime.UtcNow))) needs.Add(key);
        }
        if (needs.Count > 0 && !confirm)
            throw new CcToolException($"These need confirm: true (ask the user first): {string.Join(", ", needs)}");
        bool restart = false;
        if (ok.Count > 0)
        {
            var result = write(ok);
            foreach (var (k, v) in result.Errors ?? new Dictionary<string, string>()) { errors[k] = v; ok.Remove(k); }
            restart = result.Restart || ok.Keys.Any(k => byKey[k].AllFlags.Contains("restart"));
        }
        Audit?.Invoke("settings", string.Join(", ", ok.Keys));
        var errs = new JsonObject();
        foreach (var (k, v) in errors) errs[k] = v;
        return new JsonObject { ["applied"] = Arr(ok.Keys.Order()), ["errors"] = errs, ["restart_needed"] = restart };
    }

    JsonObject JobsList()
    {
        var runs = LoadRuns();
        var list = new JsonArray();
        foreach (var j in jobs.Values)
        {
            var last = runs.LastOrDefault(r => (string?)r["job"] == j.Id);
            var args = new JsonArray();
            foreach (var f in j.Args) args.Add(new JsonObject { ["key"] = f.Key, ["label"] = f.Label, ["type"] = f.Type });
            var item = new JsonObject
            {
                ["last_ok"] = (string?)runs.LastOrDefault(r => (string?)r["job"] == j.Id && (string?)r["state"] == "ok")?["finished"],
                ["next_run"] = null, ["missed"] = null, ["recent"] = null, ["by_hand"] = j.Schedule is null, ["due"] = null, ["needs_ok"] = null
            };
            try
            {
                if (j.Health?.Invoke() is { } known)
                    foreach (var key in item.Select(p => p.Key).ToArray())
                        if (known[key] is { } v) item[key] = v.DeepClone();
            }
            catch (Exception) { }       // the job stays in the list, with nothing claimed about it
            foreach (var (key, value) in new JsonObject
            {
                ["id"] = j.Id, ["label"] = j.Label, ["about"] = j.About, ["schedule"] = j.Schedule, ["flags"] = Arr(j.Flags),
                ["args"] = args, ["last_run"] = last?.DeepClone(), ["running"] = last is not null && (string?)last["state"] == "running"
            }) item[key] = value?.DeepClone();
            list.Add(item);
        }
        return new JsonObject { ["jobs"] = list };
    }

    JsonObject JobRun(JsonObject a)
    {
        string jobId = (string?)a["job"] ?? "";
        if (!jobs.TryGetValue(jobId, out var j)) throw new CcToolException($"No job '{jobId}'. Jobs: {string.Join(", ", jobs.Keys)}");
        bool confirm = a["confirm"]?.GetValue<bool>() ?? false;
        var last = LoadRuns().LastOrDefault(r => (string?)r["job"] == jobId);
        if (last is not null && (string?)last["state"] == "running") throw new CcToolException($"{j.Label} is already running (run {last["id"]}).");
        if ((j.Flags.Contains("confirm") || (j.Flags.Contains("market_hours") && MarketOpen(DateTime.UtcNow))) && !confirm)
            throw new CcToolException($"{j.Label} needs confirm: true (ask the user first).");
        var args = a["args"] as JsonObject ?? new JsonObject();
        string runId = Guid.NewGuid().ToString("N")[..12];
        var run = new JsonObject
        {
            ["id"] = runId, ["job"] = jobId, ["state"] = "running", ["progress"] = 0.0, ["message"] = "Starting", ["result"] = null,
            ["started"] = Now(), ["finished"] = null, ["log"] = new JsonArray()
        };
        SaveRun(run);
        Audit?.Invoke("job", jobId);
        var thread = new Thread(() => Execute(j, run, args)) { IsBackground = false, Name = "cc-job-" + jobId };
        running[runId] = thread;
        thread.Start();
        return new JsonObject { ["run"] = runId, ["job"] = jobId, ["state"] = "running" };
    }

    void Execute(Job j, JsonObject run, JsonObject args)
    {
        void Progress(double fraction, string message)
        {
            lock (run)
            {
                run["progress"] = Math.Clamp(fraction, 0, 1);
                if (message.Length > 0) { run["message"] = message; ((JsonArray)run["log"]!).Add($"{Now()} {message}"); }
            }
            SaveRun(run);
        }
        try
        {
            var result = j.Run(args, Progress);
            lock (run) { run["result"] = JsonSerializer.SerializeToNode(result); run["state"] = "ok"; run["progress"] = 1.0; if ((string?)run["message"] == "Starting") run["message"] = "Done"; }
        }
        catch (Exception e)
        {
            lock (run) { run["state"] = "failed"; run["message"] = $"{e.GetType().Name}: {e.Message}"; }
        }
        finally
        {
            lock (run) { run["finished"] = Now(); ((JsonArray)run["log"]!).Add($"{run["finished"]} {run["state"]}: {run["message"]}"); }
            SaveRun(run);
            running.TryRemove((string)run["id"]!, out _);
        }
    }

    JsonObject JobStatus(JsonObject a)
    {
        var runs = LoadRuns();
        if ((string?)a["run"] is { } runId)
            return runs.LastOrDefault(r => (string?)r["id"] == runId)?.DeepClone().AsObject()
                ?? throw new CcToolException($"No run '{runId}'.");
        var latest = new JsonArray();
        foreach (var j in jobs.Keys)
            if (runs.LastOrDefault(r => (string?)r["job"] == j) is { } r) { var c = r.DeepClone().AsObject(); c.Remove("log"); latest.Add(c); }
        return new JsonObject { ["runs"] = latest };
    }

    static readonly Regex Stamp = new(@"(\d{4}-\d\d-\d\d[ T]\d\d:\d\d:\d\d)"), Level = new(@"\b(DEBUG|INFO|WARNING|WARN|ERROR|CRITICAL|FATAL)\b");
    static readonly Dictionary<string, int> Levels = new() { ["DEBUG"] = 10, ["INFO"] = 20, ["WARN"] = 30, ["WARNING"] = 30, ["ERROR"] = 40, ["CRITICAL"] = 50, ["FATAL"] = 50 };

    JsonObject Logs(JsonObject a)
    {
        if (logs.Count == 0) return new JsonObject { ["sources"] = new JsonArray(), ["lines"] = new JsonArray() };
        string source = (string?)a["source"] ?? logs.Keys.First();
        if (!logs.TryGetValue(source, out var path)) throw new CcToolException($"No log '{source}'. Logs: {string.Join(", ", logs.Keys)}");
        int lines = Math.Clamp(a["lines"]?.GetValue<int>() ?? 200, 1, 2000);
        int minimum = Levels.GetValueOrDefault(((string?)a["level"] ?? "").ToUpperInvariant());
        string? since = ((string?)a["since"])?.Replace('T', ' ');
        var output = new JsonArray();
        foreach (var text in Tail(path, lines * (minimum > 0 || since is not null ? 4 : 1)))
        {
            var st = Stamp.Match(text.Length > 40 ? text[..40] : text);
            var lv = Level.Match(text.Length > 80 ? text[..80] : text);
            string? time = st.Success ? st.Groups[1].Value.Replace('T', ' ') : null;
            if (minimum > 0 && (!lv.Success || Levels[lv.Groups[1].Value] < minimum)) continue;
            if (since is not null && time is not null && string.CompareOrdinal(time, since[..Math.Min(19, since.Length)]) < 0) continue;
            output.Add(new JsonObject { ["time"] = time, ["level"] = lv.Success ? lv.Groups[1].Value : null, ["text"] = text });
        }
        while (output.Count > lines) output.RemoveAt(0);
        return new JsonObject { ["sources"] = Arr(logs.Keys), ["source"] = source, ["lines"] = output };
    }

    static IEnumerable<string> Tail(string path, int lines)
    {
        if (!File.Exists(path)) return [];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long size = fs.Length, start = Math.Max(0, size - lines * 400L);
        fs.Seek(start, SeekOrigin.Begin);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        var all = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        return all.Skip(Math.Max(0, all.Count - lines));
    }

    // ------------------------------------------------------------------ runs kept between processes

    List<JsonObject> LoadRuns()
    {
        lock (runsGate)
        {
            try
            {
                if (!File.Exists(runsFile)) return [];
                using var fs = new FileStream(runsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var list = JsonNode.Parse(fs) as JsonArray ?? [];
                var runs = list.OfType<JsonObject>().ToList();
                foreach (var r in runs)       // a run whose process is gone without finishing
                    if ((string?)r["state"] == "running" && !running.ContainsKey((string)r["id"]!) && (string?)r["pid"] is { } pid && !Alive(pid))
                    { r["state"] = "failed"; r["message"] = "The process running it ended before it finished."; }
                return runs;
            }
            catch (Exception e) when (e is IOException or JsonException) { return []; }
        }
    }

    void SaveRun(JsonObject run)
    {
        lock (runsGate)
        {
            var runs = LoadRuns();
            JsonObject copy;
            lock (run) { copy = run.DeepClone().AsObject(); }
            copy["pid"] = Environment.ProcessId.ToString();
            runs.RemoveAll(r => (string?)r["id"] == (string?)copy["id"]);
            runs.Add(copy);
            var keep = new JsonArray();
            var good = runs.Where(r => (string?)r["state"] == "ok").GroupBy(r => (string?)r["job"]).Select(g => g.Last()).ToHashSet();
            for (int i = 0; i < runs.Count; i++)     // the newest 50, and each job's last good run however old it is
                if (i >= runs.Count - 50 || good.Contains(runs[i])) keep.Add(runs[i].DeepClone());
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(runsFile))!);
            string temp = runsFile + ".tmp";
            File.WriteAllText(temp, keep.ToJsonString());
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(temp, runsFile, true); break; }
                catch (IOException) when (attempt < 10) { Thread.Sleep(30); }
            }
        }
    }

    static bool Alive(string pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(int.Parse(pid)); return !p.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException) { return false; }
    }

    // ------------------------------------------------------------------ values and market hours

    public static object? Coerce(CcField f, JsonNode? node)
    {
        string text = node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node?.ToJsonString() ?? "";
        switch (f.Type)
        {
            case "number":
                double d;
                if (node is JsonValue nv && nv.TryGetValue<double>(out var dd)) d = dd;
                else if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) throw new FormatException("must be a number");
                if (f.Min is { } min && d < min) throw new FormatException($"must be at least {min}");
                if (f.Max is { } max && d > max) throw new FormatException($"must be at most {max}");
                if (d == Math.Floor(d) && Math.Abs(d) < long.MaxValue) return (long)d;    // whole numbers stay integers
                return d;
            case "switch":
                if (node is JsonValue bv && bv.TryGetValue<bool>(out var b)) return b;
                return text.Trim().ToLowerInvariant() switch
                {
                    "1" or "true" or "yes" or "on" => true,
                    "0" or "false" or "no" or "off" or "" => false,
                    _ => throw new FormatException("must be on or off")
                };
            case "choice":
                if (f.Options is null || !f.Options.Contains(text)) throw new FormatException("must be one of " + string.Join(", ", f.Options ?? []));
                return text;
            case "list":
                if (node is JsonArray arr) return arr.Select(x => x?.ToString() ?? "").ToList();
                return text.Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            case "time":
                if (!Regex.IsMatch(text, "^([01][0-9]|2[0-3]):[0-5][0-9]$")) throw new FormatException("must be a time like 16:30");
                return text;
            default:
                return text;
        }
    }

    /// <summary>9:30 to 16:00 New York time, Monday to Friday; holidays count as open (safe side).</summary>
    public static bool MarketOpen(DateTime utc)
    {
        static DateTime NthSunday(int y, int m, int n)
        {
            var d = new DateTime(y, m, 1, 0, 0, 0, DateTimeKind.Utc);
            while (d.DayOfWeek != DayOfWeek.Sunday) d = d.AddDays(1);
            return d.AddDays(7 * (n - 1));
        }
        var et = utc.AddHours(utc >= NthSunday(utc.Year, 3, 2).AddHours(7) && utc < NthSunday(utc.Year, 11, 1).AddHours(6) ? -4 : -5);
        int minutes = et.Hour * 60 + et.Minute;
        return et.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && minutes >= 570 && minutes < 960;
    }

    // ------------------------------------------------------------------ MCP

    JsonArray ToolList()
    {
        JsonObject T(string n, string d, JsonObject? props = null, string[]? required = null, bool ro = true) => new()
        {
            ["name"] = n, ["description"] = d,
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = props ?? new JsonObject(), ["required"] = Arr(required ?? []) },
            ["annotations"] = new JsonObject { ["readOnlyHint"] = ro, ["destructiveHint"] = false, ["openWorldHint"] = false }
        };
        var list = new JsonArray
        {
            T("cc_info", $"{name}: id, version, the standard tools it has, its own tools."),
            T("cc_status", $"{name}: state (ok, warn, down), one-line message and vitals.")
        };
        if (groups.Count > 0)
        {
            list.Add(T("cc_settings_schema", $"{name}: its settings, grouped, with types, help and flags."));
            list.Add(T("cc_settings_get", $"{name}: current settings. Secrets come back only as set or not set."));
            list.Add(T("cc_settings_set", $"Change {name}'s settings. Flagged fields need confirm: true (ask the user first).",
                new JsonObject { ["changes"] = new JsonObject { ["type"] = "object" }, ["confirm"] = new JsonObject { ["type"] = "boolean" } }, ["changes"], false));
        }
        list.Add(T("cc_jobs", $"{name}: jobs that can be run, with arguments and last run."));
        list.Add(T("cc_job_run", $"Start one of {name}'s jobs. Flagged jobs need confirm: true (ask the user first).",
            new JsonObject { ["job"] = new JsonObject { ["type"] = "string", ["enum"] = Arr(jobs.Keys) }, ["args"] = new JsonObject { ["type"] = "object" }, ["confirm"] = new JsonObject { ["type"] = "boolean" } }, ["job"], false));
        list.Add(T("cc_job_status", $"{name}: a run's state, progress, result and log; without run, the latest run of each job.",
            new JsonObject { ["run"] = new JsonObject { ["type"] = "string" } }));
        list.Add(T("cc_logs", $"{name}: recent log lines.", new JsonObject
        {
            ["source"] = new JsonObject { ["type"] = "string", ["enum"] = Arr(logs.Keys) }, ["lines"] = new JsonObject { ["type"] = "integer" },
            ["level"] = new JsonObject { ["type"] = "string" }, ["since"] = new JsonObject { ["type"] = "string" }
        }));
        foreach (var t in tools.Values)
            list.Add(new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema.DeepClone(), ["annotations"] = new JsonObject { ["readOnlyHint"] = t.ReadOnly } });
        return list;
    }

    object? CallTool(string tool, JsonObject a) => tool switch
    {
        "cc_info" => Info(),
        "cc_status" => Status(),
        "cc_settings_schema" => Schema(),
        "cc_settings_get" => SettingsGet(),
        "cc_settings_set" => SettingsSet(a),
        "cc_jobs" => JobsList(),
        "cc_job_run" => JobRun(a),
        "cc_job_status" => JobStatus(a),
        "cc_logs" => Logs(a),
        _ => tools.TryGetValue(tool, out var t) ? t.Run(a) : throw new CcToolException($"{name} has no tool '{tool}'.")
    };

    /// <summary>One JSON-RPC message in, its answer out (null for notifications).</summary>
    public JsonObject? Handle(JsonObject msg)
    {
        var mid = msg["id"]?.DeepClone();
        string? method = (string?)msg["method"];
        if (method is null || mid is null) return null;
        var p = msg["params"] as JsonObject ?? new JsonObject();
        try
        {
            switch (method)
            {
                case "initialize":
                    string? asked = (string?)p["protocolVersion"];
                    return Result(mid, new JsonObject
                    {
                        ["protocolVersion"] = McpVersions.Contains(asked) ? asked : McpVersions[0],
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                        ["serverInfo"] = new JsonObject { ["name"] = id, ["title"] = name, ["version"] = version },
                        ["instructions"] = $"{name} on the Command Center standard ({Protocol}). Never ask for or repeat secrets; flagged changes need the user's confirmation."
                    });
                case "ping": return Result(mid, new JsonObject());
                case "tools/list": return Result(mid, new JsonObject { ["tools"] = ToolList() });
                case "tools/call":
                    object? value;
                    try { value = CallTool((string?)p["name"] ?? "", p["arguments"] as JsonObject ?? new JsonObject()); }
                    catch (CcToolException e) { return ToolError(mid, e.Message); }
                    catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException) { return ToolError(mid, $"Bad arguments: {e.Message}"); }
                    var node = value as JsonNode ?? JsonSerializer.SerializeToNode(value);
                    var res = new JsonObject
                    {
                        ["content"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = node?.ToJsonString() ?? "null" } },
                        ["isError"] = false
                    };
                    if (node is JsonObject o) res["structuredContent"] = o.DeepClone();
                    return Result(mid, res);
                default: return Error(mid, -32601, $"Method not found: {method}");
            }
        }
        catch (Exception e) { return Error(mid, -32603, $"{e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>Serves stdin/stdout until stdin closes, then waits for jobs it started (they keep running after
    /// their call returned) before returning the exit code.</summary>
    public int ServeStdio(TextReader? input = null, TextWriter? output = null)
    {
        input ??= new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        output ??= new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        string? line;
        while ((line = input.ReadLine()) is not null)
        {
            if (line.Trim().Length == 0) continue;
            JsonObject? answer;
            try { answer = JsonNode.Parse(line) is JsonObject m ? Handle(m) : Error(null, -32600, "Invalid request"); }
            catch (JsonException) { answer = Error(null, -32700, "Parse error"); }
            if (answer is not null) { output.WriteLine(answer.ToJsonString()); output.Flush(); }
        }
        foreach (var t in running.Values.ToArray()) t.Join(TimeSpan.FromMinutes(30));
        return 0;
    }

    /// <summary>On a server Command Center runs beside the app, not on the same machine. With CC_PRIVATE_PORT set, the
    /// same tools answer at /mcp on that port for the private network. Every call needs CC_MCP_TOKEN, 32 characters or
    /// more. Calls from a browser or through a proxy are refused. Returns null when CC_PRIVATE_PORT isn't set; dispose
    /// what it returns to stop.</summary>
    public IDisposable? ServePrivate(Func<string, string?>? env = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        string port = (env("CC_PRIVATE_PORT") ?? "").Trim(), token = (env("CC_MCP_TOKEN") ?? "").Trim();
        if (port == "") return null;
        if (!int.TryParse(port, out int number) || number is < 1 or > 65535) throw new ArgumentException("CC_PRIVATE_PORT must be a port number.");
        if (token.Length < 32) throw new ArgumentException("CC_PRIVATE_PORT needs CC_MCP_TOKEN with 32 characters or more.");
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://*:{number}/");
        listener.Start();
        var key = SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + token));
        var gate = new object();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext call;
                try { call = await listener.GetContextAsync(); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { if (listener.IsListening) continue; return; }
                _ = Task.Run(() => AnswerPrivate(call, key, gate));
            }
        });
        return listener;
    }

    void AnswerPrivate(HttpListenerContext call, byte[] key, object gate)
    {
        try
        {
            var (ask, reply) = (call.Request, call.Response);
            var names = ask.Headers.AllKeys.Select(k => (k ?? "").ToLowerInvariant());
            JsonObject? answer = null;
            if (names.Any(k => k is "origin" or "forwarded" || k.StartsWith("x-forwarded-", StringComparison.Ordinal) || k.StartsWith("cf-", StringComparison.Ordinal))) reply.StatusCode = 403;
            else if (ask.Url?.AbsolutePath != "/mcp") reply.StatusCode = 404;
            else if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(ask.Headers["Authorization"] ?? "")), key)) reply.StatusCode = 401;
            else if (ask.HttpMethod != "POST") reply.StatusCode = 405;
            else
            {
                var body = new MemoryStream();
                var part = new byte[16384];
                for (int n; body.Length <= 1_000_000 && (n = ask.InputStream.Read(part)) > 0;) body.Write(part, 0, n);
                if (body.Length > 1_000_000) reply.StatusCode = 413;
                else
                {
                    try { lock (gate) answer = JsonNode.Parse(body.ToArray()) is JsonObject m ? Handle(m) : Error(null, -32600, "Invalid request"); }
                    catch (JsonException) { answer = Error(null, -32700, "Parse error"); }
                    reply.StatusCode = answer is null ? 202 : 200;
                }
            }
            if (answer is not null)
            {
                var text = Encoding.UTF8.GetBytes(answer.ToJsonString());
                reply.ContentType = "application/json";
                reply.ContentLength64 = text.Length;
                reply.OutputStream.Write(text);
            }
            reply.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { call.Response.Abort(); }   // the caller went away
    }

    // ------------------------------------------------------------------ helpers

    static string Now() => DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
    static JsonArray Arr(IEnumerable<string> items) { var a = new JsonArray(); foreach (var i in items) a.Add(i); return a; }
    static JsonObject Result(JsonNode? mid, JsonNode result) => new() { ["jsonrpc"] = "2.0", ["id"] = mid, ["result"] = result };
    static JsonObject Error(JsonNode? mid, int code, string message) => new() { ["jsonrpc"] = "2.0", ["id"] = mid, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
    static JsonObject ToolError(JsonNode? mid, string text) => Result(mid, new JsonObject { ["content"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = text } }, ["isError"] = true });
}
