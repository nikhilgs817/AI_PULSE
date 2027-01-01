using System.Text.RegularExpressions;

namespace AiPulse;

/// <summary>One searchable log line. TimeMs is Unix milliseconds; Time (seconds) lets fleet replay apply the retention window.</summary>
public sealed record LogEntry(long TimeMs,string Level,string Source,string Message,string Model="",string Agent="",string TraceId="",string SpanId="")
{
    public long Time=>TimeMs/1000;
}
public sealed record LogQuery(long Start,long End,string Text="",string Level="",string Source="",string TraceId="",string Host="",int Limit=200);
public sealed record HostLog(string HostId,string Host,LogEntry Entry);

public static partial class LogText
{
    public const int MaxMessage=1000;
    public static readonly string[] Levels=["DEBUG","INFO","WARN","ERROR","FATAL"];
    public static int Rank(string level)=>Array.IndexOf(Levels,level);

    [GeneratedRegex(@"(?i)\b(bearer|basic)\s+[A-Za-z0-9._~+/=-]{8,}")]
    private static partial Regex Authorization();
    [GeneratedRegex(@"(?i)(['""]?\b[\w.-]*(?:password|passwd|pwd|secret|token(?!s)|api[_-]?key|access[_-]?key|authorization|cookie|credential)s?['""]?\s*[:=]\s*)(""[^""]*""|'[^']*'|[^\s,;&}]+)")]
    private static partial Regex Assignment();
    [GeneratedRegex(@"\b(?:sk|pk|rk|ghp|gho|ghs|github_pat|xox[abpr]|hf|glpat|AKIA|ASIA|AIza)[-_A-Za-z0-9]{12,}|\beyJ[\w-]{8,}\.[\w-]{8,}\.[\w-]*")]
    private static partial Regex KnownSecret();
    [GeneratedRegex(@"(?<=://)[^/\s:@]+:[^/\s@]+@")]
    private static partial Regex UrlCredentials();

    /// <summary>One bounded printable line with recognizable credentials removed. Pattern matching cannot catch every secret.</summary>
    public static string Clean(string? text)
    {
        if(string.IsNullOrWhiteSpace(text))return "";
        text=text[..Math.Min(text.Length,8000)];
        text=string.Concat(text.Select(c=>char.IsControl(c)?' ':c)).Trim();
        text=Authorization().Replace(text,"$1 [redacted]");
        text=Assignment().Replace(text,"$1[redacted]");
        text=KnownSecret().Replace(text,"[redacted]");
        text=UrlCredentials().Replace(text,"[redacted]@");
        return text.Length<=MaxMessage?text:text[..(MaxMessage-1)]+"…";
    }
    public static string Level(string? value)=>(value??"").Trim().ToUpperInvariant() switch
    {
        "TRACE" or "DEBUG"=>"DEBUG","WARN" or "WARNING"=>"WARN","ERROR" or "ERR"=>"ERROR",
        "FATAL" or "CRITICAL" or "PANIC"=>"FATAL",_=>"INFO"
    };
    // OpenTelemetry severity numbers: 1-4 trace, 5-8 debug, 9-12 info, 13-16 warn, 17-20 error, 21-24 fatal.
    public static string Severity(int number,string? text)=>number switch
    {
        >=21=>"FATAL",>=17=>"ERROR",>=13=>"WARN",>=9=>"INFO",>=1=>"DEBUG",_=>Level(text)
    };
}

public sealed partial class Storage
{
    public const int MaxLogRows=200_000,LogLinesPerMinute=300;
    int logRetentionDays=14;
    /// <summary>Logs age out sooner than metrics. Never longer than the host's history retention.</summary>
    public int LogRetentionDays {get=>Math.Min(Volatile.Read(ref logRetentionDays),RetentionDays);set=>Volatile.Write(ref logRetentionDays,Math.Clamp(value,1,365));}
    readonly Dictionary<string,(long Minute,int Count)> logRates=[];
    readonly Dictionary<string,long> recentLines=[];

    void InitializeLogs()=>Execute("""
        CREATE TABLE IF NOT EXISTS logs(id TEXT PRIMARY KEY,time INTEGER NOT NULL,level INTEGER NOT NULL,source TEXT NOT NULL,message TEXT NOT NULL,
            model TEXT NOT NULL,agent TEXT NOT NULL,trace TEXT NOT NULL,span TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS logs_time ON logs(time,id);
        CREATE INDEX IF NOT EXISTS logs_trace ON logs(trace) WHERE trace<>'';
        CREATE INDEX IF NOT EXISTS request_traces_run ON request_traces(run) WHERE run<>'';
        """);

