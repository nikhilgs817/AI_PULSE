using System.Collections.Immutable;
using Microsoft.Data.Sqlite;

namespace AiPulse;

public sealed record InvestigationQuery(long Start,long End,long? Focus=null,string Metric="",string Model="",string Agent="");
public sealed record Spike(string Metric,string Label,string Unit,long Start,long Peak,long End,double Value,double Baseline);
/// <summary>Work that overlapped the interval. Busy is the union of its request times, so parallel calls are not counted twice.</summary>
public sealed record WorkloadShare(string Source,string Model,string Agent,int Requests,int Failed,double BusySeconds,double Overlap,long Input,long Output);
public sealed record ResourceShare(string Kind,string Name,double? GpuGiB,double? MemoryGiB,double? Cpu);
public sealed record TraceSummary(string TraceId,long StartMs,long EndMs,int Spans,string Services,bool Failed);
public sealed record MetricSummary(string Id,string Label,string Unit,double Average,double Peak,long PeakAt);
public sealed record Investigation(long Start,long End,long From,long To,Spike? Focus,List<MetricSummary> Metrics,List<Spike> Spikes,List<WorkloadShare> Workloads,
    List<ResourceShare> Resources,List<OperationEvent> Events,List<TraceSummary> Traces,List<LogEntry> Logs,List<RequestTrace> Requests,List<string> Findings);
public sealed record HostSpan(string HostId,string Host,RequestTrace Span);

public static class SpikeFinder
{
    /// <summary>
    /// Finds stretches that rise clearly above what is typical for the window. The threshold is the median plus the larger
    /// of a fixed rise and three robust deviations, so steady load, however high, is not a spike.
    /// </summary>
    public static List<Spike> Find(string metric,string label,string unit,IReadOnlyList<MetricPoint> points,double minimumRise,long bucket)
    {
        var found=new List<Spike>();
        if(points.Count<5)return found;
        double median=Median(points.Select(p=>p.Average));
        double threshold=median+Math.Max(minimumRise,3*1.4826*Median(points.Select(p=>Math.Abs(p.Average-median))));
        int i=0;
        while(i<points.Count)
        {
            if(points[i].Average<threshold){i++;continue;}
            int first=i,last=i,peak=i;
            // One quieter bucket inside a burst does not split it. A gap in the data does.
            for(int next=i+1;next<points.Count&&next-last<=2&&points[next].Time-points[last].Time<=bucket*2;next++)
                if(points[next].Average>=threshold){last=next;if(points[next].Maximum>points[peak].Maximum)peak=next;}
            found.Add(new(metric,label,unit,points[first].Time,points[peak].Time,points[last].Time+bucket,points[peak].Maximum,median));
            i=last+1;
        }
        return found.OrderByDescending(s=>s.Value-s.Baseline).Take(20).OrderBy(s=>s.Start).ToList();
    }
    static double Median(IEnumerable<double> values)
    {
        var sorted=values.Order().ToArray();
        return sorted.Length==0?0:sorted.Length%2==1?sorted[sorted.Length/2]:(sorted[sorted.Length/2-1]+sorted[sorted.Length/2])/2;
    }
}

public sealed partial class Storage
{
    public const string ModelGpu="workload.model.gpu:",ModelMemory="workload.model.memory:",AppCpu="workload.app.cpu:",AppMemory="workload.app.memory:";
    internal const long MaxInvestigation=31*86400L;
    static readonly (string Id,string? Fallback,string Label,string Unit,double Rise)[] SpikeMetrics=
    [
        ("gpu.load","gpu.engine","GPU utilization","%",20),("cpu.load",null,"CPU utilization","%",20),
        ("ram.used",null,"System memory","GiB",2),("gpu.local",null,"GPU local memory","GiB",1),
        // Integrated GPUs keep models here; it overlaps system RAM.
        ("gpu.shared",null,"GPU shared memory","GiB",1),
        ("gpu.temperature",null,"GPU temperature","°C",10),
    ];

