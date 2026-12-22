using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AiPulse;

public sealed partial class MainWindow
{
    readonly Dictionary<string,string> hostStates=[];
    string RuleHost=>fleet?.SelectedHost??"local";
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
        nextOperations=now+2;CheckHubCopy(now);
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
        PollAlerts(now);
    }
    Control OperationsCard()
    {
        var stack=new StackPanel{Spacing=9};
        var annotate=Btn("+ Mark event");annotate.Click+=(_,_)=>MarkEvent();
        stack.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={annotate}});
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
