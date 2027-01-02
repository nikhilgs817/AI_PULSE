using System.Reflection;
using System.Text.Json.Nodes;
using CcMcp;

namespace AiPulse;

/// <summary>AI Pulse on the Command Center standard (cc/1): "AiPulse.exe --mcp" answers Command Center over stdio.
/// Settings are settings.json (Paths.Load/Save); the Google client secret comes back only as set or not set. A running
/// AI Pulse keeps its own copy of the settings, so a change needs a restart (and is kept only if AI Pulse doesn't save
/// over it first). One job, Back up now (the same as --backup-now), the app log, and the last backup in the status.</summary>
public static class AppControl
{
    static readonly string[] Restart = ["restart"];

    static readonly CcGroup[] Groups =
    [
        new("data", "Data and history", [
            new("RetentionDays", "Keep history (days)", "number", 90, Min: 7, Max: 365, Flags: Restart),
            new("CollectLogs", "Collect logs and crash records", "switch", true, Help: "For this desktop. Host Agents use their own settings file.", Flags: Restart),
            new("LogRetentionDays", "Keep logs (days)", "number", 14, Min: 1, Max: 365, Flags: Restart),
            new("ReadAgentUsage", "Read Claude Code and Codex usage", "switch", true, Flags: Restart),
            new("UsageRoots", "Extra usage folders", "list", Flags: Restart, Help: "One folder per line."),
            new("StartAtLogin", "Start at sign-in", "switch", false, Flags: Restart),
        ]),
        new("budgets", "Budgets", [
            new("DailyTokenBudget", "Daily token budget", "number", 0, Min: 0, Help: "0 is off.", Flags: Restart),
            new("DailyCostBudgetUsd", "Daily Claude Code cost budget (USD)", "number", 0, Min: 0, Help: "0 is off.", Flags: Restart),
        ]),
        new("local", "Local AI and metrics", [
            new("EnableGateway", "Gateway on", "switch", true, Flags: Restart),
            new("GatewayPort", "Gateway port", "number", 11435, Min: 1024, Max: 65535, Flags: ["restart", "confirm"]),
            new("TelemetryPort", "Telemetry port", "number", 4319, Min: 1024, Max: 65535, Flags: ["restart", "confirm"]),
            new("OllamaUrl", "Ollama address", "text", "http://127.0.0.1:11434", Flags: Restart),
            new("VllmEndpoints", "vLLM servers", "list", Flags: Restart, Help: "One address per line."),
            new("ClusterPrometheusUrl", "Cluster Prometheus address", "text", "", Flags: Restart),
            new("TemperatureWarning", "Temperature warning (°C)", "number", 90, Min: 40, Max: 110, Flags: Restart),
        ]),
        new("backups", "Backups", [
            new("BackupDirectory", "Backup folder", "path", Help: "Empty: the backups folder in AI Pulse's data.", Flags: Restart),
            new("BackupDailyCopies", "Daily copies to keep", "number", 3, Min: 1, Max: 30, Flags: Restart),
            new("BackupWeeklyCopies", "Weekly copies to keep", "number", 4, Min: 0, Max: 52, Flags: Restart),
            new("BackupBudgetMiB", "Backup space (MiB)", "number", 512, Min: 64, Max: 65536, Flags: Restart),
            new("HubCopyFolder", "Second copy of the Hub's backups", "path", Help: "A folder on another drive or a network share. Empty: off.", Flags: Restart),
        ]),
        new("drive", "Google Drive view", [
            new("DriveClientId", "OAuth client id", "text", "", Flags: Restart),
            new("DriveClientSecret", "OAuth client secret", "secret", Flags: Restart),
        ]),
    ];

    static PropertyInfo Prop(string key) => typeof(AppSettings).GetProperty(key) ?? throw new InvalidOperationException("No setting " + key);

    static IDictionary<string, object?> Read()
    {
        var s = Paths.Load();
        return Groups.SelectMany(g => g.Fields).ToDictionary(f => f.Key, f => Prop(f.Key).GetValue(s));
    }

    static CcWriteResult Write(IDictionary<string, object?> changes)
    {
        var s = Paths.Load();
        File.Copy(Paths.Settings, Paths.Settings + ".bak", true);
        foreach (var (key, value) in changes)
        {
            var p = Prop(key);
            var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            object? v = value switch
            {
                null => null,
                List<string> list => list,
                string text when t == typeof(string) => text.Length == 0 && p.PropertyType != typeof(string) ? null : text,
                _ => Convert.ChangeType(value, t, System.Globalization.CultureInfo.InvariantCulture)
            };
            if (key is ("BackupDirectory" or "HubCopyFolder") && v is string dir && dir.Length == 0) v = null;
            p.SetValue(s, v);
        }
        Paths.Save(s);
        return new CcWriteResult(Restart: true);
    }

