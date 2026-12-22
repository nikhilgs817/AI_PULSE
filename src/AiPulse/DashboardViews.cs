using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AiPulse;

// Named dashboards: templates, the widget library, and JSON import and export.
public sealed partial class MainWindow
{
    bool editingDashboard;
    readonly Stack<LayoutSnapshot> dashboardUndo=new();
    string dashboardNotice="";
    (Dashboard Board,int Index)? removedDashboard;
    List<Dashboard> Boards=>localService.Settings.Dashboards??=[];
    Dashboard? ActiveBoard=>Boards.FirstOrDefault(d=>d.Id==localService.Settings.ActiveDashboard)??Boards.FirstOrDefault();

    void PutDashboard(Dashboard board){int at=Boards.FindIndex(d=>d.Id==board.Id);if(at>=0)Boards[at]=board;Paths.Save(localService.Settings);}
    void OpenDashboard(string id,string notice="")
    {
        localService.Settings.ActiveDashboard=id;Paths.Save(localService.Settings);
        editingDashboard=false;dashboardUndo.Clear();dashboardNotice=notice;scroller!.Offset=default;RenderBody();
    }
    void AddDashboard(Dashboard board,string notice="")
    {
        if(Boards.Count>=DashboardFiles.MaxDashboards){dashboardNotice=$"You can keep up to {DashboardFiles.MaxDashboards} dashboards. Delete one first.";RenderBody();return;}
        Boards.Add(board);removedDashboard=null;OpenDashboard(board.Id,notice);
    }
    IEnumerable<string> BoardNames=>Boards.Select(d=>d.Name);

