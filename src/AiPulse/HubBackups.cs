using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AiPulse;

public sealed record HubBackupFile(string Name,long Bytes,long At,string Sha256);
public sealed record HubBackupHost(string Id,string Name,long LastBackup,string? Error,long? WaitingSince,List<HubBackupFile> Files);
public sealed record HubBackupView(int DailyCopies,int WeeklyCopies,int BudgetMiB,bool Running,List<HubBackupHost> Hosts)
{
    [System.Text.Json.Serialization.JsonIgnore] public BackupPolicy Policy=>new(DailyCopies,WeeklyCopies,BudgetMiB);
}

public sealed partial class FleetHub
{
    int backupRunning;
    Task backupRun=Task.CompletedTask;
    public HubBackupView Backups()
    {
        List<(string Id,string Name,long At,string? Error,long? Waiting)> hosts;BackupPolicy policy;
        lock(gate)
        {
            hosts=state.Hosts.Where(h=>!h.Revoked).Select(h=>(h.Id,h.Name,BackupState(h.Id).At,BackupState(h.Id).Error,Store(h).PendingResend()?.Since)).ToList();
            policy=config.BackupPolicy;
        }
        return new(policy.DailyCopies,policy.WeeklyCopies,policy.BudgetMiB,Volatile.Read(ref backupRunning)==1,hosts.Select(h=>new HubBackupHost(h.Id,h.Name,h.At,h.Error,h.Waiting,
            Storage.BackupFiles(BackupFolder(h.Id)).Select(f=>new HubBackupFile(Path.GetFileName(f.File),f.Bytes,new DateTimeOffset(f.At).ToUnixTimeSeconds(),File.ReadAllText(f.File+".sha256").Trim())).ToList())).ToList());
    }
    public void SetBackupPolicy(BackupPolicy policy)
    {
        if(policy.Bounded()!=policy)throw new InvalidDataException("Choose 1 to 14 daily copies, 0 to 12 weekly copies and a limit from 64 to 65536 MiB.");
        lock(gate)
        {
            config.BackupDailyCopies=policy.DailyCopies;config.BackupWeeklyCopies=policy.WeeklyCopies;config.BackupBudgetMiB=policy.BudgetMiB;
            FleetFiles.Write(Path.Combine(root,"hub.json"),config);
        }
    }
    /// <summary>Backs up every host now, in the background. False when a backup is already running.</summary>
    public bool StartBackup(CancellationToken ct)
    {
        if(Interlocked.CompareExchange(ref backupRunning,1,0)!=0)return false;
        backupRun=Task.Run(()=>
        {
            try
            {
                lock(maintenanceGate)foreach(var (id,_,store) in Stores())
                {
                    ct.ThrowIfCancellationRequested();
                    try{Backup(id,store,ct);backupDays[id]=DateOnly.FromDateTime(DateTime.UtcNow);}
                    catch(Exception e)when(e is not OperationCanceledException){Paths.Log("hub-backup-now",e);}
                }
            }
            catch(OperationCanceledException){}
            finally{Volatile.Write(ref backupRunning,0);}
        },CancellationToken.None);
        return true;
    }
    void MapBackups(WebApplication app,CancellationToken ct)
    {
        app.MapGet("/fleet/v1/backups",()=>Backups());
        app.MapPost("/fleet/v1/backups/run",()=>{StartBackup(ct);return Results.Accepted();});
        app.MapPost("/fleet/v1/backups/policy",(BackupPolicy policy)=>
        {
            try{SetBackupPolicy(policy);return Results.Ok(Backups());}
            catch(InvalidDataException e){return Results.BadRequest(new{error=e.Message});}
        });
        app.MapGet("/fleet/v1/backups/{host}/{name}",(string host,string name)=>
        {
            // Only names from the Hub's own list are opened, never a path from the request.
            var file=Stores(host) is [_]?Storage.BackupFiles(BackupFolder(host)).FirstOrDefault(f=>Path.GetFileName(f.File)==name):null;
            if(file==null)return Results.NotFound();
            // Sharing deletion lets rotation go on while a dashboard is still copying.
            try{return Results.Stream(new FileStream(file.File,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,1<<16,FileOptions.Asynchronous|FileOptions.SequentialScan),"application/octet-stream");}
            catch(IOException){return Results.NotFound();}
        });
    }
}

