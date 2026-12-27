using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;

namespace AiPulse;

/// <summary>
/// The permission to read the deep sensors, given once. An administrator step copies the helper to a folder only
/// administrators can change and makes a Windows task for it. The task runs as Windows itself, so nothing in this
/// person's own settings can change what the helper loads. This person may start the task, not change it.
/// </summary>
internal static class SensorPermission
{
    static string Folder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"AIPULSE Services","sensors");
    /// <summary>Windows shows its question. Returns when the permission is saved.</summary>
    internal static async Task Ask(CancellationToken ct)
    {
        if(!OperatingSystem.IsWindows())throw new WebDataException("Linux gives these readings by itself.");
        string exe=Environment.ProcessPath!;if(Path.GetFileNameWithoutExtension(exe).Equals("dotnet",StringComparison.OrdinalIgnoreCase))throw new WebDataException("Use the installed AI Pulse for the deep sensors.");
        var info=new ProcessStartInfo(exe){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
        foreach(var arg in new[]{"--install-sensor-task",WindowsIdentity.GetCurrent().User!.Value,"--data-dir",Path.Combine(Paths.Root,"sensor-setup")})info.ArgumentList.Add(arg);
        Process step;
        try{step=Process.Start(info)??throw new WebDataException("Windows could not ask for the permission.");}
        catch(Win32Exception e)when(e.NativeErrorCode==1223){throw new WebDataException("The permission was declined. Nothing was changed.");}
        using(step){await step.WaitForExitAsync(ct);if(step.ExitCode!=0||!SensorBridge.Allowed)throw new WebDataException("Windows could not save the permission.");}
    }
    /// <summary>The administrator step.</summary>
    internal static void Install(string person)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("The deep sensor task is for Windows");
        if(!Environment.IsPrivilegedProcess)throw new UnauthorizedAccessException("The deep sensors need Windows administrator approval");
        var sid=new SecurityIdentifier(person);if(!sid.IsAccountSid())throw new ArgumentException("Name the person who may start the helper");
        WindowsTasks.Remove(SensorBridge.TaskName);
        FleetInstaller.CopyProtected(Folder);
        WindowsTasks.Register(SensorBridge.TaskName,Xml(Path.Combine(Folder,"AiPulse.exe")),$"D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;{sid.Value})");
    }
    internal static void Remove(){if(OperatingSystem.IsWindows())WindowsTasks.Remove(SensorBridge.TaskName);}
    internal static string Xml(string exe)=>$"""
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>Reads temperatures and power for AI Pulse while it is open. Allowed by you on the Sensors page.</Description></RegistrationInfo>
          <Principals><Principal id="System"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings><MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden><ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings>
          <Actions Context="System"><Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>--sensor-helper --pipe $(Arg0) --parent $(Arg1)</Arguments></Exec></Actions>
        </Task>
        """;
    /// <summary>For the release checks: connects through the task as the app does, and waits for the first readings.</summary>
    internal static int Check()
    {
        using var bridge=new SensorBridge();bridge.Connect();
        for(int i=0;i<60&&!bridge.Connected;i++)Thread.Sleep(500);
        File.WriteAllText(Path.Combine(Paths.Root,"sensor-check.txt"),bridge.Status+" · "+bridge.Readings.Count+" readings");return bridge.Connected?0:1;
    }
}
