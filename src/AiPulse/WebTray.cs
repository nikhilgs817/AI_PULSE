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
    /// <summary>Shows the glass window, or brings the one that is open to the front.</summary>
    internal static void ShowGlass(Func<GlassWindow> make)=>Dispatcher.UIThread.Post(()=>
    {
        if(glass!=null){glass.Activate();return;}
        try{glass=make();glass.Closed+=(_,_)=>glass=null;glass.Show();}catch(Exception e){glass=null;Paths.Log("glass",e);open?.Invoke();}
    });
    internal static void CloseGlass(){if(Ready)Dispatcher.UIThread.Post(()=>glass?.Close());}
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
