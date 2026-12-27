using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Path=Avalonia.Controls.Shapes.Path;

namespace AiPulse;

/// <summary>How the glass window was left: how see-through, its form, its colours and its place on the screen.</summary>
internal sealed class GlassChoice
{
    /// <summary>0 is frosted, 100 is clear glass.</summary>
    public int See {get;set;}=60;
    public bool Tall {get;set;}
    /// <summary>"auto" follows what is behind the glass, as a phone does. Else "light" or "dark".</summary>
    public string Text {get;set;}="auto";
    /// <summary>Windows can't show the glass effect and let screenshots see the window. Without the effect it is plain clear glass.</summary>
    public bool InPictures {get;set;}
    public int? X {get;set;}
    public int? Y {get;set;}
}

/// <summary>One line of a plan: what is left, and when it starts again.</summary>
internal readonly record struct GlassLimit(string Plan,double? FiveHours,string FiveResets,double? Week,string WeekResets);

/// <summary>A model that is loaded: its memory on the GPU, the requests it answers now, and its last measured speed.</summary>
internal readonly record struct GlassModel(string Name,double? Gpu,bool Busy,double? Rate);

/// <summary>What the glass window shows, taken from the same answer the pages get.</summary>
internal sealed record GlassFacts(double? Gpu,double? Vram,double? VramMax,double? RamFree,string Hottest,double? Heat,double HeatLimit,string? Problem,IReadOnlyList<GlassLimit> Limits,
    long? Agents,long? AgentTokens,long? LocalTokens,long? VllmTokens,long? Spawns,IReadOnlyList<GlassModel> Models,bool Fresh)
{
    internal static GlassFacts From(JsonElement now,DateTimeOffset clock)
    {
        static JsonElement? In(JsonElement? e,string key)=>e is {ValueKind:JsonValueKind.Object} o&&o.TryGetProperty(key,out var v)&&v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)?v:null;
        static double? N(JsonElement? e,string key)=>In(e,key) is {ValueKind:JsonValueKind.Number} v?v.GetDouble():null;
        static long? L(JsonElement? e,string key)=>N(e,key) is double d?(long)d:null;
        string Resets(JsonElement? w)=>L(w,"resets") is long at?When(DateTimeOffset.FromUnixTimeSeconds(at),clock):"";
        var v=In(now,"v");var today=In(now,"today");double? cpu=N(v,"cpuTemp"),gpu=N(v,"temp");bool gpuHotter=gpu!=null&&(cpu==null||gpu>=cpu);
        var limits=In(now,"limits") is {ValueKind:JsonValueKind.Array} list?list.EnumerateArray().Select(l=>new GlassLimit(l.Str("name"),N(In(l,"five"),"left"),Resets(In(l,"five")),N(In(l,"week"),"left"),Resets(In(l,"week")))).ToList():[];
        string? problem=In(now,"open") is {ValueKind:JsonValueKind.Array} open&&open.GetArrayLength()>0?open[0].Str("rule"):null;
        var decode=In(today,"decode");
        var models=In(now,"loaded") is {ValueKind:JsonValueKind.Array} loaded?loaded.EnumerateArray().Select(m=>new GlassModel(m.Str("name"),N(m,"gpu"),N(m,"active")>0,decode is {} d&&d.Str("model")==m.Str("name")?N(decode,"rate"):null)).ToList():[];
        return new(N(v,"gpu"),N(v,"vram"),N(v,"vramMax"),N(v,"ramFree"),gpuHotter?"GPU":"CPU",gpuHotter?gpu:cpu,N(now,"tempLimit")??85,problem,limits,
            L(today,"agents"),L(today,"tools"),L(today,"local"),L(today,"vllm"),L(today,"spawns"),models,In(now,"fresh")?.ValueKind==JsonValueKind.True);
    }
    /// <summary>Minutes or hours when it is near, else the day and time.</summary>
    internal static string When(DateTimeOffset at,DateTimeOffset now)
    {
        var left=at-now;if(left<=TimeSpan.Zero)return "now";
        if(left<TimeSpan.FromHours(1))return $"{Math.Max(1,(int)left.TotalMinutes)} m";
        if(left<TimeSpan.FromHours(10))return left.Minutes==0||left.TotalHours>=3?$"{(int)left.TotalHours} h":$"{(int)left.TotalHours} h {left.Minutes} m";
        return at.ToLocalTime().ToString("ddd HH:mm",CultureInfo.InvariantCulture);
    }
    /// <summary>For the small table: a limit that starts again on another day only needs the day.</summary>
    internal static string Short(string when)=>when.Length>4&&when[3]==' '&&when.Contains(':')?when[..3]:when.Split(" h ") is [var h,_]?h+" h":when;
    internal static string Count(long? n)=>n switch{null=>"–",>=1_000_000=>(n.Value/1e6).ToString("0.00",CultureInfo.InvariantCulture)+"M",>=1000=>(n.Value/1e3).ToString("0.#",CultureInfo.InvariantCulture)+"k",_=>n.Value.ToString(CultureInfo.InvariantCulture)};
}

