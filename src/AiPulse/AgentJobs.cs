using System.Text.Json;

namespace AiPulse;

/// <summary>The jobs a person can start by hand on a computer that collects by itself. The list is fixed: a hub can ask for these and nothing else.</summary>
internal static class AgentJobs
{
    internal const string Claude="tokens-claude",Codex="tokens-codex",Antigravity="tokens-antigravity",Sensors="deep-sensors";
    internal static readonly string[] All=[Claude,Codex,Antigravity,Sensors];
    internal static string? SourceOf(string job)=>job switch{Claude=>"Claude Code",Codex=>"Codex",Antigravity=>AntigravityUsage.Source,_=>null};
}
/// <summary>One request from the hub to a computer, and its answer.</summary>
public sealed record AgentTask(string Id,string Job);
public sealed record AgentTaskResult(string Id,bool Ok,string Text,long At);
internal sealed record AgentTasks(List<AgentTask>? Tasks);
internal sealed record AgentTaskAsk(string Job);

public sealed partial class MonitorService
{
    readonly List<AgentTaskResult> finished=[];
    readonly HashSet<string> accepted=[];
    volatile bool reopenSensors;
    long sensorsMissing,sensorsOpened;
    /// <summary>Does one of the jobs now and says what came of it. Throws a message for the reader when it could not.</summary>
    internal async Task<string> RunJob(string job,CancellationToken ct)
    {
        if(AgentJobs.SourceOf(job) is {} source)
        {
            if(!Settings.ReadAgentUsage)throw new WebDataException("Counting is off on this computer.");
            var (files,news)=await Task.Run(()=>Agents.CountAll(source,ct),ct);
            var state=Store.SourceStates().FirstOrDefault(s=>s.Source==source);
            if(state?.State=="Read errors")throw new WebDataException(state.Detail);
            if(files==0)return "Nothing to count: this tool has no saved sessions here";
            long today=Store.TokenBreakdown(Budgets.StartOfLocalDay(DateTimeOffset.Now)).Where(b=>!b.Instrumented&&b.Source==source).Sum(b=>b.Total);
            return $"{files:N0} session{(files==1?"":"s")} checked, {(news==0?"nothing new":news.ToString("N0")+" had new tokens")}. {today:N0} tokens today";
        }
        if(job==AgentJobs.Sensors)return await RepairSensors(ct);
        throw new InvalidDataException("Unknown job");
    }
    /// <summary>Opens the deep sensors again and waits for the CPU temperature.</summary>
    async Task<string> RepairSensors(CancellationToken ct)
    {
        if(!OperatingSystem.IsWindows())return "Linux gives these readings by itself";
        if(!SensorBridge.DriverInstalled)throw new WebDataException("The PawnIO driver is missing. Install it from pawnio.eu, then run this again.");
        // Elsewhere the helper holds the permission. As a service, this program reads the sensors itself.
        if(Fresh&&Value("cpu.temperature") is {} now)return $"Working, CPU {now:0} °C";
        if(Environment.IsPrivilegedProcess)reopenSensors=true;else await SensorBridge.Reconnect(ct);
        for(int wait=0;wait<25;wait++)
        {
            await Task.Delay(1000,ct);
            if(!reopenSensors&&Fresh&&Value("cpu.temperature") is {} t)return $"Working, CPU {t:0} °C";
        }
        throw new WebDataException(Environment.IsPrivilegedProcess||SensorBridge.Connected?"The deep sensors are open, but this processor gives no temperature.":SensorBridge.Status+".");
    }
    /// <summary>True when the deep sensors should be opened again: someone asked, or the CPU temperature has been missing for two minutes.</summary>
    bool ReopenSensors(bool present)
    {
        long now=J.Now;
        if(reopenSensors){reopenSensors=false;sensorsOpened=now;sensorsMissing=0;return true;}
        if(present||!OperatingSystem.IsWindows()||!Environment.IsPrivilegedProcess||!SensorBridge.DriverInstalled){sensorsMissing=0;return false;}
        if(sensorsMissing==0)sensorsMissing=now;
        // A processor without this reading would otherwise be opened again all day.
        if(now-sensorsMissing<120||now-sensorsOpened<900)return false;
        sensorsOpened=now;sensorsMissing=0;Store.RecordOperation(new(now,"Opened the deep sensors again, the CPU temperature was missing"));return true;
    }
    /// <summary>Starts what the hub asked for. The answer goes back with the next readings.</summary>
    internal void Accept(List<AgentTask>? tasks)
    {
        foreach(var task in tasks??[])
        {
            if(task is null||!Guid.TryParseExact(task.Id,"N",out _)||!AgentJobs.All.Contains(task.Job))continue;
            lock(finished){if(accepted.Count>1000)accepted.Clear();if(!accepted.Add(task.Id))continue;}
            _=Task.Run(async()=>
            {
                bool ok=true;string text;
                try{using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);limit.CancelAfter(TimeSpan.FromMinutes(10));text=await RunJob(task.Job,limit.Token);}
                catch(Exception e){ok=false;if(e is not WebDataException)Paths.Log("agent-job",e);text=e switch{WebDataException=>e.Message,MetadataUserUnavailableException=>e.Message,OperationCanceledException=>"Stopped before it finished",_=>"Failed: "+e.GetType().Name};}
                lock(finished){finished.Add(new(task.Id,ok,text.Length>300?text[..300]:text,J.Now));if(finished.Count>20)finished.RemoveAt(0);}
            });
        }
    }
    internal List<AgentTaskResult> Finished{get{lock(finished)return finished.Where(f=>J.Now-f.At<600).ToList();}}
}

public sealed partial class FleetHub
{
    readonly Dictionary<string,List<(AgentTask Task,long At)>> asked=[];
    /// <summary>Puts a job in line for one computer. It takes it with its next readings, two seconds later at most.</summary>
    internal AgentTask Ask(string id,string job)
    {
        if(!AgentJobs.All.Contains(job))throw new InvalidDataException("Unknown job");
        lock(gate)
        {
            var host=state.Hosts.FirstOrDefault(h=>h.Id==id&&!h.Revoked)??throw new InvalidDataException("Unknown host");
            if(host.Snapshot?.Jobs.Contains(job)!=true)throw new InvalidDataException("Agent update needed");
            if(!asked.TryGetValue(id,out var list))asked[id]=list=[];
            if(list.FirstOrDefault(a=>a.Task.Job==job&&J.Now-a.At<600).Task is {} waiting)return waiting;
            var task=new AgentTask(Guid.NewGuid().ToString("N"),job);list.Add((task,J.Now));return task;
        }
    }
    AgentTasks Waiting(RegisteredHost host)
    {
        lock(gate)
        {
            if(!asked.TryGetValue(host.Id,out var list))return new([]);
            list.RemoveAll(a=>J.Now-a.At>600||host.Snapshot?.Done.Any(d=>d.Id==a.Task.Id)==true);
            return new(list.Select(a=>a.Task).ToList());
        }
    }
}
