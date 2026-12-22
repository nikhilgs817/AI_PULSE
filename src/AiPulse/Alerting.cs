using System.Globalization;

namespace AiPulse;

/// <summary>One comparison. Operator is Above, Below or Missing. It must hold without a break for the given seconds.</summary>
public sealed record AlertCondition(string Metric,string Operator,double Threshold,int Seconds);
/// <summary>Fires when every condition of any one group holds: conditions in a group are joined by AND, groups by OR.</summary>
public sealed record AlertDefinition
{
    public string Id {get;init;}="";
    public string Name {get;init;}="";
    /// <summary>A host id, or empty for every host.</summary>
    public string Host {get;init;}="";
    public string Severity {get;init;}="Warning";
    public bool Enabled {get;init;}=true;
    public List<List<AlertCondition>> Groups {get;init;}=[];
    public bool NotifyRecovery {get;init;}=true;
    /// <summary>The rule must be clear this long before the incident closes.</summary>
    public int ClearSeconds {get;init;}=60;
    /// <summary>After a notification, a new incident of the same rule and host waits this long before it notifies.</summary>
    public int CooldownSeconds {get;init;}=900;
    public bool InApp {get;init;}=true;
    public bool JsonLines {get;init;}
    public List<string> Channels {get;init;}=[];
}
public sealed record AlertChannel(string Id,string Name,string Type,Dictionary<string,string> Options,bool HasSecret=false);
/// <summary>Mutes notifications. Days is 0 for one period from Start to End, or a bit mask (Sunday = 1) for a weekly window.</summary>
public sealed record SilenceWindow(string Id,string Name,string Host,long Start,long End,int Days=0,int StartMinute=0,int Minutes=0,string TimeZone="");
public sealed record AlertDelivery(string ChannelId,string Channel,string Kind,string Status,int Attempts,long NextAt,long At);
public sealed record AlertIncident
{
    public string Id {get;init;}="";
    public string RuleId {get;init;}="";
    public string Rule {get;init;}="";
    public string HostId {get;init;}="";
    public string Host {get;init;}="";
    public string Severity {get;init;}="Warning";
    public long Start {get;init;}
    /// <summary>0 while the incident is open.</summary>
    public long End {get;init;}
    public string Summary {get;init;}="";
    public List<string> Evidence {get;init;}=[];
    public bool EvidenceReady {get;init;}
    public string Explanation {get;init;}="";
    public string ExplainedBy {get;init;}="";
    public long NotifiedAt {get;init;}
    /// <summary>Why no notification has gone out, for example a maintenance window.</summary>
    public string Held {get;init;}="";
    public List<AlertDelivery> Deliveries {get;init;}=[];
}
public sealed record AlertRuleStatus(string RuleId,string HostId,string Status,bool Firing);
public sealed record AlertingView(List<AlertDefinition> Rules,List<AlertChannel> Channels,List<SilenceWindow> Windows,List<AlertIncident> Incidents,List<AlertRuleStatus> States,bool Service);
/// <summary>One edit. Op: rule, rule-delete, channel, channel-delete, window, window-delete, test or explain. A secret travels only inside this request.</summary>
public sealed record AlertingChange(string Op,string Id="",AlertDefinition? Rule=null,AlertChannel? Channel=null,string? Secret=null,SilenceWindow? Window=null,string Text="",string By="");
public sealed record AlertingResult(string Message,AlertingView View);
/// <summary>What the engine knows about a host now. Known is false until its first contact is due, so a restart does not report every host missing.</summary>
public sealed record AlertHost(string Id,string Name,bool Live,bool Known,IReadOnlyList<Reading> Readings,Func<Storage> Store);

