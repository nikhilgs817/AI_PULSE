using System.Collections.Immutable;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace AiPulse;

public sealed partial class Storage : IDisposable
{
    readonly object gate=new();
    readonly SqliteConnection db;
    readonly string databasePath;
    readonly object backupGate=new();
    int retentionDays=90;
    public int RetentionDays {get=>Volatile.Read(ref retentionDays);set=>Volatile.Write(ref retentionDays,Math.Clamp(value,7,365));}
    /// <summary>Opens a database another process owns, for queries only. It is never created, checked or migrated here.</summary>
    public static Storage OpenReadOnly(string path,int retentionDays)=>new(path,retentionDays,new SqliteConnectionStringBuilder{DataSource=Path.GetFullPath(path),Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=5});
    Storage(string path,int retentionDays,SqliteConnectionStringBuilder readOnly)
    {
        RetentionDays=retentionDays;databasePath=readOnly.DataSource;
        db=new SqliteConnection(readOnly.ToString());
        try
        {
            db.Open();
            if(Scalar("SELECT 1 FROM sqlite_master WHERE name='logs'")==null)throw new InvalidOperationException("Open AI Pulse 5.0 or later once to update its database.");
        }
        catch{db.Dispose();throw;}
    }
    public Storage(string path,int retentionDays=90,bool replication=false,bool durable=false,bool checkLater=false)
    {
        RetentionDays=retentionDays;
        Replication=replication;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        databasePath=Path.GetFullPath(path);
        db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=databasePath,Pooling=false}.ToString());
        try
        {
        db.Open();
        // Reading gigabytes takes minutes after a restart. The Hub, the Agent and the web interface must work meanwhile, so theirs is checked alongside.
        bool deferCheck=(replication||durable||checkLater)&&new FileInfo(databasePath).Length>DeferredCheckBytes;
        if(!deferCheck&&Integrity()!="ok")throw new InvalidDataException(DamagedMessage);
        Execute("PRAGMA busy_timeout=5000; PRAGMA journal_mode=WAL; PRAGMA synchronous="+(replication||durable?"FULL":"NORMAL")+";");
        var version=Convert.ToInt32(Scalar("PRAGMA user_version"));
        if(version>1) throw new InvalidOperationException("Database belongs to a newer AI Pulse version.");
        Execute("""
        CREATE TABLE IF NOT EXISTS metrics(time INTEGER NOT NULL,id TEXT NOT NULL,value REAL NOT NULL,PRIMARY KEY(time,id)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS minute_metrics(time INTEGER NOT NULL,id TEXT NOT NULL,total REAL NOT NULL,count INTEGER NOT NULL,minimum REAL NOT NULL,maximum REAL NOT NULL,PRIMARY KEY(time,id)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS minute_metrics_sensor_time ON minute_metrics(id,time);
        CREATE TABLE IF NOT EXISTS sensors(id TEXT PRIMARY KEY,name TEXT,device TEXT,unit TEXT,source TEXT);
        CREATE TABLE IF NOT EXISTS usage(id TEXT PRIMARY KEY,source TEXT,model TEXT,session TEXT,time INTEGER,input INTEGER,output INTEGER,cached INTEGER,cache_write INTEGER,reasoning INTEGER,duration REAL,rate REAL,status TEXT);
        CREATE INDEX IF NOT EXISTS usage_time ON usage(time);
        CREATE INDEX IF NOT EXISTS usage_session ON usage(session);
        CREATE TABLE IF NOT EXISTS sessions(id TEXT PRIMARY KEY,source TEXT,model TEXT,state TEXT,last_seen INTEGER);
        CREATE TABLE IF NOT EXISTS checkpoints(path TEXT PRIMARY KEY,offset INTEGER,state TEXT);
        CREATE TABLE IF NOT EXISTS alerts(key TEXT PRIMARY KEY,title TEXT,detail TEXT,time INTEGER,active INTEGER);
        PRAGMA user_version=1;
        """);
        InitializeReplication();
        InitializeAccounting();
        InitializeAgentSpawns();
        InitializeClaudeCosts();
        InitializeRequestTraces();
        InitializeOperations();
        InitializeLogs();
        if(deferCheck)integrityCheck=Task.Factory.StartNew(CheckInBackground,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }
        catch{db.Dispose();throw;}
    }
    const string DamagedMessage="Monitoring database integrity check failed. Original files are preserved; use a verified backup or recovery copy.";
    internal static long DeferredCheckBytes=64L*1024*1024;
    readonly CancellationTokenSource closing=new();
    Task? integrityCheck;
    volatile bool damaged;
    /// <summary>Completes when a deferred integrity check has finished. Already complete when the check ran on open.</summary>
    internal Task IntegrityChecked=>integrityCheck??Task.CompletedTask;
    void CheckInBackground()
    {
        try
        {
            using var connection=OpenReadConnection();
            SQLitePCL.raw.sqlite3_progress_handler(connection.Handle!,1000,state=>((CancellationToken)state).IsCancellationRequested?1:0,closing.Token);
            using var c=Command(connection,null,"PRAGMA quick_check(1)");c.CommandTimeout=0;
            if(Convert.ToString(c.ExecuteScalar())!="ok")throw new InvalidDataException(DamagedMessage);
        }
        catch(Exception)when(closing.IsCancellationRequested){}
        catch(Exception e)when(e is InvalidDataException||e is SqliteException{SqliteErrorCode:11 or 26}){damaged=true;Paths.Log("database-integrity",e);} // corrupt or not a database
        catch(Exception e){Paths.Log("database-integrity-check",e);}
    }
    SqliteCommand Command(string sql,params object?[] values)=>damaged?throw new InvalidDataException(DamagedMessage):Command(db,null,sql,values);
    static SqliteCommand Command(SqliteConnection connection,SqliteTransaction? transaction,string sql,params object?[] values)
    {
        var c=connection.CreateCommand();c.CommandText=sql;
        if(transaction is not null)c.Transaction=transaction;
        for(int i=0;i<values.Length;i++) c.Parameters.AddWithValue("@p"+i,values[i]??DBNull.Value);
        return c;
    }
    void Execute(string sql,params object?[] values) {using var c=Command(sql,values);c.ExecuteNonQuery();}
    object? Scalar(string sql,params object?[] values) {using var c=Command(sql,values);return c.ExecuteScalar();}
    /// <summary>For demo data that is deleted on closing: don't wait for the disk after every write.</summary>
    internal void Throwaway(){lock(gate)Execute("PRAGMA synchronous=OFF");}
    public void Sample(long time,IEnumerable<Reading> readings)
    {
        var rows=readings.ToList();
        lock(gate){using var tx=db.BeginTransaction();SampleCore(time,rows);AppendEvent("sample",new SamplePayload(time,rows));tx.Commit();}
    }
    void SampleCore(long time,List<Reading> readings)
    {
        foreach(var r in readings)
        {
            Execute("INSERT INTO sensors VALUES(@p0,@p1,@p2,@p3,@p4) ON CONFLICT(id) DO UPDATE SET name=excluded.name,device=excluded.device,unit=excluded.unit,source=excluded.source",r.Id,r.Name,r.Device,r.Unit,r.Source);
            if(r.Value is not double v||!double.IsFinite(v))continue;
            using var c=Command("INSERT OR IGNORE INTO metrics VALUES(@p0,@p1,@p2)",time,r.Id,v);
            if(c.ExecuteNonQuery()==0)continue;
            Execute("INSERT INTO minute_metrics VALUES(@p0,@p1,@p2,1,@p2,@p2) ON CONFLICT(time,id) DO UPDATE SET total=total+excluded.total,count=count+1,minimum=min(minimum,excluded.minimum),maximum=max(maximum,excluded.maximum)",time/60*60,r.Id,v);
        }
    }
    public void PutUsage(Usage u)
    {
        if(u.Time<J.Now-RetentionDays*86400L||u.Time>J.Now+300)return;
        lock(gate){using var tx=db.BeginTransaction();UsageCore(u);AppendEvent("usage",u);tx.Commit();}
    }
    void UsageCore(Usage u)=>Execute("""
        INSERT INTO usage VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12)
        ON CONFLICT(id) DO UPDATE SET input=max(input,excluded.input),output=max(output,excluded.output),cached=max(cached,excluded.cached),cache_write=max(cache_write,excluded.cache_write),reasoning=max(reasoning,excluded.reasoning),model=CASE WHEN excluded.model='' THEN model ELSE excluded.model END,session=CASE WHEN excluded.session='' THEN session ELSE excluded.session END,duration=coalesce(excluded.duration,duration),rate=coalesce(excluded.rate,rate),status=excluded.status
        """,u.Id,u.Source,u.Model,u.Session,u.Time,Math.Max(0,u.Input),Math.Max(0,u.Output),Math.Max(0,u.Cached),Math.Max(0,u.CacheWrite),Math.Max(0,u.Reasoning),u.DurationMs,u.DecodeRate,u.Status);
    public void Session(string id,string source,string model,string state,long time)
    {
        var payload=new SessionPayload(id,source,model,state,time);
        lock(gate){using var tx=db.BeginTransaction();SessionCore(payload);AppendEvent("session",payload);tx.Commit();}
    }
    void SessionCore(SessionPayload s)=>Execute("INSERT INTO sessions VALUES(@p0,@p1,@p2,@p3,@p4) ON CONFLICT(id) DO UPDATE SET model=CASE WHEN excluded.model='' THEN model ELSE excluded.model END,state=excluded.state,last_seen=excluded.last_seen WHERE excluded.last_seen>=last_seen",s.Id,s.Source,s.Model,s.State,s.Time);
    public List<SessionInfo> Sessions(int days=1,string search="",long? start=null,long? end=null,string model="",string agent="")
    {
        lock(gate){using var c=Command("SELECT s.id,s.source,s.model,s.state,s.last_seen,coalesce(sum(u.input),0),coalesce(sum(u.output),0),coalesce(sum(u.cached),0) FROM sessions s LEFT JOIN usage u ON u.session=s.id AND u.time BETWEEN @p0 AND @p2 AND (@p3='' OR u.model=@p3) WHERE (s.last_seen BETWEEN @p0 AND @p2 OR u.id IS NOT NULL) AND (@p3='' OR s.model=@p3 OR u.id IS NOT NULL) AND (@p4='' OR s.source=@p4 OR s.id=@p4) AND (@p1='' OR instr(lower(s.id||' '||s.source||' '||s.model||' '||s.state),lower(@p1))>0) GROUP BY s.id ORDER BY s.last_seen DESC LIMIT 100",start??J.Now-days*86400L,search.Trim(),end??J.Now,model,agent);
        using var r=c.ExecuteReader();var rows=new List<SessionInfo>();while(r.Read())rows.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4),r.GetInt64(5),r.GetInt64(6),r.GetInt64(7)));return rows;}
    }
    public List<Usage> UsageSince(long since,string? source=null,int limit=20000,long? until=null,string model="",string agent="")
    {
        lock(gate){using var c=Command("SELECT * FROM usage"+ScopedUsage+" AND (@p4 IS NULL OR source=@p4) ORDER BY time DESC LIMIT @p5",since,until??long.MaxValue,model,agent,source,Math.Clamp(limit,1,20000));using var r=c.ExecuteReader();var rows=new List<Usage>();
        while(r.Read())rows.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4),r.GetInt64(5),r.GetInt64(6),r.GetInt64(7),r.GetInt64(8),r.GetInt64(9),r.IsDBNull(10)?null:r.GetDouble(10),r.IsDBNull(11)?null:r.GetDouble(11),r.GetString(12)));return rows;}
    }
    public (long Input,long Output,long Cached,long Requests) Totals(long since)
    {
        lock(gate)return Totals(db,null,since);
    }
    static (long Input,long Output,long Cached,long Requests) Totals(SqliteConnection connection,SqliteTransaction? transaction,long since,long end=long.MaxValue,string model="",string agent="")
    {
        using var command=Command(connection,transaction,"SELECT coalesce(sum(input),0),coalesce(sum(output),0),coalesce(sum(cached),0),count(*) FROM usage"+ScopedUsage+" AND source NOT LIKE '%OTLP%'",since,end,model,agent);
        using var reader=command.ExecuteReader();reader.Read();
        return(reader.GetInt64(0),reader.GetInt64(1),reader.GetInt64(2),reader.GetInt64(3));
    }
    public (string Model,double Rate,long Time)? LatestOllamaDecode(long since,long now)
    {
        lock(gate)
        {
            using var c=Command("SELECT model,rate,time FROM usage WHERE source='Ollama' AND status='Completed' AND rate>0 AND rate<=1e9 AND time BETWEEN @p0 AND @p1 ORDER BY time DESC,id DESC LIMIT 1",since,now);
            using var r=c.ExecuteReader();
            return r.Read()?(r.GetString(0),r.GetDouble(1),r.GetInt64(2)):null;
        }
    }
    public (long ActiveAgents,long Tokens,long OnPrem,long Tools) CompactActivity(long since,long now,string model="",string agent="")
    {
        lock(gate){using var c=Command("""
            SELECT (SELECT count(*) FROM sessions WHERE state IN ('Working','Recent activity') AND last_seen>=@p1-300 AND last_seen<=@p1 AND (@p2='' OR model=@p2) AND (@p3='' OR source=@p3 OR id=@p3))
                   +(SELECT count(DISTINCT agent||char(10)||run) FROM request_traces WHERE agent<>'' AND end_ms>=(@p1-300)*1000 AND end_ms<=(@p1+300)*1000 AND (@p2='' OR model=@p2) AND (@p3='' OR source=@p3 OR agent=@p3)),
                   coalesce(sum(input+output),0),
                   coalesce(sum(CASE WHEN source IN ('Ollama','AIPULSE Assistant') THEN input+output ELSE 0 END),0),
                   coalesce(sum(CASE WHEN source NOT IN ('Ollama','AIPULSE Assistant') THEN input+output ELSE 0 END),0)
            FROM usage WHERE time>=@p0 AND time<=@p1 AND source NOT LIKE '%OTLP%'
            """,since,now,model,agent);using var r=c.ExecuteReader();r.Read();return(r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3));}
    }
    public List<UsageCoverage> TokenCoverage(long now)
    {
        lock(gate){using var c=Command("SELECT source,count(*),sum(input+output),max(time) FROM usage WHERE time BETWEEN @p0 AND @p1 GROUP BY source ORDER BY source",now-RetentionDays*86400L,now);
        using var r=c.ExecuteReader();var rows=new List<UsageCoverage>();while(r.Read())rows.Add(new(r.GetString(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3)));return rows;}
    }
    public List<TokenBreakdown> TokenBreakdown(long since,long? until=null,string model="",string agent="")
    {
        // Aggregate in SQLite over the entire selected range, without UsageSince's display cap.
        lock(gate){using var c=Command("""
            SELECT source,model,sum(input),sum(output),sum(cached),sum(cache_write),sum(reasoning),
                   sum(max(0,input-cached-cache_write)),count(*),
                   sum(CASE WHEN status IN ('Completed','Reported') THEN 0 ELSE 1 END)
            FROM usage
            """+ScopedUsage+"GROUP BY source,model ORDER BY sum(input+output) DESC,source,model",since,until??J.Now,model,agent);
            using var r=c.ExecuteReader();var rows=new List<TokenBreakdown>();
            while(r.Read())rows.Add(new(r.GetString(0),r.GetString(1),r.GetInt64(2),r.GetInt64(3),r.GetInt64(4),r.GetInt64(5),r.GetInt64(6),r.GetInt64(7),r.GetInt64(8),r.GetInt64(9)));
            return rows;}
    }
    public void ExportUsage(string file,long since,long? until=null,string model="",string agent="")
    {
        // Stream the full retained range without the UI's row cap or an unbounded in-memory list.
        static string Q(string value){if(value.Length>0&&"=+-@\t\r".Contains(value[0]))value="'"+value;return "\""+value.Replace("\"","\"\"")+"\"";}
        lock(gate)
        {
            using var writer=new StreamWriter(file);
            writer.WriteLine("UTC,Source,Model,Session,InputTokens,OutputTokens,CachedInputTokens,CacheWriteTokens,ReasoningTokens,DurationMs,DecodeTokensPerSecond,Status");
            using var c=Command("SELECT * FROM usage"+ScopedUsage+"ORDER BY time DESC",since,until??J.Now,model,agent);using var r=c.ExecuteReader();
            while(r.Read())
            {
                var cells=new List<string>{Q(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(4)).ToString("O")),Q(r.GetString(1)),Q(r.GetString(2)),Q(r.GetString(3))};
                for(int i=5;i<=11;i++)cells.Add(r.IsDBNull(i)?"":Convert.ToString(r.GetValue(i),System.Globalization.CultureInfo.InvariantCulture)??"");
                cells.Add(Q(r.GetString(12)));writer.WriteLine(string.Join(',',cells));
            }
        }
    }
    public static long HistoryBucket(long since,long end)=>end-since>7*86400?3600:end-since>86400?300:60;
    SqliteConnection OpenReadConnection()
    {
        var connection=new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource=databasePath, Mode=SqliteOpenMode.ReadOnly, Pooling=false, DefaultTimeout=2
        }.ToString());
        try{connection.Open();return connection;}
        catch{connection.Dispose();throw;}
    }
    T ReadHistorySnapshot<T>(CancellationToken cancellation,Func<SqliteConnection,SqliteTransaction,T> read)
    {
        cancellation.ThrowIfCancellationRequested();
        using var connection=OpenReadConnection();
        SQLitePCL.raw.sqlite3_progress_handler(connection.Handle!,1000,state=>((CancellationToken)state).IsCancellationRequested?1:0,cancellation);
        try
        {
            using var transaction=connection.BeginTransaction(deferred:true);
            var result=read(connection,transaction);
            cancellation.ThrowIfCancellationRequested();
            return result;
        }
        catch(SqliteException) when(cancellation.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellation);
        }
    }
    internal HistoryPageSnapshot ReadHistoryPage(long since,long end,CancellationToken cancellation,string model="",string agent="")
    {
        long retentionStart=end-RetentionDays*86400L;
        return ReadHistorySnapshot(cancellation,(connection,transaction)=>
        {
            var totals=Totals(connection,transaction,Math.Max(since,retentionStart),end,model,agent);
            using var command=Command(connection,transaction,"""
                SELECT id,name,device,unit,EXISTS(
                    SELECT 1 FROM minute_metrics AS m WHERE m.id=s.id AND m.time>=@p0
                ) FROM sensors AS s ORDER BY name,device,id
                """,retentionStart);
            using var reader=command.ExecuteReader();
            var metrics=ImmutableArray.CreateBuilder<HistoryMetric>();
            while(reader.Read())
            {
                cancellation.ThrowIfCancellationRequested();
                metrics.Add(new(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetBoolean(4)));
            }
            return new HistoryPageSnapshot(totals.Input,totals.Output,totals.Cached,metrics.ToImmutable());
        });
    }
    internal ImmutableArray<ChartSeries> ReadMetricHistory(long since,long end,IReadOnlyList<MetricHistoryLine> lines,CancellationToken cancellation)
    {
        since=Math.Max(since,end-RetentionDays*86400L);
        return ReadHistorySnapshot(cancellation,(connection,transaction)=>
        {
            var series=ImmutableArray.CreateBuilder<ChartSeries>(lines.Count);
            foreach(var line in lines)
            {
                var points=ReadHistory(connection,transaction,line.SensorId,since,end,line.FallbackId,line.Scale,cancellation);
                if(!line.OmitWhenEmpty||points.Length>0)series.Add(new(line.Name,points,line.Color));
            }
            return series.ToImmutable();
        });
    }
    public List<MetricPoint> History(string id,long since,long? until=null,string? fallbackId=null)
    {
        lock(gate)return ReadHistory(db,null,id,since,until??J.Now,fallbackId,1,CancellationToken.None).ToList();
    }
    static ImmutableArray<MetricPoint> ReadHistory(SqliteConnection connection,SqliteTransaction? transaction,string id,long since,long end,string? fallbackId,double scale,CancellationToken cancellation)
    {
        long bucket=HistoryBucket(since,end);
        const string primary="SELECT time,total,count,minimum,maximum FROM minute_metrics WHERE id=@p0 AND time BETWEEN @p1 AND @p3";
        const string fallback="""
             UNION ALL SELECT time,total,count,minimum,maximum FROM minute_metrics AS alternate
             WHERE id=@p4 AND time BETWEEN @p1 AND @p3 AND NOT EXISTS (
                 SELECT 1 FROM minute_metrics WHERE id=@p0 AND time=alternate.time)
             """;
        var source=fallbackId is null?primary:primary+" "+fallback;
        var sql=$"SELECT max(@p1,time/@p2*@p2),sum(total)/sum(count),min(minimum),max(maximum) FROM ({source}) GROUP BY time/@p2 ORDER BY time/@p2";
        using var command=fallbackId is null?Command(connection,transaction,sql,id,since,bucket,end):Command(connection,transaction,sql,id,since,bucket,end,fallbackId);
        using var reader=command.ExecuteReader();
        var rows=ImmutableArray.CreateBuilder<MetricPoint>();
        while(reader.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            rows.Add(new(reader.GetInt64(0),reader.GetDouble(1)*scale,reader.GetDouble(2)*scale,reader.GetDouble(3)*scale));
        }
        return rows.ToImmutable();
    }
    public (long Offset,string State) Checkpoint(string path)
    {
        lock(gate){using var c=Command("SELECT offset,state FROM checkpoints WHERE path=@p0",path);using var r=c.ExecuteReader();return r.Read()?(r.GetInt64(0),r.GetString(1)):(0,"{}");}
    }
    public void Checkpoint(string path,long offset,string state)
    {lock(gate)Execute("INSERT INTO checkpoints VALUES(@p0,@p1,@p2) ON CONFLICT(path) DO UPDATE SET offset=excluded.offset,state=excluded.state",path,offset,state);}
    public void ResetImportCheckpoints(){lock(gate)Execute("DELETE FROM checkpoints");}
    public void Alert(string key,string title,string detail,bool active)
    {
        lock(gate)
        {
            using var tx=db.BeginTransaction();
            bool changed=Convert.ToInt64(Scalar("SELECT count(*) FROM alerts WHERE key=@p0 AND title=@p1 AND detail=@p2 AND active=@p3",key,title,detail,active?1:0))==0;
            var alert=new AlertInfo(key,title,detail,J.Now,active);AlertCore(alert);if(changed)AppendEvent("alert",alert);tx.Commit();
        }
    }
    void AlertCore(AlertInfo a)=>Execute("INSERT INTO alerts VALUES(@p0,@p1,@p2,@p3,@p4) ON CONFLICT(key) DO UPDATE SET title=excluded.title,detail=excluded.detail,time=CASE WHEN active<>excluded.active THEN excluded.time ELSE time END,active=excluded.active",a.Key,a.Title,a.Detail,a.Time,a.Active?1:0);
    public List<AlertInfo> Alerts()
    {
        lock(gate){using var c=Command("SELECT * FROM alerts ORDER BY active DESC,time DESC LIMIT 100");using var r=c.ExecuteReader();var a=new List<AlertInfo>();while(r.Read())a.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt64(3),r.GetInt64(4)==1));return a;}
    }
    /// <summary>The time of the oldest detailed reading, or 0 without readings.</summary>
    internal long OldestDetail(){lock(gate)return Convert.ToInt64(Scalar("SELECT COALESCE(min(time),0) FROM metrics"));}
    public void Retain(long now)
    {
        lock(gate){long cutoff=now-RetentionDays*86400L;Execute("DELETE FROM operations WHERE time<@p0",cutoff);Execute("DELETE FROM metrics WHERE time<@p0",now-7*86400);Execute("DELETE FROM minute_metrics WHERE time<@p0",cutoff);Execute("DELETE FROM usage WHERE time<@p0",cutoff);Execute("DELETE FROM claude_costs WHERE time<@p0",cutoff);Execute("DELETE FROM token_intervals WHERE time<@p0",cutoff);Execute("DELETE FROM token_counter_state WHERE time<@p0",cutoff*1_000_000_000);Execute("DELETE FROM sessions WHERE last_seen<@p0",cutoff);Execute("DELETE FROM agent_spawns WHERE time<@p0",cutoff);Execute("DELETE FROM request_traces WHERE end_ms<@p0",cutoff*1000);Execute("DELETE FROM alerts WHERE time<@p0 AND active=0",cutoff);RetainLogs(now);Execute("PRAGMA wal_checkpoint(PASSIVE)");}
    }
    public void Dispose()
    {
        closing.Cancel();
        try{integrityCheck?.Wait(5000);}catch(AggregateException){}
        lock(gate)db.Dispose();
    }
}
