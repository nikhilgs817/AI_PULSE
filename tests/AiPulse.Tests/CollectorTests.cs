using AiPulse;
using Microsoft.Data.Sqlite;
using Xunit;

public class CollectorTests
{
    static byte[] Number(int field,long value){var b=new List<byte>();void V(ulong x){while(x>127){b.Add((byte)(x&127|128));x>>=7;}b.Add((byte)x);}V((ulong)field<<3);V((ulong)value);return [..b];}
    static byte[] Part(int field,byte[] data)=>[..Head(field,data.Length),..data];
    static byte[] Head(int field,int length){var b=Number(field,length);b[0]|=2;return b.Length>0&&field>15?Wide(field,length):b;}
    static byte[] Wide(int field,int length){var b=new List<byte>();void V(ulong x){while(x>127){b.Add((byte)(x&127|128));x>>=7;}b.Add((byte)x);}V((ulong)field<<3|2);V((ulong)length);return [..b];}
    static byte[] Text(int field,string s)=>Part(field,System.Text.Encoding.UTF8.GetBytes(s));
    static byte[] Turn(string id,long fresh,long cached,long thinking,long answer)=>[..Part(1,[..Text(3,"a prompt that must not be kept"),..Part(4,[..Number(2,fresh),..Number(3,thinking+answer),..Number(5,cached),..Number(9,thinking),..Number(10,answer),..Text(11,id)]),..Text(19,"gemini-test")]),..Part(2,[1])];
    static void Conversation(string file,long at,params byte[][] turns)
    {
        using var db=new SqliteConnection($"Data Source={file};Pooling=False");db.Open();
        void Run(string sql,params (string,object)[] p){using var c=db.CreateCommand();c.CommandText=sql;foreach(var (n,v) in p)c.Parameters.AddWithValue(n,v);c.ExecuteNonQuery();}
        Run("CREATE TABLE IF NOT EXISTS gen_metadata(idx INTEGER PRIMARY KEY,data BLOB,size INTEGER)");Run("CREATE TABLE IF NOT EXISTS steps(idx INTEGER PRIMARY KEY,metadata BLOB)");
        Run("INSERT OR REPLACE INTO steps VALUES(1,$m)",("$m",Part(1,Number(1,at))));
        for(int i=0;i<turns.Length;i++)Run("INSERT OR REPLACE INTO gen_metadata VALUES($i,$d,0)",("$i",i),("$d",turns[i]));
    }

    [Fact]
    public void AntigravityTokensAreCountedOnceAndWithoutText()
    {
        string root=Directory.CreateTempSubdirectory("ap-agy").FullName;
        try
        {
            string folder=Path.Combine(root,".gemini","antigravity-cli","conversations");Directory.CreateDirectory(folder);string file=Path.Combine(folder,"one.db");long at=J.Now-7200;
            byte[] failed=Part(1,Part(4,Number(1,1532))); // a turn without counts
            Conversation(file,at,Turn("a",1000,5000,20,30),failed);
            using var db=new Storage(Path.Combine(root,"pulse.db"));var reader=new AntigravityUsage(db);var roots=AntigravityUsage.Roots([],root);
            reader.Poll(roots,default);reader.Poll(roots,default);
            var sum=Assert.Single(db.TokenBreakdown(at-10));
            Assert.Equal((AntigravityUsage.Source,"gemini-test",6000L,50L,5000L,20L,1L),(sum.Source,sum.Model,sum.Input,sum.Output,sum.Cached,sum.Reasoning,sum.Records));
            Assert.Equal(at,Assert.Single(db.UsageSince(at-10)).Time); // the time of the answer, not of the file
            Conversation(file,at,Turn("a",1000,5000,20,30),failed,Turn("b",1,0,0,2));File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(5));reader.Poll(roots,default);
            Assert.Equal(2,Assert.Single(db.TokenBreakdown(at-10)).Records);
            foreach(string part in new[]{"pulse.db","pulse.db-wal"}.Select(f=>Path.Combine(root,f)).Where(File.Exists))
            {
                using var open=new FileStream(part,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);using var text=new StreamReader(open,System.Text.Encoding.Latin1);
                Assert.DoesNotContain("must not be kept",text.ReadToEnd());
            }
            // A format that changed shows as an error, and invents nothing.
            Conversation(Path.Combine(folder,"two.db"),at,[255,255,255]);reader.Poll(roots,default);
            Assert.Equal("Read errors",db.SourceStates().Single(s=>s.Source==AntigravityUsage.Source).State);Assert.Equal(2,Assert.Single(db.TokenBreakdown(at-10)).Records);
        }
        finally{SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
    }

