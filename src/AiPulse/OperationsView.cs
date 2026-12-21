using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Notifications;
using System.Net.Http.Json;
using System.Text.Json;

namespace AiPulse;

public sealed partial class MainWindow
{
    readonly Dictionary<string,RuleState> ruleStates=[];
    readonly Dictionary<string,string> routeStatus=[];
    readonly Dictionary<string,string> hostStates=[];
    string RuleHost=>fleet?.SelectedHost??"local";
    static readonly string[] routes=["Dashboard","In-app notification","JSONL file","HTTPS webhook"];
    static readonly string[] conditions=["Above","Below","Missing"];
    static readonly HttpClient webhook=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(8)};
    static string WorkerState(MonitorService.CollectorStatus worker)=>J.Now>worker.NextAttempt+60?"Stalled":
        worker.LastError!=null?$"{worker.LastError} · retry in {Math.Max(0,worker.NextAttempt-J.Now)}s":
        worker.LastCompleted==0?"Starting":"OK";
    static string CollectorSummary(IReadOnlyList<MonitorService.CollectorStatus> workers)=>workers.Count==0?
        "No worker heartbeat · check agent version":$"{workers.Count(w=>WorkerState(w)=="OK")} / {workers.Count} collectors on schedule";
    long nextOperations;
    void CheckOperations()
    {
        long now=J.Now;
        if(now<nextOperations&&nextOperations-now<=2)return;
        nextOperations=now+2;
        if(ClusterMetrics.TryEndpoint(localService.Settings.ClusterPrometheusUrl,out var url)&&clusterRefresh is not {IsCompleted:false}
            &&(clusterSnapshot==null||clusterSnapshot.Url!=url||now-clusterSnapshot.Time>=60))
            clusterRefresh=LoadCluster(url,clusterRange,now);
        if(fleet!=null)
        {
            foreach(var h in fleet.Hosts)
            {
                if(hostStates.TryGetValue(h.Id,out var old)&&old!=h.Status)
                    fleet.HostStore(h.Id).RecordOperation(new(now,"Host · "+h.Status),false);
                hostStates[h.Id]=h.Status;
            }
        }
        foreach(var rule in localService.Settings.AlertRules)
        {
            var host=fleet?.Hosts.FirstOrDefault(h=>h.Id==rule.Host);
            if(fleet!=null?host==null:rule.Host!="local")continue;
            var store=fleet?.HostStore(rule.Host)??localService.Store;
            if(!ruleStates.TryGetValue(rule.Id,out var state))
                ruleStates[rule.Id]=state=new(){Active=store.SyncState("firing:"+rule.Id)=="yes"};
            var remote=fleet?.Latest(rule.Host);
            bool live=fleet==null?localService.Fresh:host?.Status=="Live"&&remote!=null&&now-fleet.LastContact<15;
            double? value=!live?null:rule.Metric=="host.heartbeat"?1:
                fleet==null?localService.Value(rule.Metric):remote?.Readings.FirstOrDefault(r=>r.Id==rule.Metric)?.Value;
            if(state.Observe(rule,now,value) is not bool firing)continue;
            var name=host?.Name??localService.HostName;
            string title=(firing?"Firing":"Recovered")+" · "+name+" · "+rule.Metric;
            string detail=Describe(rule)+" · observed "+(value?.ToString("0.##")??"missing");
            store.RecordOperation(new(now,title+" · "+detail),false);
            store.SyncState("firing:"+rule.Id,firing?"yes":"no");
            if(firing||rule.Recovery)NotifyRule(rule,title,detail,now);
        }
    }
    static string Describe(AlertRule r)=>r.Metric+" · "+r.Condition+(r.Condition=="Missing"?"":" "+r.Threshold)+" for "+r.Seconds+"s";
    internal static bool WebhookUrl(out Uri? uri)=>Uri.TryCreate(Environment.GetEnvironmentVariable("AIPULSE_ALERT_WEBHOOK"),UriKind.Absolute,out uri)
        &&uri.Scheme=="https"&&uri.UserInfo=="";
    async void NotifyRule(AlertRule rule,string title,string detail,long time)
    {
        try
        {
            var data=new{time,title,detail,rule.Id};
            routeStatus[rule.Id]="Sending";
            switch(rule.Route)
            {
                case "In-app notification":
                    notifications??=new(this){Position=NotificationPosition.TopRight,MaxItems=3};
                    notifications.Show(new Notification(title,detail,NotificationType.Information,TimeSpan.FromSeconds(20)));break;
                case "JSONL file":
                    var folder=Directory.CreateDirectory(Path.Combine(Paths.Root,"exports"));
                    File.AppendAllText(Path.Combine(folder.FullName,"alerts-"+DateTime.UtcNow.ToString("yyyy-MM")+".jsonl"),JsonSerializer.Serialize(data)+"\n");break;
                case "HTTPS webhook":
                    if(!WebhookUrl(out var url))throw new InvalidOperationException("Missing webhook configuration");
                    using(var response=await webhook.PostAsJsonAsync(url,data))response.EnsureSuccessStatusCode();break;
                default:routeStatus[rule.Id]="Recorded";return;
            }
            routeStatus[rule.Id]="Delivered";
        }
        catch(Exception ex){routeStatus[rule.Id]="Delivery failed · "+ex.GetType().Name;}
    }
    Control OperationsCard()
    {
        var stack=new StackPanel{Spacing=9};
        var create=Btn("+ Add rule");create.Click+=(_,_)=>EditRule(null);
        var annotate=Btn("+ Mark event");annotate.Click+=(_,_)=>MarkEvent();
        stack.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={create,annotate}});
        stack.Children.Add(Text("Custom alerts · evaluated across hosts while this dashboard runs, including in the tray",14,null,true));
        foreach(var rule in localService.Settings.AlertRules.Where(r=>r.Host==RuleHost))
        {
            var state=ruleStates.GetValueOrDefault(rule.Id);
            var edit=Btn("Edit");edit.Click+=(_,_)=>EditRule(rule);
            var remove=Btn("Remove");remove.Click+=(_,_)=>{localService.Settings.AlertRules.Remove(rule);Paths.Save(localService.Settings);ruleStates.Remove(rule.Id);RenderBody();};
            stack.Children.Add(new WrapPanel{ItemSpacing=8,Children={edit,remove,Text($"{Describe(rule)} · {rule.Route} · {state?.Status??"Waiting"} · {routeStatus.GetValueOrDefault(rule.Id)}",13,state?.Active==true?"#ff647c":null)}});
        }
        stack.Children.Add(Text("Collector diagnostics · "+CollectorSummary(service.CollectorHealth),15,null,true));
        if(service.CollectorHealth.Count>0)
            stack.Children.Add(Table(["Worker","Status","Last completion"],service.CollectorHealth.Select(w=>new[]{w.Name,service.IsRemote&&!service.Fresh?"Host unavailable":w.Name=="agent-import"&&!service.Settings.ReadAgentUsage?"Disabled":WorkerState(w),w.LastCompleted>0?$"{J.Now-w.LastCompleted}s ago":"—"}),"*,*,*"));
        foreach(var runtime in service.Ollama.Status)stack.Children.Add(Text($"Ollama · {runtime.Key} · {(service.Fresh?runtime.Value:"Host unavailable")}",12));
        if(GeminiBridge.SharedProviders)
        {
            var now=DateTimeOffset.UtcNow;
            string State(QuotaWindow? window)=>ProviderQuota.FreshWindow(window,now)!=null?"Fresh":"No fresh reading";
            stack.Children.Add(Text($"Command Center · ChatGPT {State(codexQuota.FiveHour)} · Claude {State(claudeQuota.FiveHour)} · Gemini {State(geminiApps.FiveHour)}",12));
        }
        if(clusterSnapshot is {} cluster)
            stack.Children.Add(Text("Kubernetes · "+string.Join(" · ",cluster.Values.Select(b=>b.Name+" "+(J.Now-cluster.Time>90?"stale":b.Error!=null?"error":b.Series.Count==0?"no data":"OK"))),12));
        stack.Children.Add(Text("Incident & event history · latest 30",15,null,true));
        stack.Children.Add(Table(["Local time","Event"],service.Store.Journal(J.Now-service.Settings.RetentionDays*86400L,J.Now,limit:30)
            .Select(e=>new[]{$"{DateTimeOffset.FromUnixTimeSeconds(e.Time).ToLocalTime():MMM d HH:mm:ss}",e.Title}),"*,4*"));
        return Card(stack);
    }
    async void EditRule(AlertRule? existing)
    {
        var host=RuleHost;
        var metrics=service.Readings.Select(r=>r.Id).Where(id=>id!="host.heartbeat").Append(existing?.Metric??"gpu.load").Distinct().Order().Prepend("host.heartbeat").ToArray();
        var metric=Choices(metrics,Array.IndexOf(metrics,existing?.Metric??"gpu.load"));
        var condition=Choices(conditions,Array.IndexOf(conditions,existing?.Condition??"Above"));
        var route=Choices(routes,Array.IndexOf(routes,existing?.Route??routes[1]));
        var threshold=new TextBox{Text=(existing?.Threshold??90).ToString()};
        var duration=new TextBox{Text=(existing?.Seconds??30).ToString()};
        var recovery=new CheckBox{Content="Notify on recovery",IsChecked=existing?.Recovery??true};
        var save=Btn("Save rule");var error=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};
        var dialog=new Window{Title="Alert rule · "+service.HostName,Width=440,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new StackPanel{Margin=new Thickness(18),Spacing=8,Children={
                new TextBlock{Text="Metric · native sensor units"},metric,condition,new TextBlock{Text="Threshold · ignored for Missing"},threshold,
                new TextBlock{Text="Continuous duration in seconds (0–86400)"},duration,new TextBlock{Text="Notification route"},route,recovery,error,save}}};
        save.Click+=(_,_)=>{
            if(!double.TryParse(threshold.Text,out double number)||!double.IsFinite(number)||!int.TryParse(duration.Text,out int seconds)||seconds is <0 or >86400)
            {error.Text="Enter a finite threshold and whole seconds from 0 to 86400.";return;}
            if(route.SelectedIndex==3&&!WebhookUrl(out _)){error.Text="Set AIPULSE_ALERT_WEBHOOK to an HTTPS endpoint and restart the dashboard.";return;}
            var rules=localService.Settings.AlertRules;
            if(existing!=null)rules.Remove(existing);
            rules.Add(new(Guid.NewGuid().ToString("N"),host,metrics[metric.SelectedIndex],conditions[condition.SelectedIndex],number,seconds,routes[route.SelectedIndex],recovery.IsChecked==true));
            Paths.Save(localService.Settings);dialog.Close();RenderBody();
        };
        await dialog.ShowDialog(this);
    }
    async void MarkEvent()
    {
        var store=service.Store;
        var type=Choices(["Deployment","Crash","Maintenance","Note"]);
        var text=new TextBox{PlaceholderText="Short description",MaxLength=160};
        var save=Btn("Mark now");
        var dialog=new Window{Title="Timeline marker · "+service.HostName,Width=390,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new StackPanel{Margin=new Thickness(20),Spacing=10,Children={type,text,save}}};
        save.Click+=(_,_)=>{store.RecordOperation(new(J.Now,type.SelectedItem+" · "+text.Text),false);dialog.Close();RenderBody();};
        await dialog.ShowDialog(this);
    }
}
