using System.Net.Http.Json;
using System.Text.Json;

namespace AiPulse;

/// <summary>Setting up: other computers, Google Drive's sign-in, a small model for Ask Pulse, and the repair of the Ollama counter.</summary>
internal sealed partial class WebApi
{
    internal const string DriveSecret="AIPulse:drive-client-secret";
    const string DemoSetup="Demo: nothing was installed. In the app, Windows asks for your permission here.";
    sealed record PullState(string Model,string Text,bool Running,bool Ok);
    PullState? pull;
    CancellationTokenSource? pulling;
    string repaired="";

    // ---------- which network adapter the chart shows ----------
    /// <summary>Auto is the connected Wi-Fi, all is every adapter together, anything else is one adapter. An adapter another computer doesn't have falls back to auto.</summary>
    (string Id,string Name) Adapter(IReadOnlyList<NetworkSample> networks)
    {
        string wanted=choices.Adapter??(data.Settings.WifiInterfaceId is {Length:>0} old?old:"auto");if(wanted=="all")return("","");
        var found=networks.FirstOrDefault(n=>n.Id==wanted)??networks.FirstOrDefault(n=>n.Wireless&&n.Connected)??networks.FirstOrDefault(n=>n.Wireless);
        return found==null?("",""):(found.Id,found.Name);
    }
    object Networks(WebView view)
    {
        var list=NetworkMetrics.From(view.Snapshot.Readings);var (id,name)=Adapter(list);
        return new{chosen=choices.Adapter??(data.Settings.WifiInterfaceId is {Length:>0} old?old:"auto"),id,name,list=list.Select(n=>new{n.Id,n.Name,n.Wireless,n.Connected})};
    }

    // ---------- filters ----------
    /// <summary>The models, agents and labs that can be chosen to filter every page.</summary>
    object Filters(string host)
    {
        var names=(host=="all"?data.Hosts.Select(h=>h.Id):[host]).SelectMany(id=>{try{return new[]{data.Read(id,s=>(s.FilterValues(true),s.FilterValues(false)))};}catch(Exception e)when(e is WebDataException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException){return [];}}).ToList();
        return new{models=names.SelectMany(n=>n.Item1).Distinct().Order(StringComparer.OrdinalIgnoreCase),agents=names.SelectMany(n=>n.Item2).Distinct().Order(StringComparer.OrdinalIgnoreCase),
            labs=AllLabs().Where(l=>l.Lab.EndMs!=null).OrderByDescending(l=>l.Lab.StartMs).Take(60).Select(l=>new{l.Lab.Id,l.Lab.Name,start=l.Lab.StartMs/1000,end=l.Lab.EndMs/1000})};
    }