    [Fact]
    public void AServiceFindsAntigravityBesideTheOtherTools()
    {
        string home=Path.Combine(Path.GetTempPath(),"person");
        Assert.All(AntigravityUsage.Roots([Path.Combine(home,".codex","sessions"),Path.Combine(home,".claude","projects")],"/service"),r=>Assert.StartsWith(Path.Combine(home,".gemini"),r));
        Assert.StartsWith("/service",AntigravityUsage.Roots([],"/service")[0]);
    }

    [Fact]
    public void ResultsOfWindowsTasksAreExplained()
    {
        WindowsTask T(int result,long last=100)=>new("\\x","x","","x.ps1",true,3,last,result,0,"");
        Assert.True(T(0).Run()!.Ok);Assert.True(T(unchecked((int)0x800710E0)).Run()!.Ok);Assert.False(T(unchecked((int)0xC000013A)).Run()!.Ok);Assert.Contains("code 7",T(7).Run()!.Text);Assert.Null(T(267011).Run());Assert.Null(T(0,0).Run());
        Assert.Equal("report.ps1",WindowsTasks.Script("powershell.exe","-NoProfile -File \"C:\\Some Folder\\report.ps1\""));Assert.Equal("app.exe",WindowsTasks.Script("\"C:\\a\\app.exe\"","--data-dir \"C:\\b\""));
        Assert.Equal("Every 5 minutes",WindowsTasks.Plan(1,"2026-01-01T09:00:00","PT5M",0));Assert.Equal("Every Wednesday at 09:00",WindowsTasks.Plan(3,"2026-01-01T09:00:00","",8));
        Assert.True((T(0) with{Name="ccusage weekly"}).ForAi);Assert.False((T(0) with{Name="Photo sync"}).ForAi);
    }

    [Fact]
    public void WindowsTasksCanBeRead()
    {
        var all=new WindowsTasks().All();
        if(OperatingSystem.IsWindows())Assert.All(all,t=>Assert.NotEqual("",t.Name));else Assert.Empty(all);
    }

    [Fact]
    public async Task AJobOfAnotherSchedulerKeepsAHistoryAndItsOwnSwitch()
    {
        string root=Directory.CreateTempSubdirectory("ap-watch").FullName;
        try
        {
            JobRun last=new(1000,true,"Worked",0);bool on=true;
            var job=new JobInfo("task-a","g","A","",new("never"),_=>Task.FromResult("Worked")){Added=true,Check=true,RunBy=()=>last,IsOn=()=>on,Turn=v=>on=v,Plan=()=>("Every day",5000)};
            using var hub=new JobHub(root,[]);hub.SetAdded([job]);hub.Watch();hub.Watch();last=new(2000,false,"It ended with code 2",0);hub.Watch();
            Assert.Equal(1,hub.NeedsYou);hub.Set("task-a",false,null,false);Assert.False(on);
            Assert.Throws<InvalidDataException>(()=>hub.Set("task-a",null,new("hour"),false)); // the times stay with the other scheduler
            Assert.True((await hub.Run("task-a")).Ok);Assert.Equal(0,hub.NeedsYou);
            string view=System.Text.Json.JsonSerializer.Serialize(hub.View());Assert.Contains("\"Next\":5000",view);Assert.Contains("code 2",view);
            hub.SetAdded([]);Assert.Empty(hub.Jobs);
        }
        finally{Directory.Delete(root,true);}
    }
}
