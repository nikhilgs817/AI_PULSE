namespace AiPulse;

public sealed record OperationEvent(long Time,string Title,string Model="",string Agent="");
public sealed record AlertRule(string Id,string Host,string Metric,string Condition,double Threshold,int Seconds,string Route,bool Recovery);

internal sealed class RuleState
{
    internal long? Since;
    internal long Previous;
    internal bool Active;
    internal string Status="Waiting";
    internal bool? Observe(AlertRule rule,long now,double? value)
    {
        if(now<Previous||now-Previous>20)Since=null;
        Previous=now;
        if(value==null&&rule.Condition!="Missing")
        {
            Since=null;
            Status=Active?"Firing · data missing":"Data missing";
            return null;
        }
        bool breach=rule.Condition switch
        {
            "Above"=>value>rule.Threshold,"Below"=>value<rule.Threshold,
            "Missing"=>value==null,_=>throw new ArgumentException("Unknown condition")
        };
        if(!breach)
        {
            Since=null;Status="Clear";
            if(!Active)return null;
            Active=false;
            return false;
        }
        Since??=now;
        Status="Pending · "+(now-Since)+"s";
        if(!Active&&now-Since<rule.Seconds)return null;
        Status="Firing";
        if(Active)return null;
        Active=true;
        return true;
    }
}

public sealed partial class Storage
{
    void InitializeOperations()=>Execute("""
        CREATE TABLE IF NOT EXISTS operations(time INTEGER,title TEXT,model TEXT,agent TEXT,id TEXT PRIMARY KEY);
        CREATE INDEX IF NOT EXISTS agent_run_markers ON request_traces(end_ms) WHERE outcome='Agent run';
        CREATE INDEX IF NOT EXISTS operations_time ON operations(time,id);
        CREATE TRIGGER IF NOT EXISTS alert_transition AFTER UPDATE OF active ON alerts
        WHEN old.active<>new.active BEGIN
          INSERT OR IGNORE INTO operations VALUES(new.time,
            (CASE new.active WHEN 1 THEN 'Alert · ' ELSE 'Recovered · ' END)||new.title,'','',
            'alert:'||new.key||':'||new.time||':'||new.active);
        END;
        CREATE TRIGGER IF NOT EXISTS alert_first AFTER INSERT ON alerts WHEN new.active=1 BEGIN
          INSERT OR IGNORE INTO operations VALUES(new.time,'Alert · '||new.title,'','','alert:'||new.key||':'||new.time||':1');
        END;
        """);

    void OperationCore(OperationEvent e,bool local=false)=>Execute("INSERT OR IGNORE INTO operations VALUES(@p0,@p1,@p2,@p3,@p4)",
        e.Time,e.Title,e.Model,e.Agent,(local?"local:":"")+J.Hash(System.Text.Json.JsonSerializer.Serialize(e)));

    internal void RecordOperation(OperationEvent e,bool replicate=true)
    {
        if(e.Time<J.Now-RetentionDays*86400L||e.Time>J.Now+300)return;
        e=e with{Title=e.Title[..Math.Min(512,e.Title.Length)],Model=e.Model[..Math.Min(512,e.Model.Length)],Agent=e.Agent[..Math.Min(512,e.Agent.Length)]};
        lock(gate)
        {
            using var tx=db.BeginTransaction();
            OperationCore(e,!replicate);
            if(replicate&&Convert.ToInt64(Scalar("SELECT changes()"))>0)AppendEvent("operation",e);
            tx.Commit();
        }
    }

    internal List<OperationEvent> Journal(long start,long end,string model="",string agent="",int limit=500)
    {
        lock(gate)
        {
            using var cmd=Command("""
                SELECT DISTINCT time,title,model,agent FROM (
                  SELECT time,title,model,agent FROM operations WHERE time BETWEEN @p0 AND @p1
                  AND (@p2='' OR model='' OR model=@p2) AND (@p3='' OR agent='' OR agent=@p3)
                  UNION ALL SELECT time,'Agent start · '||source,'',source FROM agent_spawns
                  WHERE time BETWEEN @p0 AND @p1 AND @p2='' AND (@p3='' OR source=@p3)
                  UNION ALL SELECT start_ms/1000,'Agent run · '||agent,model,agent FROM request_traces INDEXED BY agent_run_markers
                  WHERE end_ms BETWEEN @p0*1000 AND @p1*1000+999 AND outcome='Agent run'
                  AND (@p2='' OR model=@p2) AND (@p3='' OR agent=@p3)
                ) ORDER BY time DESC LIMIT @p4
                """,start,end,model,agent,limit);
            using var reader=cmd.ExecuteReader();
            List<OperationEvent> events=[];
            while(reader.Read())events.Add(new(reader.GetInt64(0),reader.GetString(1),reader.GetString(2),reader.GetString(3)));
            return events;
        }
    }

    internal List<string> FilterValues(bool models)
    {
        lock(gate)
        {
            using var c=Command(models?
                "SELECT model FROM usage UNION SELECT model FROM request_traces UNION SELECT model FROM token_intervals ORDER BY 1 LIMIT 500":
                "SELECT agent FROM request_traces UNION SELECT source FROM usage UNION SELECT source FROM agent_spawns ORDER BY 1 LIMIT 500");
            using var reader=c.ExecuteReader();List<string> result=[];
            while(reader.Read())if(!reader.IsDBNull(0)&&reader.GetString(0)!="")result.Add(reader.GetString(0));
            return result;
        }
    }

    const string ScopedUsage=" WHERE time BETWEEN @p0 AND @p1 AND (@p2='' OR model=@p2) AND (@p3='' OR session=@p3 OR source=@p3 OR EXISTS(SELECT 1 FROM request_traces t WHERE t.id=usage.id AND t.agent=@p3)) ";
}
