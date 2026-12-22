namespace AiPulse;

/// <summary>
/// The desktop's side of alerting. With a Hub from 6.0 it shows and edits the Hub's engine. Without a Hub, or with an older
/// one, it runs the same engine itself, and hands its rules over as soon as the Hub can take them.
/// </summary>
internal sealed class AlertCenter : IDisposable
{
    readonly AlertEngine local;
    readonly MonitorService monitor;
    readonly Func<FleetDashboard?> fleet;
    readonly CancellationTokenSource stop=new();
    readonly SemaphoreSlim single=new(1,1);
    readonly long started=J.Now;
    /// <summary>Null until the first answer. True when rules run in the Hub service.</summary>
    internal bool? OnHub {get;private set;}
    internal AlertingView View {get;private set;}=new([],[],[],[],[],false);
    internal string Status {get;private set;}="Connecting";
    internal AlertCenter(MonitorService monitor,Func<FleetDashboard?> fleet,AlertEngine? engine=null)
    {
        this.monitor=monitor;this.fleet=fleet;local=engine??new(Paths.Root,new SystemSecrets(Paths.Root));
        Adopt();View=local.View(false);
    }
    /// <summary>Rules from before 6.0 keep their meaning: they fire and clear at once, without a cooldown.</summary>
    void Adopt()
    {
        var old=monitor.Settings.AlertRules;if(old.Count==0)return;
        try
        {
            string webhook=Environment.GetEnvironmentVariable("AIPULSE_ALERT_WEBHOOK")??"";
            foreach(var r in old)
            {
                List<string> channels=[];
                if(r.Route=="HTTPS webhook"&&webhook!="")
                {
                    local.Apply(new("channel",Channel:new("env-webhook","Webhook from AIPULSE_ALERT_WEBHOOK","Webhook",[]),Secret:webhook)).GetAwaiter().GetResult();channels.Add("env-webhook");
                }
                local.Apply(new("rule",Rule:Convert(r) with{Channels=channels})).GetAwaiter().GetResult();
            }
            monitor.Settings.AlertRules=[];Paths.Save(monitor.Settings);
        }
        catch(Exception e)when(e is InvalidDataException or IOException or UnauthorizedAccessException){Paths.Log("alert-migration",e);} // tried again at the next start
    }
    internal static AlertDefinition Convert(AlertRule r)=>new()
    {
        Id=r.Id,Name=AlertRules.Describe(new AlertCondition(r.Metric,r.Condition,r.Threshold,r.Seconds)),Host=r.Host,Groups=[[new(r.Metric,r.Condition,r.Threshold,r.Seconds)]],
        NotifyRecovery=r.Recovery,ClearSeconds=0,CooldownSeconds=0,InApp=r.Route=="In-app notification",JsonLines=r.Route=="JSONL file"
    };
    List<AlertHost> Hosts()
    {
        if(fleet() is not {} remote)return [new("local",monitor.HostName,monitor.Fresh,monitor.LastSample>0||J.Now-started>60,monitor.Readings,()=>monitor.Store)];
        long now=J.Now;bool contact=now-remote.LastContact<15;
        // Losing the hub says nothing about the hosts behind it.
        return remote.Hosts.Where(h=>h.Status!="Revoked").Select(h=>{var latest=remote.Latest(h.Id);return new AlertHost(h.Id,h.Name,h.Status!="Offline",contact,h.Status=="Live"?latest?.Readings??[]:[],()=>remote.HostStore(h.Id));}).ToList();
    }
    internal async Task Poll()
    {
        if(!await single.WaitAsync(0))return;
        try
        {
            if(fleet() is {} remote)
            {
                AlertingView? answer=null;bool reached=false;
                try{answer=await remote.Alerting(stop.Token);reached=true;}
                catch(OperationCanceledException)when(!stop.IsCancellationRequested){}
                catch(Exception e)when(e is HttpRequestException or System.Text.Json.JsonException){}
                if(answer!=null)
                {
                    if(OnHub!=true)
                    {
                        await local.MoveTo(async c=>{answer=(await remote.ChangeAlerting(c,stop.Token)).View;},host=>host is "" or "local"?host==""?"":remote.Hosts.FirstOrDefault(h=>h.Name.Equals(Environment.MachineName,StringComparison.OrdinalIgnoreCase))?.Id:host);
                        OnHub=true;
                    }
                    View=answer!;Status="Rules run in the Hub service, also while AI Pulse is closed.";return;
                }
                if(!reached){Status=OnHub==true?"The Hub isn't answering. It keeps evaluating rules if it is running.":"Connecting to the Hub";if(OnHub!=false)return;}
                OnHub=false;Status="This Hub is older than 6.0, so rules run only while AI Pulse is open. Update the Hub to keep them running.";
            }
            else{OnHub=false;Status="Rules run while AI Pulse is open, including in the tray.";}
            await Task.Run(()=>local.Tick(Hosts(),J.Now),stop.Token);View=local.View(false);
        }
        catch(OperationCanceledException){}
        catch(Exception e){Paths.Log("alert-evaluation",e);}
        finally{single.Release();}
    }
    /// <summary>Applies one edit where the rules run. Throws InvalidDataException with text for the user.</summary>
    internal async Task<string> Apply(AlertingChange change)
    {
        if(OnHub==null)throw new InvalidDataException("Still connecting to the Hub. Try again in a moment.");
        if(OnHub==true)
        {
            var remote=fleet()??throw new InvalidDataException("The Hub is not connected.");
            try{var result=await remote.ChangeAlerting(change,stop.Token);View=result.View;return result.Message;}
            catch(Exception e)when(e is HttpRequestException or System.Text.Json.JsonException||e is OperationCanceledException&&!stop.IsCancellationRequested){throw new InvalidDataException("The Hub isn't answering. Nothing was confirmed as saved.");}
        }
        string message=await local.Apply(change,stop.Token);View=local.View(false);return message;
    }
    public void Dispose(){stop.Cancel();local.Dispose();}
}
