using System.Diagnostics;
using System.Text.Json;

namespace AiPulse;

internal static class GeminiQuota
{
    internal static QuotaWindow? Parse(string json,DateTimeOffset now)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.GetProperty("status").GetString()!="SUCCESS")return null;
        var cmd=root.GetProperty("command");
        if(cmd.GetProperty("name").GetString()!="usage")return null;
        foreach(var group in cmd.GetProperty("data").GetProperty("groups").EnumerateArray())
        foreach(var bucket in group.GetProperty("buckets").EnumerateArray())
        {
            if(bucket.GetProperty("id").GetString()!="gemini-weekly")continue;
            if(!bucket.TryGetProperty("remaining_fraction",out var value)||value.ValueKind!=JsonValueKind.Number||
                !value.TryGetDouble(out var fraction)||fraction is <0 or >1||
                !bucket.TryGetProperty("reset_time",out var reset)||reset.ValueKind!=JsonValueKind.String||
                !reset.TryGetDateTimeOffset(out var end)||end<=now)return null;
            return new((1-fraction)*100,end,now);
        }
        return null;
    }

    /// <summary>Where the Antigravity tool is on this computer, or nothing.</summary>
    internal static string? Tool()
    {
        string exe=OperatingSystem.IsWindows()?"agy.exe":"agy",home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs=new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"agy","bin"),Path.Combine(home,".local","bin"),Path.Combine(home,".agy","bin")}
            .Concat((Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator));
        return dirs.Where(Path.IsPathFullyQualified).Select(d=>Path.Combine(d,exe)).FirstOrDefault(File.Exists);
    }

    internal static async Task<QuotaWindow?> Read()
    {
        if(Program.Arguments.Contains("--ui-test"))return null;
        string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);string? path=Tool();
        if(path==null)return null;
        using var process=new Process{StartInfo=new ProcessStartInfo(path,"usage --json"){
            WorkingDirectory=home,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true}};
        try
        {
            if(!process.Start())return null;
            process.StandardInput.Close();
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var output=process.StandardOutput.ReadToEndAsync(deadline.Token);
            var error=process.StandardError.BaseStream.CopyToAsync(Stream.Null,deadline.Token);
            await Task.WhenAll(output,error,process.WaitForExitAsync(deadline.Token));
            return process.ExitCode==0?Parse(await output,DateTimeOffset.UtcNow):null;
        }
        catch(Exception e) when(e is IOException or System.ComponentModel.Win32Exception or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            try{if(!process.HasExited)process.Kill(true);}catch(Exception){}
            return null;
        }
    }
}
