using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace AiPulse;

public sealed partial class MainWindow
{
    // Invoked only by the explicit --ui-test command in an isolated test data directory.
    async Task RunUiChecks()
    {
        var results=new List<string>();timer.Stop();
        void Check(bool condition,string name){if(!condition)throw new InvalidOperationException(name);results.Add("PASS: "+name);}
        Button ButtonNamed(string name)=>this.GetVisualDescendants().OfType<Button>().First(b=>AutomationProperties.GetName(b)==name);
        ComboBox RangeNamed(string name)=>this.GetVisualDescendants().OfType<ComboBox>().Single(b=>AutomationProperties.GetName(b)==name);
        async Task<bool> WaitFor(Func<bool> condition)
        {
            for(int i=0;i<50&&!condition();i++)await Task.Delay(100);
            return condition();
        }
        async Task SelectRange(string name,int seconds)
        {
            var picker=RangeNamed(name);
            picker.SelectedItem=picker.Items.OfType<ChartRange>().Single(r=>r.Seconds==seconds);
            await Task.Delay(200);
        }
        async Task Click(string name){ButtonNamed(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(200);for(int i=0;i<20&&localService.Settings.Compact&&Math.Abs(Height-CompactHeight())>0.1;i++)await Task.Delay(50);}
        async Task Shot(string name){await Task.Delay(250);UpdateLayout();using var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96));bitmap.Render(this);bitmap.Save(Path.Combine(Paths.Root,name+".png"));}
        async Task ShotOf(Window w,string name){await Task.Delay(250);w.UpdateLayout();using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96));bitmap.Render(w);bitmap.Save(Path.Combine(Paths.Root,name+".png"));}
        bool CompactQuotasFit()
        {
            var rings = this.GetVisualDescendants().OfType<QuotaRing>().ToArray();
            var origins = rings.Select(r => r.TranslatePoint(default, this)).ToArray();
            return rings.Length == 6 && rings.All(r => r.Bounds.Width == 36 && r.Bounds.Height == 36) &&
                origins.All(p => p is { } origin && origin.Y == origins[0]?.Y && origin.X >= 0 && origin.X + 36 <= Width) &&
                origins.Zip(origins.Skip(1)).All(pair => pair.Second!.Value.X >= pair.First!.Value.X + 36);
        }
        try
        {
            int expectedIndex=Array.IndexOf(Program.Arguments,"--expect-models");
            var readyDeadline=DateTime.UtcNow.AddSeconds(30);
            while(DateTime.UtcNow<readyDeadline&&(service.Hardware?.Inventory.Count is null or 0||expectedIndex>=0&&service.Ollama.Models.Count!=int.Parse(Program.Arguments[expectedIndex+1])))await Task.Delay(250);
            service.Settings.Compact=true;service.Settings.CompactVertical=false;modelsExpanded=false;ApplyWindowLayout();RenderBody();await Shot("compact-horizontal");
            Check(Width==560&&Height==224&&header.Bounds.Height==34,"Horizontal compact layout fits the workload rows and quota row within a bounded footprint");
            Check(CompactQuotasFit() && !this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "LAST DECODE"),
                "Horizontal compact layout keeps six quota rings in one row without Last Decode");
            Check(new[]{"GPU LOAD","GPU LOCAL GiB","RAM FREE"}.All(label=>this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==label))&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.StartsWith("HOTTEST")==true||t.Text=="GPU VR SOC"),"Compact shows resource headroom and temperature");
            Check(Background==Avalonia.Media.Brushes.Transparent&&TransparencyLevelHint.Contains(WindowTransparencyLevel.AcrylicBlur)&&WindowDecorations==WindowDecorations.None,"Compact mode requests native desktop blur with a transparent window background");
            Check(new[]{glassTint,glassSheen,glassEdge,glassInnerEdge}.All(layer=>layer.IsVisible&&!layer.IsHitTestVisible)&&TransparencyBackgroundFallback==Canvas,"Glass tint, reflections and edges preserve input routing and provide a dark compositor fallback");
            results.Add("INFO: Native compact backdrop on this desktop: "+ActualTransparencyLevel);
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="ACTIVE AGENTS")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="LOCAL TOKENS TODAY"),"Compact mode displays agent activity and calendar-day tokens");
            await Click("Toggle loaded models");Check(modelsExpanded&&Height>CompactBaseHeight,"Loaded-model dropdown opens without expanding the dashboard");await Shot("compact-models");
            if(expectedIndex>=0)
            {
                int expected=int.Parse(Program.Arguments[expectedIndex+1]);Check(service.Ollama.Models.Count==expected,"All fixture models were discovered through Ollama HTTP polling");
                foreach(var model in service.Ollama.Models)Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==model.Name),"Loaded-model row exists: "+model.Name);
                var scroll=this.GetVisualDescendants().OfType<ScrollViewer>().Single();Check(scroll.Extent.Height>scroll.Viewport.Height&&Height<=CompactBaseHeight+300,"Many models scroll inside a bounded compact dropdown");
                scroll.Offset=new Vector(0,scroll.Extent.Height);await Task.Delay(150);Refresh();await Task.Delay(150);Check(this.GetVisualDescendants().OfType<ScrollViewer>().Single().Offset.Y>0,"Loaded-model scroll position survives live refresh");
            }
            await Click("Toggle loaded models");Check(!modelsExpanded&&Height==CompactBaseHeight,"Closing loaded-model dropdown restores compact height");
            await Click("Switch compact orientation");Check(service.Settings.CompactVertical&&Width==286&&Height==333,"Vertical compact layout fits the workload rows and quota row");await Shot("compact-vertical");
            Check(CompactQuotasFit() && !this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "LAST DECODE"),
                "Vertical compact layout keeps six quota rings in one row without Last Decode");
            await Click("Expand dashboard");Check(!service.Settings.Compact&&header.Bounds.Height==52,"Expanded dashboard uses a shorter header");
            Check(Background==Canvas&&TransparencyLevelHint.SequenceEqual(new[]{WindowTransparencyLevel.None})&&!glassTint.IsVisible&&!glassEdge.IsVisible&&WindowDecorations==WindowDecorations.BorderOnly,"Expanding restores the opaque dashboard and normal window border");
            var pressedHeader=header.Content;ButtonNamed("Maximize window").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(ReferenceEquals(pressedHeader,header.Content),"Window-state changes keep the active header attached until input completes");
            await Task.Delay(200);Check(WindowState==WindowState.Maximized&&ButtonNamed("Restore window")!=null,"Expanded window maximizes and exposes Restore");
            await Click("Restore window");Check(WindowState==WindowState.Normal&&ButtonNamed("Maximize window")!=null,"Restore returns to a normal resizable window");
            await Click("Maximize window");await Click("Show compact dashboard");Check(service.Settings.Compact&&WindowState==WindowState.Normal&&!CanMaximize,"Compact mode leaves maximization and remains a small widget");
            await Click("Expand dashboard");
            await Click("Overview");await Click("Overview");Check(scroller!=null&&page=="Overview","Clicking the current navigation tab repeatedly preserves its content");
            Check(this.GetVisualDescendants().OfType<TextBlock>().First(t=>t.Text=="GPU TEMPERATURE").FontSize==15,"Overview metric headings match the other card headings");
            Check(new[]{"CPU UTILIZATION","ACTIVE AGENTS","ON-PREM TOKENS · TODAY","TOOL TOKENS · TODAY","Agent resource consumption","Monitoring health","Storage & memory pressure","Wi-Fi speed & traffic"}.All(label=>this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==label)),"Overview includes hardware, workloads, independent daily token totals, Wi-Fi and collection health");
            Check(!this.GetVisualDescendants().OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="Toggle compact theme"),"The expanded header only offers the dashboard theme");
            await Click("Show compact dashboard");await Click("Toggle compact theme");
            Check(localService.Settings.CompactLightTheme&&LightTheme,"Compact theme remains available in compact mode");
            await Click("Expand dashboard");
            Check(!LightTheme,"Compact theme leaves the dashboard theme independent");
            ToggleSwitch ThemeSwitch()=>this.GetVisualDescendants().OfType<ToggleSwitch>().Single(t=>AutomationProperties.GetName(t)=="Toggle dashboard theme");
            ThemeSwitch().IsChecked=true;await Task.Delay(200);
            Check(LightTheme&&RequestedThemeVariant==Avalonia.Styling.ThemeVariant.Light,"Dashboard header switches the dashboard palette");
            await Click("Edit layout");
            Check(!this.GetVisualDescendants().OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="Assistant")&&
                ButtonNamed("Ask Pulse")!=null,"Chat launcher replaces the Assistant navigation tab");
            Check(TryCreateWidget("Build a 2×2 widget for GPU temperature",out var added)&&added.Contains("Widget shelf")&&
                TryCreateWidget("Create a widget for an unmonitored fixture value",out var rejected)&&rejected.Contains("couldn't match")&&
                TryCreateWidget("Build a 45×2 widget for CPU usage",out var invalid)&&invalid.Contains("Choose a widget size"),
                "Chat creates only recognized telemetry widgets with bounded grid dimensions");
            var widgetPrefs=Paths.Load();
            var created=widgetPrefs.CustomMetricWidgets.Single();
            Check(created.MetricId=="gpu.temperature"&&widgetPrefs.OverviewTileSizes[created.Id]==new OverviewTileSize(2,2),
                "Custom widget and its requested size persist across settings reload");
            Check(Level(null)==null&&Level(50)=="#59dfae"&&Level(78)=="#e8b65f"&&Level(95)=="#ff7187",
                "Threshold colors distinguish normal, warning, high and unavailable");
            await Click("Ask Pulse");
            Check(chatWindow?.IsVisible==true&&chatScroll?.Content is StackPanel,"Ask Pulse opens an independent chat window");
            chatWindow!.Close();
            async Task AddTile(string name,string shelfName="Widget shelf")
            {
                var button=ButtonNamed(shelfName);
                var flyout=(Flyout)button.Flyout!;
                var shelf=(StackPanel)((ScrollViewer)flyout.Content!).Content!;
                flyout.ShowAt(button);
                await Task.Delay(100);
                shelf.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="Add "+name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                flyout.Hide();
                await Task.Delay(100);
            }
            await AddTile("Active alerts");
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Active alerts"),"Widget shelf adds optional panels");
            await Click("Remove CPU UTILIZATION");
            Check(!this.GetVisualDescendants().OfType<Control>().Any(c=>AutomationProperties.GetName(c)=="Drag CPU UTILIZATION"),"Removing a tile hides it from the grid");
            await Click("Undo");
            Check(this.GetVisualDescendants().OfType<Control>().Any(c=>AutomationProperties.GetName(c)=="Drag CPU UTILIZATION"),"Undo returns a removed tile to its prior slot");
            await Click("Remove CPU UTILIZATION");
            await AddTile("CPU UTILIZATION");
            await Click("Move CPU UTILIZATION later");
            var savedLayout=Paths.Load();
            Check(savedLayout.OverviewTileOrder.IndexOf("CPU UTILIZATION")>savedLayout.OverviewTileOrder.IndexOf("GPU UTILIZATION")&&
                !savedLayout.HiddenOverviewTiles.Contains("CPU UTILIZATION")&&savedLayout.CompactLightTheme&&savedLayout.DashboardLightTheme,
                "Reordering and both theme preferences survive reloading settings");
            await Shot("overview-widget-grid-light");
            await Click("Reset layout");await Click("Done editing");
            ThemeSwitch().IsChecked=false;await Task.Delay(200);
            await Click("Show compact dashboard");await Click("Toggle compact theme");await Click("Expand dashboard");
            Check(this.GetVisualDescendants().OfType<TrendChart>().Count()>=3&&this.GetVisualDescendants().OfType<TrendChart>().All(c=>c.WindowEnd-c.WindowStart==900),"Overview trend panels share an explicit 15-minute dated time window");
            await SelectRange("Overview chart range",3600);
            Check(this.GetVisualDescendants().OfType<TrendChart>().All(c=>c.WindowEnd-c.WindowStart==3600),"Overview time-range selection updates every trend together");
            await SelectRange("Overview chart range",90*86400);
            Check(this.GetVisualDescendants().OfType<TrendChart>().All(c=>c.WindowEnd-c.WindowStart==90*86400&&c.ExpectedIntervalSeconds==3600),"Overview charts share the 90-day range and use hourly aggregation");
            var quick=RangeNamed("CPU / GPU utilization graph range").Items.OfType<ChartRange>().Select(r=>r.Seconds);
            Check(quick.SequenceEqual(new[]{0,900,3600,21600,86400,7*86400}),"Each graph offers five quick ranges and can follow the page");
            await SelectRange("CPU / GPU utilization graph range",86400);
            var overviewCharts=this.GetVisualDescendants().OfType<TrendChart>().ToArray();
            Check(overviewCharts.Single(c=>c.Series.Any(s=>s.Name=="GPU")).WindowEnd-
                overviewCharts.Single(c=>c.Series.Any(s=>s.Name=="GPU")).WindowStart==86400&&
                overviewCharts.Count(c=>c.WindowEnd-c.WindowStart==90*86400)==overviewCharts.Length-1&&
                Paths.Load().GraphRangeOverrides["overview:utilization"]==86400,
                "A chart override saves its range without changing the other Overview charts");
            await SelectRange("CPU / GPU utilization graph range",0);
            Check(this.GetVisualDescendants().OfType<TrendChart>().All(c=>c.WindowEnd-c.WindowStart==90*86400)&&
                !Paths.Load().GraphRangeOverrides.ContainsKey("overview:utilization"),"Page range clears a chart override and follows the page again");
            await SelectRange("Overview chart range",3600);
            await Click("Overview: open Agents");Check(page=="Agents","Overview resource drill-down opens the Agents page");await Click("Overview");
            Width=1280;Height=820;await Task.Delay(250);Refresh();await Task.Delay(150);
            await Shot("overview-expanded");
            linkedRange=true;RenderBody();await Task.Delay(200);
            var zoomEnd=J.Now-90;
            for(int minute=0;minute<10;minute++)service.Store.Sample(zoomEnd-minute*60,[
                new("gpu.load","GPU","Fixture","%",60+26*Math.Sin(minute),"fixture"),
                new("cpu.load","CPU","Fixture","%",27+7*Math.Cos(minute),"fixture"),
                new("ram.used","Memory","Fixture","GiB",33+2*minute,"fixture")]);
            localService.Store.RecordOperation(new(zoomEnd-200,"Deployment · fixture"));
            this.GetVisualDescendants().OfType<TrendChart>().First().SelectWindow!(zoomEnd-600,zoomEnd);
            await Task.Delay(300);
            Check(this.GetVisualDescendants().OfType<TrendChart>().All(c=>c.WindowStart==zoomEnd-600&&c.WindowEnd==zoomEnd&&c.Events.Any(e=>e.Title=="Deployment · fixture")),"Linked drag selection and deployment marker propagate to charts");
            Check(await WaitFor(()=>this.GetVisualDescendants().OfType<TrendChart>().Any(c=>c.Series.Any(s=>s.Points.Count>=8))),"Linked selection loads historical samples");
            await Shot("operations-linked");
            this.GetVisualDescendants().OfType<TrendChart>().First().SelectWindow!(0,0);
            ClearFilters();RenderBody();await Task.Delay(200);
            Check(focus==null&&!linkedRange,"Zoom and scope reset");
            long wifiNow=J.Now;for(int i=0;i<6;i++)service.Store.Sample(wifiNow-360+i*60,[new("nic.fixture-wifi.rx","Download","Fixture Wi-Fi","MiB/s",i+1,"UI fixture"),new("nic.fixture-wifi.tx","Upload","Fixture Wi-Fi","MiB/s",(i+1)/2.0,"UI fixture")]);
            var wifiFixture=new List<NetworkSample>{new("nic.fixture-wifi","Fixture Wi-Fi",true,true,600,1,2)};
            scroller!.Content=WifiPanel(wifiFixture,wifiNow-900,wifiNow,true);await Task.Delay(150);
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="8.39 Mbps")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>(t.Text??"").Contains("link 600 Mbps"))&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="16.78 Mbps"),"Wi-Fi shows actual upload/download rates separately from the negotiated link speed");
            Check(await WaitFor(()=>this.GetVisualDescendants().OfType<TrendChart>().SingleOrDefault() is { } wifiChart&&wifiChart.Series.Count==2&&wifiChart.Series.All(s=>s.Points.Count==6)),"Wi-Fi graph contains separately identified download/upload histories");await Shot("wifi-speed-fixture");
            scroller.Content=WifiPanel(wifiFixture,wifiNow-900,wifiNow,false);await Task.Delay(150);Check(!this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="8.39 Mbps"||t.Text=="16.78 Mbps"),"Stale Wi-Fi readings are unavailable rather than presented as current speed");
            Refresh();await Task.Delay(150);
            await Click("Collapse menu");Check(service.Settings.SidebarCollapsed&&ButtonNamed("Expand menu")!=null,"Sidebar collapses to named icon buttons");await Shot("sidebar-collapsed");
            await Click("Hardware");var search=this.GetVisualDescendants().OfType<TextBox>().Single();search.Focus();search.Text="not-a-real-sensor-xyz";await Task.Delay(150);Refresh();await Task.Delay(150);
            Check(ReferenceEquals(search,this.GetVisualDescendants().OfType<TextBox>().Single())&&search.IsFocused&&search.Text=="not-a-real-sensor-xyz","Search text and keyboard focus survive live refresh");
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="No hardware matches your search."),"Unmatched hardware search has an explicit empty state");
            search.Text="CPU";await Click("Hardware");Check(!this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Sensor access"||t.Text=="Live process activity")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="CPU UTILIZATION"),"Hardware shows live capacity and utilization while deep-sensor controls stay in Sensors");await Shot("hardware-search");
            search.Text="";Refresh();await Task.Delay(150);
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="SYSTEM MEMORY")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="GPU LOCAL MEMORY")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Total capacity"),"Hardware exposes memory capacity, GPU allocation and disk used/available columns");
            Check(service.Readings.Where(r=>r.Id.StartsWith("nic.")&&r.Id.EndsWith(".speed")&&r.Value.HasValue).All(r=>Format(r.Id).EndsWith("Mbps"))&&service.Readings.Where(r=>r.Id.StartsWith("nic.")&&r.Id.EndsWith(".rx")&&r.Value.HasValue).All(r=>Format(r.Id).EndsWith("MiB/s")),"Network readings retain link-speed and transfer-rate units");await Shot("hardware-live");
            search.Text="CPU";
            await Click("Sensors");Check(this.GetVisualDescendants().OfType<TextBox>().Single().Text=="","Sensors has an independent search field");
            await Click("Sensors");Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Sensor access")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Live process activity"),"Sensors owns live readings, permission status and process activity");
            this.GetVisualDescendants().OfType<TextBox>().Single().Text="no-sensor-xyz";await Task.Delay(150);Refresh();await Task.Delay(150);Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="No sensors match your search."),"Sensor search has an explicit empty state");
            this.GetVisualDescendants().OfType<TextBox>().Single().Text="CPU";await Shot("sensors-search");
            await Click("Hardware");Check(this.GetVisualDescendants().OfType<TextBox>().Single().Text=="CPU","Search survives tab changes");
            await Click("Agents");Check(this.GetVisualDescendants().OfType<TextBox>().Count(t=>AutomationProperties.GetName(t)=="Search Agents")==1,"Agents exposes searchable retained session metadata");
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Live app resource consumption")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Working set (sum)"),"Agents displays live app CPU, working-set memory and process counts separately from sessions");
            var resourceFixture=AgentResources.Group([new(801,0,"codex",1,2,100),new(802,801,"fixture-worker",2,3,50)]);
            expandedAgentApps.Add("Codex");scroller!.Content=AgentResourcePanel(resourceFixture,DateTime.UtcNow,0);await Task.Delay(150);
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="5.0%")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="150 MiB")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="fixture-worker"),"Agent app totals and expandable child-process detail show the measured values");await Shot("agents-resources-fixture");
            scroller.Content=AgentResourcePanel(resourceFixture,DateTime.UtcNow.AddSeconds(-20),0);await Task.Delay(150);
            Check(!this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="5.0%"||t.Text=="150 MiB"),"Stale process samples do not masquerade as current resource consumption");
            expandedAgentApps.Clear();Refresh();await Task.Delay(150);
            await Click("Expand menu");Check(!service.Settings.SidebarCollapsed,"Sidebar expands back to icon and label navigation");
            service.Store.PutUsage(new("fixture-tokens-old","Codex","fixture-older-model","",J.Now-3*86400,7,3,0,0,0,null,null,"Reported"));
            await Click("Token");
            Check(this.GetVisualDescendants().OfType<TextBlock>().Count(t=>t.Text=="No observations in this window")==2&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("Older records are available")==true),"Empty token windows explain missing observations and retained history instead of reporting measured zero");await Shot("token-empty-window");
            await Click("Show older recorded usage");Check(tokenDays==service.Settings.RetentionDays&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="fixture-older-model"||t.Text?.Contains("fixture-older-model")==true),"Older token observations can be opened directly from an empty recent window");
            await Click("Token range: Today");Check(tokenDays==0&&TokenWindowStart(J.Now)==J.DayStart(DateTimeOffset.UtcNow,TimeZoneInfo.Local)&&this.GetVisualDescendants().OfType<TextBlock>().Count(t=>t.Text=="No observations in this window")==2,"Today uses local midnight and excludes older usage");
            await Click("Token range: 1");
            service.Store.PutUsage(new("fixture-tokens-ollama","Ollama","fixture-local-model","",J.Now,1200,300,200,0,0,null,null,"Completed"));
            service.Store.PutUsage(new("fixture-tokens-codex","Codex","fixture-code-model","fixture-session",J.Now,900,200,600,0,80,null,null,"Reported"));
            service.Store.PutUsage(new("fixture-tokens-claude","Claude Code","fixture-claude-model","fixture-session-2",J.Now,700,150,300,100,25,null,null,"Reported"));
            long counterNow=J.Now;
            service.Store.ObserveCounter("fixture-vllm","vLLM counters","fixture-pod","fixture-vllm-model","output",counterNow,counterNow,48,false);
            service.Store.RecordAgentSpawn("Codex","fixture-agent",counterNow);
            RenderBody();
            await Click("Token");await Click("Token");Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="On-prem models")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Tools & other usage"),"Token separates on-prem models from tools and other usage");
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="1,500")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="1,950"),"Token displays exact independent totals for both sections");await Shot("token-split");
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="vLLM server tokens")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="48"),"Token exposes vLLM server counters separately from observed requests");
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.StartsWith("Codex · last recorded")==true)&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("Import disabled")==true),"Token page exposes last-recorded times and collection status separately from saved totals");
            var quotaNow = DateTimeOffset.UtcNow;
            var quotaFixture = Path.Combine(Paths.Root, "quota-ui-fixture");
            var fixtureEnvironment = new Dictionary<string, string>
            {
                ["AIPULSE_QUOTA_FILE"] = Path.Combine(quotaFixture, "claude-quota.json"),
                ["CLAUDE_CONFIG_DIR"] = quotaFixture,
                ["CODEX_HOME"] = quotaFixture,
            };
            var previousEnvironment = fixtureEnvironment.Keys.ToDictionary(key => key, Environment.GetEnvironmentVariable);
            localService.Settings.ReadAgentUsage = true;
            try
            {
                foreach (var (key, value) in fixtureEnvironment) Environment.SetEnvironmentVariable(key, value);
                var statusLineInput = System.Text.Json.JsonSerializer.Serialize(new
                {
                    rate_limits = new
                    {
                        five_hour = new { used_percentage = 84, resets_at = quotaNow.AddHours(2).ToUnixTimeSeconds() },
                        seven_day = new { used_percentage = 50, resets_at = quotaNow.AddDays(4).ToUnixTimeSeconds() },
                    },
                });
                var previousInput = Console.In;
                using var fixtureInput = new StringReader(statusLineInput);
                try
                {
                    Console.SetIn(fixtureInput);
                    ClaudeQuotaStatusLine.Run();
                }
                finally { Console.SetIn(previousInput); }
                nextCodexLiveRead = quotaNow.AddMinutes(5);
                await RefreshSubscriptionQuotas(DateTimeOffset.UtcNow, manual: true);
                Check(ClaudeQuotaStatusLine.LastSeen() is not null &&
                    claudeQuota.FiveHour?.UsedPercent == 84 && claudeQuota.Weekly?.UsedPercent == 50 &&
                    ClaudeQuotaReader.Status == "Current reading; no usage-endpoint call needed.",
                    "Manual refresh reads both Claude Code status-line windows and skips the usage endpoint");
            }
            finally
            {
                foreach (var (key, value) in previousEnvironment) Environment.SetEnvironmentVariable(key, value);
            }
            nextQuotaRead = quotaNow.AddMinutes(5);
            codexQuota = new(new(32, quotaNow.AddHours(1)), new(63, quotaNow.AddDays(2)), quotaNow);
            RenderBody();
            geminiApps=new(new(5,quotaNow.AddHours(3),quotaNow),new(0,quotaNow.AddDays(4),quotaNow),quotaNow);RenderBody();
            await Shot("token-subscription-quotas");
            var quotaRings = this.GetVisualDescendants().OfType<QuotaRing>().ToArray();
            Check(quotaRings.Length == 6 && quotaRings.All(r => r.TranslatePoint(new Point(0, 0), this)?.Y == quotaRings[0].TranslatePoint(new Point(0, 0), this)?.Y)
                && new[] { "68%", "37%", "16%", "50%", "95%", "100%" }.All(percent => this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == percent)),
                "Token displays the six quota meters in one row");
            var currentClaudeQuota = claudeQuota;
            var staleClaudeQuota = claudeQuota with { FiveHour = claudeQuota.FiveHour! with { ObservedAt = quotaNow.AddMinutes(-16) } };
            claudeQuota = staleClaudeQuota;
            RenderBody();
            Check(this.GetVisualDescendants().OfType<Control>().Any(c => AutomationProperties.GetName(c)?.StartsWith("Claude 5h usage unavailable.", StringComparison.Ordinal) == true) &&
                !this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "16%"),
                "Token hides the stale Claude five-hour percentage while keeping its fresh weekly reading");
            claudeQuota = currentClaudeQuota;
            localService.Settings.ReadAgentUsage = false;
            tokenDays=7;RenderBody();await Task.Delay(150);Check(tokenDays==7&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Cache write¹"),"Token supports period selection and detailed cache/reasoning columns");
            await Click("Show compact dashboard");Check(this.GetVisualDescendants().OfType<Control>().Any(c=>AutomationProperties.GetName(c)=="LOCAL TOKENS TODAY: "+J.Count(1500)),"Compact daily token value updates from stored input/output observations");
            Check(this.GetVisualDescendants().OfType<Control>().Any(c=>AutomationProperties.GetName(c)=="ACTIVE AGENTS: —"),"Disabled agent import is shown as unavailable rather than zero active agents");
            Check(this.GetVisualDescendants().OfType<Control>().Any(c=>AutomationProperties.GetName(c)=="vLLM TOKENS TODAY: 48"),"Compact shows vLLM tokens in the same local-day window");
            Check(this.GetVisualDescendants().OfType<Control>().Any(c=>AutomationProperties.GetName(c)=="AGENT SPAWNS TODAY: 1"),"Compact shows distinct observed starts independently of recent session activity");
            await Shot("compact-activity");
            localService.Settings.ReadAgentUsage = true;
            RenderBody();
            await Shot("compact-subscription-quotas");
            Check(CompactQuotasFit() && new[] { "68%", "37%", "16%", "50%", "95%", "100%" }.All(percent => this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == percent)),
                "Compact quota rings show the same remaining percentages as Token");
            localService.Settings.CompactQuotaProviders=["Gemini"];RenderBody();await Task.Delay(150);
            Check(this.GetVisualDescendants().OfType<QuotaRing>().Count()==2&&new[]{"95%","100%"}.All(label=>this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==label)),"Gemini can be selected by itself");
            localService.Settings.CompactQuotaProviders=["ChatGPT","Claude","Gemini"];
            claudeQuota = staleClaudeQuota;
            RenderBody();
            Check(this.GetVisualDescendants().OfType<Control>().Any(c => AutomationProperties.GetName(c)?.StartsWith("Claude 5h usage unavailable.", StringComparison.Ordinal) == true) &&
                !this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "16%"),
                "Compact hides the same stale Claude reading as Token");
            claudeQuota = currentClaudeQuota;
            localService.Settings.ReadAgentUsage = false;
            await Click("Expand dashboard");
            var gpuAt=J.Now/60*60-3600;
            service.Store.Sample(gpuAt,[new("gpu.load","GPU utilization","Fixture GPU","%",86,"UI fixture")]);
            service.Store.Sample(gpuAt,[new("history.fixture.power","Test board power","Fixture GPU","W",42,"UI fixture")]);
            await Click("History");Check(!this.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"365 days")),"Default 90-day history does not offer unavailable year ranges");
            Check(await WaitFor(()=>this.GetVisualDescendants().OfType<TrendChart>().FirstOrDefault() is { } gpuHistory&&gpuHistory.WindowEnd-gpuHistory.WindowStart==86400&&gpuHistory.Series.Any(s=>s.Points.Any(p=>p.Time==gpuAt&&p.Average==86))),"History opens with the last 24 hours of stored GPU utilization");
            await SelectRange("GPU utilization graph range",900);
            var shortGpuHistory=this.GetVisualDescendants().OfType<TrendChart>().First();
            Check(shortGpuHistory.WindowEnd-shortGpuHistory.WindowStart==900&&
                shortGpuHistory.Series.SelectMany(s=>s.Points).All(p=>p.Time!=gpuAt)&&
                this.GetVisualDescendants().OfType<TrendChart>().Skip(1).All(c=>c.WindowEnd-c.WindowStart==86400),
                "A History graph reads only its selected time frame while neighboring graphs follow the page");
            await SelectRange("GPU utilization graph range",0);
            const string powerGraph="Test board power · Fixture GPU";
            var overviewOrder=localService.Settings.OverviewTileOrder.ToArray();
            Check(await WaitFor(()=>historyMetrics.Any(metric=>metric.Id=="history.fixture.power")),"History graph shelf discovers retained measurements");
            await AddTile(powerGraph,"Add graph");
            Check(await WaitFor(()=>this.GetVisualDescendants().OfType<TrendChart>().Any(c=>c.Unit=="W"&&c.Series.Any(s=>s.Points.Any(p=>p.Average==42)))),
                "History shelf adds a graph from a retained sensor that is not live");
            await Click("Edit layout");
            await Click("Move GPU temperature earlier");
            var historyLayout=Paths.Load();
            Check(historyLayout.HistoryGraphOrder.IndexOf("gpu.temperature")<historyLayout.HistoryGraphOrder.IndexOf("gpu.load")&&
                historyLayout.HistoryGraphOrder.Contains("history.fixture.power")&&overviewOrder.SequenceEqual(historyLayout.OverviewTileOrder),
                "History graph selection and order persist independently of Overview");
            await Click("Remove "+powerGraph);
            Check(Paths.Load().HiddenHistoryGraphs.Contains("history.fixture.power"),"Removing a history graph saves its hidden state");
            await Click("Undo");
            Check(!Paths.Load().HiddenHistoryGraphs.Contains("history.fixture.power"),"Undo restores the removed graph");
            await Click("Done editing");
            service.Settings.RetentionDays=365;service.Store.RetentionDays=365;RenderBody();await Task.Delay(150);
            Check(RangeNamed("History chart range").Items.OfType<ChartRange>().Any(r=>r.Seconds==365*86400),"One-year retention enables the 365-day history range");
            await Shot("history-year");
            if(expectedIndex>=0)
            {
                localService.Settings.ClusterPrometheusUrl=localService.Settings.OllamaUrl;
                await Click("Cluster");
                Check(await WaitFor(()=>this.GetVisualDescendants().OfType<TrendChart>().Any(c=>c.Series.Any(s=>s.Points.Count==3))&&
                    new[]{"fixture-node","inference / fixture-pod / vllm","65 °C"}.All(expected=>this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==expected))),
                    "Cluster displays node, workload, and GPU data with dated Prometheus history");
                await Shot("cluster");
                RangeNamed("Cluster CPU graph range").SelectedIndex=0;
                Check(await WaitFor(()=>this.GetVisualDescendants().OfType<TrendChart>().Any(c=>c.WindowEnd-c.WindowStart==3600)),"Cluster reloads Prometheus history for a selected range");
                localService.Settings.ClusterPrometheusUrl="";
            }
            await Click("Disk");Check(page=="Disk"&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Disk space"),"Disk page opens from the navigation");
            Check(await WaitFor(()=>scroller!=null&&Math.Abs(scroller.Opacity-1)<0.001&&(scroller.RenderTransform is not Avalonia.Media.TranslateTransform t||Math.Abs(t.Y)<0.01)),"Page entry animation settles fully in place");
            var diskFixture=Path.Combine(Paths.Root,"disk-fixture");Directory.CreateDirectory(Path.Combine(diskFixture,"cache","huggingface","hub"));Directory.CreateDirectory(Path.Combine(diskFixture,"web","node_modules"));
            File.WriteAllBytes(Path.Combine(diskFixture,"cache","huggingface","hub","weights.bin"),new byte[3<<20]);File.WriteAllBytes(Path.Combine(diskFixture,"web","node_modules","pkg.js"),new byte[1<<20]);
            StartDiskScan(diskFixture);for(int i=0;i<100&&diskScan!=null;i++)await Task.Delay(100);await Task.Delay(150);
            Check(diskRoot?.Size==(4<<20)&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.StartsWith("Hugging Face cache")==true)&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="cache"),"Disk scan sizes folders and labels AI caches");
            Check(this.GetVisualDescendants().OfType<Button>().Count(b=>Equals(b.Content,"Delete…"))>=4,"Every scanned folder row offers delete");
            await Shot("disk");
            await Click("Drive");Check(page=="Drive"&&this.GetVisualDescendants().OfType<TextBox>().Any(t=>t.PlaceholderText?.StartsWith("Client ID")==true),"Drive page asks for an OAuth client before anything else");
            await Shot("drive-setup");
            localService.Settings.DriveClientId="test.apps.googleusercontent.com";driveAccount=null;File.WriteAllText(Path.Combine(Paths.Root,"drive-token.bin"),"x");
            driveItems=[new("d1","Datasets",true,0,["root"],default,true),new("f1","train.parquet",false,6<<20,["d1"],new DateTime(2026,5,1),true),new("f2","photo.jpg",false,1<<20,["root"],default,true),new("f3","shared.bin",false,2<<20,["someone-else"],default,false)];
            driveRoot=driveCurrent=DriveTree.Build(driveItems,"root");driveQuota=new(15L<<30,9L<<20,9L<<20,0);RenderBody();await Task.Delay(150);
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Datasets")&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==DriveTree.Elsewhere)&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="train.parquet"),"Drive tree shows folders, the outside-My-Drive bucket and largest files");
            Check(this.GetVisualDescendants().OfType<Button>().Count(b=>Equals(b.Content,"Delete…"))==3,"Drive offers delete only where Drive allows trashing");
            await Shot("drive");
            File.Delete(Path.Combine(Paths.Root,"drive-token.bin"));localService.Settings.DriveClientId="";driveAccount=null;driveRoot=driveCurrent=null;driveItems=[];driveQuota=null;
            await Click("Agents");Check(this.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Run load sweep")),"Agents page offers the model bench");
            if(expectedIndex>=0&&service.Ollama.Models.Count==12&&service.Ollama.Models.All(m=>m.Name.StartsWith("fixture-model-",StringComparison.Ordinal)))
            {
            this.GetVisualDescendants().OfType<Button>().First(b=>Equals(b.Content,"Run load sweep")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));for(int i=0;i<200&&benchWork==null&&lastSweep==null;i++)await Task.Delay(50);for(int i=0;i<300&&benchWork!=null;i++)await Task.Delay(100);
            Check(lastSweep is {Points.Count:4} sw&&sw.Points.All(p=>p.Errors==0&&p.TokensPerSecond>0),"Load sweep runs 1, 2, 4 and 8 at a time with no errors"+$" ({benchNotice}; {string.Join(" ",lastSweep?.Points.Select(p=>$"{p.Concurrency}:{p.Errors}:{p.FirstError}")??[])}; work={benchWork!=null})");
            this.GetVisualDescendants().OfType<Button>().First(b=>Equals(b.Content,"Run evals")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));for(int i=0;i<200&&benchWork==null&&lastEval==null;i++)await Task.Delay(50);for(int i=0;i<300&&benchWork!=null;i++)await Task.Delay(100);await Task.Delay(150);
            Check(lastEval is {Passed:4,Answers.Count:5}&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="date-format"),"Evals score the sample suite and list the failing case"+(benchNotice!=""?" ("+benchNotice+")":""));
            await Shot("bench");
            await Click("Models");await Shot("models");
            await Click("Alerts");
            Check(this.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"+ Add rule")),"Custom rule editor available");
            await Shot("alerts");
            // 7.0: templates, editing, reusable widgets, import, delete and undo.
            await Click("Dashboards");
            Check(DashboardFiles.Templates.All(t=>ButtonNamed("Template "+t.Name)!=null)&&ButtonNamed("Import dashboards")!=null,"The first visit offers every dashboard template and import");
            await Shot("dashboard-templates");
            var library=DashboardTiles(3600).Select(t=>t.Id).ToHashSet();
            Check(DashboardFiles.Templates.SelectMany(t=>t.Widgets).All(w=>DashboardFiles.MetricId(w.Widget)!=""||library.Contains(w.Widget)),"Every template widget exists in the library");
            foreach(var template in DashboardFiles.Templates){AddDashboard(DashboardFiles.Create(template,BoardNames));await Task.Delay(120);}
            Check(Boards.Count==9&&!Shows("Unavailable widget"),"All templates open without a missing widget");
            OpenDashboard(Boards[1].Id);await Task.Delay(300);
            Check(Shows("Latest observed model requests")&&Shows("GPU memory"),"The Ollama dashboard shows its widgets");
            var overviewBefore=localService.Settings.OverviewTileOrder.ToArray();
            await Click("Edit layout");int before=ActiveBoard!.Widgets.Count;
            await Click("Remove Models");Check(ActiveBoard!.Widgets.Count==before-1&&ActiveBoard.Widgets.All(w=>w.Widget!="models"),"A widget can be removed from a dashboard");
            await Click("Undo");Check(ActiveBoard!.Widgets.Count==before&&ActiveBoard.Widgets.Any(w=>w.Widget=="models"),"Undo restores the removed widget");
            await Click("Move GPU UTILIZATION earlier");Check(ActiveBoard!.Widgets.FindIndex(w=>w.Widget=="GPU UTILIZATION")==1,"Dashboard widgets can be reordered");
            PutDashboard(ActiveBoard with{Widgets=[..ActiveBoard.Widgets,new("chart:cpu.load",2),new("metric:cpu.load")]});RenderBody();await Click("Done editing");
            Check(Paths.Load().Dashboards[1].Widgets.Any(w=>w.Widget=="chart:cpu.load")&&localService.Settings.OverviewTileOrder.SequenceEqual(overviewBefore),"Dashboard edits are saved and leave Overview alone");
            string exported=DashboardFiles.Export([ActiveBoard!],[]);
            ImportDashboardText(exported);await Task.Delay(150);
            Check(Boards.Count==10&&ActiveBoard!.Name=="Ollama inference (2)"&&Shows("Imported 1 dashboard."),"An exported dashboard imports as a new one");
            ImportDashboardText("{}");await Task.Delay(100);Check(Boards.Count==10&&this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.StartsWith("Nothing was imported.")==true),"A wrong file changes nothing and says why");
            DeleteDashboard(ActiveBoard!);await Task.Delay(100);Check(Boards.Count==9&&ButtonNamed("Undo delete dashboard")!=null,"Deleting a dashboard offers Undo");
            await Click("Undo delete dashboard");Check(Boards.Count==10&&ActiveBoard!.Name=="Ollama inference (2)","Undo brings the dashboard back");DeleteDashboard(ActiveBoard!);
            OpenDashboard(Boards[0].Id);Height=1250;await Task.Delay(900);await Shot("dashboard-workstation");
            ThemeSwitch().IsChecked=true;await Task.Delay(500);await Shot("dashboard-workstation-light");ThemeSwitch().IsChecked=false;
            OpenDashboard(Boards[4].Id);await Task.Delay(900);await Click("Edit layout");await Shot("dashboard-edit");await Click("Done editing");
            for(int i=2;i<9;i++){OpenDashboard(Boards[i].Id);await Task.Delay(500);await Shot("dashboard-"+i);}
            Boards.Clear();OpenDashboard("");Height=820;await Task.Delay(200);await Click("Alerts");
            // 5.0: a spike with one busy model, a load just before it, a crash, a log line and a linked trace.
            long spikeAt=J.Now/60*60-1500;
            for(int i=-20;i<=20;i++)
                service.Store.Sample(spikeAt+i*60+1,[new("gpu.load","GPU","Fixture","%",i is >=0 and <4?94+i:7+Math.Abs(i%4),"fixture"),new("cpu.load","CPU","Fixture","%",i is >=0 and <4?46:12+Math.Abs(i%5),"fixture"),
                    new("ram.used","Memory","Fixture","GiB",i>=-1?46:31,"fixture"),new("gpu.temperature","GPU","Fixture","°C",i is >=0 and <6?74:49,"fixture"),
                    ..Storage.WorkloadReadings(i>=-1?[new("This PC","qwen3-coder:30b","Loaded",19,18.6,"",0,"")]:[],[new("Codex",[new(1,0,"codex",1,i is >=0 and <4?9:1,1800)])])]);
            string traceId=new('D',32);
            service.Store.PutTrace(new("ui-call","Ollama","qwen3-coder:30b","planner","run-1",(spikeAt+3)*1000,(spikeAt+205)*1000,1.2,2,190,null,48200,6100,200,"Completed"));
            service.Store.PutTrace(new("ui-root","OTLP · phoenix-web","","",traceId,(spikeAt+2)*1000,(spikeAt+9)*1000,null,null,null,null,0,0,0,"Service span",new('1',16)));
            service.Store.PutTrace(new("ui-child","OTLP · phoenix-api","","",traceId,(spikeAt+3)*1000,(spikeAt+8)*1000,null,null,null,null,0,0,0,"Service span",new('2',16),new('1',16),true));
            service.Store.RecordOperation(new(spikeAt-40,"Loaded · qwen3-coder:30b · This PC","qwen3-coder:30b"));service.Store.RecordOperation(new(spikeAt+260,"Crash · ollama.exe"));
            service.Store.PutLog(new((spikeAt+8)*1000,"ERROR","phoenix-api","Upstream model timed out after 5 s","","",traceId,new('2',16)));
            service.Store.PutLog(new((spikeAt+259)*1000,"FATAL","Windows","ollama.exe 0.9.1 crashed · module ggml.dll · exception c0000005"));
            bool Shows(string text)=>this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains(text,StringComparison.Ordinal)==true);
            await Click("Investigate");
            Check(await WaitFor(()=>investigation?.Spikes.Any(s=>s.Metric=="gpu.load")==true),"Investigate finds the GPU spike in the last hour");
            await Task.Delay(200);
            var overviewSpike=investigation!.Spikes.Single(s=>s.Metric=="gpu.load"&&s.Start==spikeAt);
            await Click($"Investigate {overviewSpike.Label} spike at {At(overviewSpike.Peak)}");
            Check(await WaitFor(()=>investigation?.Focus?.Metric=="gpu.load"&&foundLogs?.Count>=2),"Selecting a spike focuses its attribution");await Task.Delay(300);
            Check(investigation!.Workloads[0] is {Model:"qwen3-coder:30b",Agent:"planner"}&&Shows("Most likely workload: qwen3-coder:30b for planner")&&Shows("40s before it started")&&Shows("held 18.6 GiB"),"The spike names the model, agent, load and GPU memory");
            Check(await WaitFor(()=>this.GetVisualDescendants().OfType<TrendChart>().Count()==4&&this.GetVisualDescendants().OfType<TrendChart>().All(c=>c.Series.Any(s=>s.Points.Count>0)&&c.Highlight==(overviewSpike.Start,overviewSpike.End)&&c.Events.Any(e=>e.Title=="Crash · ollama.exe"))),"Four charts share the interval, spike and crash marker");
            // The documentation images need the whole page. Smaller test displays keep their own size.
            Width=1280;Height=1500;await Task.Delay(400);await Shot("investigate-spike");
            ThemeSwitch().IsChecked=true;await Task.Delay(500);await Shot("investigate-spike-light");ThemeSwitch().IsChecked=false;await Task.Delay(300);
            await Click("Open trace "+traceId);
            Check(await WaitFor(()=>traceSpans?.Count==2)&&openTrace==traceId,"A log line opens its trace");await Task.Delay(300);
            Check(Shows("phoenix-api · Service span · ERROR"),"The failed child span is visible");
            scroller!.Offset=new Vector(0,scroller.Extent.Height);await Shot("investigate-logs-trace");
            Height=820;await Task.Delay(300);
            this.GetVisualDescendants().OfType<TextBox>().Single(t=>AutomationProperties.GetName(t)=="Search Investigate").Text="upstream phoenix";
            Check(await WaitFor(()=>foundLogs is [{Entry.Source:"phoenix-api"}]),"Log search matches every word");
            this.GetVisualDescendants().OfType<TextBox>().Single(t=>AutomationProperties.GetName(t)=="Search Investigate").Text="";
            await Click("Save investigation report");
            Check(Directory.GetFiles(Path.Combine(Paths.Root,"exports"),"investigation-*.md").Any(f=>File.ReadAllText(f).Contains("qwen3-coder:30b")),"The investigation is saved as a report");
            this.GetVisualDescendants().OfType<TrendChart>().First().SelectWindow!(spikeAt-120,spikeAt+300);await Task.Delay(250);
            Check(this.GetVisualDescendants().OfType<TrendChart>().All(c=>c.WindowStart==spikeAt-120&&c.WindowEnd==spikeAt+300),"Zooming one chart moves them all");
            await Click("Return to live interval");Check(investigateWindow==null&&investigateFocus==null,"Live returns to the moving interval");
            await Click("Overview");this.GetVisualDescendants().OfType<TrendChart>().First().Inspect!(spikeAt+60);await Task.Delay(300);
            Check(page=="Investigate"&&await WaitFor(()=>investigation?.Focus!=null),"Clicking a chart point on Overview opens the investigation");
            openTrace="";InvestigateRange(0,0);await Click("Alerts");
            // 6.0: build a rule with AND and OR, fire it, and check the incident, channel, window and pop-up state.
            Check(await WaitFor(()=>Alerting.OnHub==false),"Alert rules run in the app when there is no hub");
            EditRule(null);await Task.Delay(300);
            Window Dialog(string title)=>OwnedWindows.Single(w=>w.Title==title);
            T Part<T>(Window w,string name) where T:Control=>w.GetVisualDescendants().OfType<T>().Single(c=>AutomationProperties.GetName(c)==name);
            void Press(Window w,string label)=>w.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,label)||AutomationProperties.GetName(b)==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var editor=Dialog("Alert rule");
            Part<ComboBox>(editor,"Template").SelectedIndex=2;await Task.Delay(200);
            Check(Part<TextBox>(editor,"Rule name").Text=="GPU busy and hot, or memory nearly full"&&editor.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains(" AND ")==true&&t.Text.Contains(") OR ")),"A template fills groups joined by AND and OR and explains them");
            await ShotOf(editor,"rule-builder");
            Press(editor,"Add AND condition to group 2");await Task.Delay(150);Press(editor,"Remove group 2 condition 2");await Task.Delay(150);
            Part<TextBox>(editor,"Threshold, group 2 condition 1").Text="x";Press(editor,"Save rule");await Task.Delay(150);
            Check(OwnedWindows.Contains(editor)&&editor.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.StartsWith("Choose a metric and enter a number")==true),"The builder refuses an invalid threshold and keeps the draft");
            Part<TextBox>(editor,"Threshold, group 2 condition 1").Text="0";Part<TextBox>(editor,"Seconds, group 2 condition 1").Text="0";
            editor.GetVisualDescendants().OfType<CheckBox>().Single(c=>Equals(c.Content,"JSONL file")).IsChecked=true;
            Press(editor,"Save rule");
            Check(await WaitFor(()=>!OwnedWindows.Contains(editor)&&Alerting.View.Rules is [{Groups:[{Count:2},{Count:1}]}]),"The rule is saved with both groups");
            Check(await WaitFor(()=>{nextOperations=0;CheckOperations();return Alerting.View.Incidents is [{End:0,NotifiedAt:>0}];}),"The OR group opens one incident and notifies");
            var alertFile=Directory.GetFiles(Path.Combine(Paths.Root,"exports"),"alerts-*.jsonl").Single();
            await Task.Delay(300);Check(File.ReadAllLines(alertFile).Length==1,"One incident writes exactly one alert");
            EditChannel(null);await Task.Delay(200);var channelEditor=Dialog("Notification channel");
            Part<TextBox>(channelEditor,"Channel name").Text="Team";Part<TextBox>(channelEditor,"Discord webhook address").Text="https://example.com/not-discord";Press(channelEditor,"Save channel");await Task.Delay(150);
            Check(OwnedWindows.Contains(channelEditor)&&Alerting.View.Channels.Count==0,"A channel with a wrong address is refused");channelEditor.Close();
            EditWindow(null);await Task.Delay(200);var windowEditor=Dialog("Maintenance window");
            Part<TextBox>(windowEditor,"Window name").Text="Nightly training";Part<ComboBox>(windowEditor,"Repeat").SelectedIndex=1;Press(windowEditor,"Save window");
            Check(await WaitFor(()=>Alerting.View.Windows is [{Days:127,StartMinute:1320,Minutes:120}]),"A weekly maintenance window is saved");
            // The picture shows an explained incident. The explanation is sample text.
            await Alerting.Apply(new("explain",Alerting.View.Incidents[0].Id,Text:"The memory rise began when qwen3-coder:30b loaded, 40 seconds before the GPU spike, so the model load is the likely cause.\n1. Unload models you are not using.\n2. Lower the context length.",By:"sample"));
            RenderBody();await Task.Delay(200);
            Check(Shows("1 open incident")&&Shows("Likely cause · sample")&&Shows("Nightly training"),"The Alerts page shows the incident, its explanation and the window");
            scroller!.Offset=default;Height=1500;await Task.Delay(300);await Shot("alerts-incident");
            ThemeSwitch().IsChecked=true;await Task.Delay(500);await Shot("alerts-incident-light");ThemeSwitch().IsChecked=false;Height=820;await Task.Delay(300);
            await Alerting.Apply(new("rule-delete",Alerting.View.Rules[0].Id));await Alerting.Apply(new("window-delete",Alerting.View.Windows[0].Id));
            Check(Alerting.View.Incidents.All(i=>i.End>0),"Removing a rule closes its incident");RenderBody();
            EditScope();
            Check(await WaitFor(()=>OwnedWindows.Any(w=>w.Title?.StartsWith("Dashboard filters")==true)),"Scope editor opens");
            var filter=OwnedWindows.Single(w=>w.Title?.StartsWith("Dashboard filters")==true);
            var options=filter.GetVisualDescendants().OfType<ComboBox>().ToArray();
            options[0].SelectedIndex=1;options[2].SelectedIndex=2;
            filter.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Apply filters")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(linkedRange&&overviewSeconds==3600&&historySeconds==3600&&scopeModel!="","Model and global time applied to dashboard");
            ClearFilters();
            }
            else if(expectedIndex>=0)throw new InvalidOperationException("Benchmark requires the synthetic UI fixture");
            await Click("Settings");
            Check(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="AI")&&
                this.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Download selected model")),"Settings contains the optional AI setup");
            Check(this.GetVisualDescendants().OfType<NumericUpDown>().Any(c=>AutomationProperties.GetName(c)=="Backup storage budget in MiB"&&c.Value==512)&&this.GetVisualDescendants().OfType<NumericUpDown>().Any(c=>AutomationProperties.GetName(c)=="Daily backup restore points"&&c.Value==3)&&this.GetVisualDescendants().OfType<NumericUpDown>().Any(c=>AutomationProperties.GetName(c)=="Weekly backup restore points"&&c.Value==4)&&this.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"Optimize existing backups")),"Settings exposes independent compressed-backup retention and storage limits without reducing monitoring history");
            await Shot("settings");
            await RunFleetUiChecks(results);
            File.WriteAllLines(Path.Combine(Paths.Root,"ui-test-results.txt"),results);
            if(Environment.GetEnvironmentVariable("AIPULSE_RENDER_BENCH")=="1")await RunRenderBench();
        }
        catch(Exception e){results.Add("FAIL: "+e);results.Add($"Layout: compact={localService.Settings.Compact}, vertical={localService.Settings.CompactVertical}, modelsExpanded={modelsExpanded}, width={Width}, height={Height}, bounds={Bounds}, transparency={ActualTransparencyLevel}");await Shot("ui-failure");File.WriteAllLines(Path.Combine(Paths.Root,"ui-test-results.txt"),results);Environment.ExitCode=1;}
        finally{if(Application.Current is App app){app.Quitting=true;(app.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown(Environment.ExitCode);}}
    }
}
