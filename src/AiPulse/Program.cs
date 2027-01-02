using Avalonia;
using System.Text.Json;

namespace AiPulse;
public static class Program
{
    public static string[] Arguments=[];
    [STAThread]
    public static int Main(string[] args)
    {
        Arguments=args;
        if (args is ["--register-gemini-host"]) { GeminiBridge.Setup(false); return 0; }
        if (args.FirstOrDefault() == GeminiBridge.Origin) return GeminiBridge.Receive();
        if(args.Contains("--sensor-helper"))return SensorBridge.Run(args);
        if(args.Contains("--claude-quota-statusline"))return ClaudeQuotaStatusLine.Run(args);
        try
        {
            if(args.Contains("--check-server"))return WebServer.Check(args);
            if(args.Contains("--server"))return WebServer.Run(args);
            if(WebMode.Wanted(args))return WebMode.Run(args); // before Paths.Initialize: it has its own folder
            Paths.Initialize(args);
            int waitIndex=Array.IndexOf(args,"--wait-for-exit");if(waitIndex>=0&&args.Length>waitIndex+1&&int.TryParse(args[waitIndex+1],out var parentId)){try{System.Diagnostics.Process.GetProcessById(parentId).WaitForExit(20000);}catch(ArgumentException){}}
            if(args.Contains("--mcp"))return AppControl.Build().ServeStdio();   // Command Center (cc/1); no window, no instance lock
            if(args.Contains("--usage-relay"))return UsageRelay.Run();
            if(args.Contains("--usage-diagnostics"))return UsageDiagnostics.Run();
            if(args.Contains("--create-agent-config")||args.Contains("--check-fleet"))
            {
                int n=Array.IndexOf(args,"--hub-connection");if(n<0||n+1>=args.Length)throw new ArgumentException("Provide a hub connection file");
                if(args.Contains("--create-agent-config"))FleetSetup.CreateAgent(args[n+1],Paths.Root,args.Contains("--include-user-metadata")).GetAwaiter().GetResult();else FleetSetup.Check(args[n+1]).GetAwaiter().GetResult();return 0;
            }
            if(args.Contains("--join-hub"))return FleetJoin.Run(args);
            if(args.Contains("--remove-fleet")){int n=Array.IndexOf(args,"--remove-fleet");if(n+1>=args.Length)throw new ArgumentException("Provide hub or agent");FleetInstaller.Remove(args[n+1]);return 0;}
            if(args.Contains("--init-hub")){int n=Array.IndexOf(args,"--hostname");FleetFiles.InitializeHub(Paths.Root,n>=0&&n+1<args.Length?args[n+1]:"localhost");return 0;}
            if(args.Contains("--install-fleet"))
            {
                int i=Array.IndexOf(args,"--install-fleet"),source=Array.IndexOf(args,"--source-config");
                if(i+1>=args.Length||source<0||source+1>=args.Length)throw new ArgumentException("Provide a role and configuration folder");
                int relay=Array.IndexOf(args,"--relay-config");
                if(relay>=0&&relay+1>=args.Length)throw new ArgumentException("Provide the local relay configuration path");
                FleetInstaller.Install(args[i+1],args[source+1],relay<0?null:args[relay+1],UsageReader.From(args));return 0;
            }
            if(args.Contains("--install-sensor-task"))
            {
                int i=Array.IndexOf(args,"--install-sensor-task");if(i+1>=args.Length)throw new ArgumentException("Name the person who may start the helper");
                SensorPermission.Install(args[i+1]);return 0;
            }
            if(args.Contains("--remove-sensor-task")){SensorPermission.Remove();return 0;}
            if(args.Contains("--sensor-check"))return SensorPermission.Check();
            if(args.Contains("--allow-usage")){FleetInstaller.AllowUsage(UsageReader.From(args)??throw new ArgumentException("Name the person whose sessions may be counted"));return 0;}
            if(args.Contains("--list-hub-backups")||args.Contains("--restore-hub"))return HubRestore.Command(args);
            if(args.Contains("--restore-hub-next"))return WebServer.RestoreNext(args);
            if(args.Contains("--fleet-test"))return FleetTests.Run().GetAwaiter().GetResult();
            if(args.Contains("--hub"))return FleetRuntime.Run("hub");
            if(args.Contains("--agent"))return FleetRuntime.Run("agent");
            if(args.Contains("--ui-test")&&!args.Contains("--data-dir"))throw new ArgumentException("UI checks require an isolated --data-dir.");
            bool exclusiveMode=!args.Contains("--diagnose")&&!args.Contains("--self-test");
            FileStream? acquired=null;
            if(exclusiveMode)
            {
                try{acquired=new FileStream(Path.Combine(Paths.Root,"instance.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
                catch(IOException) when(!args.Contains("--collect")&&!args.Contains("--restore")&&!args.Contains("--optimize-backups")&&!args.Contains("--backup-now"))
                {if(InstanceActivation.TryShow()||WebMode.Show(Paths.Root))return 0;throw;}
            }
            using var instance=acquired;
            if(args.Contains("--diagnose"))
            {
                using var h=new Hardware();h.Sample();Thread.Sleep(1500);var readings=h.Sample();
                var report=new{h.Status,h.CpuName,h.GpuName,Readings=readings};
                File.WriteAllText(Path.Combine(Paths.Root,"diagnostics.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));return 0;
            }
            if(args.Contains("--self-test"))return SelfTests.Run();
            if(args.Contains("--optimize-backups"))
            {
                var settings=Paths.Load();var result=Storage.OptimizeBackups(Paths.Backups(settings),settings.BackupPolicy);
                File.WriteAllText(Path.Combine(Paths.Root,"backup-optimization.json"),JsonSerializer.Serialize(new{result.Before,result.After,result.Converted}));return 0;
            }
            if(args.Contains("--backup-now"))
            {
                var settings=Paths.Load();using var store=new Storage(Paths.Database,settings.RetentionDays);string backup=store.Backup(Paths.Backups(settings),settings.BackupPolicy);
                Storage.VerifyBackup(backup);settings.LastBackup=DateTimeOffset.UtcNow.ToString("O");settings.LastBackupError=null;Paths.Save(settings);return 0;
            }
            if(args.Contains("--restore"))
            {
                int index=Array.IndexOf(args,"--restore");if(args.Length<=index+1)throw new ArgumentException("Provide a backup file.");
                Storage.RestoreClosedDatabase(Path.GetFullPath(args[index+1]),Paths.Database);
                if(args.Contains("--launch-after")){instance?.Dispose();System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!){ArgumentList={"--classic","--data-dir",Paths.Root},UseShellExecute=true});}return 0;
            }
            if(args.Contains("--collect"))
            {
                using var m=new MonitorService(Paths.Load());m.Start();int seconds=30;int i=Array.IndexOf(args,"--seconds");if(i>=0&&args.Length>i+1)int.TryParse(args[i+1],out seconds);Thread.Sleep(Math.Clamp(seconds,3,3600)*1000);return 0;
            }
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);return Environment.ExitCode;
        }
        catch(Exception e)
        {
            Console.Error.WriteLine(e.GetType().Name+": "+e.Message);
            if(Paths.Root!=""){Paths.Log("fatal",e);File.WriteAllText(Path.Combine(Paths.Root,"startup-error.txt"),e.GetType().Name+": "+e.Message+(args.Contains("--ui-test")||args.Contains("--diagnostic-stack")?"\n"+e.StackTrace:""));}
            return 1;
        }
    }
    public static AppBuilder BuildAvaloniaApp()=>AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
