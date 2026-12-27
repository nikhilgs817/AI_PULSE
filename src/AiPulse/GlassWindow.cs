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

/// <summary>How the glass window was left: how see-through, blurred or not, its form, its colours and its place on the screen.</summary>
internal sealed class GlassChoice
{
    public int Clear {get;set;}=45;
    public bool Blur {get;set;}=true;
    public bool Tall {get;set;}
    public bool Light {get;set;}
    public int? X {get;set;}
    public int? Y {get;set;}
    internal const int Clearest=90;
}

/// <summary>One line of a plan: what is left, and when it starts again.</summary>
internal readonly record struct GlassLimit(string Plan,double? FiveHours,string FiveResets,double? Week,string WeekResets);

/// <summary>What the glass window shows, taken from the same answer the pages get.</summary>
internal sealed record GlassFacts(double? Gpu,double? Vram,double? VramMax,double? RamFree,string Hottest,double? Heat,double HeatLimit,string? Problem,IReadOnlyList<GlassLimit> Limits,
    long? Agents,long? AgentTokens,long? LocalTokens,long? VllmTokens,long? Spawns,int Models,bool Fresh)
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
        return new(N(v,"gpu"),N(v,"vram"),N(v,"vramMax"),N(v,"ramFree"),gpuHotter?"GPU":"CPU",gpuHotter?gpu:cpu,N(now,"tempLimit")??85,problem,limits,
            L(today,"agents"),L(today,"tools"),L(today,"local"),L(today,"vllm"),L(today,"spawns"),In(now,"loaded") is {ValueKind:JsonValueKind.Array} loaded?loaded.GetArrayLength():0,In(now,"fresh")?.ValueKind==JsonValueKind.True);
    }
    /// <summary>Minutes or hours when it is near, else the day and time.</summary>
    internal static string When(DateTimeOffset at,DateTimeOffset now)
    {
        var left=at-now;if(left<=TimeSpan.Zero)return "now";
        if(left<TimeSpan.FromHours(1))return $"{Math.Max(1,(int)left.TotalMinutes)} m";
        if(left<TimeSpan.FromHours(10))return left.Minutes==0||left.TotalHours>=3?$"{(int)left.TotalHours} h":$"{(int)left.TotalHours} h {left.Minutes} m";
        return at.ToLocalTime().ToString("ddd HH:mm",CultureInfo.InvariantCulture);
    }
    internal static string Count(long? n)=>n switch{null=>"–",>=1_000_000=>(n.Value/1e6).ToString("0.00",CultureInfo.InvariantCulture)+"M",>=1000=>(n.Value/1e3).ToString("0.#",CultureInfo.InvariantCulture)+"k",_=>n.Value.ToString(CultureInfo.InvariantCulture)};
}

/// <summary>
/// The small glass window: AI Pulse at a glance over the work of the moment. It stays on top and is as small as its content.
/// Only its background is see-through; the text stays solid. A browser window can't do this, so it is a window of AI Pulse itself.
/// </summary>
internal sealed class GlassWindow : Window
{
    readonly Func<Task<JsonElement>> read;readonly GlassChoice choice;readonly Action keep;readonly Action back;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly Border face=new(){CornerRadius=new(10),BorderThickness=new(1),Padding=new(10,7)};
    readonly Border hints=new(){Opacity=0,IsHitTestVisible=false};
    Control? line;GlassFacts? facts;bool reading;

