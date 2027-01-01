using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AiPulse;

public record BaselineCursor(int Stage=0,long Time=0,string Key="",long Sequence=0);
public record BaselineTicket(string Id,long JournalSequence,int RetentionDays);
public record BaselinePage(List<SyncEvent> Events,BaselineCursor Next,bool Complete);

public sealed partial class Storage
{
    public (long First,long Latest) JournalRange()
    {
        lock(gate){long latest=Convert.ToInt64(Scalar("SELECT coalesce((SELECT seq FROM sqlite_sequence WHERE name='sync_events'),0)"));long first=Convert.ToInt64(Scalar("SELECT coalesce(min(seq),@p0) FROM sync_events",latest+1));return(first,latest);}
    }
    public long ReplicaSnapshot(string file)
    {
        return ReadHistorySnapshot(CancellationToken.None,(source,transaction)=>
        {
            using var sequence=Command(source,transaction,"SELECT coalesce((SELECT seq FROM sqlite_sequence WHERE name='sync_events'),0)");
            long latest=Convert.ToInt64(sequence.ExecuteScalar());
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var destination=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false}.ToString());
            destination.Open();source.BackupDatabase(destination);return latest;
        });
    }
    public void ResetReplica()
    {
            lock(gate){using var tx=db.BeginTransaction();Execute("DELETE FROM operations WHERE id NOT LIKE 'local:%';DELETE FROM metrics;DELETE FROM minute_metrics;DELETE FROM sensors;DELETE FROM usage;DELETE FROM sessions;DELETE FROM alerts;DELETE FROM checkpoints;DELETE FROM usage_sources;DELETE FROM token_intervals;DELETE FROM token_counter_state;DELETE FROM agent_spawns;DELETE FROM request_traces;DELETE FROM logs;DELETE FROM sync_state WHERE key<>'last-snapshot' AND key NOT LIKE 'firing:%';");tx.Commit();}
    }
    /// <summary>since limits a page to records from then on, and leaves out the minute that is still being filled.</summary>
    public BaselinePage Baseline(BaselineCursor cursor,long since=0)
    {
        if(cursor.Stage is <0 or >10||cursor.Time<0||cursor.Key.Length>512||cursor.Sequence<0)throw new InvalidDataException("Invalid baseline cursor");
        lock(gate)
        {
            var rows=new List<SyncEvent>();int bytes=0;var next=cursor;
            while(next.Stage<10&&rows.Count<1000)
            {
                string sql=next.Stage switch
                {
                    0=>"SELECT * FROM usage WHERE (time,id)>(@p0,@p1) ORDER BY time,id LIMIT @p2",
                    1=>"SELECT m.time,s.id,s.name,s.device,s.unit,s.source,m.total,m.count,m.minimum,m.maximum FROM minute_metrics m JOIN sensors s ON s.id=m.id WHERE (m.time,m.id)>(@p0,@p1) AND m.time<@p3 ORDER BY m.time,m.id LIMIT @p2",
                    2=>"SELECT id,source,model,state,last_seen FROM sessions WHERE id>@p1 ORDER BY id LIMIT @p2",
                    3=>"SELECT key,title,detail,time,active FROM alerts WHERE key>@p1 ORDER BY key LIMIT @p2",
                    4=>"SELECT * FROM token_intervals WHERE (time,id)>(@p0,@p1) ORDER BY time,id LIMIT @p2",
                    5=>"SELECT * FROM usage_sources WHERE source>@p1 ORDER BY source LIMIT @p2",
                    7=>TraceSelect+"WHERE (t.end_ms,t.id)>(@p0,@p1) ORDER BY t.end_ms,t.id LIMIT @p2",
                    9=>"SELECT time,level,source,message,model,agent,trace,span,id FROM logs WHERE (time,id)>(@p0,@p1) ORDER BY time,id LIMIT @p2",
                    8=>"SELECT time,title,model,agent,id FROM operations WHERE id NOT LIKE 'local:%' AND (time,id)>(@p0,@p1) ORDER BY time,id LIMIT @p2",
                    _=>"SELECT id,source,time,coalesce(parent_id,''),coalesce(parent,''),coalesce(identity,'') FROM agent_spawns WHERE (time,id)>(@p0,@p1) ORDER BY time,id LIMIT @p2"
                };
                long from=next.Time;string after=next.Key;
                if(since>0&&next.Stage is not (2 or 3 or 5))
                {
                    long floor=(next.Stage is 7 or 9?since*1000:next.Stage==1?since/60*60:since)-1; // traces and logs are in milliseconds
                    if(from<floor){from=floor;after="";}
                }
                using var command=Command(sql,from,after,1000-rows.Count,since>0?J.Now/60*60:long.MaxValue);using var reader=command.ExecuteReader();bool any=false;
                while(reader.Read())
                {
                    any=true;string kind,payload,key;long time=0;
                    switch(next.Stage)
                    {
                        case 0:
                            var u=new Usage(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetInt64(4),reader.GetInt64(5),reader.GetInt64(6),reader.GetInt64(7),reader.GetInt64(8),reader.GetInt64(9),reader.IsDBNull(10)?null:reader.GetDouble(10),reader.IsDBNull(11)?null:reader.GetDouble(11),reader.GetString(12));
                            kind="usage";payload=JsonSerializer.Serialize(u);time=u.Time;key=u.Id;break;
                        case 1:
                            var p=new RollupPayload(reader.GetInt64(0),new(reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),null,reader.GetString(5)),reader.GetDouble(6),reader.GetInt64(7),reader.GetDouble(8),reader.GetDouble(9));
                            kind="rollup";payload=JsonSerializer.Serialize(p);time=p.Time;key=p.Sensor.Id;break;
                        case 2:
                            var s=new SessionPayload(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetInt64(4));kind="session";payload=JsonSerializer.Serialize(s);key=s.Id;break;
                        case 3:
                            var a=new AlertInfo(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetInt64(3),reader.GetInt64(4)==1);kind="alert";payload=JsonSerializer.Serialize(a);key=a.Key;break;
                        case 4:
                            var interval=new TokenCounterInterval(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetInt64(5),reader.GetInt64(6),reader.GetInt64(7));kind="token-interval";payload=JsonSerializer.Serialize(interval);time=interval.Time;key=interval.Id;break;
                        case 5:
                            var state=new UsageSourceState(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetInt64(3),reader.GetInt64(4));kind="usage-source";payload=JsonSerializer.Serialize(state);key=state.Source;break;
                        case 8:
                            time=reader.GetInt64(0);key=reader.GetString(4);kind="operation";
                            payload=JsonSerializer.Serialize(new OperationEvent(time,reader.GetString(1),reader.GetString(2),reader.GetString(3)));break;
                        case 9:
                            var log=ReadLog(reader);kind="log";payload=JsonSerializer.Serialize(log);time=log.TimeMs;key=reader.GetString(8);break;
                        case 7:
                            var trace=ReadTrace(reader);kind="request-trace";payload=JsonSerializer.Serialize(trace);time=trace.EndMs;key=trace.Id;break;
                        default:
                            var spawn=new AgentSpawn(reader.GetString(0),reader.GetString(1),reader.GetInt64(2),reader.FieldCount>3?reader.GetString(3):"",reader.FieldCount>4?reader.GetString(4):"",reader.FieldCount>5?reader.GetString(5):"");
                            kind="agent-spawn";payload=JsonSerializer.Serialize(spawn);time=spawn.Time;key=spawn.Id;break;
                    }
                    int size=System.Text.Encoding.UTF8.GetByteCount(payload);if(rows.Count>0&&bytes+size>750_000)return new(rows,next,false);
                    bytes+=size;next=new(next.Stage,time,key,next.Sequence+1);rows.Add(new(next.Sequence,kind,payload));
                }
                if(!any)next=new(next.Stage+1,0,"",next.Sequence);
            }
            return new(rows,next,next.Stage==10);
        }
    }
}
