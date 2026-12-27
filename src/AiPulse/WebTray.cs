using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;

namespace AiPulse;

/// <summary>The icon by the clock, for the web interface: open the window, open the small window, or quit.</summary>
internal static class Tray
{
    internal static bool Ready {get;private set;}
    static Action? wait,open,small,quit;static GlassWindow? glass;
    /// <summary>Shows the icon while <paramref name="work"/> runs on another thread. When there is no place for an icon, the work runs without one.</summary>
    internal static void Run(Action work,Action openWindow,Action smallWindow,Action quitApp)
    {
        wait=work;open=openWindow;small=smallWindow;quit=quitApp;
        try{AppBuilder.Configure<Icon>().UsePlatformDetect().StartWithClassicDesktopLifetime([],ShutdownMode.OnExplicitShutdown);}
        catch(Exception e)when(!Ready){Paths.Log("web-tray",e);work();}
        finally{Ready=false;}
    }
    static DashboardPicture? page;static bool moving;static (string Host,GlassWindow Window)? warm;static Task rehearsal=Task.CompletedTask;
    /// <summary>Gets the glass window ready with its readings before it is asked for, so it moves at once.</summary>
    internal static void WarmGlass(string host,Func<GlassWindow> make){if(Ready)Dispatcher.UIThread.Post(()=>{
        if(glass!=null||moving)return;
        try{if(warm is not {} w||w.Host!=host){warm?.Window.Close();warm=(host,make());GlassLens.Warm();rehearsal=warm.Value.Window.Rehearse();}else _=w.Window.Read();}catch(Exception e){warm=null;Paths.Log("glass",e);}});}
    /// <summary>
    /// Shows the glass window, or brings the one that is open to the front. When it takes over from the dashboard,
    /// the dashboard shrinks into it: <paramref name="from"/> is its picture and <paramref name="away"/> puts the real one away.
    /// </summary>
    internal static void ShowGlass(string host,Func<GlassWindow> make,DashboardPicture? from=null,Func<Task>? away=null)=>Dispatcher.UIThread.Post(async()=>
    {
        async Task Leave(){if(away!=null){await away();away=null;}}
        if(glass!=null||moving){glass?.Activate();await Leave();return;}
        moving=true;
        try
        {
            await rehearsal;page?.Picture.Dispose();page=from;var next=glass=warm is {} w&&w.Host==host?w.Window:make();warm=null;next.Near=from?.Place;next.Closed+=(_,_)=>glass=null;
            if(from==null||!Moves(next)){next.Show();await Leave();return;}
            GlassMove.T("made");next.Hidden(true);next.Show();GlassMove.T("show knows="+next.Knows);if(!next.Knows)await next.Read();GlassMove.T("read");await next.Settle();GlassMove.T("settled");
            await GlassMove.Run(next,from,true,Leave,()=>{next.Hidden(false);return Task.CompletedTask;});
        }
        catch(Exception e){Paths.Log("glass",e);if(glass is {} left)left.Hidden(false);else open?.Invoke();}
        finally{moving=false;}
    });
    /// <summary>Lets the small window grow back into the dashboard. <paramref name="home"/> brings the real one back.</summary>
    internal static void GrowBack(Func<Task> home)=>Dispatcher.UIThread.Post(async()=>
    {
        if(glass is not {} now||moving)return;moving=true;
        try
        {
            if(page is {} to&&Moves(now)){try{await GlassMove.Run(now,to,false,()=>{now.Hidden(true);return Task.CompletedTask;},home);now.Close();return;}catch(Exception e)when(e is InvalidOperationException or ArgumentException){Paths.Log("glass-move",e);}}
            now.Close();await home();
        }
        catch(Exception e){Paths.Log("glass",e);now.Close();}
        finally{moving=false;page?.Picture.Dispose();page=null;}
    });
    /// <summary>Not when Windows is set to show no animations, and not between screens of a different scale.</summary>
    static bool Moves(GlassWindow window)=>SmallWindow.Animations&&window.Screens.All.Select(s=>s.Scaling).Distinct().Count()<=1;
    internal static void CloseGlass(){if(Ready)Dispatcher.UIThread.Post(()=>{if(!moving)glass?.Close();});}
    internal static NativeMenu Menu()
    {
        var menu=new NativeMenu();
        void Add(string text,Action? action){var item=new NativeMenuItem(text);item.Click+=(_,_)=>action?.Invoke();menu.Items.Add(item);}
        Add("Open AI Pulse",open);Add("Small window",small);menu.Items.Add(new NativeMenuItemSeparator());Add("Quit AI Pulse",quit);return menu;
    }
    sealed class Icon : Application
    {
        public override void Initialize()=>Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        public override void OnFrameworkInitializationCompleted()
        {
            var life=(IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
            var icon=new TrayIcon{ToolTipText="AI Pulse",Menu=Menu(),Icon=new WindowIcon(AssetLoader.Open(new Uri("avares://AiPulse/Assets/pulse.ico"))),IsVisible=true};
            icon.Clicked+=(_,_)=>open?.Invoke();TrayIcon.SetIcons(this,[icon]);Ready=true;
            _=Task.Run(()=>{try{wait!();}catch(Exception e){Paths.Log("web-wait",e);}finally{Dispatcher.UIThread.Post(()=>life.Shutdown());}});
            base.OnFrameworkInitializationCompleted();
        }
    }
}
