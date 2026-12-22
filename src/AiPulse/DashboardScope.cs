using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AiPulse;

public sealed partial class MainWindow
{
    string scopeModel="",scopeAgent="";
    bool EditingTiles=>page=="Dashboards"?editingDashboard:editingOverview;
    LabSessions.Lab? scopeLab;
    (long Start,long End)? focus;
    bool WorkloadFiltered=>scopeModel!=""||scopeAgent!="";
    bool ScopeMatches(string model,string agent)=>(scopeModel==""||scopeModel==model)&&(scopeAgent==""||scopeAgent==agent);
    bool MatchesTrace(RequestTrace t)=>ScopeMatches(t.Model,t.Agent)||ScopeMatches(t.Model,t.Source);
    bool MatchesModel(ModelInfo m)=>scopeModel==""||scopeModel==m.Name;

    long ScopeEnd=>focus?.End??(scopeLab?.EndMs/1000)??J.Now;
    long ScopeStart(long normal)=>focus?.Start??(scopeLab?.StartMs/1000)??(linkedRange?ScopeEnd-overviewSeconds:normal);
    List<TokenCounterTotal> ScopeCounters(long start,long end)=>scopeAgent!=""?[]:
        service.Store.CounterTotals(start,end).Where(t=>scopeModel==""||scopeModel==t.Model).ToList();
    List<AgentSpawnCount> ScopeSpawns(long start,long end)=>scopeModel!=""?[]:
        service.Store.AgentSpawns(start,end).Where(a=>scopeAgent==""||scopeAgent==a.Source).ToList();
    void ResetWindow(){focus=null;scopeLab=null;StopHistoryPage();}
    void ClearFilters(){scopeModel=scopeAgent="";linkedRange=false;ResetWindow();}
    void SharedZoom(long start,long end)
    {
        if(!linkedRange)return;
        focus=start<end?(start,end):null;
        StopHistoryPage();
        RenderBody();
    }
    static ComboBox Choices(string[] values,int index=0)=>new(){ItemsSource=values,SelectedIndex=Math.Max(0,index),HorizontalAlignment=HorizontalAlignment.Stretch};
    Control ScopeBar()
    {
        var row=new WrapPanel{Orientation=Orientation.Horizontal,ItemSpacing=10,LineSpacing=4};
        var open=Btn("Filters");open.Click+=(_,_)=>EditScope();row.Children.Add(open);
        if(WorkloadFiltered||linkedRange)
        {
            var clear=Btn("Clear filters");clear.Click+=(_,_)=>{ClearFilters();RenderBody();};row.Children.Add(clear);
        }
        var summary=new List<string>();
        if(scopeModel!="")summary.Add("Model · "+scopeModel);
        if(scopeAgent!="")summary.Add("Agent · "+scopeAgent);
        if(scopeLab!=null)summary.Add("Lab · "+scopeLab.Name);
        if(linkedRange)summary.Add($"{DateTimeOffset.FromUnixTimeSeconds(ScopeStart(0)).ToLocalTime():MMM d HH:mm} – {DateTimeOffset.FromUnixTimeSeconds(ScopeEnd).ToLocalTime():MMM d HH:mm}");
        if(summary.Count==0)summary.Add("All models & agents · page ranges");
        if(focus!=null)summary.Add("Zoomed");
        if(WorkloadFiltered||linkedRange)summary.Add("Hardware stays host-wide · quotas follow this desktop");
        var label=Text(string.Join("    ",summary),12);label.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(label);
        return row;
    }
    async void EditScope()
    {
        var selected=service;
        try
        {
            var options=await Task.Run(()=>(Models:selected.Store.FilterValues(true),Agents:selected.Store.FilterValues(false)));
            if(selected!=service)return;
            var models=options.Models.Concat(selected.Ollama.Models.Concat(selected.Ollama.Installed).Select(m=>m.Name)).Append(scopeModel).Where(x=>x!="").Distinct().Order().Prepend("All models").ToArray();
            var agents=options.Agents.Append(scopeAgent).Where(x=>x!="").Distinct().Order().Prepend("All agents and sources").ToArray();
            var model=Choices(models,Array.IndexOf(models,scopeModel));
            var agent=Choices(agents,Array.IndexOf(agents,scopeAgent));
            var labs=Labs.All().OrderByDescending(l=>l.StartMs).ToList();
            var lab=Choices(labs.Select(l=>$"{l.Name} · {DateTimeOffset.FromUnixTimeMilliseconds(l.StartMs).ToLocalTime():MMM d HH:mm}").Prepend("No lab interval").ToArray(),labs.FindIndex(l=>l.Id==scopeLab?.Id)+1);
            var ranges=QuickChartRanges.Concat(new ChartRange[]{new(2592000,"30 days"),new(7776000,"90 days"),new(service.Settings.RetentionDays*86400,"All retained")}).Where(x=>x.Seconds<=service.Settings.RetentionDays*86400).DistinctBy(x=>x.Seconds).ToList();
            var range=Choices(ranges.Select(x=>x.Label).Prepend("Page ranges").ToArray(),linkedRange?ranges.FindIndex(r=>r.Seconds==overviewSeconds)+1:0);
            var apply=Btn("Apply filters");
            var dialog=new Window{Title="Dashboard filters · "+service.HostName,Width=460,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Content=new StackPanel{Margin=new Thickness(20),Spacing=10,Children={
                    new TextBlock{Text="Model"},model,new TextBlock{Text="Agent name or usage source"},agent,
                    new TextBlock{Text="Time range across pages"},range,new TextBlock{Text="Lab interval overrides time range"},lab,
                    new TextBlock{Text="Unattributed activity is excluded from workload totals.",TextWrapping=Avalonia.Media.TextWrapping.Wrap},apply}}};
            apply.Click+=(_,_)=>{
                if(selected==service)
                {
                    ResetWindow();
                    scopeModel=model.SelectedIndex>0?models[model.SelectedIndex]:"";
                    scopeAgent=agent.SelectedIndex>0?agents[agent.SelectedIndex]:"";
                    if(lab.SelectedIndex>0)scopeLab=labs[lab.SelectedIndex-1];
                    linkedRange=scopeLab!=null||range.SelectedIndex>0;
                    if(range.SelectedIndex>0)overviewSeconds=historySeconds=ranges[range.SelectedIndex-1].Seconds;
                }
                dialog.Close();RenderBody();
            };
            await dialog.ShowDialog(this);
        }
        catch(Exception ex){Paths.Log("dashboard-filters",ex);}
    }
}
