namespace AiPulse;

public record AgentSpawn(string Id,string Source,long Time,string ParentId="",string Parent="",string Identity="");
public record AgentSpawnCount(string Source,long Count);
public record AgentSpawnNode(string Id,string Source,long Time,string ParentId,string Parent,int Depth,bool Synthetic,string Identity="");

public sealed partial class Storage
{
    void InitializeAgentSpawns()
    {
        Execute("""
            CREATE TABLE IF NOT EXISTS agent_spawns(id TEXT PRIMARY KEY,source TEXT NOT NULL,time INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS agent_spawns_time ON agent_spawns(time,id);
            """);
        // Older databases keep their rows. Missing parents stay empty and still count as starts.
        if(!HasColumn("agent_spawns","parent_id"))Execute("ALTER TABLE agent_spawns ADD COLUMN parent_id TEXT NOT NULL DEFAULT ''");
        if(!HasColumn("agent_spawns","parent"))Execute("ALTER TABLE agent_spawns ADD COLUMN parent TEXT NOT NULL DEFAULT ''");
        if(!HasColumn("agent_spawns","identity"))Execute("ALTER TABLE agent_spawns ADD COLUMN identity TEXT NOT NULL DEFAULT ''");
        Execute("CREATE INDEX IF NOT EXISTS agent_spawns_parent ON agent_spawns(parent_id,time,id)");
    }

    bool HasColumn(string table,string column)
    {
        using var command=Command("PRAGMA table_info("+table+")");
        using var reader=command.ExecuteReader();
        while(reader.Read())if(string.Equals(reader.GetString(1),column,StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }

    public void RecordAgentSpawn(string source,string identity,long time,string parent="")
    {
        long now=J.Now;
        if(source.Length is 0 or >128||identity.Length is 0 or >1024||source.Any(char.IsControl)||
           time<=0||time<now-RetentionDays*86400L||time>now+300)return;
        parent=CleanSpawnParent(identity,parent);
        var spawn=new AgentSpawn(J.Hash(source+"\n"+identity),source,time,parent==""?"":J.Hash(source+"\n"+parent),parent,identity);
        lock(gate)
        {
            using var tx=db.BeginTransaction();
            if(AgentSpawnCore(spawn))AppendEvent("agent-spawn",spawn);
            tx.Commit();
        }
    }

    internal static string CleanSpawnParent(string identity,string parent)
    {
        parent=parent.Trim();
        if(parent.Length is 0 or >1024||parent.Any(char.IsControl)||parent==identity)return "";
        return parent;
    }

    bool AgentSpawnCore(AgentSpawn spawn)
    {
        using var command=Command("""
            INSERT INTO agent_spawns(id,source,time,parent_id,parent,identity) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
            ON CONFLICT(id) DO UPDATE SET
                time=CASE WHEN excluded.time<agent_spawns.time THEN excluded.time ELSE agent_spawns.time END,
                parent_id=CASE WHEN agent_spawns.parent_id='' AND excluded.parent_id!='' THEN excluded.parent_id ELSE agent_spawns.parent_id END,
                parent=CASE WHEN agent_spawns.parent='' AND excluded.parent!='' THEN excluded.parent ELSE agent_spawns.parent END,
                identity=CASE WHEN agent_spawns.identity='' AND excluded.identity!='' THEN excluded.identity ELSE agent_spawns.identity END
            WHERE excluded.time<agent_spawns.time
               OR (agent_spawns.parent_id='' AND excluded.parent_id!='')
               OR (agent_spawns.parent='' AND excluded.parent!='')
               OR (agent_spawns.identity='' AND excluded.identity!='')
            """,spawn.Id,spawn.Source,spawn.Time,spawn.ParentId,spawn.Parent,spawn.Identity);
        return command.ExecuteNonQuery()>0;
    }

    public List<AgentSpawnCount> AgentSpawns(long since,long until)
    {
        lock(gate)
        {
            using var command=Command("SELECT source,count(*) FROM agent_spawns WHERE time BETWEEN @p0 AND @p1 GROUP BY source ORDER BY source",since,until);
            using var reader=command.ExecuteReader();
            var results=new List<AgentSpawnCount>();
            while(reader.Read())results.Add(new(reader.GetString(0),reader.GetInt64(1)));
            return results;
        }
    }

    /// <summary>Each recorded start in the window, with its parent when the importer knew one.</summary>
    public List<AgentSpawn> AgentSpawnRows(long since,long until,int limit=500)
    {
        lock(gate)
        {
            bool parents=HasColumn("agent_spawns","parent_id"),labels=HasColumn("agent_spawns","parent"),names=HasColumn("agent_spawns","identity");
            string sql="SELECT id,source,time,"+(parents?"parent_id":"''")+","+(labels?"parent":"''")+","+(names?"identity":"''")+" FROM agent_spawns WHERE time BETWEEN @p0 AND @p1 ORDER BY time,id LIMIT @p2";
            using var command=Command(sql,since,until,Math.Clamp(limit,1,2000));
            using var reader=command.ExecuteReader();
            var results=new List<AgentSpawn>();
            while(reader.Read())results.Add(new(reader.GetString(0),reader.GetString(1),reader.GetInt64(2),reader.GetString(3),reader.GetString(4),reader.GetString(5)));
            return results;
        }
    }
}

/// <summary>Depth-first parent-child order. A start whose parent was not itself recorded as a start still groups under that parent.</summary>
public static class AgentSpawnTree
{
    public static List<AgentSpawnNode> Order(IReadOnlyList<AgentSpawn> rows)
    {
        var unique=rows.DistinctBy(s=>s.Id).ToList();
        var known=unique.Select(s=>s.Id).ToHashSet();
        var children=unique.ToLookup(s=>s.ParentId!=""&&known.Contains(s.ParentId)?s.ParentId:"");
        var grouped=unique.Where(s=>s.ParentId!=""&&!known.Contains(s.ParentId)).GroupBy(s=>s.ParentId).ToDictionary(g=>g.Key,g=>g.OrderBy(s=>s.Time).ThenBy(s=>s.Id).ToList());
        var order=new List<AgentSpawnNode>();
        var seen=new HashSet<string>();
        void Visit(AgentSpawn spawn,int depth)
        {
            if(depth>32||!seen.Add(spawn.Id))return;
            order.Add(new(spawn.Id,spawn.Source,spawn.Time,spawn.ParentId,spawn.Parent,depth,false,spawn.Identity));
            foreach(var child in children[spawn.Id].OrderBy(c=>c.Time).ThenBy(c=>c.Id))Visit(child,depth+1);
        }
        foreach(var root in children[""].Where(s=>s.ParentId=="").OrderBy(s=>s.Time).ThenBy(s=>s.Id))Visit(root,0);
        foreach(var group in grouped.OrderBy(g=>g.Value[0].Time).ThenBy(g=>g.Key))
        {
            var first=group.Value[0];
            string label=first.Parent!=""?first.Parent:first.ParentId;
            order.Add(new("parent:"+first.ParentId,first.Source,first.Time,"",label,0,true,label));
            foreach(var child in group.Value)Visit(child,1);
        }
        foreach(var rest in unique.Where(s=>!seen.Contains(s.Id)).OrderBy(s=>s.Time).ThenBy(s=>s.Id))Visit(rest,0);
        return order;
    }
}