    /// <summary>Everything recorded about one interval on this host. Reads one snapshot and never blocks collection.</summary>
    public Investigation Investigate(InvestigationQuery query,CancellationToken cancellation=default)
    {
        if(query.Start<0||query.End<=query.Start||query.End>J.Now+300||query.End-query.Start>MaxInvestigation||
            query.Metric.Length>512||query.Model.Length>512||query.Agent.Length>512)
            throw new InvalidDataException("Choose an interval of up to 31 days that ends now or earlier");
        var events=Journal(query.Start,query.End,query.Model,query.Agent,200);
        var logs=SearchLogs(new(query.Start,query.End,Level:"WARN",Limit:100),cancellation);
        return ReadHistorySnapshot(cancellation,(connection,transaction)=>
        {
            long bucket=HistoryBucket(query.Start,query.End);
            var metrics=new List<MetricSummary>();var spikes=new List<Spike>();
            foreach(var m in SpikeMetrics)
            {
                var points=ReadHistory(connection,transaction,m.Id,query.Start,query.End,m.Fallback,1,cancellation);
                if(points.Length==0)continue;
                var peak=points.MaxBy(p=>p.Maximum)!;
                metrics.Add(new(m.Id,m.Label,m.Unit,points.Average(p=>p.Average),peak.Maximum,peak.Time));
                spikes.AddRange(SpikeFinder.Find(m.Id,m.Label,m.Unit,points,m.Rise,bucket));
            }
            var focus=query.Focus is long at?spikes.Where(s=>(query.Metric==""||s.Metric==query.Metric)&&at>=s.Start-bucket*2&&at<=s.End+bucket*2)
                .OrderBy(s=>Math.Abs(s.Peak-at)).FirstOrDefault():null;
            // Attribute the spike itself. With no spike at the chosen time, look at the minutes around it.
            long from=focus?.Start??(query.Focus is long f?Math.Max(query.Start,f-bucket):query.Start);
            long to=focus?.End??(query.Focus is long g?Math.Min(query.End,g+bucket):query.End);
            var requests=OverlappingRequests(connection,transaction,from,to,query.Model,query.Agent);
            var workloads=Attribute(requests,from*1000,to*1000);
            var resources=Resources(connection,transaction,from,to);
            var traces=Summaries(connection,transaction,query.Start,query.End);
            var result=new Investigation(query.Start,query.End,from,to,focus,metrics,spikes.OrderBy(s=>s.Start).ToList(),workloads,resources,events,traces,logs,
                requests.OrderByDescending(r=>r.EndMs-r.StartMs).Take(200).OrderBy(r=>r.StartMs).ToList(),[]);
            return result with{Findings=InvestigationFindings.For(result)};
        });
    }

    static List<RequestTrace> OverlappingRequests(SqliteConnection connection,SqliteTransaction transaction,long from,long to,string model,string agent)
    {
        var rows=new List<RequestTrace>();
        using(var c=Command(connection,transaction,TraceSelect+"WHERE t.end_ms>=@p0 AND t.end_ms<=@p1+604800000 AND t.start_ms<=@p1 AND t.outcome NOT IN ('Agent run','Service span') AND (@p2='' OR t.model=@p2) AND (@p3='' OR t.agent=@p3 OR t.source=@p3) ORDER BY t.end_ms LIMIT 20000",from*1000,to*1000,model,agent))
        using(var r=c.ExecuteReader())while(r.Read())rows.Add(ReadTrace(r));
        // Tool usage such as Codex and Claude Code has tokens and a finish time but usually no trace.
        // OTLP usage repeats spans that are already counted, so it only fills in when a model has no spans.
        var traced=rows.Where(t=>t.SpanId!="").Select(t=>t.Model).ToHashSet();
        using(var c=Command(connection,transaction,"""
            SELECT id,source,model,time,coalesce(duration,0),input,output,status FROM usage
            WHERE time>=@p0 AND time<=@p1+86400 AND time*1000-coalesce(duration,0)<=@p1*1000 AND (@p2='' OR model=@p2) AND (@p3='' OR source=@p3 OR session=@p3)
            AND NOT EXISTS(SELECT 1 FROM request_traces t WHERE t.id=usage.id) ORDER BY time LIMIT 20000
            """,from,to,model,agent))
        using(var r=c.ExecuteReader())while(r.Read())
        {
            string source=r.GetString(1),name=r.GetString(2);
            if(source.Contains("OTLP",StringComparison.Ordinal)&&traced.Contains(name))continue;
            long end=r.GetInt64(3)*1000;string status=r.GetString(7);
            rows.Add(new(r.GetString(0),source,name,"","",end-(long)Math.Clamp(r.GetDouble(4),0,86400_000),end,null,null,null,null,r.GetInt64(5),r.GetInt64(6),0,status));
        }
        return rows;
    }