/// <summary>Three-valued rule evaluation: a missing reading neither fires nor clears a threshold.</summary>
internal sealed class RuleClock
{
    sealed class Clock{internal long Previous;internal long? Since;internal bool? Raw;}
    readonly Dictionary<(int Group,int Index),Clock> clocks=[];
    long? clearSince;
    internal bool Active;
    internal string Status="Waiting";
    internal static bool? Compare(AlertCondition c,double? value)=>c.Operator=="Missing"?value==null:value==null?null:c.Operator=="Above"?value>c.Threshold:value<c.Threshold;
    /// <summary>Returns true when the rule starts firing, false when it has cleared, otherwise null.</summary>
    internal bool? Observe(AlertDefinition rule,long now,Func<string,double?> value)
    {
        bool firing=false;bool? holds=false;long wait=long.MaxValue;
        for(int g=0;g<rule.Groups.Count;g++)
        {
            bool sustained=true;bool? all=true;long remaining=0;
            for(int i=0;i<rule.Groups[g].Count;i++)
            {
                var c=rule.Groups[g][i];
                if(!clocks.TryGetValue((g,i),out var clock))clocks[(g,i)]=clock=new();
                if(now<clock.Previous||now-clock.Previous>20)clock.Since=null;
                clock.Previous=now;clock.Raw=Compare(c,value(c.Metric));
                if(clock.Raw==true)clock.Since??=now;else clock.Since=null;
                bool met=clock.Since is long since&&now-since>=c.Seconds;
                sustained&=met;remaining=Math.Max(remaining,clock.Since is long s?c.Seconds-(now-s):long.MaxValue);
                all=all==false||clock.Raw==false?false:all==null||clock.Raw==null?null:true;
            }
            firing|=sustained;if(all==true)wait=Math.Min(wait,remaining);
            holds=holds==true||all==true?true:holds==null||all==null?null:false;
        }
        if(!Active)
        {
            Status=firing?"Firing":holds==true&&wait>0&&wait<long.MaxValue?$"Pending · {wait}s left":holds==null?"Data missing":"Clear";
            if(!firing)return null;
            Active=true;clearSince=null;return true;
        }
        if(holds!=false){clearSince=null;Status=holds==null?"Firing · data missing":"Firing";return null;}
        clearSince??=now;
        if(now-clearSince<rule.ClearSeconds){Status=$"Clearing · {rule.ClearSeconds-(now-clearSince)}s left";return null;}
        Active=false;clearSince=null;Status="Clear";return false;
    }
}

/// <summary>
/// Evaluates rules, keeps incidents and sends notifications. It runs in the Hub service, so alerts work while the dashboard
/// is closed. A computer without a Hub runs the same engine inside the desktop app.
/// </summary>
public sealed class AlertEngine : IDisposable
{
    public const string ErrorsMetric="logs.errors.5m",CrashesMetric="logs.crashes.5m",HeartbeatMetric="host.heartbeat";
    public static readonly string[] Severities=["Info","Warning","Critical"],Operators=["Above","Below","Missing"];
    const int Attempts=5,HourlyLimit=30,KeptIncidents=500;
    static readonly int[] Backoff=[10,30,120,600];
    sealed class Config{public List<AlertDefinition> Rules {get;set;}=[];public List<AlertChannel> Channels {get;set;}=[];public List<SilenceWindow> Windows {get;set;}=[];}
    readonly object gate=new();
    readonly string root,configFile,incidentFile;
    readonly ISecretStore secrets;
    readonly AlertSender sender;
    readonly Config config;
    readonly List<AlertIncident> incidents;
    readonly Dictionary<(string Rule,string Host),RuleClock> clocks=[];
    readonly HashSet<(string Incident,string Channel,string Kind)> inFlight=[];
    readonly HashSet<string> gathering=[];
    readonly CancellationTokenSource stop=new();
    /// <summary>Test seam and shutdown wait: every send and evidence lookup that has not finished.</summary>
    internal readonly System.Collections.Concurrent.ConcurrentDictionary<Task,byte> Work=new();