/// <summary>
/// The small glass window: AI Pulse at a glance over the work of the moment. It stays on top and is as small as its content.
/// You see through it to what is behind. A browser window can't do this, so it is a window of AI Pulse itself.
/// </summary>
internal sealed class GlassWindow : Window
{
    readonly Func<Task<JsonElement>> read;readonly GlassChoice choice;readonly Action keep;readonly Action back;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly GlassPane pane=new(){Radius=Corner};
    readonly Border face=new(){CornerRadius=new(Corner),BorderThickness=new(1.5),Padding=new(14,9)};
    readonly Grid whole=new();
    ScreenBehind? behind;Backdrop? last;GlassFacts? facts;Task? going;bool light,settings,list;
    internal const double Corner=22;

    internal GlassWindow(Func<Task<JsonElement>> read,GlassChoice choice,Action keep,Action back)
    {
        this.read=read;this.choice=choice;this.keep=keep;this.back=back;light=choice.Text=="light";
        Title="AI Pulse compact";WindowDecorations=WindowDecorations.None;CanResize=false;Topmost=true;ShowInTaskbar=false;ShowActivated=false;SizeToContent=SizeToContent.WidthAndHeight;
        Background=Brushes.Transparent;TransparencyLevelHint=[WindowTransparencyLevel.Transparent];FontFamily=new("Segoe UI Variable Text, Segoe UI, Inter, sans-serif");WindowStartupLocation=WindowStartupLocation.Manual;
        whole.Children.Add(pane);whole.Children.Add(face);Content=whole;Colours();Draw();
        PointerPressed+=(_,e)=>{if(e.GetCurrentPoint(this).Properties.IsLeftButtonPressed){held=true;BeginMoveDrag(e);}};
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;if(settings||list){settings=list=false;Draw();}else back();}};
        SizeChanged+=(_,_)=>{Stay();Look();};PositionChanged+=(_,e)=>{if(!placed)return;if(held&&!own){choice.X=e.Point.X;choice.Y=e.Point.Y;}Look();};
        Opened+=(_,_)=>{if(rehearsing)return;Place();See();timer.Start();_=Read();};Closed+=(_,_)=>{timer.Stop();behind?.Dispose();last?.Drop();last=null;keep();};timer.Tick+=(_,_)=>_=Read();
    }

    internal bool Knows=>facts!=null;
    internal Task Read()=>going is {IsCompleted:false} now?now:going=ReadNow();
    async Task ReadNow()
    {
        try{facts=GlassFacts.From(await read(),DateTimeOffset.Now);}
        catch(Exception e)when(e is WebDataException or InvalidOperationException or JsonException or Microsoft.Data.Sqlite.SqliteException){facts=facts==null?null:facts with{Fresh=false};}
        Draw();
    }

    // ---------- where it is ----------
    bool placed;
    /// <summary>The window it takes over from. The first time it lands in the corner of that window, later where it was left.</summary>
    internal PixelRect? Near;
    internal PixelRect Here=>new(Position,PixelSize.FromSize(Bounds.Size,RenderScaling));
    void Place(){placed=true;Stay();}
    /// <summary>
    /// Puts the window where it was left, or in the corner, but never outside the screen, also after a monitor was unplugged.
    /// It is worked out again at every size, so a list that opens near the edge moves the window only while it is open.
    /// </summary>
    void Stay()
    {
        if(!placed)return;var size=Here.Size;var home=(Near is {} n?Screens.ScreenFromPoint(n.Center):null)?.WorkingArea??Screens.Primary?.WorkingArea;
        PixelPoint wish=choice is {X:int x,Y:int y}?new(x,y):(Near??home) is {} c?new(c.Right-size.Width-20,c.Y+20):new(40,40);
        if((Screens.ScreenFromPoint(wish)?.WorkingArea??home) is {} a)wish=new(Math.Clamp(wish.X,a.X,Math.Max(a.X,a.Right-size.Width)),Math.Clamp(wish.Y,a.Y,Math.Max(a.Y,a.Bottom-size.Height)));
        if(wish==Position)return;own=true;Position=wish;own=false;
    }
    bool own,held,rehearsing;
    /// <summary>Opens it once without anything to see, because the first time takes Windows a fifth of a second.</summary>
    internal async Task Rehearse(){if(rehearsing)return;rehearsing=true;Hidden(true);await Read();Position=new(-32000,-32000);Show();await Settle();if(rehearsing){Hide();Hidden(false);}rehearsing=false;}
    internal bool Rehearsing=>rehearsing;
    /// <summary>Waits until the window has the size of its content.</summary>
    internal async Task Settle(){UpdateLayout();for(int i=0;i<2;i++){var next=new TaskCompletionSource();RequestAnimationFrame(_=>next.TrySetResult());await Task.WhenAny(next.Task,Task.Delay(40));}Stay();}

    // ---------- the glass ----------
    internal GlassLook Now=>GlassLook.At(choice.See,light);
    internal Backdrop? Behind=>last;
    /// <summary>Starts or stops looking at what is behind the window. Without a look it is plain clear glass.</summary>
    void See()
    {
        bool look=!choice.InPictures&&ScreenBehind.LeaveOut(this,true);
        if(look)behind??=new(next=>Dispatcher.UIThread.Post(()=>Shows(next)));
        else{ScreenBehind.LeaveOut(this,false);behind?.Dispose();behind=null;last?.Drop();last=null;}
        Look();
    }
    internal void Shows(Backdrop next)
    {
        if(choice.InPictures||!IsVisible){next.Drop();return;}
        last?.Drop();last=next;
        // The text turns dark over a light window and light over a dark one, with some room between so it doesn't flicker.
        if(choice.Text=="auto"){bool turn=light?next.Light<.42:next.Light>.55;if(turn){light=!light;Colours();Draw();}}
        pane.Set(last,Now,Position,RenderScaling);
    }
    void Look(){behind?.Look(Here,Now.Blur,RenderScaling);pane.Set(last,Now,Position,RenderScaling);}

    // ---------- how it looks ----------
    IBrush Of(string dark,string bright)=>Brush.Parse(light?bright:dark);
    IBrush Ink=>Of("#ffffff","#0b1626");IBrush Quiet=>Of("#d5dfec","#2a3a52");IBrush Track=>Of("#38ffffff","#26304660");
    IBrush Good=>Of("#7df0c3","#045c43");IBrush Warn=>Of("#ffd08a","#6e3d05");IBrush Bad=>Of("#ff9dac","#a3142f");
    IBrush Used(double? v,double warn,double bad)=>v>=bad?Bad:v>=warn?Warn:Good;
    IBrush Left(double v)=>v<20?Bad:v<40?Warn:Good;
    void Colours()=>RequestedThemeVariant=light?Avalonia.Styling.ThemeVariant.Light:Avalonia.Styling.ThemeVariant.Dark;

    TextBlock T(string text,double size,IBrush ink,bool bold=false)=>new(){Text=text,FontSize=size,Foreground=ink,FontWeight=bold?FontWeight.SemiBold:FontWeight.Medium,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap};
    /// <summary>A name with its figure: beside each other, or at both ends of the place it has.</summary>
    DockPanel Fact(string name,string value,IBrush ink,double size,bool wide=false)
    {
        var row=new DockPanel{HorizontalSpacing=5};var figure=T(value,size,ink,true);var label=T(name,11,Quiet);
        DockPanel.SetDock(label,Dock.Left);row.Children.Add(label);figure.HorizontalAlignment=wide?HorizontalAlignment.Right:HorizontalAlignment.Left;row.Children.Add(figure);
        AutomationProperties.SetName(row,name+" "+value);return row;
    }
    static Grid Even(IReadOnlyList<Control> parts,int columns,double gap,double down)
    {
        var grid=new Grid{ColumnSpacing=gap,RowSpacing=down};for(int i=0;i<columns;i++)grid.ColumnDefinitions.Add(new(1,GridUnitType.Star));
        for(int i=0;i<parts.Count;i++){while(grid.RowDefinitions.Count<=i/columns)grid.RowDefinitions.Add(new(GridLength.Auto));Grid.SetColumn(parts[i],i%columns);Grid.SetRow(parts[i],i/columns);grid.Children.Add(parts[i]);}
        return grid;
    }
    static Grid Spread(IReadOnlyList<Control> parts)
    {
        var row=new Grid();for(int i=0;i<parts.Count;i++){if(i>0)row.ColumnDefinitions.Add(new(1,GridUnitType.Star));row.ColumnDefinitions.Add(new(GridLength.Auto));Grid.SetColumn(parts[i],i*2);row.Children.Add(parts[i]);}
        return row;
    }
    Button Press(string name,Control content,Action press,bool on=false)
    {
        var b=new Button{Content=content,Padding=new(4),MinWidth=0,MinHeight=0,Background=on?Track:Brushes.Transparent,BorderThickness=new(0),CornerRadius=new(9),VerticalAlignment=VerticalAlignment.Center};
        ToolTip.SetTip(b,name);AutomationProperties.SetName(b,name);b.Click+=(_,_)=>press();return b;
    }
    Button Icon(string name,string shape,Action press,bool on=false)=>Press(name,new Path{Data=Geometry.Parse(shape),Stroke=Ink,StrokeThickness=1.6,StrokeLineCap=PenLineCap.Round,StrokeJoin=PenLineJoin.Round,Width=15,Height=15,Stretch=Stretch.None},press,on);

    /// <summary>The limits as one small table: a column for each service with its mark, a row for the 5 hours and one for the week.</summary>
    Control Limits(IReadOnlyList<GlassLimit> limits)
    {
        var table=new Grid{RowDefinitions=new("Auto,Auto,Auto"),RowSpacing=choice.Tall?4:2,ColumnSpacing=choice.Tall?6:10};table.ColumnDefinitions.Add(new(GridLength.Auto));
        void Add(Control c,int row,int column){Grid.SetRow(c,row);Grid.SetColumn(c,column);table.Children.Add(c);}
        Add(T("left",10.5,Quiet),0,0);Add(T("5 h",11,Quiet),1,0);Add(T("week",11,Quiet),2,0);
        for(int i=0;i<limits.Count;i++)
        {
            var l=limits[i];table.ColumnDefinitions.Add(new(1,GridUnitType.Star));Add(Mark(l.Plan),0,i+1);
            Add(Cell(l.Plan,"5 hours",l.FiveHours,l.FiveResets),1,i+1);Add(Cell(l.Plan,"week",l.Week,l.WeekResets),2,i+1);
        }
        return table;
    }
    Control Cell(string plan,string span,double? left,string resets)
    {
        var cell=new StackPanel{Orientation=choice.Tall?Orientation.Vertical:Orientation.Horizontal,Spacing=choice.Tall?-2:4,Background=Brushes.Transparent};
        cell.Children.Add(T(left is double v?$"{v:0}%":"–",choice.Tall?12.5:13,left is double d?Left(d):Quiet,true));
        if(left!=null&&resets!=""){var when=T(GlassFacts.Short(resets),10.5,Quiet);when.Margin=new(0,1,0,0);cell.Children.Add(when);}
        string said=$"{plan}, {span}: "+(left is double x?$"{x:0}% left"+(resets==""?"":resets=="now"?", starts again now":$", starts again {(resets.Contains(':')?"on":"in")} {resets}"):"no data");
        AutomationProperties.SetName(cell,said);ToolTip.SetTip(cell,said);return cell;
    }
    // The services' own marks (from Simple Icons, CC0). Another service gets the first letter of its name.
    Control Mark(string plan)
    {
        var (shape,ink)=plan.Contains("Claude",StringComparison.OrdinalIgnoreCase)?(GlassMarks.Claude,Of("#ff9d7c","#b4482a")):plan.Contains("GPT",StringComparison.OrdinalIgnoreCase)||plan.Contains("Codex",StringComparison.OrdinalIgnoreCase)?(GlassMarks.OpenAi,Ink)
            :plan.Contains("Gemini",StringComparison.OrdinalIgnoreCase)||plan.Contains("Antigravity",StringComparison.OrdinalIgnoreCase)?(GlassMarks.Gemini,Of("#9cc2ff","#1f56c4")):("",Ink);
        Control mark=shape==""?T(plan.Length>0?plan[..1].ToUpperInvariant():"?",12,ink,true):new Path{Data=Geometry.Parse(shape),Fill=ink,Width=14,Height=14,Stretch=Stretch.Uniform};
        mark.HorizontalAlignment=HorizontalAlignment.Left;var hold=new Border{Child=mark,Background=Brushes.Transparent};AutomationProperties.SetName(hold,plan);ToolTip.SetTip(hold,plan);return hold;
    }

    void Draw()
    {
        var f=facts;string N(double? v,string form="0.0")=>v is double d&&f!.Fresh?d.ToString(form,CultureInfo.InvariantCulture):"–";
        var all=new StackPanel{Spacing=choice.Tall?7:5,Width=choice.Tall?184:430};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=1,VerticalAlignment=VerticalAlignment.Center,Children={
            Icon("How the glass looks","M1,4 H8 M12,4 H14 M1,11 H3 M7,11 H14 M10,2 A2,2 0 1 1 9.99,2 Z M5,9 A2,2 0 1 1 4.99,9 Z",()=>{settings=!settings;Draw();},settings),
            Icon("Back to the dashboard","M9,1.5 H13.5 V6 M13.5,1.5 L8.8,6.2 M6,13.5 H1.5 V9 M1.5,13.5 L6.2,8.8",back)}};
        if(f==null)all.Children.Add(Spread([T("Reading your computer",12,Quiet),buttons]));
        else
        {
            double big=choice.Tall?13:15;
            Control[] top=[Fact("GPU",N(f.Gpu,"0")+(f.Gpu!=null&&f.Fresh?"%":""),f.Fresh?Used(f.Gpu,75,90):Quiet,big,choice.Tall),Fact("VRAM",N(f.Vram)+(f.Vram!=null&&f.VramMax is double max&&f.Fresh?$"/{max:0}":""),Ink,big,choice.Tall),
                Fact("RAM free",N(f.RamFree),Ink,big,choice.Tall),Fact(f.Heat==null?"Heat":choice.Tall?f.Hottest:f.Hottest+" heat",N(f.Heat,"0")+(f.Heat!=null&&f.Fresh?"°":""),f.Fresh&&f.Heat!=null?Used(f.Heat,f.HeatLimit-7,f.HeatLimit):Quiet,big,choice.Tall)];
            if(choice.Tall){all.Children.Add(Spread([top[0],top[3],buttons]));all.Children.Add(Even([top[1]],1,0,0));all.Children.Add(top[2]);}else all.Children.Add(Spread([..top,buttons]));
            if(f.Problem!=null)all.Children.Add(T("■ "+f.Problem,12,Bad,true));
            var models=new StackPanel{Orientation=Orientation.Horizontal,Spacing=5,Children={T("Models",11,Quiet),T(f.Models.Count.ToString(CultureInfo.InvariantCulture),12.5,Ink,true),
                new Path{Data=Geometry.Parse(list?"M0,4 L4,0 L8,4":"M0,0 L4,4 L8,0"),Stroke=Ink,StrokeThickness=1.6,StrokeLineCap=PenLineCap.Round,VerticalAlignment=VerticalAlignment.Center}}};
            var open=Press(list?"Hide the loaded models":"Show the loaded models",models,()=>{list=!list;Draw();},list);open.Padding=new(5,1);open.Margin=new(-5,-1);open.HorizontalAlignment=HorizontalAlignment.Left;
            string rate=f.Models.FirstOrDefault(m=>m.Rate!=null).Rate is double r?r.ToString("0",CultureInfo.InvariantCulture)+" tok/s":"";
            var counts=new List<Control>{Fact("Agents",f.Agents?.ToString(CultureInfo.InvariantCulture)??"–",Ink,12.5),Fact("Spawns",f.Spawns?.ToString(CultureInfo.InvariantCulture)??"–",Ink,12.5),
                Fact("Tokens",GlassFacts.Count(f.AgentTokens),Ink,12.5),Fact("Local",GlassFacts.Count(f.LocalTokens),Ink,12.5)};
            if(f.VllmTokens>0)counts.Add(Fact("vLLM",GlassFacts.Count(f.VllmTokens),Ink,12.5));
            ToolTip.SetTip(counts[2],"Tokens of your agents today");ToolTip.SetTip(counts[3],"Tokens of your local models today");
            counts.Add(open);if(rate!=""&&f.VllmTokens is null or 0)counts.Add(T(rate,12.5,Ink,true));
            if(choice.Tall){if(f.Limits.Count>0)all.Children.Add(Limits(f.Limits));all.Children.Add(Even(counts,2,10,3));}
            else
            {
                var middle=new Grid{ColumnDefinitions=new(f.Limits.Count>0?"*,18,Auto":"0,0,*")};if(f.Limits.Count>0)middle.Children.Add(Limits(f.Limits));
                var right=Even(counts,2,12,4);right.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(right,2);middle.Children.Add(right);all.Children.Add(middle);
            }
            if(list)all.Children.Add(Loaded(f));
        }
        if(settings)all.Children.Add(Settings());
        // A soft edge keeps the text readable when the glass is clear and something busy is behind it.
        // Drawn twice, one soft edge alone is too weak there.
        DropShadowEffect Edge(double wide)=>new(){BlurRadius=wide,OffsetX=0,OffsetY=0,Opacity=1,Color=light?Colors.White:Colors.Black};
        all.Effect=Edge(3);face.BorderBrush=f?.Problem!=null?Bad:Brushes.Transparent;face.Child=new Border{Child=all,Effect=Edge(7)};
    }
    Control Loaded(GlassFacts f)
    {
        var rows=new StackPanel{Spacing=4,Margin=new(0,2,0,1)};
        if(f.Models.Count==0)rows.Children.Add(T("No model is loaded",12,Quiet));
        foreach(var m in f.Models)
        {
            var row=new Grid{ColumnDefinitions=new("Auto,*,Auto"),ColumnSpacing=7};
            var dot=new Avalonia.Controls.Shapes.Ellipse{Width=7,Height=7,Fill=m.Busy?Good:null,Stroke=m.Busy?Good:Quiet,StrokeThickness=1.4,VerticalAlignment=VerticalAlignment.Center};row.Children.Add(dot);
            var name=T(m.Name,12,Ink,true);name.TextTrimming=TextTrimming.CharacterEllipsis;Grid.SetColumn(name,1);row.Children.Add(name);
            string memory=m.Gpu is double g?g.ToString("0.0",CultureInfo.InvariantCulture)+" GiB":"",about=choice.Tall?memory:string.Join("   ",new[]{m.Busy?"answering":"waiting",m.Rate is double r?r.ToString("0",CultureInfo.InvariantCulture)+" tok/s":"",memory}.Where(x=>x!=""));
            var end=T(about,11.5,Quiet);Grid.SetColumn(end,2);row.Children.Add(end);
            string said=$"{m.Name}, {(m.Busy?"answering":"waiting")}, {memory} on the GPU";AutomationProperties.SetName(row,said);ToolTip.SetTip(row,said);rows.Children.Add(row);
        }
        return rows;
    }

    // ---------- the settings of the glass ----------
    Control Settings()
    {
        void Again(){keep();Colours();Draw();Look();}
        var clear=new Slider{Height=32,Minimum=0,Maximum=100,Value=choice.See,SmallChange=5,LargeChange=10,MinWidth=70,Margin=new(6,2,6,-10),VerticalAlignment=VerticalAlignment.Center};AutomationProperties.SetName(clear,"How see-through");ToolTip.SetTip(clear,"Left is frosted, right is clear");
        foreach(var gap in new[]{"SliderPreContentMargin","SliderPostContentMargin"})clear.Resources[gap]=new GridLength(0);clear.Resources["SliderHorizontalThumbWidth"]=clear.Resources["SliderHorizontalThumbHeight"]=16d;
        foreach(var state in new[]{"","PointerOver","Pressed"}){clear.Resources["SliderTrackValueFill"+state]=clear.Resources["SliderThumbBackground"+state]=Ink;clear.Resources["SliderTrackFill"+state]=Track;}
        clear.ValueChanged+=(_,e)=>{choice.See=(int)Math.Round(e.NewValue);Look();};clear.LostFocus+=(_,_)=>keep();clear.PointerCaptureLost+=(_,_)=>keep();
        var (colours,shape)=choice.Text switch{"light"=>("Dark text. Press for light text","M7.5,4.5 A3,3 0 1 1 7.49,4.5 Z M7.5,0.5 V2 M7.5,13 V14.5 M0.5,7.5 H2 M13,7.5 H14.5 M2.6,2.6 L3.7,3.7 M11.3,11.3 L12.4,12.4 M12.4,2.6 L11.3,3.7 M3.7,11.3 L2.6,12.4"),
            "dark"=>("Light text. Press to let it follow what is behind","M12.5,9.5 A6,6 0 1 1 6,2.2 A5,5 0 0 0 12.5,9.5 Z"),_=>("The text follows what is behind. Press for dark text","M7.5,1.5 A6,6 0 1 1 7.49,1.5 Z M7.5,1.5 V13.5 M7.5,4 H11.5 M7.5,7.5 H13 M7.5,11 H11.5")};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=3,HorizontalAlignment=HorizontalAlignment.Center,Children={
            Icon(colours,shape,()=>{choice.Text=choice.Text switch{"auto"=>"light","light"=>"dark",_=>"auto"};if(choice.Text!="auto")light=choice.Text=="light";Again();}),
            Icon(choice.Tall?"Make it wide":"Make it tall",choice.Tall?"M1,4 H14 V11 H1 Z":"M4,1 H11 V14 H4 Z",()=>{choice.Tall=!choice.Tall;Again();}),
            Icon(choice.InPictures?"Screenshots show this window. Press for the glass effect, which hides it from screenshots":"Screenshots don't show this window. Press to show it, without the glass effect","M1,4 H4 L5.5,2 H9.5 L11,4 H14 V12.5 H1 Z M7.5,5.5 A2.6,2.6 0 1 1 7.49,5.5 Z"+(choice.InPictures?"":" M1.5,14 L13.5,1"),()=>{choice.InPictures=!choice.InPictures;See();Again();})}};
        var bar=new DockPanel();
        if(choice.Tall){DockPanel.SetDock(buttons,Dock.Bottom);bar.Children.Add(buttons);bar.Children.Add(clear);}
        else{Label("Frosted",Dock.Left);DockPanel.SetDock(buttons,Dock.Right);bar.Children.Add(buttons);Label("Clear",Dock.Right);bar.Children.Add(clear);}
        return bar;
        void Label(string text,Dock side){var t=T(text,11,Quiet);if(side==Dock.Right)t.Margin=new(0,0,10,0);DockPanel.SetDock(t,side);bar.Children.Add(t);}
    }

    // ---------- for the move from and to the dashboard ----------
    /// <summary>The text of the window as a picture, without the glass.</summary>
    internal Avalonia.Media.Imaging.RenderTargetBitmap Words()
    {
        var picture=new Avalonia.Media.Imaging.RenderTargetBitmap(PixelSize.FromSize(face.Bounds.Size,RenderScaling),new(96*RenderScaling,96*RenderScaling));picture.Render(face);return picture;
    }
    internal void Hidden(bool on)=>whole.Opacity=on?0:1;
}