    internal static bool RequestFailed(RequestTrace t)=>t.Failed||t.HttpStatus>=400||t.Outcome.Contains("error",StringComparison.OrdinalIgnoreCase)||t.Outcome.StartsWith("Cancelled",StringComparison.Ordinal);

    internal static List<WorkloadShare> Attribute(IEnumerable<RequestTrace> requests,long fromMs,long toMs)=>
        requests.GroupBy(r=>(r.Source,r.Model,r.Agent)).Select(g=>
        {
            long busy=0,covered=long.MinValue;
            foreach(var r in g.OrderBy(r=>r.StartMs))
            {
                long start=Math.Max(Math.Max(r.StartMs,fromMs),covered),end=Math.Min(r.EndMs,toMs);
                if(end>start)busy+=end-start;
                covered=Math.Max(covered,Math.Min(r.EndMs,toMs));
            }
            return new WorkloadShare(g.Key.Source,g.Key.Model,g.Key.Agent,g.Count(),g.Count(RequestFailed),busy/1000.0,
                toMs>fromMs?busy/(double)(toMs-fromMs):0,g.Sum(r=>r.PromptTokens),g.Sum(r=>r.OutputTokens));
        }).OrderByDescending(w=>w.BusySeconds).ThenByDescending(w=>w.Input+w.Output).Take(20).ToList();

    static List<ResourceShare> Resources(SqliteConnection connection,SqliteTransaction transaction,long from,long to)
    {
        var values=new Dictionary<(string Kind,string Name),ResourceShare>();
        using var c=Command(connection,transaction,"""
            SELECT s.id,max(m.maximum),sum(m.total)/sum(m.count) FROM sensors s JOIN minute_metrics m ON m.id=s.id
            WHERE s.id>='workload.' AND s.id<'workload/' AND m.time BETWEEN @p0 AND @p1 GROUP BY s.id
            """,from/60*60,to);
        using var r=c.ExecuteReader();
        while(r.Read())
        {
            string id=r.GetString(0);double peak=r.GetDouble(1),average=r.GetDouble(2);
            foreach(var (prefix,kind) in new[]{(ModelGpu,"Model"),(ModelMemory,"Model"),(AppCpu,"App"),(AppMemory,"App")})
            {
                if(!id.StartsWith(prefix,StringComparison.Ordinal))continue;
                var key=(kind,id[prefix.Length..]);
                var row=values.GetValueOrDefault(key)??new(kind,key.Item2,null,null,null);
                values[key]=prefix==ModelGpu?row with{GpuGiB=peak}:prefix==AppCpu?row with{Cpu=average}:row with{MemoryGiB=peak};
            }
        }
        return values.Values.OrderByDescending(v=>v.Kind).ThenByDescending(v=>v.GpuGiB??0).ThenByDescending(v=>v.MemoryGiB??0).ToList();
    }

