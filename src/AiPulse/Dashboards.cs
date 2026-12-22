using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AiPulse;

/// <summary>A widget by its library id, or "metric:ID" and "chart:ID" for any reading. Width is 1 to 4 columns, Height 0 (automatic) to 8 steps.</summary>
public sealed record DashboardWidget(string Widget,int Width=0,int Height=0);
/// <summary>A named layout. It holds no readings, host names or credentials, so it can be shared.</summary>
public sealed record Dashboard
{
    public string Id {get;init;}="";
    public string Name {get;init;}="";
    /// <summary>Chart range in seconds.</summary>
    public int Seconds {get;init;}=3600;
    public List<DashboardWidget> Widgets {get;init;}=[];
}
public sealed record DashboardTemplate(string Name,string About,int Seconds,DashboardWidget[] Widgets);

public static class DashboardFiles
{
    public const string Format="aipulse-dashboards";
    public const int MaxDashboards=50,MaxWidgets=64,MaxBytes=1024*1024;
    const int Version=1;
    sealed record Item(string? Name,int Seconds,List<DashboardWidget?>? Widgets);
    sealed record Bundle(string? Format,int Version,List<Item?>? Dashboards);
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};

    public static string MetricId(string widget)=>widget.StartsWith("metric:",StringComparison.Ordinal)?widget[7..]:widget.StartsWith("chart:",StringComparison.Ordinal)?widget[6..]:"";
    static bool ValidMetric(string id)=>id.Length is >0 and <=512&&!id.Any(char.IsControl);

    /// <summary>Widgets made in chat are stored in this computer's settings. A file names the reading itself, so they work elsewhere.</summary>
    public static string Export(IEnumerable<Dashboard> dashboards,IEnumerable<CustomMetricWidget> custom)
    {
        var made=custom.ToDictionary(c=>c.Id,c=>"metric:"+c.MetricId);
        return JsonSerializer.Serialize(new Bundle(Format,Version,dashboards.Select(d=>(Item?)new Item(d.Name,d.Seconds,
            d.Widgets.Select(w=>(DashboardWidget?)(w with{Widget=made.GetValueOrDefault(w.Widget,w.Widget)})).ToList())).ToList()),Json);
    }

    /// <summary>Reads a file from anywhere: every value is checked, nothing in it is run, and unknown widgets are counted and left out.</summary>
    public static (List<Dashboard> Dashboards,int Skipped) Import(string text,IReadOnlyCollection<string> known,IReadOnlyCollection<string> taken)
    {
        if(Encoding.UTF8.GetByteCount(text)>MaxBytes)throw new InvalidDataException("The file is larger than 1 MB.");
        Bundle? bundle;
        try{bundle=JsonSerializer.Deserialize<Bundle>(text,Json);}
        catch(Exception e)when(e is JsonException or NotSupportedException){throw new InvalidDataException("This is not a readable JSON file.");}
        if(bundle?.Format!=Format||bundle.Dashboards==null)throw new InvalidDataException("This file does not contain AI Pulse dashboards.");
        if(bundle.Version>Version)throw new InvalidDataException("This file was made by a newer version of AI Pulse. Update first.");
        if(bundle.Dashboards.Count is 0 or >MaxDashboards)throw new InvalidDataException($"A file can hold 1 to {MaxDashboards} dashboards.");
        var names=taken.ToHashSet(StringComparer.CurrentCultureIgnoreCase);var result=new List<Dashboard>();int skipped=0;
        foreach(var item in bundle.Dashboards)
        {
            if(item?.Widgets==null||item.Widgets.Count>MaxWidgets)throw new InvalidDataException($"A dashboard can hold up to {MaxWidgets} widgets.");
            var widgets=new List<DashboardWidget>();
            foreach(var w in item.Widgets)
            {
                if(w?.Widget is not {} id||widgets.Any(o=>o.Widget==id)||!(MetricId(id) is {Length:>0} metric?ValidMetric(metric):known.Contains(id))){skipped++;continue;}
                widgets.Add(new(id,Math.Clamp(w.Width,0,4),Math.Clamp(w.Height,0,8)));
            }
            string name=Unique(CleanName(item.Name),names);names.Add(name);
            result.Add(new(){Id=Guid.NewGuid().ToString("N"),Name=name,Seconds=Math.Clamp(item.Seconds,900,365*86400),Widgets=widgets});
        }
        return (result,skipped);
    }
    public static string CleanName(string? name)
    {
        string clean=new string((name??"").Where(c=>!char.IsControl(c)).ToArray()).Trim();
        return clean.Length==0?"Dashboard":clean.Length>60?clean[..60].TrimEnd():clean;
    }
    public static string Unique(string name,IEnumerable<string> taken)
    {
        var names=taken.ToHashSet(StringComparer.CurrentCultureIgnoreCase);if(!names.Contains(name))return name;
        for(int n=2;;n++)if(!names.Contains($"{name} ({n})"))return $"{name} ({n})";
    }

    static DashboardWidget W(string widget,int width=0,int height=0)=>new(widget,width,height);
    public static readonly DashboardTemplate[] Templates=
    [
        new("AI workstation","This computer at a glance: load, memory, heat, models and agents",3600,
            [W("CPU UTILIZATION"),W("GPU UTILIZATION"),W("SYSTEM MEMORY"),W("GPU TEMPERATURE"),W("utilization"),W("gpu-memory"),W("models"),W("apps"),W("incidents"),W("storage")]),
        new("Ollama inference","Loaded models, GPU memory, tokens and the latest requests",3600,
            [W("LOADED MODELS"),W("ON-PREM TOKENS · TODAY"),W("GPU UTILIZATION"),W("metric:gpu.shared"),W("models"),W("gpu-memory"),W("utilization"),W("temperature"),W("requests",4)]),
        new("vLLM inference","Queue, KV cache, time to first token and server tokens",3600,
            [W("vLLM TOKENS · TODAY"),W("GPU UTILIZATION"),W("GPU LOCAL MEMORY"),W("GPU TEMPERATURE"),W("vllm",4),W("utilization"),W("gpu-memory")]),
        new("Kubernetes and K3s","Cluster readiness and restarts from Prometheus, with incidents",21600,
            [W("cluster",4),W("incidents"),W("health"),W("vllm",4)]),
        new("GPU performance","Load, memory, heat and power for tuning",3600,
            [W("GPU UTILIZATION"),W("GPU LOCAL MEMORY"),W("metric:gpu.shared"),W("GPU TEMPERATURE"),W("utilization"),W("gpu-memory"),W("temperature"),W("chart:gpu.power"),W("requests",4)]),
        new("Agent orchestration","Active agents, their starts, tokens and resource use",21600,
            [W("ACTIVE AGENTS"),W("AGENT SPAWNS · TODAY"),W("TOOL TOKENS · TODAY"),W("ON-PREM TOKENS · TODAY"),W("sessions",4),W("apps"),W("memory")]),
        new("Tokens and cost","Tokens by model and source, and the cost Claude Code reports",86400,
            [W("ON-PREM TOKENS · TODAY"),W("TOOL TOKENS · TODAY"),W("vLLM TOKENS · TODAY"),W("AGENT SPAWNS · TODAY"),W("token-models"),W("cost")]),
        new("Subscription usage","Claude, ChatGPT and Gemini limits, and what used them",86400,
            [W("subscription",4),W("token-models"),W("cost"),W("sessions",4)]),
        new("Infrastructure health","Hosts, disks, network, collectors and incidents",86400,
            [W("hosts",4),W("incidents"),W("health"),W("storage"),W("network"),W("memory"),W("temperature")]),
    ];
    public static Dashboard Create(DashboardTemplate template,IEnumerable<string> taken)=>
        new(){Id=Guid.NewGuid().ToString("N"),Name=Unique(template.Name,taken),Seconds=template.Seconds,Widgets=[..template.Widgets]};
}
