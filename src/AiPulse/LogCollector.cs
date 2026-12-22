using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AiPulse;

/// <summary>
/// Reads the operational logs this host already has: AI Pulse's own log, Ollama's warnings and errors, and Windows
/// crash records for AI runtimes and the GPU driver. Request bodies and ordinary Ollama output are never kept.
/// </summary>
public sealed partial class LogCollector(Storage store,MetadataAccess? userAccess,string? userSid=null)
{
    const long InitialTail=256*1024,MaxRead=2*1024*1024;
    readonly Dictionary<string,long> offsets=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,byte[]> heads=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,long> lastTime=[];
    long nextWindows;

    public void Poll(CancellationToken ct=default)
    {
        Tail(Path.Combine(Paths.Root,"logs","app.log"),"AI Pulse",ParseApp,null,ct);
        // The Host Agent and hub are neighbours on the main computer. The agent can read the hub's safe classifications.
        if(Path.GetFileName(Paths.Root)=="agent"&&Path.GetDirectoryName(Paths.Root) is {} parent)
            Tail(Path.Combine(parent,"hub","logs","app.log"),"AI Pulse hub",ParseApp,null,ct);
        if(OllamaLog() is {} ollama)Tail(ollama,"Ollama",ParseOllama,userAccess,ct);
        if(OperatingSystem.IsWindows()&&J.Now>=nextWindows){nextWindows=J.Now+30;WindowsEvents.Read(store,ct);}
    }

    string? OllamaLog()
    {
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(userAccess!=null&&OperatingSystem.IsWindows())
        {
            // The service has its own profile, so find the paired user's.
            if(string.IsNullOrEmpty(userSid))return null;
            using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\"+userSid);
            if(key?.GetValue("ProfileImagePath") is not string profile)return null;
            local=Path.Combine(profile,"AppData","Local");
        }
        return local==""?null:Path.Combine(local,"Ollama","server.log");
    }