    public AlertEngine(string root,ISecretStore secrets,AlertSender? sender=null)
    {
        this.root=root;this.secrets=secrets;this.sender=sender??new AlertSender();
        configFile=Path.Combine(root,"alerting.json");incidentFile=Path.Combine(root,"incidents.json");
        config=Load(configFile,()=>new Config());incidents=Load(incidentFile,()=>new List<AlertIncident>());
        foreach(var open in incidents.Where(i=>i.End==0))clocks[(open.RuleId,open.HostId)]=new(){Active=true,Status="Firing"};
    }
    static T Load<T>(string file,Func<T> empty)
    {
        if(!File.Exists(file))return empty();
        try{return FleetFiles.Read<T>(file);}
        // Keep the unreadable file for recovery instead of overwriting it with an empty one.
        catch(Exception e)when(e is System.Text.Json.JsonException or InvalidDataException or NotSupportedException){Paths.Log("alerting-config",e);File.Move(file,file+".damaged",true);return empty();}
    }
    static string SecretName(string channel)=>"AIPulse:alert-channel:"+channel;

    public AlertingView View(bool service)
    {
        lock(gate)return new([..config.Rules],[..config.Channels],[..config.Windows],incidents.OrderByDescending(i=>i.End==0).ThenByDescending(i=>i.Start).Take(100).ToList(),
            clocks.Select(c=>new AlertRuleStatus(c.Key.Rule,c.Key.Host,c.Value.Status,c.Value.Active)).ToList(),service);
    }
    public bool HasRules{get{lock(gate)return config.Rules.Count>0;}}
    /// <summary>Hands everything to another engine and forgets it here once all of it was accepted. Edits are safe to repeat after a failure.</summary>
    internal async Task MoveTo(Func<AlertingChange,Task> accept,Func<string,string?> mapHost)
    {
        List<AlertDefinition> rules;List<AlertChannel> channels;List<SilenceWindow> windows;
        lock(gate){rules=[..config.Rules];channels=[..config.Channels];windows=[..config.Windows];}
        if(rules.Count+channels.Count+windows.Count==0)return;
        foreach(var c in channels)await accept(new("channel",Channel:c with{HasSecret=false},Secret:secrets.Read(SecretName(c.Id))));
        foreach(var w in windows)if(mapHost(w.Host) is {} host)await accept(new("window",Window:w with{Host=host}));
        foreach(var r in rules)if(mapHost(r.Host) is {} host)await accept(new("rule",Rule:r with{Host=host}));
        lock(gate)
        {
            // The previous configuration stays readable next to the new one.
            FleetFiles.Write(configFile+".moved",config);
            foreach(var r in rules)Forget(r.Id,"Moved to the Hub");
            foreach(var c in channels)secrets.Delete(SecretName(c.Id));
            config.Rules.Clear();config.Channels.Clear();config.Windows.Clear();FleetFiles.Write(configFile,config);
        }
    }

