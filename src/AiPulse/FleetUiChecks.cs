using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using System.Text.Json;
using System.Net;

namespace AiPulse;

public sealed partial class MainWindow
{
    async Task RunFleetUiChecks(List<string> results)
    {
        void Check(bool value,string name){if(!value)throw new InvalidOperationException(name);results.Add("PASS: "+name);}
        string root=Path.Combine(Paths.Root,"fleet-ui");Directory.CreateDirectory(root);var connection=FleetFiles.InitializeHub(root);
        using var socket=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);socket.Start();int port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();
        var config=FleetFiles.Read<HubConfig>(Path.Combine(root,"hub.json"));config.Port=port;config.ListenAddress="127.0.0.1";FleetFiles.Write(Path.Combine(root,"hub.json"),config);connection.Url="https://localhost:"+port;
        using var hub=new FleetHub(root);using var stop=new CancellationTokenSource();var task=hub.Run(stop.Token);
        try
        {
            long now=J.Now;
            var a=hub.Enroll(new(hub.Pair().Code,Guid.NewGuid().ToString("N"),"Minisforum · fixture","Private LAN"));var b=hub.Enroll(new(hub.Pair().Code,Guid.NewGuid().ToString("N"),"Ubuntu node · fixture","VPN"));
            foreach(var pair in new[]{(a,31.0,11L),(b,74.0,63L)})
            {
                var host=hub.AuthenticateHost(pair.Item1.Token)!;
                var snapshot=new HostSnapshot{Name=host.Name,Platform=pair.Item1==a?"Windows":"Ubuntu",LogicalProcessors=4,SampledAt=now,Cpu="Fixture CPU",Gpu="Fixture GPU",ReadAgentUsage=true,ProcessSampleTime=DateTime.UtcNow,
                    Readings=[new("cpu.load","CPU","Fixture CPU","%",pair.Item2,"UI fixture"),new("ram.used","RAM","RAM","GiB",8,"UI fixture"),new("ram.total","Total","RAM","GiB",32,"UI fixture"),
                        new("ram.available","Available","RAM","GiB",24,"UI fixture"),new("gpu.load","GPU","GPU","%",82,"UI fixture"),
                        new("cpu.temperature","CPU","CPU","°C",55,"UI fixture"),new("gpu.temperature","GPU","GPU","°C",61,"UI fixture"),
                        new("gpu.local","GPU memory","GPU","GiB",5,"UI fixture"),new("gpu.local.total","Capacity","GPU","GiB",8,"UI fixture")],
                    ActiveRequests=new(){["fixture-model"]=2},Models=[new("This PC","fixture-model","Loaded",4,4,"Q4",4096,"")],ModelStatus=new(){[host.Name]="Connected"},
                    AgentApps=[new("Codex",[new(123,0,"codex",1,12,300)])]};hub.Live(host,snapshot);
                var events=new List<SyncEvent>{new(1,"sample",JsonSerializer.Serialize(new SamplePayload(now,snapshot.Readings))),new(2,"usage",JsonSerializer.Serialize(new Usage("identical-request","Ollama","fixture-model","identical-session",now,pair.Item3,2,0,0,0,null,null,"Completed"))),new(3,"session",JsonSerializer.Serialize(new SessionPayload("identical-session","Ollama","fixture-model","Working",now)))};
                for(int i=1;i<=60;i++)
                {
                    var readings=snapshot.Readings.Select(r=>r.Id switch{
                        "cpu.load"=>r with{Value=pair.Item2+9*Math.Sin(i*.6)},
                        "gpu.load"=>r with{Value=69+13*Math.Cos(i*.33)+5*Math.Sin(i*2)},
                        "ram.used"=>r with{Value=8+1.3*Math.Sin(i*.15)},_=>r}).ToList();
                    events.Add(new(3+i,"sample",JsonSerializer.Serialize(new SamplePayload(now-i*60,readings))));
                }
                hub.Ingest(host,new(host.InstallationId,events));
            }
            fleet=new(connection){SelectedHost=b.HostId};fleet.Start();
            for(int i=0;i<100&&(fleet.SelectedMonitor?.Store.Totals(now-1).Input!=63||fleet.SelectedMonitor?.RemoteSnapshot?.Name!="Ubuntu node · fixture");i++)await Task.Delay(100);
            localService.Settings.Compact=false;page="Overview";layoutPage=null;ApplyWindowLayout();RenderBody();await Task.Delay(200);
            var selector=this.GetVisualDescendants().OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)=="Select monitored host");
            Check(selector.ItemCount==3&&selector.SelectedIndex==2,"Fleet host dropdown includes All hosts and both paired hosts");
            Refresh();
            Check(footer.Text?.Contains("Ubuntu node · fixture · Ubuntu")==true&&service.LogicalProcessors==4,"Selected host supplies its own name, OS and CPU capacity instead of the dashboard machine");
            Check(service.Store.Totals(now-1).Input==63&&service.Ollama.Active.Values.Sum()==2&&ModelHost(service.Ollama.Models.Single())=="Ubuntu node · fixture"&&service.Ollama.Models.Count==1&&service.AgentApps.Single().MemoryMiB==300,"Selected-host model, token and process-resource sections share one host scope");
            var plot=this.GetVisualDescendants().OfType<MetricHistoryPlot>().First(p=>p.Id=="overview:utilization");
            var liveChart=plot.GetVisualDescendants().OfType<TrendChart>().Single();
            for(int i=0;i<100&&!liveChart.Series.Any(s=>s.Points.Count>0);i++)await Task.Delay(50);
            Check(liveChart.Series.Any(s=>s.Points.Count>0),"Selected host chart has recorded data before hover");
            var hovered=(Control)scroller!.Content!;
            ((IPseudoClasses)hovered.Classes).Set(":pointerover",true);
            for(int i=0;i<3;i++)
            {
                Refresh();
                Check(liveChart.IsAttachedToVisualTree()&&liveChart.Series.Any(s=>s.Points.Count>0),
                    "Dashboard refresh retains the populated chart while the pointer is over the page");
            }
            ((IPseudoClasses)hovered.Classes).Set(":pointerover",false);
            await Task.Delay(250);
            UpdateLayout();
            Check(this.GetVisualDescendants().OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)=="Select monitored host").GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text is "●  Live" or "●  Stale" or "●  Offline"),"Selected host has a visible status badge");
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96))){bitmap.Render(this);bitmap.Save(Path.Combine(Paths.Root,"fleet-selected-host.png"));}
            // Keep the fixture live even when the chart checks take longer than the freshness window.
            bool initialLight=LightTheme;
            TogglePalette(false);await Task.Delay(250);
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96)))
            {
                bitmap.Render(this);
                bitmap.Save(Path.Combine(Paths.Root,initialLight?"fleet-dark.png":"fleet-light.png"));
            }
            TogglePalette(false);await Task.Delay(250);
            var firstHost=hub.AuthenticateHost(a.Token)!;
            hub.Live(firstHost,firstHost.Snapshot! with { SampledAt=J.Now });
            selector=this.GetVisualDescendants().OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)=="Select monitored host");
            selector.SelectedIndex=1;for(int i=0;i<100&&(fleet.SelectedMonitor?.Store.Totals(now-1).Input!=11||fleet.SelectedMonitor?.Value("cpu.load")!=31);i++)await Task.Delay(100);RenderBody();
            Check(service.Store.Totals(now-1).Input==11&&service.Value("cpu.load")==31,"Switching hosts replaces the complete data scope without mixing identical record names");
            localService.Settings.Compact=true;localService.Settings.CompactVertical=true;ApplyWindowLayout();RenderBody();await Task.Delay(100);
            Check(this.GetVisualDescendants().OfType<QuotaRing>().Count()==6,"Fleet compact keeps desktop ChatGPT and Claude meters");
            Check(Height==309+CompactQuotaRowHeight&&header.Bounds.Height==62&&this.GetVisualDescendants().OfType<ComboBox>().Any(c=>AutomationProperties.GetName(c)=="Select monitored host"),"Compact fleet mode retains the host dropdown with a bounded additional row");
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96))){bitmap.Render(this);bitmap.Save(Path.Combine(Paths.Root,"fleet-compact.png"));}
            localService.Settings.Compact=false;page="Token";layoutPage=null;ApplyWindowLayout();RenderBody();await Task.Delay(150);
            Check(this.GetVisualDescendants().OfType<QuotaRing>().Count()==6&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Subscription usage · this PC"),"Selected fleet host keeps local subscription meters on Token");
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96))){bitmap.Render(this);bitmap.Save(Path.Combine(Paths.Root,"fleet-token.png"));}
            page="Overview";fleet.SelectedHost="";ApplyWindowLayout();layoutPage=null;RenderBody();await Task.Delay(150);
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="All hosts")&&this.GetVisualDescendants().OfType<Button>().Count(b=>b.Content?.ToString()?.StartsWith("Monitor ")==true)==2,"All hosts shows fleet status and a drill-down for each host");
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96))){bitmap.Render(this);bitmap.Save(Path.Combine(Paths.Root,"fleet-all-hosts.png"));}
            string saved=Path.Combine(root,"ui-connection.json");FleetFiles.Write(saved,connection);localService.Settings.FleetConnectionFile=saved;hub.Maintain();page="Settings";layoutPage=null;RenderBody();
            NumericUpDown? HubNumber(string name)=>this.GetVisualDescendants().OfType<NumericUpDown>().FirstOrDefault(c=>AutomationProperties.GetName(c)=="Hub "+name);
            for(int i=0;i<100&&(HubNumber("daily copies")==null||hubBackupBusy);i++)await Task.Delay(100);
            Check(HubNumber("daily copies")?.Value==3&&HubNumber("weekly copies")?.Value==4&&HubNumber("limit per computer · gb")?.Value==4&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.StartsWith("Ubuntu node · fixture · ")==true&&t.Text.Contains("1 copy")),"Settings shows the Hub's backups and their limits");
            HubNumber("daily copies")!.Value=5;this.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Save Hub backup settings")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            for(int i=0;i<100&&(hubBackupBusy||hub.Backups().DailyCopies!=5);i++)await Task.Delay(100);Check(hub.Backups().DailyCopies==5&&hubBackupNotice=="Hub backup settings saved.","Saving changes the Hub");
            string secondFolder=Path.Combine(Paths.Root,"second-copy");Directory.CreateDirectory(secondFolder);localService.Settings.HubCopyFolder=secondFolder;for(int i=0;i<100&&!fleet.Hosts.All(h=>h.LastBackup>0);i++)await Task.Delay(100);nextHubCopy=0;CheckHubCopy(J.Now);if(hubCopy!=null)await hubCopy;
            Check(Directory.GetFiles(secondFolder,"*.db.gz",SearchOption.AllDirectories).Length==2&&localService.Settings.HubCopyError==null,"A new Hub backup is copied to the second folder by itself");
            Check(this.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Save and copy now")).IsEnabled,"The copy button is ready again when a copy is done");
            nextHubCopy=0;hubCopy=null;CheckHubCopy(J.Now);Check(hubCopy==null,"A backup that was already copied is left alone");
            await Task.Delay(200);var backupsTitle=this.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text=="Hub backups");backupsTitle.BringIntoView(new Rect(0,0,10,620));await Task.Delay(300);
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96))){bitmap.Render(this);bitmap.Save(Path.Combine(Paths.Root,"hub-backups.png"));}
            localService.Settings.HubCopyFolder=null;localService.Settings.LastHubCopy=null;localService.Settings.FleetConnectionFile=null;Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Central dashboard & Host Agents"),"Fleet setup provides hub, network profile, pairing and boot-agent installation controls");
        }
        finally{fleet?.Dispose();fleet=null;stop.Cancel();try{await task;}catch(OperationCanceledException){}localService.Settings.Compact=false;page="Overview";layoutPage=null;ApplyWindowLayout();RenderBody();}
    }
}
