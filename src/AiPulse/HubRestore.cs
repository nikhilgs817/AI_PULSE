using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AiPulse;

/// <summary>Asks a Host Agent to send its own history again, because the Hub went back to an older copy of it.</summary>
public record ResendRequest(string Id,long Since);

public sealed partial class Storage
{
    const string ResendKey="resend",ResendIdKey="resend-id",ResendSinceKey="resend-since",ResendCursorKey="resend-cursor";

    /// <summary>
    /// Prepares a closed copy of a Hub database to be used again. The Host Agent has already deleted what it delivered after
    /// this copy was made, so the copy carries a request for that history. Dashboards must reload it, so their delivery
    /// journal starts again at a number that no earlier journal can have reached.
    /// </summary>
    internal static ResendRequest MarkRestored(string file,string installationId,bool anyHost)
    {
        using var database=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false}.ToString());database.Open();
        SqliteCommand Sql(string text,params (string Name,object Value)[] values){var c=database.CreateCommand();c.CommandText=text;foreach(var (name,value) in values)c.Parameters.AddWithValue(name,value);return c;}
        using(var mode=Sql("PRAGMA journal_mode=DELETE"))mode.ExecuteScalar();
        using(var tables=Sql("SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN('sync_state','sync_events','minute_metrics')"))
            if(Convert.ToInt32(tables.ExecuteScalar())!=3)throw new InvalidDataException("This is not a backup of a Hub history.");
        using(var owner=Sql("SELECT count(*) FROM sync_state WHERE key=@k",("@k","applied:"+installationId)))
            if(!anyHost&&Convert.ToInt32(owner.ExecuteScalar())==0)throw new InvalidDataException("This backup belongs to another computer. Add --any-host if that computer's Host Agent was installed again.");
        using var newest=Sql("SELECT max(coalesce((SELECT max(time) FROM minute_metrics),0),coalesce((SELECT max(time) FROM usage),0))");
        var request=new ResendRequest(Guid.NewGuid().ToString("N"),Math.Max(0,Convert.ToInt64(newest.ExecuteScalar())-3600));
        using var tx=database.BeginTransaction();
        void Run(string text,params (string,object)[] values){using var c=Sql(text,values);c.Transaction=tx;c.ExecuteNonQuery();}
        Run("DELETE FROM sync_events");
        Run("DELETE FROM sqlite_sequence WHERE name='sync_events'");
        Run("INSERT INTO sqlite_sequence(name,seq) VALUES('sync_events',@s)",("@s",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        Run("INSERT INTO sync_state VALUES(@k,@v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",("@k",ResendKey),("@v",JsonSerializer.Serialize(request)));
        tx.Commit();
        return request;
    }

    /// <summary>Hub: what the Host Agent still has to be asked for.</summary>
    public ResendRequest? PendingResend()=>SyncState(ResendKey) is {Length:>0} text?JsonSerializer.Deserialize<ResendRequest>(text):null;
    /// <summary>Hub: the Host Agent has stored the request and will send everything since then.</summary>
    public void ConfirmResend(string id)
    {
        lock(gate)
        {
            if(PendingResend() is not {} request||request.Id!=id)return;
            using var tx=db.BeginTransaction();
            // A Claude request first read from its session file can be replaced by its exact record later. If that happened
            // after the backup, only the exact record comes again, and keeping both would count the request twice.
            Execute("DELETE FROM usage WHERE id LIKE 'claude:%' AND time>=@p0",request.Since);
            SyncState(ResendKey,"");tx.Commit();
        }
    }

    /// <summary>Agent: the last request that was accepted, to confirm it with every upload.</summary>
    public string AcceptedResend()=>SyncState(ResendIdKey);
    public void AcceptResend(ResendRequest request)
    {
        if(!Guid.TryParseExact(request.Id,"N",out _)||request.Since<0||request.Since>J.Now+300)throw new InvalidDataException("Invalid resend request");
        lock(gate)
        {
            if(AcceptedResend()==request.Id)return;
            using var tx=db.BeginTransaction();
            SyncState(ResendIdKey,request.Id);SyncState(ResendSinceKey,request.Since.ToString());SyncState(ResendCursorKey,JsonSerializer.Serialize(new BaselineCursor()));
            tx.Commit();
        }
    }
    /// <summary>
    /// Agent: puts the next page of a requested resend into the upload queue. Call only when the queue is empty: the Hub then
    /// has every sample of the finished minutes, so replacing its minute totals with this host's own cannot count one twice.
    /// </summary>
    public bool QueueResend()
    {
        lock(gate)
        {
            if(SyncState(ResendCursorKey) is not {Length:>0} saved)return false;
            long.TryParse(SyncState(ResendSinceKey),out long since);
            var page=Baseline(JsonSerializer.Deserialize<BaselineCursor>(saved)??new(),Math.Max(1,since));
            using var tx=db.BeginTransaction();
            foreach(var e in page.Events)Queue(e.Kind,e.Payload);
            SyncState(ResendCursorKey,page.Complete?"":JsonSerializer.Serialize(page.Next));
            tx.Commit();return true;
        }
    }
}