    /// <summary>Validates and applies one edit. Returns a message for a test, otherwise an empty string.</summary>
    public async Task<string> Apply(AlertingChange change,CancellationToken ct=default)
    {
        AlertChannel? test=null;
        lock(gate)
        {
            switch(change.Op)
            {
                case "rule":
                    var rule=AlertRules.Validate(change.Rule,config.Channels);
                    if(config.Rules.Count>=200&&!config.Rules.Any(r=>r.Id==rule.Id))throw new InvalidDataException("At most 200 rules");
                    var old=config.Rules.FirstOrDefault(r=>r.Id==rule.Id);
                    // A different trigger or scope ends what the old one reported. Name, severity and routing changes do not.
                    if(old!=null&&(!old.Enabled.Equals(rule.Enabled)||old.Host!=rule.Host||!SameGroups(old,rule)))Forget(rule.Id,"Rule changed");
                    Put(config.Rules,rule,r=>r.Id==rule.Id);break;
                case "rule-delete":Forget(change.Id,"Rule removed");config.Rules.RemoveAll(r=>r.Id==change.Id);break;
                case "channel":
                    var channel=AlertSender.Validate(change.Channel,change.Secret);
                    if(config.Channels.Count>=50&&!config.Channels.Any(c=>c.Id==channel.Id))throw new InvalidDataException("At most 50 channels");
                    bool had=config.Channels.FirstOrDefault(c=>c.Id==channel.Id)?.HasSecret==true;
                    if(!string.IsNullOrEmpty(change.Secret)){secrets.Write(SecretName(channel.Id),change.Secret);had=true;}
                    if(!had&&AlertSender.NeedsSecret(channel))throw new InvalidDataException("Enter the "+AlertSender.SecretLabel(channel.Type)+".");
                    Put(config.Channels,channel with{HasSecret=had},c=>c.Id==channel.Id);break;
                case "channel-delete":
                    config.Channels.RemoveAll(c=>c.Id==change.Id);secrets.Delete(SecretName(change.Id));
                    for(int i=0;i<config.Rules.Count;i++)if(config.Rules[i].Channels.Contains(change.Id))config.Rules[i]=config.Rules[i] with{Channels=config.Rules[i].Channels.Where(c=>c!=change.Id).ToList()};
                    break;
                case "window":
                    var window=AlertRules.Validate(change.Window);
                    if(config.Windows.Count>=100&&!config.Windows.Any(w=>w.Id==window.Id))throw new InvalidDataException("At most 100 maintenance windows");
                    Put(config.Windows,window,w=>w.Id==window.Id);break;
                case "window-delete":config.Windows.RemoveAll(w=>w.Id==change.Id);break;
                case "explain":
                    if(change.Text.Length is 0 or >8000||change.By.Length>100)throw new InvalidDataException("Invalid explanation");
                    Update(change.Id,i=>i with{Explanation=change.Text,ExplainedBy=change.By});SaveIncidents();return "";
                case "test":test=config.Channels.FirstOrDefault(c=>c.Id==change.Id)??throw new InvalidDataException("Unknown channel");break;
                default:throw new InvalidDataException("Unknown change");
            }
            if(test==null){FleetFiles.Write(configFile,config);return "";}
        }
        string? secret=secrets.Read(SecretName(test.Id));
        var sent=await sender.Send(test,secret,new AlertMessage("Test","Info","Test notification from AI Pulse","AI Pulse","If you can read this, "+test.Name+" works.",[],J.Now,0,""),ct);
        return sent.Ok?"Delivered":sent.Detail;
    }
    static bool SameGroups(AlertDefinition a,AlertDefinition b)=>a.Groups.Count==b.Groups.Count&&a.Groups.Zip(b.Groups).All(p=>p.First.SequenceEqual(p.Second));
    static void Put<T>(List<T> list,T value,Predicate<T> same){int at=list.FindIndex(same);if(at<0)list.Add(value);else list[at]=value;}
    void Forget(string rule,string why)
    {
        for(int i=0;i<incidents.Count;i++)if(incidents[i].RuleId==rule&&incidents[i].End==0)incidents[i]=incidents[i] with{End=J.Now,Held=why};
        foreach(var key in clocks.Keys.Where(k=>k.Rule==rule).ToList())clocks.Remove(key);
        SaveIncidents();
    }
    void Update(string id,Func<AlertIncident,AlertIncident> change){int at=incidents.FindIndex(i=>i.Id==id);if(at<0)throw new InvalidDataException("Unknown incident");incidents[at]=change(incidents[at]);}
    void SaveIncidents(){if(incidents.Count>KeptIncidents){var keep=incidents.OrderByDescending(i=>i.End==0).ThenByDescending(i=>i.Start).Take(KeptIncidents).ToHashSet();incidents.RemoveAll(i=>!keep.Contains(i));}FleetFiles.Write(incidentFile,incidents);}

    /// <summary>The window that mutes this host now, if any.</summary>
    internal SilenceWindow? Silenced(string host,long now)=>config.Windows.FirstOrDefault(w=>(w.Host==""||w.Host==host)&&AlertRules.Covers(w,now));

