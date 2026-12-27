using System.Text.Json;
using System.Security.Cryptography;
using System.Text;

namespace AiPulse;

public record Reading(string Id, string Name, string Device, string Unit, double? Value, string Source);
public record ModelInfo(string Host, string Name, string State, double? MemoryGiB, double? GpuGiB, string Quantization, long Context, string Digest);
public record ProcessInfo(int Id, string Name, double? Cpu, double MemoryMiB);
public record Usage(string Id, string Source, string Model, string Session, long Time, long Input, long Output, long Cached, long CacheWrite, long Reasoning, double? DurationMs, double? DecodeRate, string Status);
public record SessionInfo(string Id, string Source, string Model, string State, long LastSeen, long Input, long Output, long Cached);
public record MetricPoint(long Time, double Average, double Minimum, double Maximum);
public record AlertInfo(string Key, string Title, string Detail, long Time, bool Active);
public record Endpoint(string Name, string Url);
public record UsageCoverage(string Source,long Records,long Tokens,long LastSeen);
public record TokenBreakdown(string Source,string Model,long Input,long Output,long Cached,long CacheWrite,long Reasoning,long Uncached,long Records,long Incomplete)
{
    public bool OnPrem=>IsOnPrem(Source);
    public static bool IsOnPrem(string source)=>source is "Ollama" or "AIPULSE Assistant" or "Ollama (OTLP)" or "vLLM (OTLP)";
    public bool Instrumented=>Source.Contains("OTLP",StringComparison.Ordinal);
    public bool HasMeasuredUsage=>Total>0||Incomplete<Records;
    public long Total=>Input+Output;
}

public sealed class AppSettings
{
    public AssistantSettings Assistant {get;set;}=new();
    public List<string> UsageRoots {get;set;}=[];
    public string? FleetConnectionFile {get;set;}
    /// <summary>Rules saved before 6.0. They move into the alert engine at the next start.</summary>
    public List<AlertRule> AlertRules {get;set;}=[];
    /// <summary>Send new critical incidents to AI Bridge for an explanation while the dashboard runs.</summary>
    public bool ExplainCriticalIncidents {get;set;}
    public string SelectedHostId {get;set;}="";
    public bool FleetDashboard {get;set;}
    public bool Compact { get; set; } = true;
    public bool Pinned { get; set; } = true;
    public bool CompactVertical { get; set; }
    public bool CompactLightTheme { get; set; }
    public bool DashboardLightTheme { get; set; }
    public List<string> OverviewTileOrder { get; set; } = [];
    public List<string> HiddenOverviewTiles { get; set; } = [];
    public Dictionary<string,OverviewTileSize> OverviewTileSizes { get; set; } = [];
    public List<CustomMetricWidget> CustomMetricWidgets { get; set; } = [];
    /// <summary>Named dashboards. Overview keeps its own layout.</summary>
    public List<Dashboard> Dashboards { get; set; } = [];
    public string ActiveDashboard { get; set; } = "";
    public List<string> HistoryGraphOrder { get; set; } = [];
    public List<string> HiddenHistoryGraphs { get; set; } = [];
    public Dictionary<string,OverviewTileSize> HistoryGraphSizes { get; set; } = [];
    public Dictionary<string,int> GraphRangeOverrides { get; set; } = [];
    public double? ChatLauncherRight { get; set; }
    public double? ChatLauncherBottom { get; set; }
    public bool SidebarCollapsed { get; set; }
    public List<string> CompactQuotaProviders { get; set; } = ["ChatGPT","Claude","Gemini"];
    public bool ReduceMotion { get; set; }
    public bool RequestSensorsAtLaunch { get; set; }
    public int RetentionDays { get; set; } = 90;
    /// <summary>Store operational log lines and Windows crash records so they can be searched.</summary>
    public bool CollectLogs { get; set; } = true;
    public int LogRetentionDays { get; set; } = 14;
    public bool StartAtLogin { get; set; }
    public bool ReadAgentUsage { get; set; } = true;
    public bool EnableGateway { get; set; } = true;
    public int MetricsPilotPort {get;set;}
    /// <summary>Daily token budget across all sources; 0 is off.</summary>
    public long DailyTokenBudget { get; set; }
    /// <summary>Daily budget for reported Claude Code cost in US dollars; 0 is off.</summary>
    public double DailyCostBudgetUsd { get; set; }
    /// <summary>Your own Google OAuth client (Google Cloud, Desktop app) for the Drive view. Empty until set.</summary>
    public string DriveClientId { get; set; } = "";
    public string DriveClientSecret { get; set; } = "";
    public int TelemetryPort {get;set;}=4319;
    public int GatewayPort { get; set; } = 11435;
    public string OllamaUrl { get; set; } = "http://127.0.0.1:11434";
    public string WifiInterfaceId { get; set; } = "";
    public List<Endpoint> RemoteEndpoints { get; set; } = [];
    // vLLM servers read directly from /metrics. 8000 is vLLM's default port; non-vLLM servers are ignored.
    public List<string> VllmEndpoints { get; set; } = ["http://127.0.0.1:8000"];
    public string ClusterPrometheusUrl { get; set; } = "";
    public double? X { get; set; }
    public double? Y { get; set; }
    public double CompactWidth { get; set; } = 650;
    public double CompactHeight { get; set; } = 450;
    public double TemperatureWarning { get; set; } = 90;
    public string? BackupDirectory { get; set; }
    public int BackupDailyCopies {get;set;}=3;
    public int BackupWeeklyCopies {get;set;}=4;
    public int BackupBudgetMiB {get;set;}=512;
    [System.Text.Json.Serialization.JsonIgnore]
    public BackupPolicy BackupPolicy=>new BackupPolicy(BackupDailyCopies,BackupWeeklyCopies,BackupBudgetMiB).Bounded();
    public string? LastBackup { get; set; }
    public string? LastBackupError { get; set; }
    /// <summary>A second place for the Hub's backups, such as a network drive. Empty is off.</summary>
    public string? HubCopyFolder { get; set; }
    public string? LastHubCopy { get; set; }
    public string? HubCopyError { get; set; }
}

