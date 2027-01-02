using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiPulse;

/// <summary>
/// The web interface, served to this computer only, and to the people on a list when it has its own address behind Cloudflare Access. Started with --web it shows real data, with --demo invented data.
/// It never opens the folder of another AI Pulse for writing.
/// </summary>
internal static class WebMode
{
    internal const int DefaultPort=11450;
    /// <summary>Marks a request that came through the web address, not from this computer.</summary>
    const string Away="away";
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    /// <summary>The program may carry its mode in its name, so a double-click needs no shortcut.</summary>
    internal static bool Wanted(string[] args)=>args.Contains("--web")||args.Contains("--demo")||Opens(args);
    static bool Named(string[] args,string name)=>args.Length==0&&Path.GetFileNameWithoutExtension(Environment.ProcessPath??"")==name;
    /// <summary>AI Pulse opened the ordinary way. Anything else on the command line is a tool, a test or the classic window.</summary>
    internal static bool Opens(string[] args)
    {
        for(int i=0;i<args.Length;i++)
            if(args[i] is "--data-dir" or "--port" or "--after"){if(++i==args.Length)return false;}
            else if(args[i] is not ("--no-window" or "--tray"))return false;
        return true;
    }
    /// <summary>Shows the interface that already runs on this folder. False when there is none.</summary>
    internal static bool Show(string root)
    {
        try
        {
            string url="http://127.0.0.1:"+int.Parse(File.ReadAllText(Path.Combine(root,"web.port")).Trim())+"/";
            using var http=new HttpClient(new SocketsHttpHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(4)};
            if(JsonDocument.Parse(http.GetStringAsync(url+"health").GetAwaiter().GetResult()).RootElement.Str("app")!="ai-pulse")return false;
            OpenWindow(url);return true;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or FormatException or HttpRequestException or TaskCanceledException or JsonException){return false;}
    }
    static string? Value(string[] args,string name){int i=Array.IndexOf(args,name);return i<0?null:i+1<args.Length&&!args[i+1].StartsWith("--",StringComparison.Ordinal)?args[i+1]:throw new ArgumentException("Pass "+name+" followed by a value.");}

    internal static int Port(string[] args)=>int.TryParse(Value(args,"--port"),out int wanted)&&wanted is >0 and <=65535?wanted:DefaultPort;