    Control DashboardsPage()
    {
        var stack=new StackPanel{Spacing=8};
        if(ActiveBoard is not {} board)
        {
            stack.Children.Add(Heading("Dashboards","Start from a template, then change anything. Every dashboard can be exported as a JSON file."));
            if(dashboardNotice!="")stack.Children.Add(DashboardNotice());
            stack.Children.Add(TemplateGrid(t=>AddDashboard(DashboardFiles.Create(t,BoardNames))));
            var row=new WrapPanel{ItemSpacing=8};row.Children.Add(Named("Start empty","Start an empty dashboard",NewEmptyDashboard));row.Children.Add(Named("Import…","Import dashboards",ImportDashboards));stack.Children.Add(row);
            return stack;
        }
        if(dashboardNotice!="")stack.Children.Add(DashboardNotice());
        int seconds=Math.Clamp(board.Seconds,900,service.Settings.RetentionDays*86400);
        if(seconds!=board.Seconds)board=board with{Seconds=seconds};
        var tiles=DashboardTiles(seconds);
        // A widget made in chat can be deleted later. Its place stays visible and removable.
        foreach(var missing in board.Widgets.Where(w=>tiles.All(t=>t.Id!=w.Widget)))
            tiles.Add(new(missing.Widget,"Unavailable widget",1,()=>Message("Unavailable widget","This widget no longer exists. Remove it in Edit layout.")));
        stack.Children.Add(WidgetLayout(tiles,board:board,title:DashboardTitle(board)));
        return stack;
    }
    Control DashboardNotice()
    {
        var row=new WrapPanel{ItemSpacing=10,Children={Text(dashboardNotice,12,"#bba3ff")}};
        if(removedDashboard is {} removed)row.Children.Add(Named("Undo","Undo delete dashboard",()=>{Boards.Insert(Math.Min(removed.Index,Boards.Count),removed.Board);removedDashboard=null;OpenDashboard(removed.Board.Id);}));
        return row;
    }
    Control DashboardTitle(Dashboard board)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        var picker=new ComboBox{ItemsSource=Boards.Select(d=>d.Name).ToArray(),SelectedIndex=Boards.FindIndex(d=>d.Id==board.Id),FontSize=16,MinWidth=190,MaxWidth=320};
        AutomationProperties.SetName(picker,"Dashboard");
        picker.SelectionChanged+=(_,_)=>{if(picker.SelectedIndex>=0&&picker.SelectedIndex<Boards.Count&&Boards[picker.SelectedIndex].Id!=ActiveBoard?.Id)OpenDashboard(Boards[picker.SelectedIndex].Id);};
        row.Children.Add(picker);
        var add=Named("+ New","New dashboard",NewDashboard);row.Children.Add(add);
        var more=Btn("More ▾");AutomationProperties.SetName(more,"Dashboard actions");
        var menu=new MenuFlyout();
        void Item(string label,Action action){var item=new MenuItem{Header=label};item.Click+=(_,_)=>action();menu.Items.Add(item);}
        Item("Rename…",()=>RenameDashboard(board));
        Item("Duplicate",()=>AddDashboard(board with{Id=Guid.NewGuid().ToString("N"),Name=DashboardFiles.Unique(board.Name,BoardNames)}));
        menu.Items.Add(new Separator());
        Item("Export this dashboard…",()=>ExportDashboards([board]));
        if(Boards.Count>1)Item($"Export all {Boards.Count}…",()=>ExportDashboards(Boards));
        Item("Import…",ImportDashboards);
        menu.Items.Add(new Separator());
        Item("Delete",()=>DeleteDashboard(board));
        more.Flyout=menu;row.Children.Add(more);
        return row;
    }
    void DeleteDashboard(Dashboard board)
    {
        int at=Boards.FindIndex(d=>d.Id==board.Id);if(at<0)return;
        Boards.RemoveAt(at);removedDashboard=(board,at);
        OpenDashboard(Boards.ElementAtOrDefault(Math.Min(at,Boards.Count-1))?.Id??"",$"Deleted {board.Name}.");
    }
    void NewEmptyDashboard(){AddDashboard(new(){Id=Guid.NewGuid().ToString("N"),Name=DashboardFiles.Unique("Dashboard",BoardNames)});editingDashboard=true;RenderBody();}
    Control TemplateGrid(Action<DashboardTemplate> choose)
    {
        var grid=new WrapPanel{ItemSpacing=10,LineSpacing=10};
        foreach(var t in DashboardFiles.Templates)
        {
            var button=new Button{Width=250,MinHeight=92,Padding=new Thickness(14),HorizontalContentAlignment=HorizontalAlignment.Left,VerticalContentAlignment=VerticalAlignment.Top,Background=Panel,BorderBrush=Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),
                Content=new StackPanel{Spacing=5,Children={Text(t.Name,14,null,true),Text(t.About,11,"#9eb1ca")}}};
            AutomationProperties.SetName(button,"Template "+t.Name);button.Click+=(_,_)=>choose(t);grid.Children.Add(button);
        }
        return grid;
    }
    async void NewDashboard()
    {
        Window? dialog=null;
        var content=new StackPanel{Margin=new Thickness(20),Spacing=14,Children={Text("New dashboard",18,null,true)}};
        content.Children.Add(TemplateGrid(t=>{dialog!.Close();AddDashboard(DashboardFiles.Create(t,BoardNames));}));
        content.Children.Add(Named("Start empty","Start an empty dashboard",()=>{dialog!.Close();NewEmptyDashboard();}));
        dialog=new(){Title="New dashboard",Width=830,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Canvas,RequestedThemeVariant=RequestedThemeVariant,Content=content};
        await dialog.ShowDialog(this);
    }
    async void RenameDashboard(Dashboard board)
    {
        var name=Label(new TextBox{Text=board.Name,MaxLength=60},"Dashboard name");var save=Btn("Rename");var error=Text("",12,"#ff647c");
        var dialog=Editor("Rename dashboard",400,name,error,save);
        save.Click+=(_,_)=>{
            if(string.IsNullOrWhiteSpace(name.Text)){error.Text="Enter a name.";return;}
            string wanted=DashboardFiles.CleanName(name.Text);
            if(Boards.Any(d=>d.Id!=board.Id&&d.Name.Equals(wanted,StringComparison.CurrentCultureIgnoreCase))){error.Text="Another dashboard has this name.";return;}
            if(Boards.FirstOrDefault(d=>d.Id==board.Id) is {} current)PutDashboard(current with{Name=wanted});
            dialog.Close();RenderBody();
        };
        await dialog.ShowDialog(this);
    }
    static readonly FilePickerFileType dashboardType=new("AI Pulse dashboards"){Patterns=["*.json"]};
    async void ExportDashboards(IReadOnlyList<Dashboard> boards)
    {
        try
        {
            string stem=boards.Count==1?new string(boards[0].Name.Select(c=>char.IsLetterOrDigit(c)?c:'-').ToArray()).Trim('-').ToLowerInvariant():"dashboards";
            var file=await StorageProvider.SaveFilePickerAsync(new(){Title="Export dashboards",SuggestedFileName="ai-pulse-"+(stem==""?"dashboard":stem)+".json",FileTypeChoices=[dashboardType]});
            if(file==null)return;
            await using(var stream=await file.OpenWriteAsync()){stream.SetLength(0);await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(DashboardFiles.Export(boards,localService.Settings.CustomMetricWidgets??[])));}
            dashboardNotice=$"Exported {Count(boards.Count,"dashboard")} to {file.Name}.";
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Paths.Log("dashboard-export",e);dashboardNotice="The file could not be written. Choose another folder.";}
        RenderBody();
    }
    async void ImportDashboards()
    {
        try
        {
            var files=await StorageProvider.OpenFilePickerAsync(new(){Title="Import dashboards",AllowMultiple=false,FileTypeFilter=[dashboardType]});
            if(files.Count==0)return;
            await using var stream=await files[0].OpenReadAsync();
            var buffer=new byte[DashboardFiles.MaxBytes+1];int length=await stream.ReadAtLeastAsync(buffer,buffer.Length,throwOnEndOfStream:false);
            ImportDashboardText(System.Text.Encoding.UTF8.GetString(buffer,0,length).TrimStart('\uFEFF'));
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Paths.Log("dashboard-import",e);dashboardNotice="The file could not be read.";RenderBody();}
    }
    internal void ImportDashboardText(string text)
    {
        try
        {
            var (added,skipped)=DashboardFiles.Import(text,DashboardTiles(3600).Select(t=>t.Id).Where(id=>!id.StartsWith("custom:",StringComparison.Ordinal)).ToHashSet(),BoardNames.ToArray());
            if(Boards.Count+added.Count>DashboardFiles.MaxDashboards)throw new InvalidDataException($"You can keep up to {DashboardFiles.MaxDashboards} dashboards. Delete some first.");
            Boards.AddRange(added);removedDashboard=null;
            OpenDashboard(added[0].Id,$"Imported {Count(added.Count,"dashboard")}."+(skipped>0?$" Left out {Count(skipped,"widget")} this version doesn't have or that were repeated.":""));
        }
        catch(InvalidDataException e){removedDashboard=null;dashboardNotice="Nothing was imported. "+e.Message;RenderBody();}
    }
    async void AddMetricWidget(Dashboard board)
    {
        var metrics=MetricChoices([]).Where(m=>m.Id is not (AlertEngine.HeartbeatMetric or AlertEngine.ErrorsMetric or AlertEngine.CrashesMetric)).ToArray();
        var metric=Label(Choices(metrics.Select(m=>m.Label).ToArray()),"Reading");var kind=Label(Choices(["Current value","Graph"],1),"Show as");
        var save=Btn("Add widget");var error=Text("",12,"#ff647c");
        var dialog=Editor("Add any reading",520,new StackPanel{Spacing=10,Children={Text("Reading",12,"#9eb1ca"),metric,Text("Show as",12,"#9eb1ca"),kind}},error,save);
        save.Click+=(_,_)=>{
            if(metric.SelectedIndex<0||Boards.FirstOrDefault(d=>d.Id==board.Id) is not {} current)return;
            string id=(kind.SelectedIndex==1?"chart:":"metric:")+metrics[metric.SelectedIndex].Id;
            if(current.Widgets.Any(w=>w.Widget==id)){error.Text="This dashboard already has that widget.";return;}
            if(current.Widgets.Count>=DashboardFiles.MaxWidgets){error.Text=$"A dashboard can hold up to {DashboardFiles.MaxWidgets} widgets.";return;}
            PutDashboard(current with{Widgets=[..current.Widgets,new(id)]});dialog.Close();RenderBody();
        };
        await dialog.ShowDialog(this);
    }

    /// <summary>The widget library: everything on Overview, more cards, and any reading used on any dashboard.</summary>
    List<OverviewTile> DashboardTiles(int seconds)
    {
        var tiles=HostTiles(seconds);long now=ScopeEnd,start=ScopeStart(now-seconds);bool fresh=service.Fresh;
        void Add(string id,string label,int span,Func<Control> build)=>tiles.Add(new(id,label,span,build));
        Add("gpu-memory","GPU memory",2,()=>MetricChart("dashboard:gpu-memory","GPU memory",start,now,"GiB",null,[new("Local","gpu.local","#ad8bfa",OmitWhenEmpty:true),new("Shared","gpu.shared","#ff9e64",OmitWhenEmpty:true)]));
        Add("incidents","Open incidents",2,IncidentTile);
        Add("vllm","vLLM servers",4,VllmCard);
        Add("cluster","Kubernetes cluster",4,ClusterTile);
        Add("subscription","Subscription usage",4,SubscriptionQuotaCard);
        Add("hosts","Monitored computers",4,HostsTile);
        Add("token-models","Tokens by model",2,()=>
        {
            var rows=service.Store.TokenBreakdown(start,now,scopeModel,scopeAgent).Where(r=>r.Total>0).OrderByDescending(r=>r.Total).ToList();
            var s=new StackPanel{Spacing=10,Children={Text("Tokens by model",16,null,true)}};
            s.Children.Add(rows.Count==0?Text("No token usage in this range.",12,"#8ba0bd"):Table(["Model","Source","Input","Output"],rows.Take(8).Select(r=>new[]{r.Model,r.Source,CompactCount(r.Input),CompactCount(r.Output)}),"1.6*,1.2*,*,*"));
            s.Children.Add(Text("A tool that calls a monitored local model can appear in both rows. Totals are not added together.",11,"#8ba0bd"));s.Children.Add(OpenPage("All usage","Token"));return Card(s);
        });
        Add("cost","Claude Code cost",2,()=>
        {
            var s=new StackPanel{Spacing=10,Children={Text("Claude Code cost",16,null,true)}};
            var models=service.Store.ClaudeCostBy("model",start,6);
            s.Children.Add(Text(models.Count==0?"—":"$"+service.Store.ClaudeCostSince(start).ToString("0.00",System.Globalization.CultureInfo.CurrentCulture),29,"#e9f0ff",true));
            if(models.Count>0)s.Children.Add(Table(["Model","Requests","Cost"],models.Select(m=>new[]{m.Key,m.Requests.ToString("N0"),"$"+m.Cost.ToString("0.00",System.Globalization.CultureInfo.CurrentCulture)}),"2*,*,*"));
            s.Children.Add(Text(models.Count==0?"No cost reported in this range. Claude Code reports it through OpenTelemetry.":"As reported by Claude Code. On a subscription this is not what you pay.",11,"#8ba0bd"));return Card(s);
        });
        Add("sessions","Agent sessions",4,()=>
        {
            var rows=service.Store.Sessions(1,"",start,now,scopeModel,scopeAgent).OrderByDescending(r=>r.LastSeen).Take(8).ToList();
            var s=new StackPanel{Spacing=10,Children={Text("Agent sessions",16,null,true)}};
            s.Children.Add(rows.Count==0?Text("No agent sessions in this range.",12,"#8ba0bd"):Table(["Last seen","Source","Model","State","Input","Output"],rows.Select(r=>new[]{At(r.LastSeen),r.Source,r.Model,r.State,CompactCount(r.Input),CompactCount(r.Output)}),"1.2*,*,1.4*,*,*,*"));
            s.Children.Add(OpenPage("All sessions","Agents"));return Card(s);
        });
        foreach(string id in Boards.SelectMany(b=>b.Widgets).Select(w=>w.Widget).Distinct())
        {
            string metric=DashboardFiles.MetricId(id);if(metric=="")continue;
            var reading=service.Readings.FirstOrDefault(r=>r.Id==metric);string name=reading?.Name is {Length:>0} n?n:metric,unit=reading?.Unit??"";
            if(id.StartsWith("chart:",StringComparison.Ordinal))Add(id,name+" graph",2,()=>MetricChart("dashboard:"+metric,name,start,now,unit,unit=="%"?100:null,[new(name,metric,"#40d5ed")]));
            else Add(id,name,1,()=>Metric(name,fresh?Format(metric):"—",reading==null?"Not reported by this host · "+metric:"Live · "+metric,
                fresh&&metric.EndsWith(".load",StringComparison.Ordinal)?Level(service.Value(metric)):null));
        }
        return tiles;
    }
    Control IncidentTile()
    {
        var open=Alerting.View.Incidents.Where(i=>i.End==0).ToList();var s=new StackPanel{Spacing=8,Children={Text("Open incidents",16,null,true)}};
        if(open.Count==0)s.Children.Add(Text(Alerting.View.Rules.Count==0?"No alert rules yet.":"No open incidents.",12,Alerting.View.Rules.Count==0?"#8ba0bd":"#59dfae"));
        foreach(var i in open.Take(5))s.Children.Add(Text($"{i.Severity} · {i.Rule} · {i.Host} · {Span(J.Now-i.Start)}",13,SeverityColor(i.Severity),true));
        if(open.Count>5)s.Children.Add(Text($"and {open.Count-5} more",12));
        s.Children.Add(OpenPage("Open alerts","Alerts"));return Card(s);
    }
    Control HostsTile()
    {
        var s=new StackPanel{Spacing=10,Children={Text("Monitored computers",16,null,true)}};
        if(fleet==null)s.Children.Add(Text($"{localService.HostName} · {(localService.Fresh?"Live":"Waiting")} · this computer only",12));
        else s.Children.Add(Table(["Computer","State","CPU","GPU","RAM","Incidents"],fleet.Hosts.Where(h=>h.Status!="Revoked").Select(h=>
        {
            var latest=h.Status=="Live"?fleet.Latest(h.Id):null;string Value(string id,string unit)=>latest?.Readings.FirstOrDefault(r=>r.Id==id)?.Value is double v?v.ToString("0.#")+unit:"—";
            return new[]{h.Name,h.Status,Value("cpu.load"," %"),Value("gpu.load"," %"),Value("ram.used"," GiB"),OpenIncidents(h.Id).ToString()};
        }),"1.6*,*,*,*,*,*"));
        return Card(s);
    }
    Control ClusterTile()
    {
        var s=new StackPanel{Spacing=8,Children={Text("Kubernetes cluster",16,null,true)}};
        if(!ClusterMetrics.TryEndpoint(localService.Settings.ClusterPrometheusUrl,out var url)){s.Children.Add(Text("Not connected. Enter your cluster's Prometheus URL in Settings.",12,"#8ba0bd"));s.Children.Add(OpenPage("Open Settings","Settings"));return Card(s);}
        long now=J.Now;RefreshCluster(url,now);var data=clusterSnapshot;
        if(data==null||data.Url!=url||now-data.Time>90){s.Children.Add(Text("Waiting for current cluster measurements…",12,"#8ba0bd"));return Card(s);}
        List<ClusterMetrics.Series> Of(int batch,string key)=>data.Values[batch].Series.Where(x=>x.Labels.GetValueOrDefault("aipulse_metric")==key&&x.Points.Count>0).ToList();
        void Ready(string what,List<ClusterMetrics.Series> rows,string? error)
        {
            int ready=rows.Count(r=>r.Points[^1].Value>0);
            s.Children.Add(Pair(what,rows.Count==0?error??"No samples":$"{ready} of {rows.Count} ready"));
        }
        Ready("Nodes",Of(0,"ready"),data.Values[0].Error);Ready("Pods",Of(1,"ready"),data.Values[1].Error);
        var crash=Of(1,"crash").Where(x=>x.Points[^1].Value>0).ToList();
        s.Children.Add(Text(crash.Count==0?"No crash loops":"Crash loop · "+string.Join(", ",crash.Take(4).Select(x=>x.Labels.GetValueOrDefault("namespace")+"/"+x.Labels.GetValueOrDefault("pod"))),13,crash.Count==0?"#59dfae":"#ff647c",true));
        var restarts=Of(1,"restarts").Where(x=>x.Points[^1].Value>0).OrderByDescending(x=>x.Points[^1].Value).Take(4).ToList();
        if(restarts.Count>0)s.Children.Add(Text("Most restarts · "+string.Join(", ",restarts.Select(x=>$"{x.Labels.GetValueOrDefault("pod")} {x.Points[^1].Value:0}")),12));
        s.Children.Add(OpenPage("Open cluster","Cluster"));return Card(s);
    }
}