public static class Paths
{
    static readonly object settingsGate=new();
    public static string Root { get; private set; } = "";
    internal static string DefaultRoot => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AI Pulse")
        : Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"), "ai-pulse");
    public static string Database => Path.Combine(Root,"data","pulse.db");
    public static string Settings => Path.Combine(Root,"settings.json");
    public static string Backups(AppSettings s) => string.IsNullOrWhiteSpace(s.BackupDirectory) ? Path.Combine(Root,"backups") : s.BackupDirectory;
    public static void Initialize(string[] args)
    {
        int ix=Array.IndexOf(args,"--data-dir");
        if(ix>=0&&(ix+1>=args.Length||string.IsNullOrWhiteSpace(args[ix+1])||
                  args[ix+1].StartsWith("--",StringComparison.Ordinal)||
                  ix+2<args.Length&&!args[ix+2].StartsWith("--",StringComparison.Ordinal)))
            throw new ArgumentException("Pass --data-dir followed by one quoted path.");
        Root=ix>=0 ? Path.GetFullPath(args[ix+1]) : DefaultRoot;
        foreach(var sub in new[]{"data","backups","logs","exports"}) Directory.CreateDirectory(Path.Combine(Root,sub));
    }
    public static AppSettings Load()
    {
        if(!File.Exists(Settings)) return new();
        try {var settings=JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Settings)) ?? new();settings.RetentionDays=Math.Clamp(settings.RetentionDays,7,365);return settings;}
        catch { File.Copy(Settings,Settings+".invalid-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"),true); return new(); }
    }
    public static void Save(AppSettings settings)
    {
        lock(settingsGate){
        var temp=Settings+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(settings,new JsonSerializerOptions{WriteIndented=true}));
        for(int attempt=0;;attempt++)
        {
            try{File.Move(temp,Settings,true);break;}
            catch(Exception e)when(attempt<5&&OperatingSystem.IsWindows()&&e is IOException or UnauthorizedAccessException){Thread.Sleep(50*(attempt+1));}
        }
        }
    }
    public static void Log(string component, Exception e)
    {
        // Exception bodies can contain request content. Persist only safe diagnostic classifications.
        try {var path=Path.Combine(Root,"logs","app.log"); if(File.Exists(path)&&new FileInfo(path).Length>2_000_000) File.Move(path,path+".previous",true);
        File.AppendAllText(path,$"{DateTimeOffset.UtcNow:O} {component}: {e.GetType().Name} (0x{e.HResult:X})\n");} catch { }
    }
    // For fixed, application-authored messages only (never request content or exception text).
    public static void Note(string component, string message)
    {
        try {var path=Path.Combine(Root,"logs","app.log"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);if(File.Exists(path)&&new FileInfo(path).Length>2_000_000)File.Move(path,path+".previous",true);
        File.AppendAllText(path,$"{DateTimeOffset.UtcNow:O} {component}: {message.ReplaceLineEndings(" ")}\n");} catch { }
    }
}

public static class J
{
    public static double? SensorValue(double? value,string unit)
    {
        if(value is not double number||!double.IsFinite(number))return null;
        if(unit=="%"&&(number<0||number>100))return null;
        if(unit=="°C"&&(number<=0||number>150))return null;
        if(unit is "GiB" or "MiB" or "B/s" or "RPM" or "MHz"&&number<0)return null;
        return number;
    }
    public static JsonElement Get(this JsonElement j,string key) => j.ValueKind==JsonValueKind.Object&&j.TryGetProperty(key,out var v)?v:default;
    public static string Str(this JsonElement j,string key,string fallback="") {var v=j.Get(key);return v.ValueKind==JsonValueKind.String?v.GetString()??fallback:fallback;}
    public static long Num(this JsonElement j,string key) {var v=j.Get(key);return v.ValueKind==JsonValueKind.Number&&v.TryGetInt64(out var n)?n:0;}
    public static double? Dbl(this JsonElement j,string key) {var v=j.Get(key);return v.ValueKind==JsonValueKind.Number&&v.TryGetDouble(out var n)&&double.IsFinite(n)?n:null;}
    public static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public static long DayStart(DateTimeOffset now,TimeZoneInfo zone)
    {
        var date=TimeZoneInfo.ConvertTime(now,zone).Date;
        return new DateTimeOffset(date,zone.GetUtcOffset(date)).ToUnixTimeSeconds();
    }
    public static long Timestamp(JsonElement j) => DateTimeOffset.TryParse(j.Str("timestamp"),out var t)?t.ToUnixTimeSeconds():Now;
    public static string Count(long n) => n>=1_000_000?$"{n/1_000_000.0:0.00}M":n>=1000?$"{n/1000.0:0.0}k":n.ToString("N0");
    public static string Size(double? v) => v.HasValue?$"{v:0.0} GiB":"—";
}