/// <summary>What a dashboard does with the Hub's backups: read and change them, and keep a second copy somewhere else.
/// The copy is made by the signed-in user, so a network drive opens with that user's own access.</summary>
public static class HubBackups
{
    public const string TooOld="The Hub is older than 7.1. Update the Hub service.";
    static async Task<T> Answer<T>(HttpResponseMessage response,CancellationToken ct)
    {
        using(response)
        {
            if(response.StatusCode==HttpStatusCode.NotFound)throw new InvalidDataException(TooOld);
            if(response.StatusCode==HttpStatusCode.BadRequest)
            {
                using var doc=System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                throw new InvalidDataException(doc.RootElement.Str("error","The Hub refused the change."));
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(ct).ConfigureAwait(false)??throw new HttpRequestException("Empty answer");
        }
    }
    public static async Task<HubBackupView> View(HttpClient hub,CancellationToken ct=default)=>await Answer<HubBackupView>(await hub.GetAsync("/fleet/v1/backups",ct).ConfigureAwait(false),ct).ConfigureAwait(false);
    public static async Task<HubBackupView> Save(HttpClient hub,BackupPolicy policy,CancellationToken ct=default)=>await Answer<HubBackupView>(await hub.PostAsJsonAsync("/fleet/v1/backups/policy",policy,ct).ConfigureAwait(false),ct).ConfigureAwait(false);
    /// <summary>Starts a backup and waits for it. Throws when a host could not be backed up.</summary>
    public static async Task<HubBackupView> Run(HttpClient hub,CancellationToken ct=default)
    {
        using(var started=await hub.PostAsync("/fleet/v1/backups/run",null,ct).ConfigureAwait(false))
        {
            if(started.StatusCode==HttpStatusCode.NotFound)throw new InvalidDataException(TooOld);
            started.EnsureSuccessStatusCode();
        }
        while(true)
        {
            var view=await View(hub,ct).ConfigureAwait(false);
            if(!view.Running)return view.Hosts.FirstOrDefault(h=>h.Error is {Length:>0}) is {} failed?throw new InvalidDataException(failed.Name+": "+failed.Error):view;
            await Task.Delay(2000,ct).ConfigureAwait(false);
        }
    }
    internal static string HostFolder(string folder,HubBackupHost host)
    {
        string name=string.Concat(host.Name.Select(c=>char.IsLetterOrDigit(c)||c is '-' or '_'?c:'-')).Trim('-');
        return Path.Combine(folder,(name.Length==0?"host":name[..Math.Min(name.Length,60)])+"-"+host.Id[..8]);
    }
    /// <summary>Brings a folder up to date with the Hub's backups, and rotates it by the same rules. Returns how many files were copied.</summary>
    public static async Task<int> Copy(HttpClient hub,string folder,CancellationToken ct=default,Action<string>? progress=null)
    {
        if(!Path.IsPathFullyQualified(folder))throw new InvalidDataException("Use a full path for the second copy.");
        // A missing drive must fail here, not turn into a new folder on another one.
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException("The folder for the second copy is not available: "+folder);
        var view=await View(hub,ct).ConfigureAwait(false);int copied=0;
        foreach(var host in view.Hosts)
        {
            if(!Guid.TryParseExact(host.Id,"N",out _))throw new InvalidDataException("Invalid host");
            string target=HostFolder(folder,host);Directory.CreateDirectory(target);
            foreach(var stale in Directory.EnumerateFiles(target,"pulse-*.partial"))File.Delete(stale);
            var have=Storage.BackupFiles(target).ToDictionary(f=>Path.GetFileName(f.File));
            var known=host.Files.Where(f=>Storage.IsBackupName(f.Name)).ToList();
            var keep=Storage.SelectBackups(known.Select(f=>new BackupEntry(f.Name,f.Bytes,DateTimeOffset.FromUnixTimeSeconds(f.At).UtcDateTime)).UnionBy(have.Select(p=>p.Value with{File=p.Key}),f=>f.File),view.Policy);
            foreach(var file in known.Where(f=>keep.Contains(f.Name)&&!have.ContainsKey(f.Name)).OrderByDescending(f=>f.At))
            {
                progress?.Invoke($"Copying {host.Name} · {DateTimeOffset.FromUnixTimeSeconds(file.At).ToLocalTime():MMM d}");
                await Download(hub,host.Id,file,Path.Combine(target,file.Name),ct).ConfigureAwait(false);copied++;
            }
            Storage.PruneBackups(target,view.Policy);
        }
        return copied;
    }
    static async Task Download(HttpClient hub,string host,HubBackupFile file,string destination,CancellationToken ct)
    {
        string partial=destination+".partial";
        try
        {
            using(var response=await hub.GetAsync($"/fleet/v1/backups/{host}/{file.Name}",HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var buffer=new byte[1<<20];
                using(var input=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))using(var output=File.Create(partial))
                {
                    int count;while((count=await input.ReadAsync(buffer,ct).ConfigureAwait(false))>0){hash.AppendData(buffer,0,count);await output.WriteAsync(buffer.AsMemory(0,count),ct).ConfigureAwait(false);}
                    output.Flush(true);
                }
                if(!string.Equals(Convert.ToHexString(hash.GetHashAndReset()),file.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("A copied backup does not match its checksum.");
            }
            File.Move(partial,destination,true);
            File.SetLastWriteTimeUtc(destination,DateTimeOffset.FromUnixTimeSeconds(file.At).UtcDateTime); // rotation goes by the backup's own time
            await File.WriteAllTextAsync(destination+".sha256",file.Sha256,ct).ConfigureAwait(false);
        }
        finally{File.Delete(partial);}
    }
    static readonly SemaphoreSlim copying=new(1,1);
    /// <summary>Copies to the folder in the settings and records the outcome there. Null when no folder is set.</summary>
    public static async Task<string?> CopyConfigured(AppSettings settings,FleetConnection connection,CancellationToken ct=default,Action<string>? progress=null)
    {
        if(string.IsNullOrWhiteSpace(settings.HubCopyFolder))return null;
        await copying.WaitAsync(ct).ConfigureAwait(false);var started=DateTimeOffset.UtcNow; // a backup that finishes during the copy is newer
        try
        {
            using var hub=FleetFiles.Client(connection);int count=await Copy(hub,settings.HubCopyFolder.Trim(),ct,progress).ConfigureAwait(false);
            settings.LastHubCopy=started.ToString("O");settings.HubCopyError=null;
            return count==0?"The second copy is up to date.":$"Copied {count} backup{(count==1?"":"s")} to the second folder.";
        }
        catch(Exception e)when(e is not OperationCanceledException){settings.HubCopyError=Explain(e);throw;}
        finally{copying.Release();}
    }
    internal static string Explain(Exception e)=>e switch
    {
        InvalidDataException or DirectoryNotFoundException=>e.Message,
        UnauthorizedAccessException=>"Windows or the network drive refused access to the folder.",
        HttpRequestException or TaskCanceledException=>"The Hub is not answering.",
        IOException=>"The folder could not be written. Check its free space and connection.",
        _=>"The copy failed: "+e.GetType().Name
    };
}