    internal void Tail(string file,string source,Func<string,long,LogEntry?> parse,MetadataAccess? access,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var text=access==null?ReadNew(file):access.Read(()=>ReadNew(file));
            if(text==null)return;
            foreach(var raw in text.Split('\n'))
            {
                ct.ThrowIfCancellationRequested();
                var entry=parse(raw.TrimEnd('\r'),lastTime.GetValueOrDefault(file));
                if(entry==null)continue;
                lastTime[file]=entry.TimeMs;
                store.PutLog(entry);
                if(entry.Level=="FATAL")store.RecordOperation(new(entry.Time,"Crash · "+source));
            }
        }
        catch(MetadataUserUnavailableException){}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }

    string? ReadNew(string file)
    {
        var info=new FileInfo(file);
        if(!info.Exists||info.Attributes.HasFlag(FileAttributes.ReparsePoint))return null;
        long length=info.Length,offset=offsets.TryGetValue(file,out var known)?known:Math.Max(0,length-InitialTail);
        if(length==offset&&known>0)return null;
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        // A rotated file can already be longer than the last position, so also compare how it begins.
        var head=new byte[(int)Math.Min(96,length)];stream.ReadExactly(head);
        if(length<offset||heads.TryGetValue(file,out var before)&&!head.AsSpan().StartsWith(before))offset=0;
        heads[file]=head;
        if(length==offset)return null;
        stream.Position=offset;
        var buffer=new byte[(int)Math.Min(MaxRead,length-offset)];
        int read=stream.ReadAtLeast(buffer,buffer.Length,throwOnEndOfStream:false);
        int end=read==0?-1:Array.LastIndexOf(buffer,(byte)'\n',read-1);
        if(end<0){if(read==MaxRead)offsets[file]=offset+read;return null;}
        offsets[file]=offset+end+1;
        return Encoding.UTF8.GetString(buffer,0,end+1);
    }

    // "2026-12-21T07:16:25.1234567+00:00 component: IOException (0x80070020)"
    internal static LogEntry? ParseApp(string line,long _)
    {
        int first=line.IndexOf(' ');
        if(first<19||!DateTimeOffset.TryParse(line[..first],CultureInfo.InvariantCulture,DateTimeStyles.None,out var at))return null;
        string message=line[(first+1)..];
        return new(at.ToUnixTimeMilliseconds(),message.Contains("(0x",StringComparison.Ordinal)?"ERROR":"INFO","AI Pulse",message);
    }

    [GeneratedRegex(@"(?:^|\s)(time|level|source|msg|err|error|status|model)=(""(?:[^""\\]|\\.)*""|\S+)")]
    private static partial Regex Pair();
    [GeneratedRegex(@"^\[GIN\] (\d{4}/\d{2}/\d{2} - \d{2}:\d{2}:\d{2}) \|\s*(5\d{2}) \|\s*([^|]+?)\s*\|\s*[^|]*\|\s*([A-Z]+)\s+""([^""?]{1,200})")]
    private static partial Regex FailedRequest();
    // Keeps warnings, errors, panics and failed requests. Only the message and error text are taken, never the other fields.
    internal static LogEntry? ParseOllama(string line,long previous)
    {
        if(FailedRequest().Match(line) is {Success:true} failed&&
            DateTime.TryParseExact(failed.Groups[1].Value,"yyyy/MM/dd - HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var local))
            return new(new DateTimeOffset(local).ToUnixTimeMilliseconds(),"ERROR","Ollama",$"HTTP {failed.Groups[2].Value} · {failed.Groups[4].Value} {failed.Groups[5].Value} · {failed.Groups[3].Value}");
        if(line.StartsWith("panic:",StringComparison.Ordinal)||line.StartsWith("fatal error:",StringComparison.Ordinal))
            return previous>0?new(previous,"FATAL","Ollama",LogText.Clean(line)):null;
        if(!line.StartsWith("time=",StringComparison.Ordinal))return null;
        var fields=new Dictionary<string,string>();
        foreach(Match m in Pair().Matches(line))fields.TryAdd(m.Groups[1].Value,m.Groups[2].Value.Trim('"').Replace("\\\"","\""));
        string level=LogText.Level(fields.GetValueOrDefault("level"));
        if(LogText.Rank(level)<LogText.Rank("WARN")||!DateTimeOffset.TryParse(fields.GetValueOrDefault("time"),CultureInfo.InvariantCulture,DateTimeStyles.None,out var at))return null;
        var message=string.Join(" · ",new[]{fields.GetValueOrDefault("msg"),fields.GetValueOrDefault("error")??fields.GetValueOrDefault("err"),fields.GetValueOrDefault("source")}.Where(s=>!string.IsNullOrEmpty(s)));
        // A runner that died took its model down with it, even though the server keeps going.
        bool runner=message.Contains("runner",StringComparison.OrdinalIgnoreCase)&&(message.Contains("terminated",StringComparison.OrdinalIgnoreCase)||message.Contains("no longer running",StringComparison.OrdinalIgnoreCase));
        return new(at.ToUnixTimeMilliseconds(),runner?"FATAL":level,"Ollama",LogText.Clean(message));
    }
}

/// <summary>Windows crash, hang, driver-reset and unexpected-restart records. Only names and codes are read, never dumps or stack text.</summary>
internal static partial class WindowsEvents
{
    internal sealed record Record(long TimeMs,string Provider,int Id,string[] Values);
    static readonly string[] Watched=["ollama","llama","python","node","vllm","lm studio","lmstudio","codex","claude","aipulse","docker","wsl","vmmem","comfyui","koboldcpp","jan"];
    const string Application="*[System[Provider[@Name='Application Error' or @Name='Application Hang' or @Name='.NET Runtime'] and (EventID=1000 or EventID=1002 or EventID=1026)";
    const string SystemLog="*[System[(Provider[@Name='Display'] and EventID=4101 or Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 or Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001)";

    [GeneratedRegex(@"Application:\s*(\S[^\r\n]{0,100}?\.exe)",RegexOptions.IgnoreCase)]
    private static partial Regex DotNetApp();
    [GeneratedRegex(@"Exception Info:\s*([\w.]+)")]
    private static partial Regex DotNetException();

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void Read(Storage store,CancellationToken ct)
    {
        foreach(var (log,query) in new[]{("Application",Application),("System",SystemLog)})
        {
            string key="log-events:"+log;
            long.TryParse(store.SyncState(key),out long after);
            // First run looks back a week, so recent crashes appear at once.
            long since=after>0?after:DateTimeOffset.UtcNow.AddDays(-7).ToUnixTimeMilliseconds();
            string from=DateTimeOffset.FromUnixTimeMilliseconds(since).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture);
            long newest=since;
            using var reader=new System.Diagnostics.Eventing.Reader.EventLogReader(new System.Diagnostics.Eventing.Reader.EventLogQuery(log,System.Diagnostics.Eventing.Reader.PathType.LogName,query+$" and TimeCreated[@SystemTime>'{from}']]]"));
            for(int i=0;i<500&&reader.ReadEvent(TimeSpan.FromSeconds(3)) is {} record;i++)
                using(record)
                {
                    ct.ThrowIfCancellationRequested();
                    if(record.TimeCreated is not {} created)continue;
                    long at=new DateTimeOffset(created).ToUnixTimeMilliseconds();
                    newest=Math.Max(newest,at);
                    Record parsed=new(at,record.ProviderName??"",record.Id,record.Properties.Select(p=>p.Value?.ToString()??"").Take(20).ToArray());
                    if(Describe(parsed) is not {} found)continue;
                    store.PutLog(found.Log);
                    if(found.Operation!="")store.RecordOperation(new(found.Log.Time,found.Operation));
                }
            store.SyncState(key,newest.ToString(CultureInfo.InvariantCulture));
        }
    }

    internal static (LogEntry Log,string Operation)? Describe(Record e)
    {
        string V(int i)=>i<e.Values.Length?LogText.Clean(Path.GetFileName(e.Values[i].Replace('\\','/'))):"";
        bool IsWatched(string app)=>Watched.Any(w=>app.StartsWith(w,StringComparison.OrdinalIgnoreCase));
        (LogEntry,string) Entry(string level,string message,string operation)=>(new(e.TimeMs,level,"Windows",message),operation);
        switch(e.Provider,e.Id)
        {
            case ("Application Error",1000):
                return IsWatched(V(0))?Entry("FATAL",$"{V(0)} {V(1)} crashed · module {V(3)} · exception {V(6)}","Crash · "+V(0)):null;
            case ("Application Hang",1002):
                return IsWatched(V(0))?Entry("ERROR",$"{V(0)} {V(1)} stopped responding and was closed","Crash · "+V(0)+" stopped responding"):null;
            case (".NET Runtime",1026):
                string text=string.Join('\n',e.Values),app=DotNetApp().Match(text).Groups[1].Value;
                // The matching Application Error record already marks the crash.
                return IsWatched(app)?Entry("ERROR",$"{app} ended on an unhandled exception · {DotNetException().Match(text).Groups[1].Value}",""):null;
            case ("Display",4101):
                return Entry("FATAL",$"The display driver {V(0)} stopped responding and was reset","Crash · GPU driver reset");
            case ("Microsoft-Windows-Kernel-Power",41):
                return Entry("FATAL","Windows restarted without shutting down cleanly","Crash · Windows restarted unexpectedly");
            case ("Microsoft-Windows-WER-SystemErrorReporting",1001):
                return Entry("FATAL","Windows restarted after a bugcheck · "+V(0),"Crash · Windows bugcheck");
            default:return null;
        }
    }
}
