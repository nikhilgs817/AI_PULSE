using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AiPulse.Tests;

public sealed class LiveAgentsTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"aip-live-"+Guid.NewGuid().ToString("N"));
    public LiveAgentsTests()=>Directory.CreateDirectory(root);
    public void Dispose(){SqliteConnection.ClearAllPools();if(Directory.Exists(root))Directory.Delete(root,true);}

    [Fact]
    public void OlderSpawnTablesGainParentColumnsWithoutLosingRows()
    {
        string file=Path.Combine(root,"legacy.db");
        using(var db=new Storage(file))db.RecordAgentSpawn("Codex","legacy-child",J.Now);
        SqliteConnection.ClearAllPools();
        using(var raw=new SqliteConnection("Data Source="+file))
        {
            raw.Open();
            using var drop=raw.CreateCommand();
            drop.CommandText="DROP INDEX IF EXISTS agent_spawns_parent; ALTER TABLE agent_spawns DROP COLUMN parent_id; ALTER TABLE agent_spawns DROP COLUMN parent; ALTER TABLE agent_spawns DROP COLUMN identity;";
            drop.ExecuteNonQuery();
        }
        using(var reader=Storage.OpenReadOnly(file,90))
        {
            var rows=reader.AgentSpawnRows(J.Now-10,J.Now+10);
            Assert.Single(rows);Assert.Equal("",rows[0].ParentId);Assert.Equal("",rows[0].Parent);
            Assert.Equal(1,reader.AgentSpawns(J.Now-10,J.Now+10).Sum(s=>s.Count));
        }
        using(var upgraded=new Storage(file))
        {
            upgraded.RecordAgentSpawn("Codex","legacy-child",J.Now,"parent-session");
            var row=Assert.Single(upgraded.AgentSpawnRows(J.Now-10,J.Now+10));
            Assert.Equal("parent-session",row.Parent);Assert.Equal(J.Hash("Codex\nparent-session"),row.ParentId);Assert.Equal("legacy-child",row.Identity);
            Assert.Equal(1,upgraded.AgentSpawns(J.Now-10,J.Now+10).Sum(s=>s.Count));
        }
    }

    [Fact]
    public void SpawnTreeNestsChildrenAndKeepsOlderRowsWithoutAParent()
    {
        using var db=new Storage(Path.Combine(root,"tree.db"));
        long now=J.Now;
        db.RecordAgentSpawn("Codex","reviewer",now-30);
        db.RecordAgentSpawn("Codex","reviewer-lint",now-20,"reviewer");
        db.RecordAgentSpawn("Codex","reviewer-lint-tests",now-10,"reviewer-lint");
        db.RecordAgentSpawn("Claude Code","planner:research",now-5,"planner");
        db.RecordAgentSpawn("Claude Code","legacy",now-1);
        var order=AgentSpawnTree.Order(db.AgentSpawnRows(now-60,now));
        Assert.Equal(["Codex","Codex","Codex","Claude Code","Claude Code","Claude Code"],order.Select(n=>n.Source));
        Assert.Equal([0,1,2,0,0,1],order.Select(n=>n.Depth));
        Assert.False(order[3].Synthetic);Assert.Equal("",order[3].ParentId);
        Assert.True(order[4].Synthetic);Assert.Equal("planner",order[4].Parent);
        Assert.Equal(1,order[5].Depth);Assert.Equal("planner",order[5].Parent);
    }

    [Fact]
    public async Task DemoWebApiShowsLiveCallsSpawnTreeAndNestedTraceParents()
    {
        Paths.Initialize(["--data-dir",Path.Combine(root,"demo")]);
        using var data=WebSource.Create(root,true);data.Start();
        using var api=new WebApi(data,root);var app=WebMode.Build(api,Port());await app.StartAsync();
        try
        {
            using var http=new HttpClient{BaseAddress=new(app.Urls.First())};
            var agents=await http.GetFromJsonAsync<JsonElement>("/api/agents?host=workstation&days=1");
            var live=agents.GetProperty("inFlight");
            Assert.True(live.GetArrayLength()>=1);
            Assert.Equal("planner",live[0].GetProperty("agent").GetString());
            Assert.False(string.IsNullOrEmpty(live[0].GetProperty("model").GetString()));
            Assert.True(live[0].GetProperty("elapsedMs").GetInt64()>=0);
            var tree=agents.GetProperty("spawnTree").EnumerateArray().ToList();
            Assert.Contains(tree,n=>n.GetProperty("identity").GetString()=="reviewer-lint"&&n.GetProperty("parent").GetString()=="reviewer"&&n.GetProperty("depth").GetInt32()==1);
            Assert.Contains(tree,n=>n.GetProperty("synthetic").GetBoolean()&&n.GetProperty("parent").GetString()=="planner");
            Assert.Contains(tree,n=>n.GetProperty("parent").GetString()==""&&n.GetProperty("depth").GetInt32()==0&&!n.GetProperty("synthetic").GetBoolean());
            var models=await http.GetFromJsonAsync<JsonElement>("/api/models?host=workstation");
            Assert.True(models.GetProperty("inFlight").GetArrayLength()>=1);
            var runs=agents.GetProperty("runs");Assert.True(runs.GetArrayLength()>=1);
            string trace=runs[0].GetProperty("id").GetString()!;
            var spans=await http.GetFromJsonAsync<JsonElement>("/api/trace?host=workstation&id="+Uri.EscapeDataString(trace));
            Assert.Contains(spans.EnumerateArray(),s=>s.GetProperty("span").GetProperty("parentSpanId").GetString()!="");
            string pages=await http.GetStringAsync("/pages.js");
            Assert.Contains("stepOrder",pages);Assert.Contains("spawnTree",pages);Assert.Contains("inFlight",pages);Assert.Contains("parentSpanId",pages);
        }
        finally{await app.StopAsync();await app.DisposeAsync();}
    }

    static int Port(){using var l=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);l.Start();return ((System.Net.IPEndPoint)l.LocalEndpoint).Port;}
}
