using System.Net.Http;
using System.Net.Sockets;

namespace AiPulse;

/// <summary>Adds this computer to a hub from a terminal, for servers without a desktop: one pairing file, one command.</summary>
public static class FleetJoin
{
    /// <summary>A fresh agent configuration from a pairing file. The hub's certificate fingerprint stays, so another address can't lead to another hub.</summary>
    internal static HostAgentConfig Prepare(HostAgentConfig pairing,string? address,string? home)
    {
        if(pairing.PairingCode.Length==0||pairing.Connection.Token.Length>0)throw new InvalidDataException("Use a fresh pairing file. Each one works once, for 10 minutes.");
        var uri=FleetFiles.ValidateConnection(pairing.Connection);
        if(address!=null)
        {
            if(Uri.CheckHostName(address)==UriHostNameType.Unknown)throw new InvalidDataException("--hub-address takes a name or an IP address, without https:// or a port.");
            pairing.Connection.Url=new UriBuilder(uri){Host=address}.Uri.GetLeftPart(UriPartial.Authority);
            FleetFiles.ValidateConnection(pairing.Connection);
        }
        pairing.InstallationId=Guid.NewGuid().ToString("N");pairing.HostId="";pairing.HubEpoch="";pairing.WindowsUserSid="";
        pairing.UsageRoots=home==null?[]:[Path.Combine(home,".codex","sessions"),Path.Combine(home,".claude","projects")];
        return pairing;
    }
    /// <summary>The home folder of the person who typed sudo; root's own sessions are not counted.</summary>
    internal static string? HomeOf(string? uid,IEnumerable<string> passwd)=>int.TryParse(uid,out int id)&&id>0?passwd.Select(l=>l.Split(':')).FirstOrDefault(p=>p.Length>5&&p[2]==id.ToString())?[5]:null;

    public static int Run(string[] args)
    {
        string? Value(string name){int i=Array.IndexOf(args,name);return i<0?null:i+1<args.Length?args[i+1]:throw new ArgumentException("Give a value after "+name);}
        if(!OperatingSystem.IsLinux())throw new PlatformNotSupportedException("On Windows, choose the pairing file in Settings");
        if(Environment.UserName!="root")throw new UnauthorizedAccessException("Run this with sudo");
        string root=FleetInstaller.ServiceRoot("agent"),saved=Path.Combine(root,"agent.json");
        if(File.Exists(saved)&&FleetFiles.Read<HostAgentConfig>(saved).HostId!="")throw new InvalidOperationException("This computer already belongs to a hub. To update it, use: ai-pulse --install-fleet agent --source-config "+root);
        string? home=null;
        if(args.Contains("--count-tokens"))home=HomeOf(Environment.GetEnvironmentVariable("SUDO_UID"),File.ReadLines("/etc/passwd"))??throw new InvalidOperationException("--count-tokens counts the sessions of the person who types sudo. Run it from that account.");
        var config=Prepare(FleetFiles.Read<HostAgentConfig>(Value("--join-hub")!),Value("--hub-address"),home);
        Console.WriteLine("Looking for the hub at "+config.Connection.Url);
        Reach(config.Connection).GetAwaiter().GetResult();
        string folder=Directory.CreateTempSubdirectory("ai-pulse-join-").FullName;
        try
        {
            FleetFiles.Write(Path.Combine(folder,"agent.json"),config);
            FleetFiles.Write(Path.Combine(folder,"settings.json"),new AppSettings{ReadAgentUsage=home!=null,UsageRoots=config.UsageRoots});
            FleetInstaller.Install("agent",folder);
        }
        finally{Directory.Delete(folder,true);}
        for(int i=0;i<30;i++)
        {
            if(FleetFiles.Read<HostAgentConfig>(saved).HostId!=""){Console.WriteLine($"Done. {config.Name} sends its readings to the hub, and starts again by itself after a reboot.");return 0;}
            Thread.Sleep(1000);
        }
        throw new InvalidOperationException("The service runs, but the hub did not accept the pairing file. It works once, for 10 minutes: make a new one and run the command again. Details: journalctl -u aipulse-agent, and "+Path.Combine(root,"logs"));
    }
    static async Task Reach(FleetConnection connection)
    {
        using var client=FleetFiles.Client(connection);client.Timeout=TimeSpan.FromSeconds(8);
        // Without a token the hub refuses, and that is enough: it is there, and it has the right certificate.
        try{using var _=await client.GetAsync("/fleet/v1/hosts");}
        catch(HttpRequestException e)when(e.InnerException is SocketException{SocketErrorCode:SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData}||e.HttpRequestError==HttpRequestError.NameResolutionError)
        {throw new InvalidOperationException("This computer doesn't know the hub's name. Add --hub-address with the hub's IP address.");}
        catch(HttpRequestException e)when(e.HttpRequestError==HttpRequestError.SecureConnectionError)
        {throw new InvalidOperationException("Something answers at this address, but it isn't the hub of this pairing file.");}
        catch(Exception e)when(e is HttpRequestException or TaskCanceledException)
        {throw new InvalidOperationException("The hub doesn't answer. Check that it is on, that both computers are on the same network, and that its firewall lets this network in.");}
    }
}