    internal GlassWindow(Func<Task<JsonElement>> read,GlassChoice choice,Action keep,Action back)
    {
        this.read=read;this.choice=choice;this.keep=keep;this.back=back;
        Title="AI Pulse compact";WindowDecorations=WindowDecorations.None;CanResize=false;Topmost=true;ShowInTaskbar=false;ShowActivated=false;SizeToContent=SizeToContent.WidthAndHeight;
        Background=Brushes.Transparent;FontFamily=new("Segoe UI Variable Text, Segoe UI, Inter, sans-serif");WindowStartupLocation=WindowStartupLocation.Manual;Content=face;Controls();Clearness();Draw();
        PointerPressed+=(_,e)=>{if(e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)BeginMoveDrag(e);};
        PointerEntered+=(_,_)=>Hints(true);PointerExited+=(_,_)=>Hints(IsKeyboardFocusWithin);
        GotFocus+=(_,_)=>Hints(true);LostFocus+=(_,_)=>Hints(IsPointerOver);
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;back();}};
        SizeChanged+=(_,_)=>Stay();PositionChanged+=(_,e)=>{if(!placed)return;choice.X=e.Point.X;choice.Y=e.Point.Y;};
        Opened+=(_,_)=>{Place();timer.Start();_=Read();};Closed+=(_,_)=>{timer.Stop();keep();};timer.Tick+=(_,_)=>_=Read();
    }

    async Task Read()
    {
        if(reading)return;reading=true;
        try{facts=GlassFacts.From(await read(),DateTimeOffset.Now);}
        catch(Exception e)when(e is WebDataException or InvalidOperationException or JsonException or Microsoft.Data.Sqlite.SqliteException){facts=facts==null?null:facts with{Fresh=false};}
        finally{reading=false;}
        Draw();
    }

    // ---------- where it is ----------
    bool placed;
    void Place()
    {
        var area=(Screens.ScreenFromWindow(this)??Screens.Primary)?.WorkingArea;
        Position=choice is {X:int x,Y:int y}?new(x,y):area is {} a?new(a.Right-(int)(Bounds.Width*RenderScaling)-16,a.Y+16):new(40,40);
        placed=true;Stay();
    }
    /// <summary>Never outside the screen, also after a monitor was unplugged or the window grew.</summary>
    void Stay()
    {
        if(!placed)return;var area=(Screens.ScreenFromPoint(Position)??Screens.ScreenFromWindow(this)??Screens.Primary)?.WorkingArea;if(area is not {} a)return;
        int width=(int)Math.Ceiling(Bounds.Width*RenderScaling),height=(int)Math.Ceiling(Bounds.Height*RenderScaling);
        var to=new PixelPoint(Math.Clamp(Position.X,a.X,Math.Max(a.X,a.Right-width)),Math.Clamp(Position.Y,a.Y,Math.Max(a.Y,a.Bottom-height)));if(to!=Position)Position=to;
    }

    // ---------- how it looks ----------
    IBrush Of(string dark,string light)=>Brush.Parse(choice.Light?light:dark);
    IBrush Ink=>Of("#f2f6fd","#101d30");IBrush Quiet=>Of("#b8c6da","#33455f");IBrush Track=>Of("#3da0b9e1","#33324b73");
    IBrush Good=>Of("#6be6b7","#08694f");IBrush Warn=>Of("#ffc672","#7a470b");IBrush Bad=>Of("#ff8a9c","#a81f38");
    IBrush Used(double? v,double warn,double bad)=>v>=bad?Bad:v>=warn?Warn:Good;
    IBrush Left(double v)=>v<20?Bad:v<40?Warn:Good;

    void Clearness()
    {
        double solid=1-Math.Clamp(choice.Clear,0,GlassChoice.Clearest)/100d;
        var tint=choice.Light?Color.FromRgb(247,250,255):Color.FromRgb(18,28,43);
        // Never fully clear, so the window can always be found and held.
        face.Background=new SolidColorBrush(tint,solid);
        TransparencyLevelHint=choice.Blur?[WindowTransparencyLevel.Blur,WindowTransparencyLevel.AcrylicBlur,WindowTransparencyLevel.Transparent]:[WindowTransparencyLevel.Transparent];
        TransparencyBackgroundFallback=new SolidColorBrush(tint);
        RequestedThemeVariant=choice.Light?Avalonia.Styling.ThemeVariant.Light:Avalonia.Styling.ThemeVariant.Dark;
    }

    TextBlock T(string text,double size,IBrush ink,bool bold=false)=>new(){Text=text,FontSize=size,Foreground=ink,FontWeight=bold?FontWeight.SemiBold:FontWeight.Normal,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap};
    /// <summary>A name with its figure: beside each other when wide, at both ends of the row when tall.</summary>
    Control Fact(string name,string value,IBrush ink,double size)
    {
        var row=new DockPanel{HorizontalSpacing=5};var figure=T(value,size,ink,true);var label=T(name,11,Quiet);
        DockPanel.SetDock(label,Dock.Left);row.Children.Add(label);figure.HorizontalAlignment=choice.Tall?HorizontalAlignment.Right:HorizontalAlignment.Left;row.Children.Add(figure);
        AutomationProperties.SetName(row,name+" "+value);return row;
    }
    Control Row(Control[] parts,Thickness margin=default)
    {
        if(choice.Tall){var two=new UniformGridOf(2,12);foreach(var p in parts)two.Children.Add(p);two.Margin=margin;return two;}
        var row=new Grid{Margin=margin};for(int i=0;i<parts.Length;i++){if(i>0)row.ColumnDefinitions.Add(new(1,GridUnitType.Star));row.ColumnDefinitions.Add(new(GridLength.Auto));Grid.SetColumn(parts[i],i*2);row.Children.Add(parts[i]);}
        return row;
    }
    sealed class UniformGridOf : Grid
    {
        readonly int columns;internal UniformGridOf(int columns,double gap){this.columns=columns;ColumnSpacing=gap;for(int i=0;i<columns;i++)ColumnDefinitions.Add(new(1,GridUnitType.Star));Children.CollectionChanged+=(_,_)=>Arrange();}
        void Arrange(){for(int i=0;i<Children.Count;i++){while(RowDefinitions.Count<=i/columns)RowDefinitions.Add(new(GridLength.Auto));SetColumn(Children[i],i%columns);SetRow(Children[i],i/columns);}}
    }
    Control Plan(GlassLimit l)
    {
        var box=new StackPanel();box.Children.Add(T(l.Plan,11.5,Ink,true));box.Children.Add(Bar("5h",l.FiveHours,l.FiveResets,l.Plan));box.Children.Add(Bar("wk",l.Week,l.WeekResets,l.Plan));return box;
    }
    Control Bar(string span,double? left,string resets,string plan)
    {
        var row=new Grid{ColumnDefinitions=new("17,*,32,56"),Height=15};
        row.Children.Add(T(span,10.5,Quiet));
        var ink=left is double d?Left(d):Quiet;double part=Math.Clamp(left??0,0,100);
        var bar=new Grid{Height=4,ColumnDefinitions=[new(part,GridUnitType.Star),new(100-part,GridUnitType.Star)],VerticalAlignment=VerticalAlignment.Center};
        var full=new Border{Background=Track,CornerRadius=new(2)};Grid.SetColumnSpan(full,2);bar.Children.Add(full);
        if(part>0)bar.Children.Add(new Border{Background=ink,CornerRadius=new(2),MinWidth=3});
        Grid.SetColumn(bar,1);row.Children.Add(bar);
        var figure=T(left is double v?$"{v:0}%":"–",11,ink,true);figure.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(figure,2);row.Children.Add(figure);
        var when=T(left==null?"no data":resets,10.5,Quiet);when.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(when,3);row.Children.Add(when);
        AutomationProperties.SetName(row,$"{plan} {(span=="wk"?"week":"5 hours")}: {(left is double x?$"{x:0} percent left, starts again {resets}":"no data")}");return row;
    }

    void Draw()
    {
        var f=facts;string N(double? v,string form="0.0")=>v is double d&&f!.Fresh?d.ToString(form,CultureInfo.InvariantCulture):"–";
        var all=new StackPanel{Spacing=4,Width=choice.Tall?190:440};
        if(f==null)all.Children.Add(T("Reading your computer",12,Quiet));
        else
        {
            var top=new List<Control>();
            if(!choice.Tall)top.Add(new Path{Data=Geometry.Parse("M0,9 L6,9 9,2 13,15 16,6 18,9 26,9"),StrokeThickness=2,StrokeJoin=PenLineJoin.Round,VerticalAlignment=VerticalAlignment.Center,Stroke=new LinearGradientBrush{StartPoint=new(0,0,RelativeUnit.Relative),EndPoint=new(1,0,RelativeUnit.Relative),GradientStops=[new(Color.Parse("#22c3ee"),0),new(Color.Parse("#a24bff"),1)]}});
            double big=choice.Tall?12.5:15;
            top.Add(Fact("GPU",N(f.Gpu,"0")+(f.Gpu!=null&&f.Fresh?"%":""),f.Fresh?Used(f.Gpu,75,90):Quiet,big));
            top.Add(Fact("VRAM",N(f.Vram)+(f.Vram!=null&&f.VramMax is double max&&f.Fresh?$"/{max:0}":""),Ink,big));
            top.Add(Fact("RAM free",N(f.RamFree),Ink,big));
            top.Add(Fact(f.Heat==null?"Heat":f.Hottest,N(f.Heat,"0")+(f.Heat!=null&&f.Fresh?"°":""),f.Fresh&&f.Heat!=null?Used(f.Heat,f.HeatLimit-7,f.HeatLimit):Quiet,big));
            all.Children.Add(Row([..top]));
            if(f.Problem!=null)all.Children.Add(T("■ "+f.Problem,11.5,Bad,true));
            if(choice.Tall)foreach(var l in f.Limits)all.Children.Add(Plan(l));
            else{var plans=new UniformGridOf(Math.Max(1,f.Limits.Count),14);foreach(var l in f.Limits)plans.Children.Add(Plan(l));all.Children.Add(plans);}
            var counts=new List<Control>{Fact("Agents",f.Agents?.ToString(CultureInfo.InvariantCulture)??"–",Ink,11.5),Fact(choice.Tall?"Tokens":"Agent tokens",GlassFacts.Count(f.AgentTokens),Ink,11.5),Fact("Local",GlassFacts.Count(f.LocalTokens),Ink,11.5)};
            if(f.VllmTokens>0)counts.Add(Fact("vLLM",GlassFacts.Count(f.VllmTokens),Ink,11.5));
            counts.Add(Fact("Spawns",f.Spawns?.ToString(CultureInfo.InvariantCulture)??"–",Ink,11.5));counts.Add(Fact("Models",f.Models.ToString(CultureInfo.InvariantCulture),Ink,11.5));
            line=Row([..counts]);line.Opacity=hints.Opacity>0?0:1;
            var foot=new Grid{MinHeight=choice.Tall?50:24};foot.Children.Add(line);if(hints.Parent is Panel old)old.Children.Remove(hints);foot.Children.Add(hints);all.Children.Add(foot);
        }
        // A soft shadow keeps the text readable over a busy window.
        all.Effect=new DropShadowEffect{BlurRadius=3,OffsetX=0,OffsetY=0,Opacity=choice.Light?.7:.8,Color=choice.Light?Colors.White:Colors.Black};
        face.BorderBrush=f?.Problem!=null?Bad:Of("#48bed2f5","#663c557d");face.Child=all;
    }

    // ---------- the controls, shown while it is pointed at ----------
    Slider? clear;
    void Controls()
    {
        Button Small(string name,string shape,Action press,bool? on=null)
        {
            var b=new Button{Content=new Path{Data=Geometry.Parse(shape),Stroke=Ink,StrokeThickness=1.5,Width=15,Height=15,Stretch=Stretch.None},Padding=new(5),MinWidth=26,Height=24,Background=on==true?Track:Brushes.Transparent,BorderThickness=new(0),CornerRadius=new(6)};
            ToolTip.SetTip(b,name);AutomationProperties.SetName(b,name);b.Click+=(_,_)=>press();return b;
        }
        void Again(){keep();Clearness();Controls();Draw();}
        clear=new Slider{Height=32,Minimum=0,Maximum=GlassChoice.Clearest,Value=choice.Clear,SmallChange=5,LargeChange=10,MinWidth=70,Margin=new(6,3,6,-11),VerticalAlignment=VerticalAlignment.Center};AutomationProperties.SetName(clear,"How see-through");ToolTip.SetTip(clear,"How see-through");
        foreach(var gap in new[]{"SliderPreContentMargin","SliderPostContentMargin"})clear.Resources[gap]=new GridLength(0);clear.Resources["SliderHorizontalThumbWidth"]=clear.Resources["SliderHorizontalThumbHeight"]=14d;
        foreach(var state in new[]{"","PointerOver","Pressed"}){clear.Resources["SliderTrackValueFill"+state]=clear.Resources["SliderThumbBackground"+state]=Of("#a78bfa","#6b46c9");clear.Resources["SliderTrackFill"+state]=Track;}
        clear.ValueChanged+=(_,e)=>{choice.Clear=(int)Math.Round(e.NewValue);Clearness();};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,HorizontalAlignment=HorizontalAlignment.Center};
        buttons.Children.Add(Small(choice.Blur?"Don't blur what is behind":"Blur what is behind","M7.5,1 C10,5 12,7 12,10 A4.5,4.5 0 0 1 3,10 C3,7 5,5 7.5,1 Z",()=>{choice.Blur=!choice.Blur;Again();},choice.Blur));
        buttons.Children.Add(Small(choice.Tall?"Make it wide":"Make it tall",choice.Tall?"M1,4 H14 V11 H1 Z":"M4,1 H11 V14 H4 Z",()=>{choice.Tall=!choice.Tall;Again();}));
        buttons.Children.Add(Small(choice.Light?"Dark colours":"Light colours",choice.Light?"M12.5,9.5 A6,6 0 1 1 6,2.2 A5,5 0 0 0 12.5,9.5 Z":"M7.5,4.5 A3,3 0 1 1 7.49,4.5 Z M7.5,0.5 V2 M7.5,13 V14.5 M0.5,7.5 H2 M13,7.5 H14.5 M2.6,2.6 L3.7,3.7 M11.3,11.3 L12.4,12.4 M12.4,2.6 L11.3,3.7 M3.7,11.3 L2.6,12.4",()=>{choice.Light=!choice.Light;Again();}));
        buttons.Children.Add(Small("Back to the dashboard","M9,1.5 H13.5 V6 M13.5,1.5 L8.8,6.2 M6,13.5 H1.5 V9 M1.5,13.5 L6.2,8.8",back));
        var bar=new DockPanel();
        if(choice.Tall){DockPanel.SetDock(buttons,Dock.Bottom);bar.Children.Add(buttons);bar.Children.Add(clear);}
        else{var label=T("See-through",11,Quiet);DockPanel.SetDock(label,Dock.Left);DockPanel.SetDock(buttons,Dock.Right);bar.Children.Add(label);bar.Children.Add(buttons);bar.Children.Add(clear);}
        hints.Child=bar;
    }
    void Hints(bool on){hints.Opacity=on?1:0;hints.IsHitTestVisible=on;if(line!=null)line.Opacity=on?0:1;if(!on)keep();}
}