    // ---------- a small model for Ask Pulse ----------
    object SmallModels()=>LocalAssistant.Profiles.Select(p=>new{p.Tag,p.Label,p.Developer,size=p.ApproximateDownload});
    object PullModel(string tag)
    {
        var profile=LocalAssistant.Profile(tag);if(pull is {Running:true})throw new WebDataException("A download is already running.");
        var settings=new AssistantSettings{Enabled=true,Model=profile.Tag,Endpoint=LocalAssistant.Endpoint(data.Settings.OllamaUrl).ToString()};
        pulling=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);var ct=pulling.Token;pull=new(tag,"Starting",true,true);
        _=Task.Run(async()=>
        {
            try
            {
                if(Demo)for(int i=4;i<=100;i+=8){pull=pull! with{Text=$"Downloading, {i}%"};await Task.Delay(400,ct);}
                else{using var assistant=new LocalAssistant();await assistant.Pull(settings,new Steps(t=>{if(pull is {Running:true} p)pull=p with{Text=t};}),ct);}
                pull=new(tag,Demo?"Ready (demo, nothing was downloaded)":"Ready. Ask Pulse uses it now",false,true);
                choices.Ai=new(){Kind="local",LocalModel=tag,Provider=choices.Ai.Provider,Model=choices.Ai.Model};Save();
            }
            catch(OperationCanceledException){pull=new(tag,stop.IsCancellationRequested||pulling?.IsCancellationRequested==true?"Stopped. Ollama keeps the part it has":"The download took too long. Start it again to go on",false,false);}
            catch(Exception e){Paths.Log("web-model-pull",e);pull=new(tag,e is HttpRequestException?"Ollama doesn't answer. Start Ollama and try again":e.Message,false,false);}
        });
        return Said("Downloading");
    }
    sealed class Steps(Action<string> tell):IProgress<string>{public void Report(string value)=>tell(value);}

    // ---------- the relay that counts Ollama tokens ----------
    bool CanRepair=>Demo||Owner&&OperatingSystem.IsWindows()&&MainWindow.CaptureScript()!=null;
    async Task<string> Repair(CancellationToken ct)
    {
        MustOwn();if(!OperatingSystem.IsWindows()&&!Demo)throw new WebDataException("The repair is for Windows. On Linux, send requests to the gateway address in the settings.");
        if(Demo){await Task.Delay(1500,ct);return repaired="Checked. The counter runs and sees the requests (demo)";}
        string text=await Task.Run(MainWindow.RunCaptureRepair,ct);if(!text.StartsWith("Relay",StringComparison.Ordinal))throw new WebDataException(repaired=text);
        return repaired="Checked. The counter is set up and running";
    }

    // ---------- your own Google sign-in for Drive ----------
    internal static string DriveClientSecret(AppSettings s)=>(OperatingSystem.IsWindows()?SystemSecrets.ReadCredential(DriveSecret):Environment.GetEnvironmentVariable("AIPULSE_DRIVE_CLIENT_SECRET")) is {Length:>0} kept?kept:s.DriveClientSecret;
    object SaveDriveClient(string id,string secret)
    {
        MustOwn();id=id.Trim();secret=secret.Trim();var s=data.Settings;
        if(id==""){s.DriveClientId="";s.DriveClientSecret="";if(OperatingSystem.IsWindows()&&!Demo)new SystemSecrets(Paths.Root).Delete(DriveSecret);if(!Demo)Paths.Save(s);return Said("Removed");}
        if(!DriveAccount.Configured(id)||id.Length>300)throw new InvalidDataException("The client ID ends in .apps.googleusercontent.com. Copy it from the Google Cloud page.");
        if(secret.Length>200||secret.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)))throw new InvalidDataException("That doesn't look like a client secret.");
        if(Demo)return Said("Demo: this would save your sign-in details.");
        if(secret!="")
        {
            if(!OperatingSystem.IsWindows())throw new InvalidDataException("On this system, start AI Pulse with the secret in AIPULSE_DRIVE_CLIENT_SECRET. It is never written to a file.");
            new SystemSecrets(Paths.Root).Write(DriveSecret,secret);s.DriveClientSecret="";
        }
        else if(DriveClientSecret(s)=="")throw new InvalidDataException("Enter the client secret too.");
        s.DriveClientId=id;Paths.Save(s);return Said("Saved. Now connect Google Drive");
    }

    // ---------- other computers ----------
    static string SetupFolder(string role)=>Path.Combine(Paths.Root,"fleet-setup",role);
    /// <summary>Why the services can't be installed from here. Null when they can.</summary>
    static string? NoServices()=>OperatingSystem.IsWindows()&&!File.Exists(Path.Combine(AppContext.BaseDirectory,"AiPulse.exe"))?"The services need AiPulse.exe in the program folder. This copy was unpacked for comparing and has other names.":null;
    FleetConnection? Connected(){try{return data.Settings.FleetConnectionFile is {Length:>0} file&&File.Exists(file)?FleetFiles.Read<FleetConnection>(file):null;}catch(Exception e)when(e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException){return null;}}
    object Computers()
    {
        string Status(string role)=>Demo?role=="hub"?"Running":"Not installed":FleetInstaller.Status(role) switch{"Running" or "active"=>"Running","Stopped" or "inactive"=>"Stopped","StartPending" or "activating"=>"Starting","failed"=>"Failed",var x when x.StartsWith("Not installed",StringComparison.Ordinal)=>"Not installed",_=>"Not installed"};
        var c=Demo?new FleetConnection{Url="https://main-computer:11440",NetworkType="Private LAN"}:Connected();
        return new{hub=Status("hub"),agent=Status("agent"),connected=Demo||data is HubSource,saved=c==null?null:new{c.Url,c.NetworkType,fingerprint=c.CertificateSha256},uses=data.Settings.FleetDashboard,cannot=Demo?null:NoServices(),name=Demo?"main-computer":Environment.MachineName,data.Locked,windows=Demo||OperatingSystem.IsWindows()};
    }
    void MayInstall(){MustOwn();if(NoServices() is {} why)throw new WebDataException(why);}
    static object Asked(string role,bool remove=false)
    {
        try{FleetInstaller.Request(role,SetupFolder(role),remove);}
        catch(System.ComponentModel.Win32Exception e)when(e.NativeErrorCode==1223){throw new WebDataException("You said no to Windows, so nothing was changed.");}
        return Said(remove?"Approve it in the window that opened. The recorded data is kept.":"Approve it in the window that opened. The service starts by itself from then on.");
    }
    async Task<object> Fleet(string action,JsonElement body,CancellationToken ct)
    {
        string S(string key)=>body.Str(key).Trim();var s=data.Settings;
        if(Demo){await Task.Delay(500,ct);return Said(DemoSetup);}
        switch(action)
        {
            case "hub-create":
                MayInstall();string address=S("address");if(address=="")throw new InvalidDataException("Enter the name or address other computers use for this one.");
                FleetFiles.InitializeHub(SetupFolder("hub"),address);s.FleetConnectionFile=Path.Combine(SetupFolder("hub"),"dashboard-connection.json");Paths.Save(s);return Asked("hub");
            case "hub-use":
            {
                MustOwn();var saved=Connected()??throw new WebDataException("Set up the hub first, or enter its address.");await TryHub(saved,ct);
                s.FleetDashboard=true;Paths.Save(s);return new{text="The hub answers. Restart AI Pulse to use it.",restart=true};
            }
            case "hub-connect":
            {
                MustOwn();var old=Connected();var next=new FleetConnection{Url=S("url").TrimEnd('/'),CertificateSha256=S("fingerprint").Replace(":","").ToLowerInvariant(),Token=S("token") is {Length:>0} t?t:old?.Token??"",NetworkType=S("network")};
                await TryHub(next,ct);string file=Path.Combine(Paths.Root,"fleet-dashboard.json");FleetFiles.Write(file,next);s.FleetConnectionFile=file;s.FleetDashboard=true;Paths.Save(s);
                return new{text="The hub answers. Restart AI Pulse to use it.",restart=true};
            }
            case "hub-alone":MustOwn();s.FleetDashboard=false;Paths.Save(s);return new{text="Saved. After a restart, AI Pulse reads only this computer again.",restart=true};
            case "agent-install":
            {
                MayInstall();HostAgentConfig config;
                try{config=JsonSerializer.Deserialize<HostAgentConfig>(body.Str("pairing"),FleetFiles.Json)??throw new JsonException();}catch(JsonException){throw new InvalidDataException("This is not a pairing file.");}
                FleetFiles.ValidateConnection(config.Connection);if(config.PairingCode.Length==0||config.Connection.Token.Length>0)throw new InvalidDataException("Use a fresh pairing file. Each one works once, for 10 minutes.");
                bool tokens=body.Get("tokens").ValueKind==JsonValueKind.True;config.InstallationId=Guid.NewGuid().ToString("N");
                config.WindowsUserSid=tokens&&OperatingSystem.IsWindows()?System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value??"":"";
                string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);config.UsageRoots=tokens?[Path.Combine(home,".codex","sessions"),Path.Combine(home,".claude","projects")]:[];
                string folder=SetupFolder("agent");FleetFiles.Write(Path.Combine(folder,"agent.json"),config);FleetFiles.Write(Path.Combine(folder,"settings.json"),new AppSettings{ReadAgentUsage=tokens,UsageRoots=config.UsageRoots});
                foreach(var old in new[]{"history.db.gz","history.db.gz.sha256"})File.Delete(Path.Combine(folder,old));
                if(body.Get("history").ValueKind==JsonValueKind.True&&data is OwnSource)
                {
                    string copy=await Task.Run(()=>data.Read(data.DefaultHost,x=>x.Backup(Path.Combine(folder,"migration"),new BackupPolicy(1,0,512),ct)),ct);
                    File.Copy(copy,Path.Combine(folder,"history.db.gz"),true);File.Copy(copy+".sha256",Path.Combine(folder,"history.db.gz.sha256"),true);
                }
                return Asked("agent");
            }
            case "service-remove":MustOwn();if(S("role") is not ("hub" or "agent"))throw new InvalidDataException("Choose the hub or the agent.");return Asked(S("role"),true);
            default:throw new InvalidDataException("Unknown action");
        }
    }
    static async Task TryHub(FleetConnection connection,CancellationToken ct)
    {
        using var client=FleetFiles.Client(connection);
        try{_=await client.GetFromJsonAsync<List<HostSummary>>("/fleet/v1/hosts",ct)??throw new JsonException();}
        catch(HttpRequestException e)when(e.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden){throw new WebDataException("The hub refused the access token.");}
        catch(Exception e)when(e is HttpRequestException or JsonException||e is TaskCanceledException&&!ct.IsCancellationRequested){throw new WebDataException("The hub didn't answer. Check that it runs, its address and the certificate fingerprint.");}
    }
    static List<string> Folders(string text)=>text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(f=>Path.IsPathFullyQualified(f)?f:throw new InvalidDataException("Enter the whole path of each folder, for example D:\\Logs\\codex.")).Distinct().Take(20).ToList();
    static string? BackupPlace(string text)
    {
        text=text.Trim();if(text=="")return null;
        if(!Path.IsPathFullyQualified(text))throw new InvalidDataException("Enter the whole path of the folder for the copies, for example D:\\Backups.");
        if(Path.GetPathRoot(text) is {Length:>0} drive&&!Directory.Exists(drive))throw new InvalidDataException($"{drive} is not connected.");
        try{Directory.CreateDirectory(text);string probe=Path.Combine(text,".ai-pulse-test");File.WriteAllText(probe,"");File.Delete(probe);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){throw new InvalidDataException("AI Pulse can't write in this folder. Choose another one.");}
        return text;
    }
}
