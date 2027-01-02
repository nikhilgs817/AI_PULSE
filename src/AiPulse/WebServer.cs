using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using System.Runtime.InteropServices;

namespace AiPulse;

/// <summary>
/// AI Pulse on a server, in one container: the hub that the computers send their readings to, and the page behind a sign-in.
/// The computers connect out to the hub. Nothing here reads the server's own programs or sessions.
/// </summary>
internal sealed class WebServer
{
    internal const int HubPort=11440;
    const string RestoreFile="restore-hub.json";
    internal sealed record Waiting(string Host,string? From,bool AnyHost);

    internal ServerDoor Door {get;}
    /// <summary>The address the computers use for the hub. Empty until AIPULSE_HUB_ADDRESS is set.</summary>
    internal string HubUrl {get;}
    internal string Network {get;}
    internal Func<bool> Ready {get;set;}=()=>false;

    internal WebServer(Func<string,string?> env,ServerDoor? door=null)
    {
        Door=door??new(env);string given=(env("AIPULSE_HUB_ADDRESS")??"").Trim();
        if(given!="")
        {
            // A name or an address, with or without a port.
            if(given.Contains("://",StringComparison.Ordinal)||!Uri.TryCreate("https://"+given,UriKind.Absolute,out var uri)||uri.AbsolutePath!="/"||uri.UserInfo!=""||uri.Query!="")
                throw new InvalidDataException("AIPULSE_HUB_ADDRESS is a name or an IP address, with a port when it isn't 11440. For example pulse-hub.example.com:31440.");
            HubUrl="https://"+uri.Host+":"+(given.EndsWith("]",StringComparison.Ordinal)||!given[(given.LastIndexOf(']')+1)..].Contains(':')?HubPort:uri.Port);
        }
        else HubUrl="";
        Network=(env("AIPULSE_HUB_NETWORK")??"").Trim() switch{""=>"Private LAN","Private LAN"=>"Private LAN","VPN"=>"VPN",_=>throw new InvalidDataException("AIPULSE_HUB_NETWORK is Private LAN or VPN.")};
    }
    /// <summary>What goes into a pairing file. The page itself talks to the hub inside the container.</summary>
    internal FleetConnection ForComputers(FleetConnection own)=>HubUrl==""
        ?throw new WebDataException("The computers can't find this server yet. Set AIPULSE_HUB_ADDRESS to the address they use for it, then start it again.")
        :new(){Url=HubUrl,CertificateSha256=own.CertificateSha256,NetworkType=Network};

    /// <summary>Done from a browser, these would change the server itself, or open a window that nobody sees.</summary>
    static readonly HashSet<string> Never=["window","open-folder","show-folder","stop","delete","restore","task-add","task-remove","sensors","ai-key","drive-connect","drive-disconnect","drive-client","claude-connect","hub-create","hub-use","hub-connect","hub-alone","agent-install","service-remove"];
    internal static bool Refuses(string action)=>Never.Contains(action);

    internal static int Computers=>HubRestore.List(HubFolder).Count();
    static string HubFolder=>Path.Combine(Paths.Root,"hub");
    /// <summary>Notes which computer's history goes back. The next start does it, because the hub must be stopped for it.</summary>
    internal static int RestoreNext(string[] args)
    {
        string? Value(string name){int i=Array.IndexOf(args,name);return i<0?null:i+1<args.Length&&!args[i+1].StartsWith("--",StringComparison.Ordinal)?args[i+1]:throw new ArgumentException("Give a value after "+name+".");}
        string host=Value("--restore-hub-next")!;string? from=Value("--from");
        if(!HubRestore.List(HubFolder).Any(l=>l.StartsWith(host+"  (id ",StringComparison.OrdinalIgnoreCase)||l.EndsWith("(id "+host+")",StringComparison.Ordinal)))throw new InvalidDataException("No paired computer has that name or id.");
        if(from!=null)Storage.VerifyBackup(Path.GetFullPath(from));
        FleetFiles.Write(Path.Combine(Paths.Root,RestoreFile),new Waiting(host,from==null?null:Path.GetFullPath(from),args.Contains("--any-host")));
        Console.WriteLine("Restart AI Pulse now. It puts the copy back while it starts.");return 0;
    }
    static void RestoreWaiting()
    {
        string file=Path.Combine(Paths.Root,RestoreFile);if(!File.Exists(file))return;
        var next=FleetFiles.Read<Waiting>(file);File.Delete(file); // tried once: a bad copy must not stop every start
        try{var done=HubRestore.Restore(HubFolder,next.Host,next.From,next.AnyHost);Console.WriteLine($"Restored {done.Host} from {Path.GetFileName(done.Backup)}. The history it replaced was kept as {done.Previous}");}
        catch(Exception e)when(e is InvalidDataException or InvalidOperationException or IOException or Microsoft.Data.Sqlite.SqliteException){Paths.Log("server-restore",e);Console.Error.WriteLine("Nothing was restored: "+e.Message);}
    }

