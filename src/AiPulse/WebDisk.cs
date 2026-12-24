namespace AiPulse;

/// <summary>Looks at drives and Google Drive for the Storage page. It only reads, until the person holds Delete on one folder.</summary>
internal sealed class WebDisk(bool demo,AppSettings settings,string sourceRoot) : IDisposable
{
    readonly object gate=new();
    readonly Dictionary<string,(DiskNode Tree,DateTime At,double Seconds)> trees=[];
    readonly CancellationTokenSource stop=new();
    CancellationTokenSource? scan;
    DiskScanProgress? progress;
    string scanning="",failed="";
    int listed;
    List<DriveItem> items=[];
    DriveQuota? quota;
    const string Google="google";
    DriveAccount Account=>new(settings.DriveClientId,settings.DriveClientSecret,Path.Combine(settings.DriveClientId!=""&&File.Exists(Path.Combine(sourceRoot,"drive-token.bin"))?sourceRoot:Paths.Root,"drive-token.bin"));
    (List<string> Keep,List<string> System) Safe(){var (keep,system)=DiskSafety.Defaults();keep.Add(sourceRoot);keep.Add(Paths.DefaultRoot);if(settings.BackupDirectory is {Length:>0} b)keep.Add(b);return(keep,system);}
    static string? Separator(string root)=>root.Contains('\\')?"\\":"/";
    internal List<(string Root,long Size,long Free)> Drives()=>demo?[("C:\\",1860L<<30,1116L<<30),("D:\\",1820L<<30,1697L<<30)]:
        DriveInfo.GetDrives().Where(d=>d.IsReady&&d.DriveType is DriveType.Fixed or DriveType.Removable).Where(d=>{try{return OperatingSystem.IsWindows()?d.TotalSize>0:HardwareInventory.IsStorageVolume(d);}catch(IOException){return false;}}).Select(d=>(d.RootDirectory.FullName,d.TotalSize,d.AvailableFreeSpace)).ToList();
    static DiskNode Find(DiskNode tree,string path)
    {
        var node=tree;
        foreach(var part in path.Split('\n',StringSplitOptions.RemoveEmptyEntries))node=node.Children.FirstOrDefault(c=>c.Name==part)??throw new WebDataException("This folder is no longer in the scan.");
        return node;
    }
    string? Protected(string root,DiskNode n,(List<string> Keep,List<string> System) safe)=>!n.CanDelete?root==Google?"Google Drive keeps this":"Protected":demo||root==Google?null:DiskSafety.Blocked(n.FullPath,safe.Keep,safe.System);
    internal object View(string root,string path)
    {
        var drives=Drives();if(root=="")root=drives.FirstOrDefault().Root??"";
        lock(gate)
        {
            object? tree=null;
            if(trees.TryGetValue(root,out var known))
            {
                var node=Find(known.Tree,path);var safe=Safe();
                tree=new{size=node.Size,files=node.Files,folders=node.Folders,own=node.OwnFileBytes,at=new DateTimeOffset(known.At,TimeSpan.Zero).ToUnixTimeSeconds(),known.Seconds,known.Tree.Denied,
                    children=node.Children.OrderByDescending(c=>c.Size).Take(200).Select(c=>new{c.Name,c.Size,c.Files,c.Label,open=c.Children.Count>0,c.Denied,changed=c.LastWriteUtc==default?0:new DateTimeOffset(c.LastWriteUtc,TimeSpan.Zero).ToUnixTimeSeconds(),keep=Protected(root,c,safe)}),
                    labelled=DiskScanner.Labelled(known.Tree).Select(c=>new{c.Name,c.Size,c.Label,path=PathOf(c)})};
            }
            var google=Account;
            return new{root,path,drives=drives.Select(d=>new{root=d.Root,size=d.Size,free=d.Free}),folder=root!=Google&&!drives.Any(d=>d.Root==root)?root:null,scanning,files=progress?.FilesSeen,bytes=progress?.BytesSeen,listed,failed,tree,canDelete=demo||root==Google||RecycleBin.Supported,
                google=new{configured=demo||DriveAccount.Configured(settings.DriveClientId),connected=!demo&&google.Connected,limit=quota?.Limit,used=quota?.Usage,trash=quota?.UsageInTrash,files=DriveTree.LargestFiles(items,15).Select(f=>new{f.Id,f.Name,size=f.Bytes,changed=new DateTimeOffset(f.Modified.ToUniversalTime()).ToUnixTimeSeconds()})}};
        }
    }
    static string PathOf(DiskNode n){var parts=new List<string>();for(var x=n;x.Parent!=null;x=x.Parent)parts.Insert(0,x.Name);return string.Join('\n',parts);}
    internal void Scan(string root)
    {
        lock(gate)
        {
            if(scanning!="")throw new WebDataException("A scan is already running.");
            if(root!=Google&&!Drives().Any(d=>d.Root==root)&&(demo||!Path.IsPathFullyQualified(root)||!Directory.Exists(root)))throw new WebDataException(demo?"The demo knows only its two drives.":"This folder was not found. Enter the whole path, for example D:\\Models.");
            if(root==Google&&(demo||!Account.Connected))throw new WebDataException(demo?"Google Drive isn't part of the demo.":"Connect Google Drive in your current AI Pulse first.");
            scanning=root;failed="";listed=0;scan=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);progress=new();
        }
        _=Task.Run(async()=>
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();var ct=scan!.Token;
            try
            {
                DiskNode tree;
                if(root==Google){var account=Account;quota=await account.Quota(ct);var all=await account.ListAll(n=>listed=n,ct);tree=DriveTree.Build(all,await account.RootId(ct));lock(gate)items=all;}
                else if(demo){await Task.Delay(900,ct);tree=DemoSource.Drive(root);}
                else tree=DiskScanner.Scan(root,ct,progress);
                lock(gate)trees[root]=(tree,DateTime.UtcNow,clock.Elapsed.TotalSeconds);
            }
            catch(OperationCanceledException){}
            catch(Exception e){Paths.Log("web-scan",e);lock(gate)failed=root==Google?"Google Drive didn't answer. Try again, or connect it again in your current AI Pulse.":"This drive could not be read.";}
            finally{lock(gate){scanning="";progress=null;}}
        });
    }
    /// <summary>Opens Google's own sign-in page. AI Pulse gets a token for this one app, never the password.</summary>
    internal Task Connect(Action<string> open,CancellationToken ct)=>demo?throw new WebDataException("Google Drive isn't part of the demo."):Account.Connect(open,ct);
    /// <summary>Shows a scanned folder in the file manager, or a Drive folder or file in Google Drive.</summary>
    internal void Show(string root,string path,Action<string> folder,Action<string> page)
    {
        if(demo)throw new WebDataException("The demo has no real folders to open.");
        if(root==Google&&path.StartsWith("file:",StringComparison.Ordinal)){string id=path[5..];lock(gate)if(!items.Any(i=>i.Id==id))throw new WebDataException("This file is no longer in the list.");page("https://drive.google.com/file/d/"+Uri.EscapeDataString(id)+"/view");return;}
        DiskNode node;lock(gate){if(!trees.TryGetValue(root,out var known))throw new WebDataException("Look at the drive first.");node=Find(known.Tree,path);}
        if(root==Google)page(node.RemoteId==null||path==""?"https://drive.google.com/drive/my-drive":"https://drive.google.com/drive/folders/"+Uri.EscapeDataString(node.RemoteId));else folder(node.FullPath);
    }
    internal async Task Disconnect(){if(demo)throw new WebDataException("Google Drive isn't part of the demo.");await Account.Disconnect();lock(gate){trees.Remove(Google);items=[];quota=null;}}
    internal void Cancel(){lock(gate)scan?.Cancel();}
    /// <summary>Moves one folder to the Recycle Bin or the Drive trash. The page calls this only after a press and hold.</summary>
    internal async Task<string> Delete(string root,string path,CancellationToken ct)
    {
        DiskNode node;lock(gate){if(!trees.TryGetValue(root,out var known)||path=="")throw new WebDataException("Look at the drive first.");node=Find(known.Tree,path);}
        if(Protected(root,node,Safe()) is {} why)throw new WebDataException(why);
        if(root==Google){if(node.RemoteId==null)throw new WebDataException("This item can't be deleted here.");await Account.Trash(node.RemoteId,ct);}
        else if(!demo&&await Task.Run(()=>RecycleBin.Send(node.FullPath),ct) is {} error)throw new WebDataException(error);
        lock(gate)DiskScanner.Remove(node);
        return $"{node.Name}, {DiskScanner.Bytes(node.Size)}, is in the {(root==Google?"Drive trash":"Recycle Bin")}"+(demo?" (demo, nothing was deleted)":"");
    }
    public void Dispose(){stop.Cancel();}
}