    static CcStatus Status()
    {
        var s = Paths.Load();
        var vitals = new List<(string, string, string)>();
        // With a central Hub, the history that matters is the Hub's. This PC's own database is only what was here before.
        bool central = AppInvestigation.Central(s);
        if (central) { }
        else if (s.LastBackupError is { Length: > 0 }) vitals.Add(("Last backup", "failed", "warn"));
        else if (DateTimeOffset.TryParse(s.LastBackup, out var at))
            vitals.Add(("Last backup", $"{at.ToLocalTime():MMM d, h:mm tt}", DateTimeOffset.UtcNow - at < TimeSpan.FromDays(2) ? "ok" : "warn"));
        else vitals.Add(("Last backup", "never", "warn"));
        if (!central && File.Exists(Paths.Database)) vitals.Add(("History", $"{new FileInfo(Paths.Database).Length / 1048576.0:0.#} MB", "ok"));
        AppInvestigation.Vitals(s, vitals);
        if (central && s.HubCopyFolder is { Length: > 0 })
            vitals.Add(s.HubCopyError is { Length: > 0 } ? ("Second copy", "failed", "warn")
                : DateTimeOffset.TryParse(s.LastHubCopy, out var copied) ? ("Second copy", $"{copied.ToLocalTime():MMM d, h:mm tt}", DateTimeOffset.UtcNow - copied < TimeSpan.FromDays(2) ? "ok" : "warn")
                : ("Second copy", "not yet", "warn"));
        bool bad = !central && s.LastBackupError is { Length: > 0 };
        return new CcStatus(bad ? "warn" : "ok", bad ? "The last backup failed: " + s.LastBackupError : $"AI Pulse {Version} is set up.", vitals);
    }

    /// <summary>What the settings say about a daily job. They keep the last good time and the last error, not every run.</summary>
    static JsonObject Did(string? good, string? error)
    {
        var known = new JsonObject();
        if (!DateTimeOffset.TryParse(good, out var at)) return known;
        known["last_ok"] = at.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
        if (error is not { Length: > 0 }) known["missed"] = DateTimeOffset.UtcNow - at > TimeSpan.FromHours(26);
        return known;
    }

    static object BackupNow(JsonObject _, Action<double, string> progress)
    {
        var settings = Paths.Load();
        if (AppInvestigation.Connection(settings) is { } central)
        {
            progress(0.1, "The Hub is backing up its history");
            return Ask(central, async hub =>
            {
                var view = await HubBackups.Run(hub);
                return (object)new { hub = true, hosts = view.Hosts.Select(h => new { name = h.Name, copies = h.Files.Count, newest_bytes = h.Files.FirstOrDefault()?.Bytes ?? 0 }) };
            });
        }
        progress(0.1, "Backing up the history");
        using var store = new Storage(Paths.Database, settings.RetentionDays);
        string backup = store.Backup(Paths.Backups(settings), settings.BackupPolicy);
        progress(0.8, "Checking the backup");
        Storage.VerifyBackup(backup);
        settings = Paths.Load();
        settings.LastBackup = DateTimeOffset.UtcNow.ToString("O");
        settings.LastBackupError = null;
        Paths.Save(settings);
        return new { file = Path.GetFileName(backup), bytes = new FileInfo(backup).Length };
    }

    static T Ask<T>(FleetConnection connection, Func<HttpClient, Task<T>> work)
    {
        using var hub = FleetFiles.Client(connection);
        try { return Task.Run(() => work(hub)).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException) { throw new CcToolException(HubBackups.Explain(e)); }
    }

    static object CopyHubBackups(JsonObject _, Action<double, string> progress)
    {
        var settings = Paths.Load();
        if (AppInvestigation.Connection(settings) is not { } central) throw new CcToolException("AI Pulse isn't using a central Hub.");
        if (string.IsNullOrWhiteSpace(settings.HubCopyFolder)) throw new CcToolException("Set a folder for the second copy first.");
        string? done = null, error = null;
        try { done = Task.Run(() => HubBackups.CopyConfigured(settings, central, default, text => progress(0.3, text))).GetAwaiter().GetResult(); }
        catch (Exception e) { Paths.Log("hub-second-copy", e); error = HubBackups.Explain(e); }
        var latest = Paths.Load(); // a copy can take minutes: keep whatever else changed meanwhile
        latest.LastHubCopy = settings.LastHubCopy;
        latest.HubCopyError = settings.HubCopyError;
        Paths.Save(latest);
        return error == null ? new { result = done } : throw new CcToolException(error);
    }

    static string Version => typeof(AppControl).Assembly.GetName().Version?.ToString(3) ?? "0";

    /// <summary>What Command Center sees of a server: its jobs, its log and how many computers report to it.</summary>
    internal static CcServer ForServer(WebApi api, WebServer server) =>
        new HubControl(Paths.Root, api).AddTo(new CcServer("ai-pulse", "AI Pulse", Version, Path.Combine(Paths.Root, "logs", "cc-runs.json"))
            .AddLog("app", Path.Combine(Paths.Root, "logs", "app.log"))
            .SetStatus(() => server.Door.Problem() is { Length: > 0 } missing ? new CcStatus("warn", "Closed to everyone. " + missing)
                : !server.Ready() ? new CcStatus("warn", "The hub isn't ready yet")
                : new CcStatus("ok", "Running", [("Paired computers", WebServer.Computers.ToString(System.Globalization.CultureInfo.InvariantCulture), "ok")])));

    public static CcServer Build() =>
        AppInvestigation.AddTools(new HubControl(HubControl.DefaultFolder).AddTo(new CcServer("ai-pulse", "AI Pulse", Version, Path.Combine(Paths.Root, "logs", "cc-runs.json"))
            .AddSettings(Groups, Read, Write)
            .AddJob("backup_now", "Back up now", BackupNow, about: "Copies and checks AI Pulse's history now. With a central Hub, the Hub backs up every computer.", schedule: "Every day", health: () => Did(Paths.Load().LastBackup, Paths.Load().LastBackupError))
            .AddJob("copy_hub_backups", "Copy Hub backups to the second folder", CopyHubBackups, about: "Brings the second folder up to date with the Hub's backups.", schedule: "Every day", health: () => Did(Paths.Load().LastHubCopy, Paths.Load().HubCopyError))
            .AddLog("app", Path.Combine(Paths.Root, "logs", "app.log"))
            .SetStatus(Status)));
}
