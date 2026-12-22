using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace AiPulse;

// Settings > Central dashboard: the Hub's own backups, and the second copy this desktop keeps of them.
public sealed partial class MainWindow
{
    HubBackupView? hubBackups;
    string hubBackupNotice="";
    bool hubBackupBusy,hubBackupAsked,hubCopying;
    long nextHubCopy;
    Task? hubCopy;

    FleetConnection? HubConnection()
    {
        try{return localService.Settings.FleetConnectionFile is {} file&&File.Exists(file)?FleetFiles.Read<FleetConnection>(file):null;}
        catch(Exception e){Paths.Log("hub-backups",e);return null;}
    }
    async Task HubBackupAction(string doing,Func<HttpClient,Task<string>> work)
    {
        if(hubBackupBusy||HubConnection() is not {} connection)return;
        hubBackupBusy=true;hubBackupNotice=doing;if(page=="Settings")RenderBody();
        try{using var hub=FleetFiles.Client(connection);hubBackupNotice=await work(hub);hubBackups=await HubBackups.View(hub);}
        catch(Exception e){Paths.Log("hub-backups",e);hubBackupNotice=HubBackups.Explain(e);}
        hubBackupBusy=false;if(page=="Settings")RenderBody();
    }
    async Task CopyHubBackups()
    {
        if(hubCopying||HubConnection() is not {} connection)return;
        hubCopying=true;
        try
        {
            // Copies can take minutes on a network drive, so they never run on the window's thread.
            string? done=await Task.Run(()=>HubBackups.CopyConfigured(localService.Settings,connection));
            if(done!=null)hubBackupNotice=done;nextHubCopy=J.Now+300;
        }
        catch(Exception e){Paths.Log("hub-second-copy",e);hubBackupNotice="Second copy: "+HubBackups.Explain(e);nextHubCopy=J.Now+1800;}
        hubCopying=false;Paths.Save(localService.Settings);if(page=="Settings"&&!hubBackupBusy)RenderBody();
    }
    /// <summary>Called with the other periodic checks: copies each new Hub backup once.</summary>
    void CheckHubCopy(long now)
    {
        if(fleet==null||now<nextHubCopy||hubCopying||string.IsNullOrWhiteSpace(localService.Settings.HubCopyFolder))return;
        long newest=fleet.Hosts.Max(h=>h.LastBackup)??0;
        long last=DateTimeOffset.TryParse(localService.Settings.LastHubCopy,out var at)?at.ToUnixTimeSeconds():0;
        if(newest<=last){nextHubCopy=now+60;return;}
        nextHubCopy=now+1800;hubCopy=CopyHubBackups();
    }
    Control HubBackupPanel()
    {
        var s=new StackPanel{Spacing=12};s.Children.Add(Text("Hub backups",16,null,true));
        s.Children.Add(Text("The Hub backs up every computer's history once a day. Changes apply to the next backup, and need no administrator.",12,"#a1b2c9"));
        if(!hubBackupAsked){hubBackupAsked=true;_=HubBackupAction("Reading the Hub's backups…",_=>Task.FromResult(""));}
        if(hubBackups is {} view)
        {
            foreach(var host in view.Hosts)
            {
                string size=host.Files.Count==0?"":$" · {(host.Files.Count==1?"1 copy":host.Files.Count+" copies")}, {Size(host.Files.Sum(f=>f.Bytes))}";
                string state=host.Error??(host.LastBackup==0?"no backup yet":DateTimeOffset.FromUnixTimeSeconds(host.LastBackup).ToLocalTime().ToString("MMM d, h:mm tt")+size);
                s.Children.Add(Text(host.Name+" · "+state,13,host.Error!=null?"#ffb86b":null));
                if(host.WaitingSince is {} since)s.Children.Add(Text($"Restored. Waiting for this computer to send its history since {DateTimeOffset.FromUnixTimeSeconds(since).ToLocalTime():MMM d, h:mm tt} again. Its Host Agent must be 7.1 or later.",12,"#ffb86b"));
            }
            NumericUpDown Number(string label,int value,int minimum,int maximum,int step,WrapPanel row)
            {
                var box=new NumericUpDown{Value=value,Minimum=minimum,Maximum=maximum,Increment=step,FormatString="0",Width=150};AutomationProperties.SetName(box,"Hub "+label.ToLowerInvariant());
                row.Children.Add(new StackPanel{Spacing=5,Margin=new Thickness(0,0,16,6),Children={Text(label,12),box}});return box;
            }
            var row=new WrapPanel();
            var daily=Number("Daily copies",view.DailyCopies,1,14,1,row);var weekly=Number("Weekly copies",view.WeeklyCopies,0,12,1,row);var limit=Number("Limit per computer · GB",Math.Max(1,(int)Math.Round(view.BudgetMiB/1024.0)),1,64,1,row);
            s.Children.Add(row);
            var save=Btn("Save Hub backup settings");save.IsEnabled=!hubBackupBusy;save.Click+=async(_,_)=>
            {
                var policy=new BackupPolicy((int)(daily.Value??3),(int)(weekly.Value??4),(int)(limit.Value??4)*1024);
                await HubBackupAction("Saving…",async hub=>{await HubBackups.Save(hub,policy);return "Hub backup settings saved.";});
            };
            var run=Btn("Back up the Hub now");run.IsEnabled=!hubBackupBusy;run.Click+=async(_,_)=>await HubBackupAction("Backing up the Hub. A large history takes a few minutes…",async hub=>{await HubBackups.Run(hub);return "The Hub's backup is done and checked.";});
            s.Children.Add(new WrapPanel{Children={Spaced(save),Spaced(run)}});
        }
        s.Children.Add(Text("Second copy",13,null,true));
        s.Children.Add(Text("A backup on the same drive is lost with that drive. Choose a folder on another drive or a network share. This desktop copies each new Hub backup there while AI Pulse is open or in the tray, with your own access to that folder.",12,"#a1b2c9"));
        var folder=new TextBox{Text=localService.Settings.HubCopyFolder??"",PlaceholderText="Folder for the second copy"};AutomationProperties.SetName(folder,"Second copy folder");s.Children.Add(folder);
        var choose=Btn("Choose folder…");choose.Click+=async(_,_)=>
        {
            var picked=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title="Choose a folder for the second copy",AllowMultiple=false});
            if(picked.Count>0&&picked[0].TryGetLocalPath() is {} path)folder.Text=path;
        };
        var copy=Btn(hubCopying?"Copying…":"Save and copy now");copy.IsEnabled=!hubCopying;copy.Click+=(_,_)=>
        {
            string path=folder.Text?.Trim()??"";
            if(path!=""&&(!Path.IsPathFullyQualified(path)||!Directory.Exists(path))){hubBackupNotice="That folder is not available. Create it first, and use its full path.";RenderBody();return;}
            localService.Settings.HubCopyFolder=path==""?null:path;localService.Settings.LastHubCopy=null;localService.Settings.HubCopyError=null;Paths.Save(localService.Settings);
            hubBackupNotice=path==""?"The second copy is off. Files already copied stay where they are.":"Copying to the second folder…";
            if(path!="")hubCopy=CopyHubBackups();RenderBody();
        };
        s.Children.Add(new WrapPanel{Children={Spaced(choose),Spaced(copy)}});
        if(localService.Settings.HubCopyFolder!=null)
            s.Children.Add(Text(localService.Settings.HubCopyError is {} error?"Last copy failed: "+error:DateTimeOffset.TryParse(localService.Settings.LastHubCopy,out var at)?$"Up to date · checked {at.ToLocalTime():MMM d, h:mm tt}":"Not copied yet",12,localService.Settings.HubCopyError!=null?"#ffb86b":null));
        if(hubBackupNotice!="")s.Children.Add(Text(hubBackupNotice,12,"#8ba0bd"));
        return s;
        static string Size(long bytes)=>bytes>=1L<<30?$"{bytes/1073741824.0:0.0} GB":$"{bytes/1048576.0:0.#} MB";
        static Control Spaced(Control c){c.Margin=new Thickness(0,0,10,8);return c;}
    }
}