    /// <summary>One evaluation of every rule. Call it every two seconds; a pause longer than 20 seconds restarts pending durations.</summary>
    public void Tick(IReadOnlyList<AlertHost> hosts,long now)
    {
        lock(gate)
        {
            bool changed=false;var logCounts=new Dictionary<(string,string),double?>();
            foreach(var rule in config.Rules.Where(r=>r.Enabled))
                foreach(var host in hosts.Where(h=>h.Known&&(rule.Host==""||rule.Host==h.Id)))
                {
                    if(!clocks.TryGetValue((rule.Id,host.Id),out var clock))clocks[(rule.Id,host.Id)]=clock=new();
                    double? Value(string metric)
                    {
                        if(metric==HeartbeatMetric)return host.Live?1:null;
                        // Log counts come from history, which is still readable when the host is offline.
                        if(metric is ErrorsMetric or CrashesMetric)
                        {
                            if(!logCounts.TryGetValue((host.Id,metric),out var count))
                                try{logCounts[(host.Id,metric)]=count=host.Store().CountLogs((now-300)*1000,metric==CrashesMetric?"FATAL":"ERROR");}
                                catch(Exception e)when(e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or ObjectDisposedException){logCounts[(host.Id,metric)]=count=null;}
                            return count;
                        }
                        return host.Live?host.Readings.FirstOrDefault(r=>r.Id==metric)?.Value:null;
                    }
                    if(clock.Observe(rule,now,Value) is not bool firing)continue;
                    changed=true;
                    if(firing)
                    {
                        string summary=string.Join(" or ",rule.Groups.Where(g=>g.All(c=>RuleClock.Compare(c,Value(c.Metric))==true)).Select(g=>string.Join(" and ",g.Select(c=>AlertRules.Describe(c)+(Value(c.Metric) is double v?$" (now {AlertRules.Number(v)})":"")))));
                        incidents.Add(new(){Id=Guid.NewGuid().ToString("N"),RuleId=rule.Id,Rule=rule.Name,HostId=host.Id,Host=host.Name,Severity=rule.Severity,Start=now,Summary=summary});
                    }
                    else
                    {
                        int at=incidents.FindLastIndex(i=>i.RuleId==rule.Id&&i.HostId==host.Id&&i.End==0);
                        if(at>=0)
                        {
                            var ended=incidents[at] with{End=now};
                            // Someone who was told about the problem is told that it ended. An incident nobody heard about ends quietly.
                            if(ended.NotifiedAt>0&&rule.NotifyRecovery)ended=ended with{Deliveries=[..ended.Deliveries,..Outbox(rule,"Recovered",now)]};
                            incidents[at]=ended;
                            if(ended.NotifiedAt>0&&rule.NotifyRecovery&&rule.JsonLines)Append(ended,"Recovered",now);
                        }
                    }
                    host.Store().RecordOperation(new(now,$"{(firing?"Firing":"Recovered")} · {rule.Severity} · {rule.Name}"),false);
                }
            foreach(var key in clocks.Keys.Where(k=>!config.Rules.Any(r=>r.Id==k.Rule&&r.Enabled)||!hosts.Any(h=>h.Id==k.Host)&&hosts.Count>0).ToList())
            {
                int at=incidents.FindLastIndex(i=>i.RuleId==key.Rule&&i.HostId==key.Host&&i.End==0);
                if(at>=0){incidents[at]=incidents[at] with{End=now,Held="Host removed"};changed=true;}
                clocks.Remove(key);
            }
            changed|=Notify(hosts,now);
            if(changed)SaveIncidents();
            Dispatch(now);
        }
    }
    List<AlertDelivery> Outbox(AlertDefinition rule,string kind,long now)=>rule.Channels.Select(id=>config.Channels.FirstOrDefault(c=>c.Id==id)).OfType<AlertChannel>().Select(c=>new AlertDelivery(c.Id,c.Name,kind,"Pending",0,now,0)).ToList();
    bool Notify(IReadOnlyList<AlertHost> hosts,long now)
    {
        bool changed=false;
        for(int n=0;n<incidents.Count;n++)
        {
            var i=incidents[n];
            if(i.End!=0||i.NotifiedAt!=0)continue;
            var rule=config.Rules.FirstOrDefault(r=>r.Id==i.RuleId);if(rule==null)continue;
            if(!i.EvidenceReady&&now-i.Start<15)
            {
                if(gathering.Add(i.Id)&&hosts.FirstOrDefault(h=>h.Id==i.HostId) is {} host)Track(Gather(i,host));
                continue;
            }
            string held="";
            if(Silenced(i.HostId,now) is {} window)held="Maintenance · "+window.Name;
            else
            {
                long last=incidents.Where(o=>o.RuleId==i.RuleId&&o.HostId==i.HostId&&o.Id!=i.Id).Select(o=>o.NotifiedAt).DefaultIfEmpty().Max();
                if(last>0&&now-last<rule.CooldownSeconds)held=$"Cooldown · {rule.CooldownSeconds/60} min after the last notification";
            }
            if(held!=""){if(held!=i.Held){incidents[n]=i with{Held=held};changed=true;}continue;}
            incidents[n]=i=i with{NotifiedAt=now,Held="",Deliveries=[..i.Deliveries,..Outbox(rule,"Firing",now)]};changed=true;
            if(rule.JsonLines)Append(i,"Firing",now);
        }
        return changed;
    }
    async Task Gather(AlertIncident incident,AlertHost host)
    {
        List<string> evidence=[];
        try{evidence=await Task.Run(()=>host.Store().Investigate(new(incident.Start-1800,incident.Start,incident.Start-1),stop.Token).Findings.Take(6).ToList(),stop.Token);}
        catch(OperationCanceledException){return;}
        catch(Exception e){Paths.Log("alert-evidence",e);}
        lock(gate)
        {
            gathering.Remove(incident.Id);
            int at=incidents.FindIndex(i=>i.Id==incident.Id);if(at<0)return;
            incidents[at]=incidents[at] with{Evidence=evidence,EvidenceReady=true};SaveIncidents();
        }
    }
    void Append(AlertIncident i,string kind,long now)
    {
        try
        {
            var folder=Directory.CreateDirectory(Path.Combine(root,"exports"));
            File.AppendAllText(Path.Combine(folder.FullName,"alerts-"+DateTimeOffset.FromUnixTimeSeconds(now).ToString("yyyy-MM",CultureInfo.InvariantCulture)+".jsonl"),
                System.Text.Json.JsonSerializer.Serialize(new{time=now,state=kind,i.Severity,i.Rule,i.Host,i.Summary,i.Evidence,incident=i.Id})+"\n");
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Paths.Log("alert-jsonl",e);}
    }
    void Dispatch(long now)
    {
        foreach(var i in incidents.ToList())
            foreach(var d in i.Deliveries.Where(d=>d.Status is "Pending" or "Retrying" or "Hourly limit"&&d.NextAt<=now))
            {
                var key=(i.Id,d.ChannelId,d.Kind);
                if(inFlight.Contains(key))continue;
                // A recovery never overtakes the message it answers.
                if(d.Kind=="Recovered"&&i.Deliveries.Any(o=>o.ChannelId==d.ChannelId&&o.Kind=="Firing"&&o.Status is "Pending" or "Retrying" or "Hourly limit"))continue;
                var channel=config.Channels.FirstOrDefault(c=>c.Id==d.ChannelId);
                if(channel==null){Settle(i.Id,d,d with{Status="Channel removed",At=now});continue;}
                int recent=incidents.SelectMany(o=>o.Deliveries).Count(o=>o.ChannelId==d.ChannelId&&o.Status=="Delivered"&&now-o.At<3600)+inFlight.Count(f=>f.Channel==d.ChannelId);
                if(recent>=HourlyLimit){Settle(i.Id,d,d with{Status="Hourly limit",NextAt=now+300});continue;}
                inFlight.Add(key);Track(Deliver(i,d,channel));
            }
    }
    async Task Deliver(AlertIncident i,AlertDelivery d,AlertChannel channel)
    {
        SendResult result;
        try
        {
            string? secret=secrets.Read(SecretName(channel.Id));
            result=await sender.Send(channel,secret,new AlertMessage(d.Kind,i.Severity,i.Rule,i.Host,i.Summary,i.Evidence,i.Start,i.End,i.Id),stop.Token);
        }
        catch(OperationCanceledException)when(stop.IsCancellationRequested){return;}
        catch(Exception e){Paths.Log("alert-delivery",e);result=new(false,true,"Failed · "+e.GetType().Name);}
        lock(gate)
        {
            inFlight.Remove((i.Id,d.ChannelId,d.Kind));long now=J.Now;int attempts=d.Attempts+1;
            Settle(i.Id,d,result.Ok?d with{Status="Delivered",Attempts=attempts,At=now}:
                result.Retry&&attempts<Attempts?d with{Status="Retrying",Attempts=attempts,NextAt=now+Backoff[attempts-1],At=now}:d with{Status=result.Detail,Attempts=attempts,At=now});
        }
    }
    void Settle(string incident,AlertDelivery old,AlertDelivery next)
    {
        int at=incidents.FindIndex(i=>i.Id==incident);if(at<0||old==next)return;
        incidents[at]=incidents[at] with{Deliveries=incidents[at].Deliveries.Select(d=>d.ChannelId==old.ChannelId&&d.Kind==old.Kind?next:d).ToList()};SaveIncidents();
    }
    void Track(Task task){Work[task]=0;task.ContinueWith(t=>Work.TryRemove(t,out _),TaskScheduler.Default);}
    public void Dispose(){stop.Cancel();try{Task.WaitAll([..Work.Keys],3000);}catch(AggregateException){}sender.Dispose();}
}

