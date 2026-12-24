using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Layout;
using Avalonia.Media;

namespace AiPulse;

// Incidents, the visual rule builder, channels and maintenance windows on the Alerts page.
public sealed partial class MainWindow
{
    AlertCenter? alertCenter;
    Task? alertPoll;
    Dictionary<string,(bool Notified,bool Ended)>? announced;
    readonly HashSet<string> explaining=[];
    readonly Dictionary<string,string> explainErrors=[];
    string alertNotice="";
    AlertCenter Alerting=>alertCenter??=new(localService,()=>fleet);
    static string SeverityColor(string severity)=>severity=="Critical"?"#ff647c":severity=="Warning"?"#e8b45f":"#5aa9ff";
    int OpenIncidents(string host)=>Alerting.View.Incidents.Count(i=>i.End==0&&i.HostId==host);

    void PollAlerts(long now)
    {
        if(alertPoll is {IsCompleted:false})return;
        alertPoll=Poll();
        async Task Poll(){await Alerting.Poll();if(IsVisible||announced!=null)Announce();}
    }
    /// <summary>Shows each notified incident and its recovery once. What was already open at start is on the page, not in a pop-up.</summary>
    void Announce()
    {
        var view=Alerting.View;if(Alerting.OnHub==null)return;
        var seen=announced;announced=view.Incidents.ToDictionary(i=>i.Id,i=>(i.NotifiedAt>0,i.End>0));
        if(seen==null)return;
        foreach(var i in view.Incidents)
        {
            var before=seen.GetValueOrDefault(i.Id);var rule=view.Rules.FirstOrDefault(r=>r.Id==i.RuleId);
            if(i.End==0&&i.Severity=="Critical"&&i.EvidenceReady&&i.Explanation==""&&!before.Notified&&i.NotifiedAt>0&&localService.Settings.ExplainCriticalIncidents)Explain(i);
            if(rule is not {InApp:true}||i.NotifiedAt==0)continue;
            if(!before.Notified&&i.End==0)Toast(i.Severity+" · "+i.Rule+" · "+i.Host,i.Summary,i.Severity=="Critical"?NotificationType.Error:i.Severity=="Warning"?NotificationType.Warning:NotificationType.Information);
            else if(before is {Notified:true,Ended:false}&&i.End>0&&rule.NotifyRecovery)Toast("Recovered · "+i.Rule+" · "+i.Host,"After "+Span(i.End-i.Start)+".",NotificationType.Success);
        }
        void Toast(string title,string detail,NotificationType type)
        {
            notifications??=new(this){Position=NotificationPosition.TopRight,MaxItems=3};
            notifications.Show(new Notification(title,detail,type,TimeSpan.FromSeconds(20)));
        }
    }
    static string Span(long seconds)=>seconds<90?$"{seconds} s":seconds<5400?$"{seconds/60} min":seconds<172800?$"{seconds/3600.0:0.#} h":$"{seconds/86400.0:0.#} days";