/// <summary>The marks of the services, 24 by 24, from Simple Icons (CC0). They belong to their owners and only name the service here.</summary>
internal static class GlassMarks
{
    internal const string Claude="m4.7144 15.9555 4.7174-2.6471.079-.2307-.079-.1275h-.2307l-.7893-.0486-2.6956-.0729-2.3375-.0971-2.2646-.1214-.5707-.1215-.5343-.7042.0546-.3522.4797-.3218.686.0608 1.5179.1032 2.2767.1578 1.6514.0972 2.4468.255h.3886l.0546-.1579-.1336-.0971-.1032-.0972L6.973 9.8356l-2.55-1.6879-1.3356-.9714-.7225-.4918-.3643-.4614-.1578-1.0078.6557-.7225.8803.0607.2246.0607.8925.686 1.9064 1.4754 2.4893 1.8336.3643.3035.1457-.1032.0182-.0728-.164-.2733-1.3539-2.4467-1.445-2.4893-.6435-1.032-.17-.6194c-.0607-.255-.1032-.4674-.1032-.7285L6.287.1335 6.6997 0l.9957.1336.419.3642.6192 1.4147 1.0018 2.2282 1.5543 3.0296.4553.8985.2429.8318.091.255h.1579v-.1457l.1275-1.706.2368-2.0947.2307-2.6957.0789-.7589.3764-.9107.7468-.4918.5828.2793.4797.686-.0668.4433-.2853 1.8517-.5586 2.9021-.3643 1.9429h.2125l.2429-.2429.9835-1.3053 1.6514-2.0643.7286-.8196.85-.9046.5464-.4311h1.0321l.759 1.1293-.34 1.1657-1.0625 1.3478-.8804 1.1414-1.2628 1.7-.7893 1.36.0729.1093.1882-.0183 2.8535-.607 1.5421-.2794 1.8396-.3157.8318.3886.091.3946-.3278.8075-1.967.4857-2.3072.4614-3.4364.8136-.0425.0304.0486.0607 1.5482.1457.6618.0364h1.621l3.0175.2247.7892.522.4736.6376-.079.4857-1.2142.6193-1.6393-.3886-3.825-.9107-1.3113-.3279h-.1822v.1093l1.0929 1.0686 2.0035 1.8092 2.5075 2.3314.1275.5768-.3218.4554-.34-.0486-2.2039-1.6575-.85-.7468-1.9246-1.621h-.1275v.17l.4432.6496 2.3436 3.5214.1214 1.0807-.17.3521-.6071.2125-.6679-.1214-1.3721-1.9246L14.38 17.959l-1.1414-1.9428-.1397.079-.674 7.2552-.3156.3703-.7286.2793-.6071-.4614-.3218-.7468.3218-1.4753.3886-1.9246.3157-1.53.2853-1.9004.17-.6314-.0121-.0425-.1397.0182-1.4328 1.9672-2.1796 2.9446-1.7243 1.8456-.4128.164-.7164-.3704.0667-.6618.4008-.5889 2.386-3.0357 1.4389-1.882.929-1.0868-.0062-.1579h-.0546l-6.3385 4.1164-1.1293.1457-.4857-.4554.0608-.7467.2307-.2429 1.9064-1.3114Z";
    internal const string OpenAi="M22.2819 9.8211a5.9847 5.9847 0 0 0-.5157-4.9108 6.0462 6.0462 0 0 0-6.5098-2.9A6.0651 6.0651 0 0 0 4.9807 4.1818a5.9847 5.9847 0 0 0-3.9977 2.9 6.0462 6.0462 0 0 0 .7427 7.0966 5.98 5.98 0 0 0 .511 4.9107 6.051 6.051 0 0 0 6.5146 2.9001A5.9847 5.9847 0 0 0 13.2599 24a6.0557 6.0557 0 0 0 5.7718-4.2058 5.9894 5.9894 0 0 0 3.9977-2.9001 6.0557 6.0557 0 0 0-.7475-7.0729zm-9.022 12.6081a4.4755 4.4755 0 0 1-2.8764-1.0408l.1419-.0804 4.7783-2.7582a.7948.7948 0 0 0 .3927-.6813v-6.7369l2.02 1.1686a.071.071 0 0 1 .038.052v5.5826a4.504 4.504 0 0 1-4.4945 4.4944zm-9.6607-4.1254a4.4708 4.4708 0 0 1-.5346-3.0137l.142.0852 4.783 2.7582a.7712.7712 0 0 0 .7806 0l5.8428-3.3685v2.3324a.0804.0804 0 0 1-.0332.0615L9.74 19.9502a4.4992 4.4992 0 0 1-6.1408-1.6464zM2.3408 7.8956a4.485 4.485 0 0 1 2.3655-1.9728V11.6a.7664.7664 0 0 0 .3879.6765l5.8144 3.3543-2.0201 1.1685a.0757.0757 0 0 1-.071 0l-4.8303-2.7865A4.504 4.504 0 0 1 2.3408 7.872zm16.5963 3.8558L13.1038 8.364 15.1192 7.2a.0757.0757 0 0 1 .071 0l4.8303 2.7913a4.4944 4.4944 0 0 1-.6765 8.1042v-5.6772a.79.79 0 0 0-.407-.667zm2.0107-3.0231l-.142-.0852-4.7735-2.7818a.7759.7759 0 0 0-.7854 0L9.409 9.2297V6.8974a.0662.0662 0 0 1 .0284-.0615l4.8303-2.7866a4.4992 4.4992 0 0 1 6.6802 4.66zM8.3065 12.863l-2.02-1.1638a.0804.0804 0 0 1-.038-.0567V6.0742a4.4992 4.4992 0 0 1 7.3757-3.4537l-.142.0805L8.704 5.459a.7948.7948 0 0 0-.3927.6813zm1.0976-2.3654l2.602-1.4998 2.6069 1.4998v2.9994l-2.5974 1.4997-2.6067-1.4997Z";
    internal const string Gemini="M11.04 19.32Q12 21.51 12 24q0-2.49.93-4.68.96-2.19 2.58-3.81t3.81-2.55Q21.51 12 24 12q-2.49 0-4.68-.93a12.3 12.3 0 0 1-3.81-2.58 12.3 12.3 0 0 1-2.58-3.81Q12 2.49 12 0q0 2.49-.96 4.68-.93 2.19-2.55 3.81a12.3 12.3 0 0 1-3.81 2.58Q2.49 12 0 12q2.49 0 4.68.96 2.19.93 3.81 2.55t2.55 3.81";
}