    static List<TraceSummary> Summaries(SqliteConnection connection,SqliteTransaction transaction,long start,long end)
    {
        using var c=Command(connection,transaction,"""
            SELECT t.run,min(t.start_ms),max(t.end_ms),count(*),group_concat(DISTINCT t.source),max(l.failed) FROM request_traces t JOIN span_links l ON l.id=t.id
            WHERE t.end_ms BETWEEN @p0 AND @p1 GROUP BY t.run ORDER BY max(l.failed) DESC,max(t.end_ms) DESC LIMIT 20
            """,start*1000,end*1000+999);
        using var r=c.ExecuteReader();var rows=new List<TraceSummary>();
        while(r.Read())rows.Add(new(r.GetString(0),r.GetInt64(1),r.GetInt64(2),r.GetInt32(3),r.GetString(4).Replace("OTLP · ","").Replace(",",", "),r.GetInt64(5)!=0));
        return rows;
    }

    /// <summary>Per-model and per-app consumption, stored with each hardware sample so that past use can be attributed later.</summary>
    internal static IEnumerable<Reading> WorkloadReadings(IEnumerable<ModelInfo> models,IEnumerable<AgentResource> apps)
    {
        foreach(var g in models.Where(m=>m.Name.Length is >0 and <=300).GroupBy(m=>m.Name).Take(20))
        {
            if(g.Any(m=>m.GpuGiB.HasValue))yield return new(ModelGpu+g.Key,"Model GPU memory",g.Key,"GiB",g.Sum(m=>m.GpuGiB??0),"Ollama");
            if(g.Any(m=>m.MemoryGiB.HasValue))yield return new(ModelMemory+g.Key,"Model memory",g.Key,"GiB",g.Sum(m=>m.MemoryGiB??0),"Ollama");
        }
        foreach(var app in apps.Take(20))
        {
            if(app.Cpu is double cpu)yield return new(AppCpu+app.App,"App CPU",app.App,"%",Math.Clamp(cpu,0,100),"Processes");
            yield return new(AppMemory+app.App,"App memory",app.App,"GiB",app.MemoryMiB/1024,"Processes");
        }
    }
}

/// <summary>Plain statements about an interval. They report overlap and timing and say when evidence is missing; they never claim proof.</summary>
public static class InvestigationFindings
{
    static string Clock(long t)=>DateTimeOffset.FromUnixTimeSeconds(t).ToLocalTime().ToString("HH:mm:ss");
    static string Value(double v,string unit)=>unit=="%"?$"{v:0}%":$"{v:0.#} {unit}";

