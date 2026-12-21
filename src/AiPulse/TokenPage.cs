using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AiPulse;

public sealed partial class MainWindow
{
    bool linkedRange;
    int tokenDays=1;
    bool tokenExportBusy;
    string tokenNotice="";
    long TokenWindowStart(long now)=>linkedRange?now-Math.Min(overviewSeconds,service.Settings.RetentionDays*86400):tokenDays==0?J.DayStart(DateTimeOffset.FromUnixTimeSeconds(now),TimeZoneInfo.Local):now-tokenDays*86400L;
    static bool OnPremSource(string source)=>TokenBreakdown.IsOnPrem(source);
    Control TokenPage()
    {
        var stack=new StackPanel{Spacing=18};
        stack.Children.Add(Heading("Token","Observed token usage · on-prem models and tools shown separately"));
        stack.Children.Add(SubscriptionQuotaCard());
        stack.Children.Add(HealthCard());
        tokenDays=Math.Min(tokenDays,service.Settings.RetentionDays);
        long now=ScopeEnd,since=ScopeStart(TokenWindowStart(now));
        var periods=new WrapPanel{Orientation=Orientation.Horizontal};
        foreach(int days in new[]{0,1,7,30,90,180,365}.Where(d=>d<=service.Settings.RetentionDays).Append(service.Settings.RetentionDays).Distinct().Order())
        {
            var b=Btn(days==0?"Today":days==1?"Last 24 hours":days==service.Settings.RetentionDays?$"All retained · {days} days":$"{days} days");b.Margin=new Thickness(0,0,8,8);if(!linkedRange&&days==tokenDays)b.Background=Selected;
            Avalonia.Automation.AutomationProperties.SetName(b,"Token range: "+(days==0?"Today":days==service.Settings.RetentionDays?"All retained":days.ToString()));
            b.Click+=(_,_)=>{ResetWindow();linkedRange=false;tokenDays=days;RenderBody();};periods.Children.Add(b);
        }
        if(linkedRange)stack.Children.Add(Text("Linked to Overview and History · choosing a preset unlinks the range",12));
        stack.Children.Add(periods);
        stack.Children.Add(Text($"{DateTimeOffset.FromUnixTimeSeconds(since).ToLocalTime():MMM d, yyyy HH:mm} → {DateTimeOffset.FromUnixTimeSeconds(now).ToLocalTime():MMM d, yyyy HH:mm zzz} · {service.HostName}",12,"#9eb1ca"));
        var rows=service.Store.TokenBreakdown(since,now,scopeModel,scopeAgent);
        var coverage=service.Store.TokenCoverage(now);
        // Instrumented app spans can overlap the gateway/server boundary. Display them
        // independently rather than manufacturing an all-source consumption total.
        var instrumented=rows.Where(r=>r.Instrumented).ToList();
        var onPrem=rows.Where(r=>r.OnPrem&&!r.Instrumented).ToList();
        var tools=rows.Where(r=>!r.OnPrem&&!r.Instrumented).ToList();
        var counters=ScopeCounters(since,now);
        var totals=TokenSummary.From(rows,counters);
        var summary=new UniformGrid{Columns=3};
        Control Summary(string title,long? count,string detail)
        {
            var card=Metric(title,count?.ToString("N0")??"—",detail);
            card.Margin=new Thickness(0,0,8,0);
            return card;
        }
        string RequestDetail(List<TokenBreakdown> records)=>records.Count==0?"No observations in this window":$"Input {records.Sum(r=>r.Input):N0} · output {records.Sum(r=>r.Output):N0}"+(records.Any(r=>r.Incomplete>0)?" · incomplete coverage":"");
        summary.Children.Add(Summary("On-prem requests",totals.LocalRequests,RequestDetail(onPrem)));
        summary.Children.Add(Summary("vLLM server tokens",totals.VllmCounters,totals.VllmCounters.HasValue?"Observed input + output across configured replicas":"No measured vLLM intervals in this window"));
        summary.Children.Add(Summary("Tools & other usage",totals.ToolRequests,RequestDetail(tools)));
        stack.Children.Add(summary);
        var collection=new StackPanel{Spacing=8};collection.Children.Add(Text("Collection & recorded history",16,null,true));
        collection.Children.Add(Text("Local tools: "+(service.Settings.ReadAgentUsage?service.AgentStatus:"Import disabled. Enable local usage metadata in Settings."),12,"#9eb1ca"));
        collection.Children.Add(Text("Ollama gateway: "+service.GatewayStatus,12,"#9eb1ca"));
        foreach(var state in service.Store.SourceStates())
        {
            bool stale=now-state.Checked>90;
            collection.Children.Add(Text(state.Source+" · "+(stale?"Collector status stale":state.State)+(state.LastObserved>0?" · last observation "+DateTimeOffset.FromUnixTimeSeconds(state.LastObserved).ToLocalTime().ToString("MMM d HH:mm:ss"):" · no observations"),13,stale||state.State is "Error" or "Incomplete" or "Disconnected" or "Storage error"?"#e8b65f":"#b3c8e2",true));
            collection.Children.Add(Text(state.Detail,12,"#9eb1ca"));
        }
        if(service.IsRemote&&!service.RemoteLive)collection.Children.Add(Text("Host is offline or stale. Showing the history received so far.",12,"#e8b65f"));
        foreach(var source in coverage)collection.Children.Add(Text($"{source.Source} · last recorded {DateTimeOffset.FromUnixTimeSeconds(source.LastSeen).ToLocalTime():MMM d, yyyy HH:mm:ss zzz} · {source.Tokens:N0} tokens in retained history",12,"#9eb1ca"));
        if(coverage.Count==0)collection.Children.Add(Text("No retained usage records yet. Running an app or loading a model does not provide token counts.",12,"#9eb1ca"));
        var older=coverage.Where(c=>c.LastSeen<since).ToList();
        if(older.Count>0)
        {
            var show=Btn("Show older recorded usage");Avalonia.Automation.AutomationProperties.SetName(show,"Show older recorded usage");show.Click+=(_,_)=>{ResetWindow();linkedRange=false;tokenDays=service.Settings.RetentionDays;RenderBody();};collection.Children.Add(show);
        }
        stack.Children.Add(Card(collection));
        string Empty(bool localSource)=>coverage.Any(c=>OnPremSource(c.Source)==localSource)?"No usage recorded in this window. Older records are available; choose a longer range or Show older recorded usage.":localSource?"No observed local usage yet. Send Ollama requests through the AIPULSE gateway to measure tokens; loading a model alone does not consume recorded tokens.":service.Settings.ReadAgentUsage?"No readable tool usage recorded yet. Codex / Claude Code must write supported token metadata; desktop Chat usage may not be available.":"Local usage import is disabled in Settings. Retained records remain available when present.";
        stack.Children.Add(TokenSection("On-prem models",onPrem,"Ollama usage observed through the AIPULSE gateway, plus optional local assistant usage. Direct Ollama calls and discovery-only remote endpoints are not counted.",Empty(true)));
        stack.Children.Add(TokenSection("Tools & other usage",tools,"Codex and Claude Code usage reported in readable local session files. Tool names identify the usage source; they do not prove where the model is hosted.",Empty(false)));
        if(!WorkloadFiltered&&focus==null&&scopeLab==null&&ClaudeCostCard(since) is {} costCard)stack.Children.Add(costCard);
        if(instrumented.Count>0)stack.Children.Add(TokenSection("Instrumented applications · independent boundary",instrumented,"OTLP request spans may describe calls also seen by a gateway or server. Compare these observations; do not add them to the sections above.","No instrumented request observations."));
        var counterPanel=new StackPanel{Spacing=10};counterPanel.Children.Add(Text("Server / tool counters · independent boundary",16,null,true));
        counterPanel.Children.Add(Text("vLLM, Kubernetes replicas and native tool metrics. Cumulative counters start from a baseline; resets and replay are handled per instance. Only whole intervals inside this period are included, so a cross-midnight interval is not guessed. These totals are never added to request totals.",12,"#9eb1ca"));
        if(counters.Count==0)counterPanel.Children.Add(Text("No measured intervals. Configure an OTLP exporter or the supplied OpenTelemetry Collector profile; Kubernetes discovery alone cannot supply tokens.",13,"#8da1bd"));
        else counterPanel.Children.Add(Table(["Source / instance","Model","Token kind","Observed tokens","From → to"],counters.Select(c=>new[]{c.Source+"\n"+c.Instance,c.Model,c.Kind,c.Tokens.ToString("N0"),DateTimeOffset.FromUnixTimeSeconds(c.First).ToLocalTime().ToString("MMM d HH:mm:ss")+" → "+DateTimeOffset.FromUnixTimeSeconds(c.Last).ToLocalTime().ToString("MMM d HH:mm:ss")}),"2*,*,*,*,2*"));
        stack.Children.Add(Card(counterPanel));
        stack.Children.Add(Message("Reading the split","Input includes cache reads and cache writes. Reasoning is included in output. Total = input + output; do not add the subset columns again. — means there are no observations in the selected window, not measured zero consumption. A zero category means no tokens were recorded for that field, which can also mean the provider did not report it. Records are usage events, not a request count."));
        stack.Children.Add(Message("Coverage","On-prem and tool totals are independent observations: a tool using a monitored Ollama backend may appear in both, so no combined total is presented. No API billing or desktop subscription allowance is inferred. Claude desktop/Chat/Cowork usage may not be available. Remote k3s discovery alone does not provide token accounting."));
        var export=Btn(tokenExportBusy?"Exporting…":"Export selected period CSV");export.IsEnabled=!tokenExportBusy;
        export.Click+=async(_,_)=>
        {
            var exportStore=service.Store;var exportHost=service.HostName;tokenExportBusy=true;var model=scopeModel;var agent=scopeAgent;long exportUntil=ScopeEnd,exportSince=ScopeStart(TokenWindowStart(exportUntil));RenderBody();
            try{var file=System.IO.Path.Combine(Paths.Root,"exports","tokens-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv");await Task.Run(()=>exportStore.ExportUsage(file,exportSince,exportUntil,model,agent));tokenNotice="Exported "+exportHost+" to "+file;}
            catch(Exception e){Paths.Log("token-export",e);tokenNotice="Export failed. Check folder access and available disk space.";}
            finally{tokenExportBusy=false;if(page=="Token")RenderBody();}
        };
        stack.Children.Add(export);if(tokenNotice!="")stack.Children.Add(Text(tokenNotice,12,"#59dfae"));return stack;
    }
    Control TokenSection(string title,List<TokenBreakdown> rows,string coverage,string empty)
    {
        var section=new StackPanel{Spacing=12};section.Children.Add(Text(title,16,null,true));section.Children.Add(Text(coverage,12,"#9eb1ca"));
        if(rows.Count==0){section.Children.Add(Text(empty,13,"#8da1bd"));return Card(section);}
        var totals=new StackPanel{Spacing=7};
        totals.Children.Add(Text($"Input {rows.Sum(r=>r.Input):N0} · uncached {rows.Sum(r=>r.Uncached):N0} · cache read {rows.Sum(r=>r.Cached):N0} · cache write {rows.Sum(r=>r.CacheWrite):N0}",13));
        totals.Children.Add(Text($"Output {rows.Sum(r=>r.Output):N0} · reasoning {rows.Sum(r=>r.Reasoning):N0} included · {rows.Sum(r=>r.Records):N0} usage records",13));section.Children.Add(totals);
        var table=Table(["Source / model","Input","Output","Cache read¹","Cache write¹","Reasoning²","Total"],rows.Select(r=>new[]{r.Source+"\n"+(string.IsNullOrWhiteSpace(r.Model)?"Model not reported":r.Model),r.Input.ToString("N0"),r.Output.ToString("N0"),r.Cached.ToString("N0"),r.CacheWrite.ToString("N0"),r.Reasoning.ToString("N0"),r.Total.ToString("N0")}),"2.2*,*,*,*,*,*,*");
        table.MinWidth=900;section.Children.Add(new ScrollViewer{Content=table,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
        if(rows.Sum(r=>r.Incomplete)>0)section.Children.Add(Text($"{rows.Sum(r=>r.Incomplete):N0} records have incomplete or unavailable usage. Any reported tokens are included; this is not a complete consumption total.",12,"#e8b65f"));
        return Card(section);
    }

    /// <summary>Reported Claude Code cost for the selected window, by model and by prompt. Hidden until Claude Code sends cost over OTel.</summary>
    Control? ClaudeCostCard(long since)
    {
        double total=service.Store.ClaudeCostSince(since);
        if(total<=0)return null;
        var panel=new StackPanel{Spacing=10};
        panel.Children.Add(Text("Claude Code cost · reported by Claude Code",15,null,true));
        panel.Children.Add(Text($"${total:0.00} in this window"+(service.Settings.DailyCostBudgetUsd>0?$" · daily budget ${service.Settings.DailyCostBudgetUsd:0.00}":""),22,"#72d4e8",true));
        var models=service.Store.ClaudeCostBy("model",since,6);
        if(models.Count>0)panel.Children.Add(Table(["Model","Requests","Cost"],models.Select(m=>new[]{m.Key,m.Requests.ToString("N0"),$"${m.Cost:0.000}"}),"2*,*,*"));
        var prompts=service.Store.ClaudeCostBy("prompt",since,8);
        if(prompts.Count>0)
        {
            panel.Children.Add(Text("Most expensive prompts · one prompt can make many API requests",13,null,true));
            panel.Children.Add(Table(["Prompt id","Requests","Cost","Last request"],prompts.Select(p=>new[]{p.Key.Length>12?p.Key[..12]:p.Key,p.Requests.ToString("N0"),$"${p.Cost:0.000}",DateTimeOffset.FromUnixTimeSeconds(p.LastSeen).ToLocalTime().ToString("MMM d HH:mm")}),"2*,*,*,*"));
        }
        panel.Children.Add(Text("Claude Code estimates this cost itself; subscription plans are not billed per request, so treat it as the API-equivalent cost.",11,"#8ea3c0"));
        return Card(panel);
    }
}