    internal static int Run(string[] args)
    {
        bool demo=args.Contains("--demo")||Named(args,"AI Pulse demo"),own=!demo&&Opens(args)&&!Named(args,"AI Pulse new look");
        string source=Path.GetFullPath(Value(args,own?"--data-dir":"--source")??Paths.DefaultRoot);
        string root=own?source:demo?Path.Combine(Path.GetTempPath(),"ai-pulse-demo-"+Environment.ProcessId):Path.GetFullPath(Value(args,"--data-dir")??Path.TrimEndingDirectorySeparator(Paths.DefaultRoot)+" new look");
        int port=Port(args);bool window=!args.Contains("--no-window");
        if(demo)foreach(var old in Directory.EnumerateDirectories(Path.GetTempPath(),"ai-pulse-demo-*"))
            // A demo that was ended by force leaves its folder behind. Its number is the process that made it.
            if(int.TryParse(Path.GetFileName(old)["ai-pulse-demo-".Length..],out int id)&&!Alive(id))try{Directory.Delete(old,true);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        Paths.Initialize(["--data-dir",root]);
        // After a restart the program before this one still has to let go of the folder and the port.
        if(int.TryParse(Value(args,"--after"),out int before))try{using var old=Process.GetProcessById(before);old.WaitForExit(15000);}catch(ArgumentException){}
        FileStream? held=null,instance=null;
        try
        {
            try{held=new FileStream(Path.Combine(root,"web.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException)
            {
                // Already running: show that one.
                if(window&&File.Exists(Path.Combine(root,"web.port")))OpenWindow("http://127.0.0.1:"+File.ReadAllText(Path.Combine(root,"web.port")).Trim()+"/");
                return 0;
            }
            // The classic window and this one never look after the same history at once.
            if(root==source)
                try{instance=new FileStream(Path.Combine(root,"instance.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
                catch(IOException){if(InstanceActivation.TryShow())return 0;throw;}
            string next=Path.Combine(root,"restore-next.txt");
            string? restored=null;
            if(File.Exists(next)){string backup=File.ReadAllText(next);File.Delete(next);Storage.RestoreClosedDatabase(backup,Paths.Database);restored=Path.GetFileName(backup);}
            using var data=WebSource.Create(source,demo);using var api=new WebApi(data,source);
            data.Start();api.Start();
            if(restored!=null)api.Came("restore","Put back "+restored);else if(args.Contains("--after"))api.Came("restart","Restarted");
            WebApplication? app=null;
            for(int tries=0;app==null;tries++)
            {
                var candidate=Build(api,port+tries);
                try{candidate.StartAsync().GetAwaiter().GetResult();app=candidate;port+=tries;}
                catch(IOException)when(tries<20){candidate.DisposeAsync().AsTask().GetAwaiter().GetResult();}
            }
            File.WriteAllText(Path.Combine(root,"web.port"),port.ToString());
            string url=$"http://127.0.0.1:{port}/";Console.WriteLine("AI Pulse is open at "+url);
            using var ended=new CancellationTokenSource();
            app.Lifetime.ApplicationStopping.Register(ended.Cancel);api.StopRequested+=()=>ended.Cancel();
            var shown=window&&!args.Contains("--after")?OpenWindow(url):null; // after a restart the window is still there
            void Wait()
            {
            // With a window of its own the program ends soon after the last page is closed, unless it stays by the clock. Without one it runs until it is stopped.
            while(!ended.IsCancellationRequested)
            {
                ended.Token.WaitHandle.WaitOne(5000);
                if(window&&!(Tray.Ready&&api.TrayOn)&&J.Now-api.LastRequest>(shown==null?600:shown.HasExited?30:8*3600))break;
            }
            }
            // The icon by the clock needs the main thread, so the waiting moves to another one.
            if(OperatingSystem.IsWindows()&&(window||args.Contains("--tray"))){api.OpenDashboard=()=>OpenWindow(url);Tray.Run(Wait,()=>OpenWindow(url),()=>api.Glass(),ended.Cancel);}else Wait();
            app.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return 0;
        }
        finally
        {
            instance?.Dispose();held?.Dispose();
            if(demo)try{Directory.Delete(root,true);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
    }

    static bool Alive(int id){try{using var p=Process.GetProcessById(id);return !p.HasExited;}catch(ArgumentException){return false;}}

    internal static WebApplication Build(WebApi api,int port)
    {
        var builder=WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k=>{k.Listen(api.Server==null?IPAddress.Loopback:IPAddress.Any,port);k.AddServerHeader=false;k.Limits.MaxRequestBodySize=1024*1024;});
        var app=builder.Build();var access=api.Access;var server=api.Server;
        app.Use(async(context,next)=>
        {
            var h=context.Response.Headers;
            h.ContentSecurityPolicy="default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            h.XContentTypeOptions="nosniff";h["Referrer-Policy"]="no-referrer";h.CacheControl="no-store";h["Cross-Origin-Resource-Policy"]="same-origin";
            // On a server the door answers first: nobody reaches anything below without being signed in and on the list.
            if(server!=null&&!await server.Door.Opens(context,server.Ready))return;
            // Another site can neither read this page through a changed DNS name nor send it commands.
            string host=context.Request.Host.Value??"";
            bool remote=server==null&&access!=null&&string.Equals(host,access.Host,StringComparison.OrdinalIgnoreCase);
            if(server==null&&!remote&&host!="127.0.0.1:"+port&&host!="localhost:"+port){context.Response.StatusCode=403;return;}
            // Through the tunnel every request carries Cloudflare's token, and every one is checked.
            if(remote&&!await access!.Allows(context.Request.Headers["Cf-Access-Jwt-Assertion"].ToString(),context.RequestAborted)){context.Response.StatusCode=403;await context.Response.WriteAsync("Sign in with an account that is allowed here.");return;}
            context.Items[Away]=remote;
            bool post=HttpMethods.IsPost(context.Request.Method);string origin=context.Request.Headers.Origin.ToString();
            if(origin!=""&&!string.Equals(origin,server!=null?server.Door.Url:(remote?"https://":"http://")+host,StringComparison.OrdinalIgnoreCase)||post&&context.Request.Headers["X-AI-Pulse"]!="1"||context.Request.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site"&&context.Request.Path!="/"){context.Response.StatusCode=403;return;}
            // Command Center only looks: that must not keep the program open after its window is closed.
            if(context.Request.Path.StartsWithSegments("/api")&&!context.Request.Headers.ContainsKey("X-AI-Pulse-Reader"))api.LastRequest=J.Now;
            try{await next();}
            catch(OperationCanceledException)when(context.RequestAborted.IsCancellationRequested){}
            catch(Exception e)when(!context.Response.HasStarted)
            {
                bool known=e is WebDataException or InvalidDataException or ArgumentException;if(!known)Paths.Log("web "+context.Request.Path,e);
                context.Response.StatusCode=known?400:500;await context.Response.WriteAsJsonAsync(new{error=known?e.Message:e is InvalidOperationException?e.Message:"This could not be read just now."},Json);
            }
        });
        foreach(var (path,file,type) in new[]{("/","index.html","text/html; charset=utf-8"),("/app.css","app.css","text/css; charset=utf-8"),("/wordmark.png","wordmark.png","image/png"),("/charts.js","charts.js","text/javascript; charset=utf-8"),("/pulse.js","pulse.js","text/javascript; charset=utf-8"),("/pages.js","pages.js","text/javascript; charset=utf-8"),("/app.js","app.js","text/javascript; charset=utf-8"),("/icon.png","pulse.png","image/png")})
        {
            var bytes=Asset(file);app.MapGet(path,()=>Results.Bytes(bytes,type));
        }
        app.MapGet("/health",()=>Results.Json(new{app="ai-pulse",version=Version,mode=api.Mode,tray=Tray.Ready},Json));
        app.MapGet("/api/{page}",async(string page,HttpContext context)=>Results.Json(await api.Get(page,context.Request.Query,context.RequestAborted),Json));
        // A server has no screen to open a folder on, so its files are downloaded.
        if(server!=null)app.MapGet("/file/{name}",(string name)=>api.Made(name) is {} file?Results.File(file,"application/octet-stream",Path.GetFileName(file)):Results.NotFound());
        app.MapPost("/api/do/{action}",async(string action,HttpContext context)=>
        {
            using var body=await JsonDocument.ParseAsync(context.Request.Body,cancellationToken:context.RequestAborted);
            if(context.Items[Away] is true&&CfAccess.Refuses(action,body.RootElement))return Results.Json(new{error="This can only be done on the computer AI Pulse runs on."},Json,statusCode:403);
            if(server!=null&&WebServer.Refuses(action))return Results.Json(new{error="This can't be done from the page of a server. The server guide shows how."},Json,statusCode:403);
            return Results.Json(await api.Do(action,body.RootElement,context.RequestAborted),Json);
        });
        return app;
    }
    internal static string Version=>typeof(WebMode).Assembly.GetName().Version?.ToString(3)??"";
    static byte[] Asset(string name)
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("web/"+name)??throw new FileNotFoundException(name);
        using var memory=new MemoryStream();stream.CopyTo(memory);return memory.ToArray();
    }
    /// <summary>A window without browser controls when Edge or Chrome is there, otherwise the default browser. Null when its life can't be followed.</summary>
    static Process? OpenWindow(string url)
    {
        try
        {
            if(OperatingSystem.IsWindows())
                foreach(var browser in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.LocalApplicationData}.SelectMany(f=>new[]{@"Microsoft\Edge\Application\msedge.exe",@"Google\Chrome\Application\chrome.exe"}.Select(p=>Path.Combine(Environment.GetFolderPath(f),p))))
                    if(File.Exists(browser))return Process.Start(new ProcessStartInfo(browser){ArgumentList={"--app="+url,"--user-data-dir="+Path.Combine(Paths.Root,"window"),"--no-first-run","--no-default-browser-check","--window-size=1480,940"},UseShellExecute=false});
            Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
        }
        catch(Exception e)when(e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException){Paths.Log("web-window",e);}
        return null;
    }
}
