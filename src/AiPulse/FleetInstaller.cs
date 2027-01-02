using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AiPulse;

/// <summary>Whose saved sessions the service may count, and where they are. Only counts, models and times are read.</summary>
public sealed record UsageReader(string Sid,List<string> Roots)
{
    internal static UsageReader Mine()
    {
        string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new(OperatingSystem.IsWindows()?WindowsIdentity.GetCurrent().User?.Value??"":"",[Path.Combine(home,".codex","sessions"),Path.Combine(home,".claude","projects")]);
    }
    internal IEnumerable<string> Arguments()=>new[]{"--usage-user",Sid}.Concat(Roots.SelectMany(r=>new[]{"--usage-root",r}));
    internal static UsageReader? From(string[] args)
    {
        List<string> Of(string name)=>args.Select((a,i)=>(a,i)).Where(x=>x.a==name&&x.i+1<args.Length).Select(x=>args[x.i+1]).ToList();
        if(Of("--usage-user").FirstOrDefault() is not {} sid)return null;
        var roots=Of("--usage-root");if(roots.Count is 0 or >10||roots.Any(r=>!Path.IsPathFullyQualified(r)))throw new ArgumentException("Give the full path of each folder with sessions");
        if(OperatingSystem.IsWindows()&&!new SecurityIdentifier(sid).IsAccountSid())throw new ArgumentException("Name a person, not a group");
        return new(sid,roots);
    }
    internal void Save(string file){var config=FleetFiles.Read<HostAgentConfig>(file);config.WindowsUserSid=Sid;config.UsageRoots=Roots;FleetFiles.Write(file,config);}
}
public static class FleetInstaller
{
    public static string Status(string role)
    {
        try
        {
            if(OperatingSystem.IsWindows()){using var service=new System.ServiceProcess.ServiceController(role=="hub"?"AIPULSEHub":"AIPULSEAgent");return service.Status.ToString();}
            var info=new ProcessStartInfo("systemctl"){UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true,ArgumentList={"is-active","aipulse-"+role}};using var process=Process.Start(info)!;string result=process.StandardOutput.ReadToEnd().Trim();process.WaitForExit(2000);return result;
        }catch{return "Not installed / unavailable";}
    }
    /// <summary>Starts the program again with administrator rights to install or remove a service. The system asks the person first.</summary>
    internal static void Request(string role,string folder,bool remove=false)
    {
        var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=true};
        if(OperatingSystem.IsWindows())info.Verb="runas";
        else{info=new ProcessStartInfo("pkexec"){UseShellExecute=false};info.ArgumentList.Add(Environment.ProcessPath!);}
        foreach(var arg in new[]{remove?"--remove-fleet":"--install-fleet",role,"--source-config",folder,"--data-dir",Path.Combine(folder,"install-log")})info.ArgumentList.Add(arg);
        if(!remove&&role=="agent"&&File.Exists(UsageRelay.ConfigFile))
        {
            info.ArgumentList.Add("--relay-config");
            info.ArgumentList.Add(UsageRelay.ConfigFile);
        }
        Process.Start(info);
    }
    public static void Remove(string role)
    {
        if(role is not ("hub" or "agent"))throw new ArgumentException("Choose hub or agent");
        if(OperatingSystem.IsWindows())
        {
            string name=role=="hub"?"AIPULSEHub":"AIPULSEAgent";using var controller=new System.ServiceProcess.ServiceController(name);if(controller.Status!=System.ServiceProcess.ServiceControllerStatus.Stopped){controller.Stop();controller.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(30));}Run("sc.exe","delete",name);
            if(role=="hub")Run("netsh.exe","advfirewall","firewall","delete","rule","name=AIPULSE Hub");
        }
        else{Run("systemctl","disable","--now","aipulse-"+role);File.Delete("/etc/systemd/system/aipulse-"+role+".service");Run("systemctl","daemon-reload");}
        // Keep history, pairing identity and installed runtime so removal never deletes monitoring data.
    }
    public static string ServiceRoot(string role)=>OperatingSystem.IsWindows()?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"AIPULSE",role):"/var/lib/aipulse-"+role;
    static void Run(string exe,params string[] arguments)
    {
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};foreach(var arg in arguments)info.ArgumentList.Add(arg);
        using var p=Process.Start(info)??throw new IOException("Could not start service manager");string output=p.StandardOutput.ReadToEnd()+p.StandardError.ReadToEnd();if(!p.WaitForExit(30000)||p.ExitCode!=0)throw new IOException("Service manager failed: "+Path.GetFileName(exe));
    }
    internal static UsageRelayConfig ReadAgentRelay(string path)
    {
        using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
        var source=doc.RootElement;
        var key=source.Str("ReadKey");
        if(key.Length!=64||!key.All(Uri.IsHexDigit)||
            !source.TryGetProperty("ListenPort",out var listener)||!listener.TryGetInt32(out int port)||
            !source.TryGetProperty("BackendPort",out var backend)||!backend.TryGetInt32(out int privatePort)||
            port is <1024 or >65535||privatePort is <1024 or >65535||port==privatePort)
            throw new InvalidDataException("Invalid relay connection. Reconnect Ollama capture before updating the Host Agent.");
        // The service imports metadata only. Backend ownership stays with the user relay.
        return new UsageRelayConfig { ListenPort=port,BackendPort=privatePort,ReadKey=key,LaunchBackend=false,OllamaExecutable="" };
    }
    /// <summary>Copies this program to a folder that only administrators can change.</summary>
    internal static void CopyProtected(string folder)
    {
        foreach(var each in new[]{Path.GetDirectoryName(folder)!,folder}){ValidateServiceDirectory(each);Directory.CreateDirectory(each);ProtectDirectory(each);}
        CopyRuntime(AppContext.BaseDirectory,folder);
    }
    /// <summary>Lets the service that is already here count the tokens of one person, then starts it again. The readings and the pairing stay.</summary>
    internal static void AllowUsage(UsageReader reader)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("On Linux, install the agent again with token counting on");
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))throw new UnauthorizedAccessException("This needs Windows administrator approval");
        reader.Save(Path.Combine(ServiceRoot("agent"),"agent.json"));
        using var service=new System.ServiceProcess.ServiceController("AIPULSEAgent");
        if(service.Status!=System.ServiceProcess.ServiceControllerStatus.Stopped){service.Stop();service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(30));}
        service.Start();
    }
    /// <summary>Asks Windows for the permission and waits until it is done.</summary>
    internal static async Task AskUsage(string folder,CancellationToken ct)
    {
        if(!OperatingSystem.IsWindows())throw new WebDataException("On Linux, install the agent again with token counting on.");
        var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
        info.ArgumentList.Add("--allow-usage");foreach(var arg in UsageReader.Mine().Arguments())info.ArgumentList.Add(arg);
        info.ArgumentList.Add("--data-dir");info.ArgumentList.Add(Path.Combine(folder,"install-log"));
        Process step;
        try{step=Process.Start(info)??throw new WebDataException("Windows could not ask for the permission.");}
        catch(System.ComponentModel.Win32Exception e)when(e.NativeErrorCode==1223){throw new WebDataException("The permission was declined. Nothing was changed.");}
        using(step){await step.WaitForExitAsync(ct);if(step.ExitCode!=0)throw new WebDataException("Windows could not change the service.");}
    }
    public static void Install(string role,string sourceConfig,string? relayConfig=null,UsageReader? reader=null)
    {
        if(role is not ("hub" or "agent"))throw new ArgumentException("Choose hub or agent");
        sourceConfig=Path.GetFullPath(sourceConfig);
        var relay=role=="agent"&&relayConfig!=null?ReadAgentRelay(relayConfig):null;
        if(role=="hub")_ = FleetFiles.Read<HubConfig>(Path.Combine(sourceConfig,"hub.json"));else FleetFiles.ValidateConnection(FleetFiles.Read<HostAgentConfig>(Path.Combine(sourceConfig,"agent.json")).Connection);
        string root=ServiceRoot(role);
        string binaryRoot=OperatingSystem.IsWindows()?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"AIPULSE Services",role):"/usr/lib/aipulse-services/"+role;
        string exe=Path.Combine(binaryRoot,OperatingSystem.IsWindows()?"AiPulse.exe":"AiPulse");
        if(OperatingSystem.IsWindows())
        {
            if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))throw new UnauthorizedAccessException("Service installation requires Windows administrator approval");
            string service=role=="hub"?"AIPULSEHub":"AIPULSEAgent";
            try{using var controller=new System.ServiceProcess.ServiceController(service);if(controller.Status!=System.ServiceProcess.ServiceControllerStatus.Stopped){controller.Stop();controller.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(30));}}catch(InvalidOperationException){}
            foreach(var folder in new[]{Path.GetDirectoryName(binaryRoot)!,binaryRoot,Path.GetDirectoryName(root)!,root})
            {
                ValidateServiceDirectory(folder);
                Directory.CreateDirectory(folder);ProtectDirectory(folder);
            }
            CopyRuntime(AppContext.BaseDirectory,binaryRoot);
            CopyConfig(role,sourceConfig,root);
            if(role=="agent")reader?.Save(Path.Combine(root,"agent.json"));
            if(relay!=null)FleetFiles.Write(Path.Combine(root,"usage-relay.json"),relay);
            string command="\""+exe+"\" --"+role+" --data-dir \""+root+"\"";
            try{Run("sc.exe","create",service,"binPath=",command,"start=","auto","DisplayName=",role=="hub"?"AIPULSE Hub":"AIPULSE Host Agent");}
            catch(IOException){Run("sc.exe","config",service,"binPath=",command,"start=","auto");}
            Run("sc.exe","failure",service,"reset=","86400","actions=","restart/5000/restart/15000/restart/60000");Run("sc.exe","start",service);
            if(role=="hub"){try{Run("netsh.exe","advfirewall","firewall","delete","rule","name=AIPULSE Hub");}catch(IOException){}var hub=FleetFiles.Read<HubConfig>(Path.Combine(root,"hub.json"));Run("netsh.exe","advfirewall","firewall","add","rule","name=AIPULSE Hub","dir=in","action=allow","protocol=TCP","localport="+hub.Port,"program="+exe,"profile=private,domain");}
        }
        else
        {
            if(Environment.UserName!="root")throw new UnauthorizedAccessException("Service installation requires administrator privileges");
            Directory.CreateDirectory(root);Directory.CreateDirectory(binaryRoot);File.SetUnixFileMode(root,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
            // A running program can't be replaced, and starting a running service would keep the old one.
            if(File.Exists("/etc/systemd/system/aipulse-"+role+".service"))Run("systemctl","stop","aipulse-"+role);
            CopyRuntime(AppContext.BaseDirectory,binaryRoot);CopyConfig(role,sourceConfig,root);
            if(relay!=null)FleetFiles.Write(Path.Combine(root,"usage-relay.json"),relay);
            try{Run("id","aipulse");}catch(IOException){Run("useradd","--system","--no-create-home","--shell","/usr/sbin/nologin","aipulse");}
            string account="aipulse";
            if(role=="agent"&&FleetFiles.Read<HostAgentConfig>(Path.Combine(root,"agent.json")).UsageRoots.Count>0)
            {
                string? origin=Environment.GetEnvironmentVariable("SUDO_UID")??Environment.GetEnvironmentVariable("PKEXEC_UID");
                if(int.TryParse(origin,out int uid)&&uid>0&&File.ReadLines("/etc/passwd").Any(line=>line.Split(':') is var parts&&parts.Length>3&&parts[2]==uid.ToString()))account=uid.ToString();
            }
            Run("chown","-R",account,root);Run("chmod","-R","go-rwx",root);Run("chmod","+x",exe);
            AllowUnderSELinux(exe);
            string unit="aipulse-"+role;
            File.WriteAllText("/etc/systemd/system/"+unit+".service",$"[Unit]\nDescription=AIPULSE {role}\nAfter=network.target\n\n[Service]\nType=simple\nUser={account}\nWorkingDirectory={root}\nEnvironment=DOTNET_EnableDiagnostics=0\nPrivateTmp=true\nExecStart={exe} --{role} --data-dir {root}\nRestart=always\nRestartSec=5\nUMask=0077\nNoNewPrivileges=true\nProtectSystem=strict\nProtectHome=read-only\nReadWritePaths={root}\n\n[Install]\nWantedBy=multi-user.target\n");
            Run("systemctl","daemon-reload");Run("systemctl","enable","--now",unit);
        }
    }
    /// <summary>Red Hat systems start a service freely only when its program is labelled as one. Files copied below /usr/lib are labelled as libraries.</summary>
    static void AllowUnderSELinux(string exe)
    {
        if(!File.Exists("/sys/fs/selinux/enforce"))return;
        // semanage keeps the label when the system relabels its files; small installations don't have it.
        try{Run("semanage","fcontext","-a","-t","bin_t",exe);}catch(Exception e)when(e is IOException or System.ComponentModel.Win32Exception){}
        Run("chcon","-t","bin_t",exe);
    }
    static void CopyConfig(string role,string source,string destination)
    {
        string history=Path.Combine(source,File.Exists(Path.Combine(source,"history.db.gz"))?"history.db.gz":"history.db");
        if(role=="agent"&&File.Exists(history)&&!File.Exists(Path.Combine(destination,"data","pulse.db")))
        {
            Storage.MaterializeBackup(history,Path.Combine(destination,"data","pulse.db"));
            File.WriteAllText(Path.Combine(destination,"seed-history"),"Seed retained minute history and usage on first agent start.");
        }
        // Identity and credentials survive upgrades. Config replacement is an explicit separate operation.
        // An agent that never reached its hub has neither: its pairing code has run out, so the new file counts.
        string saved=Path.Combine(destination,"agent.json");
        bool unpaired=role=="agent"&&Path.GetFullPath(source)!=Path.GetFullPath(destination)&&File.Exists(saved)&&FleetFiles.Read<HostAgentConfig>(saved).HostId=="";
        foreach(string name in role=="hub"?new[]{"hub.json","hub.pfx"}:new[]{"agent.json","settings.json"})
        {
            string target=Path.Combine(destination,name);if(File.Exists(target)&&!unpaired)continue;
            string file=Path.Combine(source,name);if(File.Exists(file)){File.Copy(file,target,true);FleetFiles.Protect(target);}
        }
    }
    static void CopyRuntime(string source,string destination)
    {
        foreach(var file in Directory.EnumerateFiles(source))
        {
            string name=Path.GetFileName(file);
            if(Path.GetExtension(name) is not (".dll" or ".so" or ".dylib" or ".json" or ".exe")&&name!="AiPulse")continue;
            if(name.EndsWith(".json")&&!name.EndsWith(".deps.json")&&!name.EndsWith(".runtimeconfig.json"))continue;
            if(name.EndsWith(".exe")&&name!="AiPulse.exe")continue;
            File.Copy(file,Path.Combine(destination,name),true);
        }
        string runtimes=Path.Combine(source,"runtimes");if(Directory.Exists(runtimes))foreach(var file in Directory.EnumerateFiles(runtimes,"*",SearchOption.AllDirectories)){string target=Path.Combine(destination,"runtimes",Path.GetRelativePath(runtimes,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target,true);}
    }
    static void ValidateServiceDirectory(string path)
    {
        if(!OperatingSystem.IsWindows())return;
        if(!Directory.Exists(path))return;
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("Service directories cannot be reparse points");
        var admin=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);var system=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
        var acl=new DirectoryInfo(path).GetAccessControl();var owner=acl.GetOwner(typeof(SecurityIdentifier));
        if(!admin.Equals(owner)&&!system.Equals(owner))throw new UnauthorizedAccessException("Existing service directory has an untrusted owner");
        var write=FileSystemRights.Write|FileSystemRights.Delete|FileSystemRights.ChangePermissions|FileSystemRights.TakeOwnership|FileSystemRights.DeleteSubdirectoriesAndFiles;
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier)))
            if(rule.AccessControlType==AccessControlType.Allow&&(rule.FileSystemRights&write)!=0&&!admin.Equals(rule.IdentityReference)&&!system.Equals(rule.IdentityReference))throw new UnauthorizedAccessException("Existing service directory permits unprivileged writes");
    }
    static void ProtectDirectory(string directory)
    {
        if(!OperatingSystem.IsWindows())return;
        var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null));
        foreach(var sid in new[]{new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null)})acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        new DirectoryInfo(directory).SetAccessControl(acl);
    }
}