    /// <summary>For the container's own health check: asks the server beside it whether it is ready.</summary>
    internal static int Check(string[] args)
    {
        using var http=new HttpClient(new SocketsHttpHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(4)};
        try{return http.GetAsync("http://127.0.0.1:"+WebMode.Port(args)+"/readyz").GetAwaiter().GetResult().IsSuccessStatusCode?0:1;}
        catch(Exception e)when(e is HttpRequestException or TaskCanceledException){return 1;}
    }

    internal static int Run(string[] args)
    {
        Paths.Initialize(args);int port=WebMode.Port(args);
        var server=new WebServer(Environment.GetEnvironmentVariable);
        using var page=new FileStream(Path.Combine(Paths.Root,"web.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        string hubFolder=HubFolder,own=Path.Combine(Paths.Root,"server-connection.json");
        var made=FleetFiles.InitializeHub(hubFolder,server.HubUrl==""?"localhost":new Uri(server.HubUrl).Host.Trim('[',']'));
        FleetFiles.Write(own,new FleetConnection{Url="https://127.0.0.1:"+HubPort,CertificateSha256=made.CertificateSha256,Token=made.Token});
        var settings=Paths.Load();settings.FleetDashboard=true;settings.FleetConnectionFile=own;Paths.Save(settings);
        RestoreWaiting();
        using var service=new FileStream(Path.Combine(hubFolder,"service.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        using var ended=new CancellationTokenSource();int code=0;
        using var term=PosixSignalRegistration.Create(PosixSignal.SIGTERM,c=>{c.Cancel=true;ended.Cancel();});
        using var stop=PosixSignalRegistration.Create(PosixSignal.SIGINT,c=>{c.Cancel=true;ended.Cancel();});
        using var hub=new FleetHub(hubFolder);
        // Without its hub the page would only show old readings, so the program ends and the container starts it again.
        var work=Task.Run(async()=>{try{await hub.Run(ended.Token);}catch(OperationCanceledException)when(ended.IsCancellationRequested){}catch(Exception e){Paths.Log("server-hub",e);Console.Error.WriteLine("The hub stopped: "+e.Message);code=1;}finally{ended.Cancel();}});
        using(var data=WebSource.Create(Paths.Root,false,server:true))using(var api=new WebApi(data,Paths.Root,server))
        {
            server.Ready=()=>data is HubSource{Connected:true};data.Start();api.StopRequested+=ended.Cancel;
            var app=WebMode.Build(api,port);app.StartAsync().GetAwaiter().GetResult();File.WriteAllText(Path.Combine(Paths.Root,"web.port"),port.ToString());
            string missing=server.Door.Problem();Console.WriteLine(missing==""?"AI Pulse is open at "+server.Door.Url:"AI Pulse is closed to everyone. "+missing);
            if(server.HubUrl=="")Console.WriteLine("Set AIPULSE_HUB_ADDRESS before you add computers.");
            // A job that was missed runs right away, and it needs the hub.
            for(int i=0;i<60&&!server.Ready();i++)if(ended.Token.WaitHandle.WaitOne(500))break;
            api.Start();
            using var command=AppControl.ForServer(api,server).ServePrivate();      // for Command Center, only when CC_PRIVATE_PORT is set
            ended.Token.WaitHandle.WaitOne();
            app.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        work.Wait(TimeSpan.FromSeconds(20));return code;
    }
}