public static class AlertRules
{
    public static string Number(double v)=>v.ToString("0.##",CultureInfo.CurrentCulture);
    static string Duration(int seconds)=>seconds==0?"":seconds%3600==0?$" for {seconds/3600} h":seconds%60==0?$" for {seconds/60} min":$" for {seconds} s";
    public static string Describe(AlertCondition c)=>c.Metric==AlertEngine.HeartbeatMetric&&c.Operator=="Missing"?"no contact"+Duration(c.Seconds):
        c.Metric+(c.Operator=="Missing"?" missing":(c.Operator=="Above"?" above ":" below ")+Number(c.Threshold))+Duration(c.Seconds);
    public static string Describe(AlertDefinition r)=>string.Join(" OR ",r.Groups.Select(g=>r.Groups.Count>1&&g.Count>1?"("+string.Join(" AND ",g.Select(Describe))+")":string.Join(" AND ",g.Select(Describe))));
    static bool ValidId(string id)=>id.Length is >0 and <=64&&id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-');
    static string Named(string name,string what){name=LogText.Clean(name).Trim();return name.Length is >0 and <=120?name:throw new InvalidDataException("Give the "+what+" a name of up to 120 characters.");}
    internal static AlertDefinition Validate(AlertDefinition? r,IReadOnlyCollection<AlertChannel> channels)
    {
        if(r==null||!ValidId(r.Id)||r.Host.Length>64||r.Groups==null||r.Channels==null)throw new InvalidDataException("Invalid rule");
        string name=Named(r.Name,"rule");
        if(!AlertEngine.Severities.Contains(r.Severity))throw new InvalidDataException("Choose a severity.");
        if(r.Groups.Count is 0 or >10||r.Groups.Any(g=>g==null||g.Count is 0 or >10))throw new InvalidDataException("Add 1 to 10 conditions in each group.");
        foreach(var c in r.Groups.SelectMany(g=>g))
        {
            if(c.Metric.Length is 0 or >512||!AlertEngine.Operators.Contains(c.Operator)||!double.IsFinite(c.Threshold))throw new InvalidDataException("Choose a metric and enter a number for every condition.");
            if(c.Seconds is <0 or >86400)throw new InvalidDataException("A duration is 0 to 86400 seconds.");
        }
        if(r.ClearSeconds is <0 or >86400||r.CooldownSeconds is <0 or >604800)throw new InvalidDataException("Clear time is up to 1 day and cooldown up to 7 days.");
        if(r.Channels.Any(id=>!channels.Any(c=>c.Id==id)))throw new InvalidDataException("A selected channel no longer exists.");
        return r with{Name=name,Channels=r.Channels.Distinct().ToList()};
    }
    internal static SilenceWindow Validate(SilenceWindow? w)
    {
        if(w==null||!ValidId(w.Id)||w.Host.Length>64)throw new InvalidDataException("Invalid maintenance window");
        if(w.Days==0?w.Start<=0||w.End<=w.Start||w.End-w.Start>366*86400L:w.Days is <0 or >127||w.StartMinute is <0 or >=1440||w.Minutes is <1 or >1440)throw new InvalidDataException("Enter a start and an end after it, up to one year.");
        if(w.Days!=0&&!TimeZoneInfo.TryFindSystemTimeZoneById(w.TimeZone,out _))throw new InvalidDataException("Unknown time zone");
        return w with{Name=Named(w.Name,"maintenance window")};
    }
    /// <summary>A weekly window starts on its listed days and may run past midnight.</summary>
    internal static bool Covers(SilenceWindow w,long now)
    {
        if(w.Days==0)return now>=w.Start&&now<w.End;
        if(!TimeZoneInfo.TryFindSystemTimeZoneById(w.TimeZone,out var zone))return false;
        var local=TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(now),zone);int minute=local.Hour*60+local.Minute,day=(int)local.DayOfWeek;
        return (w.Days>>day&1)==1&&minute>=w.StartMinute&&minute<w.StartMinute+w.Minutes||(w.Days>>((day+6)%7)&1)==1&&minute+1440<w.StartMinute+w.Minutes;
    }
    internal static string Describe(SilenceWindow w)
    {
        string At(long t)=>DateTimeOffset.FromUnixTimeSeconds(t).ToLocalTime().ToString("MMM d HH:mm");
        if(w.Days==0)return At(w.Start)+" – "+At(w.End);
        string[] names=["Sun","Mon","Tue","Wed","Thu","Fri","Sat"];int end=(w.StartMinute+w.Minutes)%1440;
        return (w.Days==127?"Every day":string.Join(", ",names.Where((_,i)=>(w.Days>>i&1)==1)))+$" {w.StartMinute/60:00}:{w.StartMinute%60:00} – {end/60:00}:{end%60:00}";
    }

    /// <summary>Replays recorded minutes, so a threshold can be tuned before it wakes anyone. Host contact and log counts have no recorded series.</summary>
    internal static (int Fired,int Minutes) Replay(AlertDefinition rule,Storage store,long start,long end)
    {
        var series=new Dictionary<string,Dictionary<long,MetricPoint>>();
        foreach(var c in rule.Groups.SelectMany(g=>g))
        {
            if(c.Metric is AlertEngine.HeartbeatMetric or AlertEngine.ErrorsMetric or AlertEngine.CrashesMetric||c.Operator=="Missing")throw new InvalidDataException("Only thresholds on recorded metrics can be replayed.");
            if(!series.ContainsKey(c.Metric))series[c.Metric]=store.MinuteSeries(c.Metric,start,end);
        }
        var clock=new RuleClock();int fired=0,minutes=0;
        for(long t=start/60*60;t<end;t+=60)
        {
            if(series.Values.Any(s=>s.ContainsKey(t)))minutes++;
            // Four steps a minute keep the clock's 20-second gap rule satisfied.
            for(int step=0;step<60;step+=15)if(clock.Observe(rule,t+step,id=>series[id].TryGetValue(t,out var p)?p.Average:null)==true)fired++;
        }
        return (fired,minutes);
    }
}

public sealed partial class Storage
{
    internal double CountLogs(long sinceMs,string level)
    {lock(gate)return Convert.ToDouble(Scalar("SELECT count(*) FROM logs WHERE time>=@p0 AND level>=@p1",sinceMs,LogText.Rank(level)));}
    internal Dictionary<long,MetricPoint> MinuteSeries(string id,long start,long end)
    {
        lock(gate)
        {
            using var c=Command("SELECT time,total/count,minimum,maximum FROM minute_metrics WHERE id=@p0 AND time BETWEEN @p1 AND @p2",id,start-60,end);
            using var r=c.ExecuteReader();var rows=new Dictionary<long,MetricPoint>();
            while(r.Read())rows[r.GetInt64(0)/60*60]=new(r.GetInt64(0),r.GetDouble(1),r.GetDouble(2),r.GetDouble(3));
            return rows;
        }
    }
}