    async void Change(AlertingChange change,string done="")
    {
        try{string message=await Alerting.Apply(change);alertNotice=change.Op=="test"?message=="Delivered"?"Test delivered.":"Test failed. "+message:done;}
        catch(InvalidDataException e){alertNotice=e.Message;}
        if(page=="Alerts")RenderBody();
    }
    async void Explain(AlertIncident i)
    {
        if(!explaining.Add(i.Id))return;
        explainErrors.Remove(i.Id);if(page=="Alerts")RenderBody();
        try
        {
            Investigation? around=null;var remote=fleet;long end=Math.Min(J.Now,i.End>0?i.End+300:i.Start+900);
            var query=new InvestigationQuery(i.Start-1800,Math.Max(end,i.Start+60),i.Start);
            try{around=remote!=null?(await remote.Investigate(i.HostId,remote.HostStore(i.HostId),query,CancellationToken.None)).Value:await Task.Run(()=>localService.Store.Investigate(query));}
            catch(Exception e)when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException){Paths.Log("alert-evidence",e);}
            var (text,by)=await AiBridge.Ask(AiBridge.Prompt(i,around),CancellationToken.None);
            await Alerting.Apply(new("explain",i.Id,Text:text,By:by));
        }
        catch(Exception e)when(e is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException){explainErrors[i.Id]=e is System.Text.Json.JsonException?"AI Bridge sent an unreadable answer.":e.Message;}
        finally{explaining.Remove(i.Id);if(page=="Alerts")RenderBody();}
    }

    Control IncidentsCard()
    {
        var view=Alerting.View;var s=new StackPanel{Spacing=12};var open=view.Incidents.Where(i=>i.End==0).ToList();
        s.Children.Add(Text(open.Count==0?"No open incidents":Count(open.Count,"open incident"),17,open.Count==0?"#59dfae":SeverityColor(open.MaxBy(i=>Array.IndexOf(AlertEngine.Severities,i.Severity))!.Severity),true));
        s.Children.Add(Text(Alerting.Status,12,"#8ba0bd"));
        if(alertNotice!="")s.Children.Add(Text(alertNotice,12,"#bba3ff"));
        foreach(var i in open.Take(20))s.Children.Add(Incident(i));
        var ended=view.Incidents.Where(i=>i.End>0).ToList();
        if(ended.Count>0)
        {
            s.Children.Add(Text("Recently ended",14,null,true));
            foreach(var i in ended.Take(5))s.Children.Add(Incident(i));
            if(ended.Count>5)s.Children.Add(Table(["Started","Lasted","Severity","Rule","Host"],ended.Skip(5).Take(20).Select(i=>new[]{At(i.Start),Span(i.End-i.Start),i.Severity,i.Rule,i.Host}),"*,*,*,2*,*"));
        }
        var auto=new CheckBox{Content="Explain critical incidents automatically while AI Pulse is open",IsChecked=localService.Settings.ExplainCriticalIncidents};
        auto.IsCheckedChanged+=(_,_)=>{localService.Settings.ExplainCriticalIncidents=auto.IsChecked==true;Paths.Save(localService.Settings);};
        s.Children.Add(auto);
        s.Children.Add(Text("Explain with AI sends the incident's readings, model and agent names, events and log lines through your AI Bridge, which may use a hosted model.",11,"#8ba0bd"));
        return Card(s);
    }
    Control Incident(AlertIncident i)
    {
        var s=new StackPanel{Spacing=6};
        s.Children.Add(Text($"{i.Severity} · {i.Rule} · {i.Host}",14,i.End==0?SeverityColor(i.Severity):"#9eb1ca",true));
        s.Children.Add(Text(i.Summary+" · "+(i.End==0?$"since {At(i.Start)}, {Span(J.Now-i.Start)}":$"{At(i.Start)}, lasted {Span(i.End-i.Start)}"),12));
        foreach(var line in i.Evidence)s.Children.Add(Text("•  "+line,12,"#9eb1ca"));
        if(i.Explanation!="")
        {
            s.Children.Add(Text("Likely cause · "+i.ExplainedBy,12,"#bba3ff",true));
            s.Children.Add(new SelectableTextBlock{Text=i.Explanation,FontSize=12,Foreground=Ink(null),TextWrapping=TextWrapping.Wrap});
        }
        if(i.Held!="")s.Children.Add(Text("Not notified · "+i.Held,11,"#e8b45f"));
        foreach(var d in i.Deliveries)s.Children.Add(Text($"{d.Channel} · {(d.Kind=="Firing"?"alert":"recovery")} · {(d.Status=="Pending"?"sending":d.Status=="Retrying"?$"retrying at {At(d.NextAt)}":d.Status)}",11,d.Status.StartsWith("Failed",StringComparison.Ordinal)?"#ff647c":"#8ba0bd"));
        if(explainErrors.TryGetValue(i.Id,out var error))s.Children.Add(Text(error,12,"#ff647c"));
        var actions=new WrapPanel{ItemSpacing=8,LineSpacing=8};
        if(i.HostId==RuleHost)actions.Children.Add(Named("Investigate","Investigate incident "+i.Rule,()=>InspectAt(i.Start)));
        bool busy=explaining.Contains(i.Id);
        var explain=Named(busy?"Explaining…":i.Explanation==""?"Explain with AI":"Explain again","Explain incident "+i.Rule,()=>Explain(i));explain.IsEnabled=!busy;actions.Children.Add(explain);
        if(i.End==0)actions.Children.Add(Named("Mute host 1 h","Mute "+i.Host+" for one hour",()=>Change(new("window",Window:new(Guid.NewGuid().ToString("N"),"Muted from an incident",i.HostId,J.Now,J.Now+3600)),i.Host+" is muted for one hour.")));
        s.Children.Add(actions);
        return new Border{Child=s,Padding=new Thickness(12),CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(3,0,0,0),BorderBrush=Ink(i.End==0?SeverityColor(i.Severity):"#4a5a72"),Background=Paint("#152033","#f2f6fc")};
    }
    string HostLabel(string id)=>id==""?"Every host":fleet?.Hosts.FirstOrDefault(h=>h.Id==id)?.Name??(id=="local"?localService.HostName:"Removed host");
    Control RulesCard()
    {
        var view=Alerting.View;var s=new StackPanel{Spacing=10};
        s.Children.Add(Text("Rules",17,null,true));
        s.Children.Add(new WrapPanel{ItemSpacing=8,Children={Named("+ Add rule","+ Add rule",()=>EditRule(null))}});
        if(view.Rules.Count==0)s.Children.Add(Text("No rules yet. Start with a template such as GPU too hot or Host offline.",12,"#9eb1ca"));
        foreach(var rule in view.Rules)
        {
            var states=view.States.Where(x=>x.RuleId==rule.Id).ToList();
            string state=!rule.Enabled?"Off":states.Count==0?"Waiting":string.Join(", ",states.GroupBy(x=>x.Status).Select(g=>states.Count==1?g.Key:$"{string.Join(" and ",g.Take(3).Select(x=>HostLabel(x.HostId)))}: {g.Key}"));
            var to=rule.Channels.Select(id=>view.Channels.FirstOrDefault(c=>c.Id==id)?.Name).OfType<string>().ToList();if(rule.InApp)to.Insert(0,"In-app");if(rule.JsonLines)to.Add("JSONL file");
            var row=new StackPanel{Spacing=4};
            row.Children.Add(Text($"{rule.Name} · {rule.Severity} · {HostLabel(rule.Host)}",13,states.Any(x=>x.Firing)?SeverityColor(rule.Severity):null,true));
            row.Children.Add(Text(AlertRules.Describe(rule),12));
            row.Children.Add(Text($"{state} · {(to.Count==0?"Recorded only":string.Join(", ",to))}",11,"#8ba0bd"));
            row.Children.Add(new WrapPanel{ItemSpacing=8,Children={Named("Edit","Edit rule "+rule.Name,()=>EditRule(rule)),Named(rule.Enabled?"Turn off":"Turn on",(rule.Enabled?"Turn off rule ":"Turn on rule ")+rule.Name,()=>Change(new("rule",Rule:rule with{Enabled=!rule.Enabled}))),Named("Remove","Remove rule "+rule.Name,()=>Change(new("rule-delete",rule.Id),"Removed "+rule.Name+"."))}});
            s.Children.Add(row);
        }
        return Card(s);
    }
    Control ChannelsCard()
    {
        var view=Alerting.View;var s=new StackPanel{Spacing=10};
        s.Children.Add(Text("Notification channels",17,null,true));
        s.Children.Add(new WrapPanel{ItemSpacing=8,Children={Named("+ Add channel","+ Add channel",()=>EditChannel(null))}});
        if(view.Channels.Count==0)s.Children.Add(Text("Send alerts by email, Discord, Telegram or a webhook. In-app messages need no channel.",12,"#9eb1ca"));
        foreach(var c in view.Channels)
            s.Children.Add(new WrapPanel{ItemSpacing=8,Children={Text(c.Name+" · "+c.Type,13),Named("Send test","Send test to "+c.Name,()=>{alertNotice="Sending a test to "+c.Name+"…";RenderBody();Change(new("test",c.Id));}),Named("Edit","Edit channel "+c.Name,()=>EditChannel(c)),Named("Remove","Remove channel "+c.Name,()=>Change(new("channel-delete",c.Id),"Removed "+c.Name+" and its stored secret."))}});
        return Card(s);
    }
    Control WindowsCard()
    {
        var view=Alerting.View;var s=new StackPanel{Spacing=10};long now=J.Now;
        s.Children.Add(Text("Maintenance windows",17,null,true));
        s.Children.Add(Text("Incidents are still recorded. If one is still open when the window ends, its notification goes out then.",12,"#9eb1ca"));
        s.Children.Add(new WrapPanel{ItemSpacing=8,Children={Named("+ Add window","+ Add window",()=>EditWindow(null))}});
        foreach(var w in view.Windows)
            s.Children.Add(new WrapPanel{ItemSpacing=8,Children={Text($"{w.Name} · {HostLabel(w.Host)} · {AlertRules.Describe(w)}{(AlertRules.Covers(w,now)?" · Active now":w.Days==0&&w.End<=now?" · Ended":"")}",13,AlertRules.Covers(w,now)?"#e8b45f":null),Named("Edit","Edit window "+w.Name,()=>EditWindow(w)),Named("Remove","Remove window "+w.Name,()=>Change(new("window-delete",w.Id),"Removed "+w.Name+"."))}});
        return Card(s);
    }

    internal static readonly (string Name,string Severity,AlertCondition[][] Groups)[] RuleTemplates=
    [
        ("GPU too hot","Critical",[[new("gpu.temperature","Above",90,120)]]),
        ("GPU busy and hot, or memory nearly full","Warning",[[new("gpu.load","Above",95,300),new("gpu.temperature","Above",85,60)],[new("ram.load","Above",95,60)]]),
        ("Host offline","Critical",[[new(AlertEngine.HeartbeatMetric,"Missing",0,60)]]),
        ("A program crashed","Warning",[[new(AlertEngine.CrashesMetric,"Above",0,0)]]),
        ("Many errors","Warning",[[new(AlertEngine.ErrorsMetric,"Above",20,0)]]),
    ];
    (string Id,string Label)[] MetricChoices(IEnumerable<string> used)
    {
        var known=new List<(string,string)>{(AlertEngine.HeartbeatMetric,"Host contact"),(AlertEngine.CrashesMetric,"Crashes in 5 minutes"),(AlertEngine.ErrorsMetric,"Error log lines in 5 minutes")};
        string[] first=["gpu.load","gpu.temperature","gpu.local","gpu.shared","cpu.load","cpu.temperature","ram.load","ram.used"];
        var readings=service.Readings.DistinctBy(r=>r.Id).OrderBy(r=>Array.IndexOf(first,r.Id) is var n and >=0?n:100).ThenBy(r=>r.Name,StringComparer.CurrentCultureIgnoreCase);
        known.AddRange(readings.Select(r=>(r.Id,$"{r.Name}{(r.Unit==""?"":$" ({r.Unit})")} · {r.Id}")));
        known.AddRange(first.Concat(used).Distinct().Where(id=>!known.Any(k=>k.Item1==id)).Select(id=>(id,id)));
        return known.ToArray();
    }
    /// <summary>The error and Save stay visible while a long form scrolls.</summary>
    Window Editor(string title,double width,Control content,TextBlock error,Button save)
    {
        var footer=new StackPanel{Spacing=8,Margin=new Thickness(20,10,20,18),Children={error,save}};DockPanel.SetDock(footer,Dock.Bottom);
        return new(){Title=title,Width=width,MaxHeight=860,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Canvas,Foreground=Ink(null),RequestedThemeVariant=RequestedThemeVariant,
        Content=new DockPanel{Children={footer,new ScrollViewer{Content=new Border{Padding=new Thickness(20,20,20,4),Child=content}}}}};
    }
    static T Label<T>(T control,string name) where T:Control{Avalonia.Automation.AutomationProperties.SetName(control,name);return control;}
    ComboBox HostChoice(string selected,out string[] ids)
    {
        var hosts=fleet==null?[("local",localService.HostName)]:fleet.Hosts.Where(h=>h.Status!="Revoked").Select(h=>(h.Id,h.Name)).ToArray();
        ids=[..hosts.Select(h=>h.Item1),""];
        return Label(Choices([..hosts.Select(h=>h.Item2),"Every host"],Array.IndexOf(ids,selected)),"Host");
    }

    async void EditRule(AlertDefinition? existing)
    {
        var start=existing??new AlertDefinition{Id=Guid.NewGuid().ToString("N"),Host=RuleHost,Groups=[[new("gpu.load","Above",90,60)]]};
        var metrics=MetricChoices(start.Groups.SelectMany(g=>g).Select(c=>c.Metric));
        var name=Label(new TextBox{Text=start.Name,PlaceholderText="Name, for example GPU too hot",MaxLength=120},"Rule name");
        var severity=Label(Choices(AlertEngine.Severities,Array.IndexOf(AlertEngine.Severities,start.Severity)),"Severity");
        var host=HostChoice(start.Host,out var hostIds);
        var groups=new StackPanel{Spacing=10};var summary=Text("",13,"#bba3ff");var result=Text("",12);
        // Each editor row, by group, in the order shown.
        var rows=new List<List<(ComboBox Metric,ComboBox Operator,TextBox Threshold,TextBox Seconds)>>();
        List<List<AlertCondition>> Read()=>rows.Select(g=>g.Select(r=>new AlertCondition(metrics[Math.Max(0,r.Metric.SelectedIndex)].Id,AlertEngine.Operators[Math.Max(0,r.Operator.SelectedIndex)],
            r.Operator.SelectedIndex==2?0:double.TryParse(r.Threshold.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out double t)?t:double.NaN,int.TryParse(r.Seconds.Text,out int seconds)?seconds:-1)).ToList()).ToList();
        void Preview(){try{var read=Read();summary.Text=read.SelectMany(g=>g).Any(c=>!double.IsFinite(c.Threshold)||c.Seconds<0)?"Enter a number and whole seconds in every condition.":"Alert when "+AlertRules.Describe(start with{Groups=read})+".";}catch(ArgumentException){}}
        void Build(List<List<AlertCondition>> from)
        {
            groups.Children.Clear();rows.Clear();
            for(int g=0;g<from.Count;g++)
            {
                int group=g;var box=new StackPanel{Spacing=8};rows.Add([]);
                box.Children.Add(Text(from.Count==1?"All of these are true":$"Group {g+1} · all of these are true",12,"#9eb1ca",true));
                for(int c=0;c<from[g].Count;c++)
                {
                    int index=c;var condition=from[g][c];string where=$"group {g+1} condition {c+1}";
                    if(c>0)box.Children.Add(Text("AND",11,"#40d5ed",true));
                    var metric=Label(Choices(metrics.Select(m=>m.Label).ToArray(),Array.FindIndex(metrics,m=>m.Id==condition.Metric)),"Metric, "+where);
                    var op=Label(Choices(["is above","is below","is missing"],Array.IndexOf(AlertEngine.Operators,condition.Operator)),"Comparison, "+where);
                    var threshold=Label(new TextBox{Text=double.IsFinite(condition.Threshold)?condition.Threshold.ToString(CultureInfo.CurrentCulture):""},"Threshold, "+where);
                    var seconds=Label(new TextBox{Text=condition.Seconds<0?"":condition.Seconds.ToString()},"Seconds, "+where);
                    threshold.IsVisible=op.SelectedIndex!=2;
                    metric.SelectionChanged+=(_,_)=>Preview();op.SelectionChanged+=(_,_)=>{threshold.IsVisible=op.SelectedIndex!=2;Preview();};threshold.TextChanged+=(_,_)=>Preview();seconds.TextChanged+=(_,_)=>Preview();
                    var drop=Named("Remove","Remove "+where,()=>{var next=Read();next[group].RemoveAt(index);if(next[group].Count==0)next.RemoveAt(group);Build(next);});drop.IsEnabled=from.Sum(x=>x.Count)>1;
                    var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("*,110,90,Auto,80,Auto,Auto"),ColumnSpacing=8};
                    Control[] cells=[metric,op,threshold,Text("for",12),seconds,Text("s",12),drop];
                    for(int n=0;n<cells.Length;n++){Grid.SetColumn(cells[n],n);grid.Children.Add(cells[n]);}
                    box.Children.Add(grid);rows[g].Add((metric,op,threshold,seconds));
                }
                box.Children.Add(Named("+ AND condition",$"Add AND condition to group {g+1}",()=>{var next=Read();next[group].Add(new("gpu.temperature","Above",85,60));Build(next);}));
                if(g>0)groups.Children.Add(Text("OR",13,"#e8b45f",true));
                groups.Children.Add(new Border{Child=box,Padding=new Thickness(12),CornerRadius=new CornerRadius(8),BorderBrush=Line,BorderThickness=new Thickness(1),Background=Panel});
            }
            groups.Children.Add(Named("+ OR group","Add OR group",()=>{var next=Read();next.Add([new("ram.load","Above",95,60)]);Build(next);}));
            Preview();
        }
        Build(start.Groups);
        var template=Label(Choices(["Choose a template…",..RuleTemplates.Select(t=>t.Name)]),"Template");
        template.SelectionChanged+=(_,_)=>{if(template.SelectedIndex<1)return;var t=RuleTemplates[template.SelectedIndex-1];name.Text=t.Name;severity.SelectedIndex=Array.IndexOf(AlertEngine.Severities,t.Severity);Build(t.Groups.Select(g=>g.ToList()).ToList());};
        var clear=Label(new TextBox{Text=start.ClearSeconds.ToString()},"Clear seconds");var cooldown=Label(new TextBox{Text=(start.CooldownSeconds/60.0).ToString("0.##",CultureInfo.CurrentCulture)},"Cooldown minutes");
        var recovery=new CheckBox{Content="Notify when it recovers",IsChecked=start.NotifyRecovery};var inApp=new CheckBox{Content="In-app message",IsChecked=start.InApp};var json=new CheckBox{Content="JSONL file",IsChecked=start.JsonLines};
        var channels=Alerting.View.Channels.Select(c=>(c.Id,Box:new CheckBox{Content=c.Name+" · "+c.Type,IsChecked=start.Channels.Contains(c.Id)})).ToList();
        var send=new WrapPanel{ItemSpacing=14};send.Children.Add(inApp);send.Children.Add(json);foreach(var c in channels)send.Children.Add(c.Box);
        var save=Btn("Save rule");var error=Text("",12,"#ff647c");var replayStore=service.Store;
        AlertDefinition Draft()=>start with{Name=name.Text??"",Severity=AlertEngine.Severities[Math.Max(0,severity.SelectedIndex)],Host=hostIds[Math.Max(0,host.SelectedIndex)],Groups=Read(),
            ClearSeconds=int.TryParse(clear.Text,out int s)?s:-1,CooldownSeconds=double.TryParse(cooldown.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out double m)&&m is >=0 and <=10080?(int)(m*60):-1,
            NotifyRecovery=recovery.IsChecked==true,InApp=inApp.IsChecked==true,JsonLines=json.IsChecked==true,Channels=channels.Where(c=>c.Box.IsChecked==true).Select(c=>c.Id).ToList()};
        var replay=Btn("Try on the last 24 hours");
        replay.Click+=async(_,_)=>{
            replay.IsEnabled=false;result.Text="Replaying…";
            try{var draft=AlertRules.Validate(Draft() with{Name="Draft"},Alerting.View.Channels);long now=J.Now;var (fired,minutes)=await Task.Run(()=>AlertRules.Replay(draft,replayStore,now-86400,now));result.Text=minutes==0?$"{service.HostName} has no readings of these metrics in the last 24 hours.":$"Would have fired {fired} time{(fired==1?"":"s")} on {service.HostName} in {minutes/60.0:0.#} recorded hours.";}
            catch(InvalidDataException e){result.Text=e.Message;}
            finally{replay.IsEnabled=true;}
        };
        var top=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*"),ColumnSpacing=12};top.Children.Add(new StackPanel{Spacing=5,Children={Text("Severity",12,"#9eb1ca"),severity}});var where2=new StackPanel{Spacing=5,Children={Text("Host",12,"#9eb1ca"),host}};Grid.SetColumn(where2,1);top.Children.Add(where2);
        var timing=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*"),ColumnSpacing=12};timing.Children.Add(new StackPanel{Spacing=5,Children={Text("Must be clear for (seconds)",12,"#9eb1ca"),clear}});var cool=new StackPanel{Spacing=5,Children={Text("Cooldown between notifications (minutes)",12,"#9eb1ca"),cooldown}};Grid.SetColumn(cool,1);timing.Children.Add(cool);
        var content=new StackPanel{Spacing=12};
        if(existing==null)content.Children.Add(template);
        foreach(Control c in new Control[]{name,top,groups,summary,new WrapPanel{ItemSpacing=10,Children={replay,result}},timing,Text("Notify by",12,"#9eb1ca"),send,recovery})content.Children.Add(c);
        var dialog=Editor("Alert rule",760,content,error,save);
        save.Click+=async(_,_)=>{
            save.IsEnabled=false;error.Text="";
            try{var rule=Draft();await Alerting.Apply(new("rule",Rule:AlertRules.Validate(rule,Alerting.View.Channels)));alertNotice="Saved "+rule.Name+".";dialog.Close();if(page=="Alerts")RenderBody();}
            catch(InvalidDataException e){error.Text=e.Message;save.IsEnabled=true;}
        };
        await dialog.ShowDialog(this);
    }

    async void EditChannel(AlertChannel? existing)
    {
        var start=existing??new AlertChannel(Guid.NewGuid().ToString("N"),"","Discord",[]);
        string Old(string key,string fallback="")=>start.Options.GetValueOrDefault(key)??fallback;
        var type=Label(Choices(AlertSender.Types,Array.IndexOf(AlertSender.Types,start.Type)),"Channel type");type.IsEnabled=existing==null;
        var name=Label(new TextBox{Text=start.Name,PlaceholderText="Name, for example Phone",MaxLength=120},"Channel name");
        var fields=new StackPanel{Spacing=8};var boxes=new Dictionary<string,TextBox>();TextBox secret=new();
        void Build()
        {
            fields.Children.Clear();boxes.Clear();string kind=AlertSender.Types[type.SelectedIndex];
            void Field(string key,string label,string fallback=""){fields.Children.Add(Text(label,12,"#9eb1ca"));boxes[key]=Label(new TextBox{Text=Old(key,fallback)},label);fields.Children.Add(boxes[key]);}
            if(kind=="Email"){Field("host","Mail server");Field("port","Port (STARTTLS)","587");Field("user","User name, if it needs one");Field("from","From");Field("to","To, separated by commas");}
            if(kind=="Telegram")Field("chat","Chat id");
            string label=AlertSender.SecretLabel(kind);fields.Children.Add(Text(char.ToUpperInvariant(label[0])+label[1..]+(existing?.HasSecret==true?" · set. Leave empty to keep it":""),12,"#9eb1ca"));
            secret=Label(new TextBox{PasswordChar='•'},label);fields.Children.Add(secret);
            fields.Children.Add(Text(kind switch{"Email"=>"Gmail needs an app password, not your normal one.","Telegram"=>"Create a bot with @BotFather, then send it one message.","Discord"=>"Discord: Channel settings, Integrations, Webhooks, Copy webhook URL.",_=>"Receives JSON over HTTPS."}+(Alerting.OnHub==true?" Stored in Credential Manager on the Hub computer.":" Stored in Credential Manager on this computer."),11,"#8ba0bd"));
        }
        type.SelectionChanged+=(_,_)=>Build();Build();
        var save=Btn("Save channel");var error=Text("",12,"#ff647c");
        var dialog=Editor("Notification channel",480,new StackPanel{Spacing=10,Children={type,name,fields,Text("Messages include the host name, rule and up to six findings about models and agents.",11,"#8ba0bd")}},error,save);
        save.Click+=async(_,_)=>{
            save.IsEnabled=false;error.Text="";
            try{var channel=new AlertChannel(start.Id,name.Text??"",AlertSender.Types[type.SelectedIndex],boxes.ToDictionary(b=>b.Key,b=>b.Value.Text??""));string? value=string.IsNullOrWhiteSpace(secret.Text)?null:secret.Text.Trim();AlertSender.Validate(channel,value);await Alerting.Apply(new("channel",Channel:channel,Secret:value));alertNotice="Saved "+channel.Name+". Send a test to check it.";dialog.Close();if(page=="Alerts")RenderBody();}
            catch(InvalidDataException e){error.Text=e.Message;save.IsEnabled=true;}
        };
        await dialog.ShowDialog(this);
    }

    async void EditWindow(SilenceWindow? existing)
    {
        const string format="yyyy-MM-dd HH:mm";var now=DateTimeOffset.Now;
        var start=existing??new SilenceWindow(Guid.NewGuid().ToString("N"),"",RuleHost,now.ToUnixTimeSeconds(),now.ToUnixTimeSeconds()+7200);
        var name=Label(new TextBox{Text=start.Name,PlaceholderText="Name, for example Nightly training",MaxLength=120},"Window name");
        var host=HostChoice(start.Host,out var ids);
        var kind=Label(Choices(["Once","Every week"],start.Days==0?0:1),"Repeat");
        var from=Label(new TextBox{Text=(start.Days==0?DateTimeOffset.FromUnixTimeSeconds(start.Start).ToLocalTime():now).ToString(format,CultureInfo.InvariantCulture)},"Start");
        var time=Label(new TextBox{Text=start.Days==0?"22:00":$"{start.StartMinute/60:00}:{start.StartMinute%60:00}"},"Start time");
        var length=Label(new TextBox{Text=(start.Days==0?(start.End-start.Start)/60:start.Minutes).ToString()},"Length in minutes");
        var days=new[]{"Sun","Mon","Tue","Wed","Thu","Fri","Sat"}.Select((d,i)=>new CheckBox{Content=d,IsChecked=start.Days==0||(start.Days>>i&1)==1}).ToArray();
        var daysRow=new WrapPanel{ItemSpacing=10};foreach(var d in days)daysRow.Children.Add(d);
        var once=new StackPanel{Spacing=5,Children={Text("Start (year-month-day hour:minute)",12,"#9eb1ca"),from}};var weekly=new StackPanel{Spacing=5,Children={daysRow,Text("Start time",12,"#9eb1ca"),time}};
        void Show(){once.IsVisible=kind.SelectedIndex==0;weekly.IsVisible=!once.IsVisible;}
        kind.SelectionChanged+=(_,_)=>Show();Show();
        var save=Btn("Save window");var error=Text("",12,"#ff647c");
        var dialog=Editor("Maintenance window",460,new StackPanel{Spacing=10,Children={name,host,kind,once,weekly,Text("Length in minutes",12,"#9eb1ca"),length}},error,save);
        save.Click+=async(_,_)=>{
            save.IsEnabled=false;error.Text="";
            try
            {
                if(!int.TryParse(length.Text,out int minutes)||minutes<1)throw new InvalidDataException("Enter the length in whole minutes.");
                SilenceWindow window;
                if(kind.SelectedIndex==0)
                {
                    if(!DateTime.TryParseExact(from.Text?.Trim(),format,CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var at))throw new InvalidDataException("Enter the start as 2026-12-31 22:00.");
                    long begin=new DateTimeOffset(at).ToUnixTimeSeconds();window=new(start.Id,name.Text??"",ids[Math.Max(0,host.SelectedIndex)],begin,begin+minutes*60L);
                }
                else
                {
                    if(!TimeOnly.TryParseExact(time.Text?.Trim(),"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var at))throw new InvalidDataException("Enter the start time as 22:00.");
                    int mask=days.Select((d,i)=>d.IsChecked==true?1<<i:0).Sum();if(mask==0)throw new InvalidDataException("Choose at least one day.");
                    window=new(start.Id,name.Text??"",ids[Math.Max(0,host.SelectedIndex)],0,0,mask,at.Hour*60+at.Minute,minutes,TimeZoneInfo.Local.Id);
                }
                window=AlertRules.Validate(window);await Alerting.Apply(new("window",Window:window));alertNotice="Saved "+window.Name+".";dialog.Close();if(page=="Alerts")RenderBody();
            }
            catch(InvalidDataException e){error.Text=e.Message;save.IsEnabled=true;}
        };
        await dialog.ShowDialog(this);
    }
}
