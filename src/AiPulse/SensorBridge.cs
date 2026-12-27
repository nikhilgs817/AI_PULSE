using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AiPulse;

// The helper only collects hardware readings and writes them to this person's pipe.
// It never accepts commands, URLs, file paths or device writes from the UI.
// Windows Task Scheduler starts it, so the permission is given once and not at each start.
public sealed class SensorBridge : IDisposable
{
    internal const string TaskName="AI Pulse sensors";
    readonly CancellationTokenSource stop=new();
    public List<Reading> Readings {get;private set;}=[];
    public long LastSeen {get;private set;}
    public string Status{get;private set;}="Deep sensor access is not connected";
    public bool Connecting {get;private set;}
    public bool Connected=>LastSeen>0&&J.Now-LastSeen<8;
    public static bool DriverInstalled
    {
        get{if(!OperatingSystem.IsWindows())return false;try{using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");return key!=null;}catch{return false;}}
    }
    /// <summary>True once the person has allowed the deep sensors. From then on Windows does not ask again.</summary>
    public static bool Allowed=>OperatingSystem.IsWindows()&&WindowsTasks.Exists(TaskName);
    Task? receiver,asking;
    /// <summary>Connects. The first time, Windows asks the person for the permission.</summary>
    public void Enable()
    {
        if(!OperatingSystem.IsWindows()||receiver is {IsCompleted:false}||asking is {IsCompleted:false})return;
        if(!DriverInstalled){Status="The PawnIO driver is missing";return;}
        if(Allowed){Connect();return;}
        Connecting=true;Status="Waiting for your permission";
        asking=Task.Run(async()=>
        {
            try{await SensorPermission.Ask(stop.Token);Connect();}
            catch(OperationCanceledException){}
            catch(WebDataException e){Status=e.Message;Connecting=false;}
            catch(Exception e){Paths.Log("sensor-permission",e);Status="Windows could not save the permission";Connecting=false;}
        });
    }
    /// <summary>Connects again without asking anybody. Used by the job that keeps the deep sensors on.</summary>
    internal async Task Reconnect(CancellationToken ct)
    {
        if(!Allowed)throw new WebDataException("Allow the deep sensors once on the Sensors page. After that this runs by itself.");
        if(receiver is {IsCompleted:false} old&&!Connected)await Task.WhenAny(old,Task.Delay(20_000,ct));
        if(receiver is not {IsCompleted:false})Connect();
    }
    internal void Connect()
    {
        if(!OperatingSystem.IsWindows()||receiver is {IsCompleted:false})return;
        string pipe="ai-pulse-sensors-"+Guid.NewGuid().ToString("N");
        // Only this person and Windows itself, which runs the helper, can open the pipe. Its name is new each time.
        var security=new PipeSecurity();var sid=WindowsIdentity.GetCurrent().User!;
        security.SetAccessRuleProtection(true,false);security.SetOwner(sid);
        foreach(var who in new[]{sid,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)})security.AddAccessRule(new PipeAccessRule(who,PipeAccessRights.FullControl,AccessControlType.Allow));
        var server=NamedPipeServerStreamAcl.Create(pipe,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.FirstPipeInstance,0,0,security);
        Connecting=true;Status="Waiting for the sensor helper";
        try{WindowsTasks.StartWith(TaskName,pipe,Environment.ProcessId.ToString());}
        catch(Exception e){Connecting=false;server.Dispose();Paths.Log("sensor-task",e);Status="Windows could not start the sensor helper";return;}
        receiver=Task.Run(async()=>
        {
            using(server)
            {
                try
                {
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    await server.WaitForConnectionAsync(timeout.Token);
                    using var reader=new StreamReader(server);
                    while(!stop.IsCancellationRequested)
                    {using var readTimeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);readTimeout.CancelAfter(TimeSpan.FromSeconds(15));var line=await reader.ReadLineAsync(readTimeout.Token);if(line==null)break;if(line.Length>2_000_000)break;var rows=JsonSerializer.Deserialize<List<Reading>>(line);if(rows!=null){Readings=rows;LastSeen=J.Now;Connecting=false;Status="Deep sensor access connected";}}
                }
                catch(Exception e){if(!stop.IsCancellationRequested)Paths.Log("sensor-pipe",e);}
                Connecting=false;LastSeen=0;Readings=[];Status="The sensor helper stopped";
            }
        });
    }
    public static int Run(string[] args)
    {
        string Arg(string key){var i=Array.IndexOf(args,key);return i>=0&&args.Length>i+1?args[i+1]:"";}
        string pipe=Arg("--pipe");const string Start="ai-pulse-sensors-";
        // A pipe of this app on this computer and nothing else.
        if(!pipe.StartsWith(Start,StringComparison.Ordinal)||!Guid.TryParseExact(pipe[Start.Length..],"N",out _)||!int.TryParse(Arg("--parent"),out var pid))return 1;
        try
        {
            using var parent=Process.GetProcessById(pid);
            using var client=new NamedPipeClientStream(".",pipe,PipeDirection.Out,PipeOptions.None,TokenImpersonationLevel.Anonymous);
            client.Connect(15000);if(!GetNamedPipeServerProcessId(client.SafePipeHandle,out uint serverId)||serverId!=pid)return 2;
            using var writer=new StreamWriter(client){AutoFlush=true};using var hardware=new Hardware(useDriverMetrics:false);
            while(!parent.HasExited&&client.IsConnected){var rows=hardware.Sample().Where(r=>r.Id.StartsWith("sensor")||r.Id is "cpu.temperature" or "gpu.temperature" or "gpu.power").ToList();writer.WriteLine(JsonSerializer.Serialize(rows));Thread.Sleep(2000);}return 0;
        }catch{return 1;}
    }
    public void Dispose(){stop.Cancel();try{receiver?.Wait(1000);}catch{}stop.Dispose();}
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint processId);
}