public sealed record HubRestoreResult(string Host,string HostId,string Backup,long Since,string? Previous);

/// <summary>Puts one monitored computer's central history back from a backup, while the Hub service is stopped.</summary>
public static class HubRestore
{
    static List<RegisteredHost> Hosts(string root)
    {
        if(!File.Exists(Path.Combine(root,"hub.json"))||!File.Exists(Path.Combine(root,"hosts.json")))throw new InvalidDataException("There is no Hub with paired computers in this folder. Give the Hub's data folder with --data-dir.");
        return FleetFiles.Read<HubState>(Path.Combine(root,"hosts.json")).Hosts.Where(h=>!h.Revoked).ToList();
    }
    static string Folder(string root,string id)=>Path.Combine(root,"hosts",id);
    public static IEnumerable<string> List(string root)
    {
        foreach(var host in Hosts(root))
        {
            yield return $"{host.Name}  (id {host.Id})";
            var files=Storage.BackupFiles(Path.Combine(Folder(root,host.Id),"backups"));
            if(files.Count==0)yield return "  no backups";
            foreach(var file in files)yield return $"  {file.At.ToLocalTime():yyyy-MM-dd HH:mm}  {file.Bytes/1048576.0,7:0} MB  {file.File}";
        }
    }
    public static HubRestoreResult Restore(string root,string name,string? backup=null,bool anyHost=false)
    {
        var matches=Hosts(root).Where(h=>h.Id==name||string.Equals(h.Name,name,StringComparison.OrdinalIgnoreCase)).ToList();
        if(matches.Count!=1)throw new InvalidDataException(matches.Count==0?"No paired computer has that name or id.":"More than one computer has that name. Use its id.");
        var host=matches[0];FileStream service;
        try{service=new FileStream(Path.Combine(root,"service.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){throw new InvalidOperationException("The Hub is running. Stop the Hub service first.");}
        using(service)
        {
            backup=Path.GetFullPath(backup??Storage.BackupFiles(Path.Combine(Folder(root,host.Id),"backups")).FirstOrDefault()?.File??throw new InvalidDataException("This computer has no backup on the Hub. Give a file with --from."));
            ResendRequest? request=null;
            string? previous=Storage.RestoreClosedDatabase(backup,Path.Combine(Folder(root,host.Id),"pulse.db"),staged=>request=Storage.MarkRestored(staged,host.InstallationId,anyHost));
            return new(host.Name,host.Id,backup,request!.Since,previous);
        }
    }
    public static int Command(string[] args)
    {
        string? Value(string name){int i=Array.IndexOf(args,name);return i<0?null:i+1<args.Length&&!args[i+1].StartsWith("--",StringComparison.Ordinal)?args[i+1]:throw new ArgumentException("Give a value after "+name+".");}
        if(args.Contains("--list-hub-backups")){foreach(var line in List(Paths.Root))Console.WriteLine(line);return 0;}
        var done=Restore(Paths.Root,Value("--restore-hub")!,Value("--from"),args.Contains("--any-host"));
        Console.WriteLine($"Restored {done.Host} from {Path.GetFileName(done.Backup)}.");
        if(done.Previous!=null)Console.WriteLine("The replaced history was kept as "+done.Previous);
        Console.WriteLine($"Start the Hub service. {done.Host} then sends its own history since {DateTimeOffset.FromUnixTimeSeconds(done.Since).ToLocalTime():yyyy-MM-dd HH:mm} again.");
        return 0;
    }
}