    /// <summary>Stores a cleaned line once. Returns false for duplicates, repeats of the same text within a minute, lines outside retention and lines over the per-source rate limit.</summary>
    public bool PutLog(LogEntry entry)
    {
        long now=J.Now;
        if(entry.Time<now-LogRetentionDays*86400L||entry.Time>now+300)return false;
        entry=entry with{Message=LogText.Clean(entry.Message),Source=LogText.Clean(entry.Source)};
        if(entry.Message==""||entry.Source=="")return false;
        ValidateLog(entry);
        lock(gate)
        {
            // A retry loop repeats one line every few seconds. Traced lines always stay with their trace.
            string text=entry.Level+"\n"+entry.Source+"\n"+entry.Message;
            if(entry.TraceId==""&&recentLines.TryGetValue(text,out long last)&&entry.TimeMs>=last&&entry.TimeMs-last<60_000)return false;
            if(recentLines.Count>1000)recentLines.Clear();
            recentLines[text]=entry.TimeMs;
            if(Scalar("SELECT 1 FROM logs WHERE id=@p0",LogId(entry))!=null)return false;
            // A crash loop must not fill the disk or the upload queue.
            long minute=entry.Time/60;
            var rate=logRates.GetValueOrDefault(entry.Source);
            if(rate.Minute!=minute)rate=(minute,0);
            rate.Count++;
            if(logRates.Count>200&&!logRates.ContainsKey(entry.Source))logRates.Clear();
            logRates[entry.Source]=rate;
            if(rate.Count>LogLinesPerMinute)return false;
            if(rate.Count==LogLinesPerMinute)entry=entry with{Level="WARN",Message=$"More than {LogLinesPerMinute} lines in one minute from this source. The rest of this minute is not stored."};
            using var tx=db.BeginTransaction();
            LogCore(entry);AppendEvent("log",entry);tx.Commit();
            return true;
        }
    }
    static string LogId(LogEntry e)=>J.Hash(string.Join('\n',e.TimeMs,e.Level,e.Source,e.Message,e.TraceId,e.SpanId));
    void LogCore(LogEntry e)=>Execute("INSERT OR IGNORE INTO logs VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",
        LogId(e),e.TimeMs,LogText.Rank(e.Level),e.Source,e.Message,e.Model,e.Agent,e.TraceId,e.SpanId);

    internal static void ValidateLog(LogEntry e)
    {
        static void Text(string? s,int max){if(s==null||s.Length>max||s.Any(char.IsControl))throw new InvalidDataException("Invalid log text");}
        if(e.TimeMs<=0||LogText.Rank(e.Level)<0)throw new InvalidDataException("Invalid log level or time");
        Text(e.Message,LogText.MaxMessage);Text(e.Source,LogText.MaxMessage);Text(e.Model,512);Text(e.Agent,80);
        if(e.Message==""||e.Source=="")throw new InvalidDataException("Empty log entry");
        if(e.TraceId!=""&&!ValidId(e.TraceId,32)||e.SpanId!=""&&!ValidId(e.SpanId,16))throw new InvalidDataException("Invalid log trace identity");
    }

    public List<LogEntry> SearchLogs(LogQuery query,CancellationToken cancellation=default)
    {
        // Every word must appear somewhere in the line, its source, model, agent or trace ID.
        var words=query.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Take(8).Select(w=>w.ToLowerInvariant()).ToArray();
        string filter=string.Concat(words.Select((_,i)=>$" AND instr(lower(message||' '||source||' '||model||' '||agent||' '||trace),@p{i+6})>0"));
        var values=new object?[]{query.Start*1000,query.End*1000+999,Math.Max(0,LogText.Rank(query.Level)),query.Source,query.TraceId.ToUpperInvariant(),Math.Clamp(query.Limit,1,1000)}.Concat(words).ToArray();
        return ReadHistorySnapshot(cancellation,(connection,transaction)=>
        {
            using var c=Command(connection,transaction,"SELECT time,level,source,message,model,agent,trace,span FROM logs WHERE time BETWEEN @p0 AND @p1 AND level>=@p2 AND (@p3='' OR source=@p3) AND (@p4='' OR trace=@p4)"+filter+" ORDER BY time DESC,id LIMIT @p5",values);
            using var r=c.ExecuteReader();var rows=new List<LogEntry>();
            while(r.Read())rows.Add(ReadLog(r));
            return rows;
        });
    }
    static LogEntry ReadLog(Microsoft.Data.Sqlite.SqliteDataReader r)=>new(r.GetInt64(0),LogText.Levels[Math.Clamp(r.GetInt32(1),0,4)],r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),r.GetString(7));

    void RetainLogs(long now)
    {
        Execute("DELETE FROM logs WHERE time<@p0",(now-LogRetentionDays*86400L)*1000);
        Execute("DELETE FROM logs WHERE id IN (SELECT id FROM logs ORDER BY time DESC,id LIMIT -1 OFFSET @p0)",MaxLogRows);
    }

    /// <summary>Every stored span of one trace on this host. The hub joins the hosts.</summary>
    public List<RequestTrace> TraceSpans(string traceId,CancellationToken cancellation=default)
    {
        traceId=traceId.Trim().ToUpperInvariant();
        if(!ValidId(traceId,32))return [];
        return ReadHistorySnapshot(cancellation,(connection,transaction)=>
        {
            using var c=Command(connection,transaction,TraceSelect+"WHERE t.run IN (@p0,@p1) AND l.span IS NOT NULL ORDER BY t.start_ms,t.id LIMIT 1000",traceId,traceId.ToLowerInvariant());
            using var r=c.ExecuteReader();var rows=new List<RequestTrace>();
            while(r.Read())rows.Add(ReadTrace(r));
            return rows;
        });
    }
}