    public static List<string> For(Investigation i)
    {
        var list=new List<string>();
        if(i.Metrics.Count==0)list.Add("No hardware samples were recorded in this interval, so spikes cannot be detected.");
        if(i.Focus is {} s)
            list.Add($"{s.Label} reached {Value(s.Value,s.Unit)} at {Clock(s.Peak)}. {Value(s.Baseline,s.Unit)} is typical for this interval.");
        else if(i.From!=i.Start||i.To!=i.End)
            list.Add("The selected time is not part of a detected spike. Attribution covers the minutes around it.");
        string period=i.Focus!=null?"the spike":"this period";
        var busy=i.Workloads.Where(w=>w.BusySeconds>0).ToList();
        if(busy.FirstOrDefault() is {} top)
        {
            string who=(top.Model==""?top.Source:top.Model)+(top.Agent!=""?" for "+top.Agent:"");
            string strength=top.Overlap>=.5&&(busy.Count<2||busy[1].Overlap<top.Overlap/2)?"Most likely workload":"Possible workload";
            list.Add($"{strength}: {who} was working for {Math.Min(1,top.Overlap)*100:0}% of {period} · {top.Requests:N0} request{(top.Requests==1?"":"s")}, {J.Count(top.Input+top.Output)} tokens.");
            if(busy.Count>1)list.Add($"{busy.Count-1} other workload{(busy.Count==2?"":"s")} overlapped it. Overlap shows timing, not how the hardware was shared.");
        }
        else if(i.Workloads.Count>0)list.Add("Recorded requests finished in "+period+" without a duration, so their overlap is unknown.");
        else list.Add("No recorded model request overlapped "+period+". Other programs, untraced clients or model loading may explain it.");
        long lead=i.Focus?.Start??i.From;
        foreach(var e in i.Events.Where(e=>e.Time>=lead-180&&e.Time<=i.To&&(e.Title.StartsWith("Loaded",StringComparison.Ordinal)||e.Title.StartsWith("Evicted",StringComparison.Ordinal)||e.Title.StartsWith("Deployment",StringComparison.Ordinal))).OrderBy(e=>e.Time).Take(3))
            list.Add(e.Title+(e.Time<=lead?$" · {lead-e.Time}s before it started":" · during it")+".");
        if(i.Resources.Where(r=>r.Kind=="Model"&&r.GpuGiB>0).MaxBy(r=>r.GpuGiB) is {} largest)
            list.Add($"{largest.Name} held {largest.GpuGiB:0.0} GiB of GPU memory.");
        if(i.Resources.Where(r=>r.Kind=="App"&&r.Cpu>=5).MaxBy(r=>r.Cpu) is {} app)
            list.Add($"{app.Name} processes used {app.Cpu:0}% of the CPU on average.");
        int failed=i.Workloads.Sum(w=>w.Failed);
        if(failed>0)list.Add($"{failed:N0} request{(failed==1?"":"s")} failed or were cancelled.");
        foreach(var e in i.Events.Where(e=>e.Title.StartsWith("Crash",StringComparison.Ordinal)).Take(3))list.Add($"{e.Title} at {Clock(e.Time)}.");
        int errors=i.Logs.Count(l=>LogText.Rank(l.Level)>=LogText.Rank("ERROR"));
        if(errors>0)list.Add($"{errors:N0} error log line{(errors==1?"":"s")} in the full interval.");
        return list;
    }

    public static string Report(Investigation i,string host)
    {
        static string Cell(string s)=>s.Replace("|","\\|").Replace("\n"," ");
        static string Local(long t)=>DateTimeOffset.FromUnixTimeSeconds(t).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz");
        var b=new System.Text.StringBuilder();
        b.AppendLine($"# Investigation · {host}").AppendLine().AppendLine($"{Local(i.Start)} to {Local(i.End)}").AppendLine().AppendLine("## Findings").AppendLine();
        foreach(var f in i.Findings)b.AppendLine("- "+f);
        b.AppendLine().AppendLine("## Hardware").AppendLine().AppendLine("| Metric | Average | Peak | At |").AppendLine("|---|---|---|---|");
        foreach(var m in i.Metrics)b.AppendLine($"| {m.Label} | {Value(m.Average,m.Unit)} | {Value(m.Peak,m.Unit)} | {Local(m.PeakAt)} |");
        b.AppendLine().AppendLine("## Workloads that overlapped").AppendLine().AppendLine("| Model | Agent | Source | Requests | Failed | Busy | Tokens in / out |").AppendLine("|---|---|---|---|---|---|---|");
        foreach(var w in i.Workloads)b.AppendLine($"| {Cell(w.Model)} | {Cell(w.Agent)} | {Cell(w.Source)} | {w.Requests} | {w.Failed} | {w.BusySeconds:0.0} s ({w.Overlap*100:0}%) | {w.Input:N0} / {w.Output:N0} |");
        b.AppendLine().AppendLine("## Events").AppendLine();
        foreach(var e in i.Events.OrderBy(e=>e.Time))b.AppendLine($"- {Local(e.Time)} · {Cell(e.Title)}");
        b.AppendLine().AppendLine("## Warnings and errors").AppendLine();
        foreach(var l in i.Logs.OrderBy(l=>l.TimeMs))b.AppendLine($"- {Local(l.Time)} · {l.Level} · {Cell(l.Source)} · {Cell(l.Message)}{(l.TraceId==""?"":" · trace "+l.TraceId)}");
        return b.ToString();
    }
}
