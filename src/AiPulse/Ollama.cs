using System.Text.Json;
using System.Collections.Concurrent;

namespace AiPulse;

public sealed class Ollama : IDisposable
{
    internal const string DirectIpv6Host="This PC · direct IPv6";
    readonly HttpClient client=new(){Timeout=TimeSpan.FromSeconds(4)};
    readonly HttpClient localClient=new(new SocketsHttpHandler{AllowAutoRedirect=false,UseProxy=false}){Timeout=TimeSpan.FromSeconds(4)};
    public List<ModelInfo> Models {get;private set;}=[];
    public List<ModelInfo> Installed {get;private set;}=[];
    public Dictionary<string,string> Status {get;private set;}=[];
    readonly Dictionary<string,(string Url,List<ModelInfo> Models)> inventory=[];
    DateTime nextInventory=DateTime.MinValue;
    public ConcurrentDictionary<string,int> Active {get;}=new();
    readonly HashSet<string> aliases=[];
    /// <summary>Loaded model to its expiry time, which Ollama reports in fractions of a microsecond.</summary>
    internal static Dictionary<string,string> Residency(JsonElement root)
    {
        var found=new Dictionary<string,string>();
        if(root.Get("models") is {ValueKind:JsonValueKind.Array} list)foreach(var m in list.EnumerateArray())found[m.Str("name")]=m.Str("expires_at");
        return found;
    }
    /// <summary>True once two addresses showed a model with the identical expiry, until they load different models. An expiry moves with each request, so one difference proves nothing.</summary>
    internal bool SameServer(string url,Dictionary<string,string> relay,Dictionary<string,string> direct)
    {
        if(!relay.Keys.ToHashSet().SetEquals(direct.Keys))aliases.Remove(url);
        else if(direct.Any(m=>m.Value!=""&&relay[m.Key]==m.Value))aliases.Add(url);
        return aliases.Contains(url);
    }
    public async Task Poll(AppSettings settings,CancellationToken ct,int? relayPort=null,OllamaCaptureRuntime? capture=null)
    {
        string local=capture?.Select(settings.OllamaUrl)??settings.OllamaUrl;
        var endpoints=new List<Endpoint>{new("This PC",local)};
        endpoints.AddRange(settings.RemoteEndpoints);
        if(capture is {Fresh:true}&&OllamaCaptureRuntime.UsesCanonicalPort(settings.OllamaUrl,capture.Port))
        {
            // Preserve visibility of a separate Ollama instance without merging its residency with the relay's backend.
            foreach(var route in capture.Routes.Where(route=>route.Direct))
            {
                var uri=new Uri(route.Url);
                if(endpoints.Any(endpoint=>Uri.TryCreate(endpoint.Url,UriKind.Absolute,out var existing)&&existing==uri))continue;
                endpoints.Add(new(uri.HostNameType==UriHostNameType.IPv6?DirectIpv6Host:"This PC · direct IPv4",route.Url));
            }
        }
        Dictionary<string,string> localResidency=[];
        var models=new List<ModelInfo>();
        var status=new Dictionary<string,string>();
        bool refresh=DateTime.UtcNow>nextInventory;
        var activeEndpoints=endpoints.Select(endpoint=>endpoint.Name).ToHashSet();
        foreach(var previous in inventory.Keys.Where(name=>!activeEndpoints.Contains(name)).ToList())inventory.Remove(previous);
        foreach(var endpoint in endpoints)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var url=Validate(endpoint.Url);
                var http=new Uri(url).IsLoopback?localClient:client;
                using var response=await http.GetAsync(url+"/api/ps",ct);
                response.EnsureSuccessStatusCode();
                using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                var loadedNow=Residency(doc.RootElement);
                if(endpoint.Name=="This PC")localResidency=loadedNow;
                // The direct address can reach the same server as the relay. Counting it twice would double its memory.
                if(!endpoint.Name.StartsWith("This PC · direct",StringComparison.Ordinal)||!SameServer(endpoint.Url,localResidency,loadedNow))
                    models.AddRange(ReadLoaded(doc.RootElement,endpoint.Name));
                status[endpoint.Name]="Connected";
                bool known=inventory.TryGetValue(endpoint.Name,out var cached)&&cached.Url==url;
                if(!known)inventory.Remove(endpoint.Name);
                if(refresh||!known)
                {
                    try
                    {
                        using var tags=await http.GetAsync(url+"/api/tags",ct);
                        tags.EnsureSuccessStatusCode();
                        using var td=JsonDocument.Parse(await tags.Content.ReadAsStringAsync(ct));
                        var installed=td.RootElement.Get("models").EnumerateArray().Select(m=>new ModelInfo(endpoint.Name,m.Str("name"),"Installed",
                            m.Dbl("size")/1073741824,null,m.Get("details").Str("quantization_level"),m.Get("details").Num("context_length"),m.Str("digest"))).ToList();
                        inventory[endpoint.Name]=(url,installed);
                    }
                    catch(Exception e) when(!ct.IsCancellationRequested&&e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
                    {
                        // A tags lookup can fail independently of current model residency.
                    }
                }
            }
            catch(Exception e) when(!ct.IsCancellationRequested&&e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                if(inventory.TryGetValue(endpoint.Name,out var cached)&&cached.Url!=endpoint.Url.TrimEnd('/'))inventory.Remove(endpoint.Name);
                status[endpoint.Name]="Offline / unavailable";
            }
        }
        if(refresh)nextInventory=DateTime.UtcNow.AddMinutes(1);
        Models=models;
        Installed=endpoints.Where(e=>inventory.ContainsKey(e.Name)).SelectMany(e=>inventory[e.Name].Models).ToList();
        Status=status;
    }

    internal static Uri? DirectIpv6Endpoint(AppSettings settings,int? relayPort)
    {
        if(relayPort is not int port||!Uri.TryCreate(settings.OllamaUrl,UriKind.Absolute,out var local)||
            local.Scheme!="http"||!local.IsLoopback||local.HostNameType==UriHostNameType.IPv6||
            local.Port!=port||local.AbsolutePath!="/")return null;
        var direct=new Uri($"http://[::1]:{port}");
        return settings.RemoteEndpoints.Any(endpoint=>Uri.TryCreate(endpoint.Url,UriKind.Absolute,out var configured)&&configured==direct)
            ?null:direct;
    }

    List<ModelInfo> ReadLoaded(JsonElement document,string host)
    {
        var models=new List<ModelInfo>();
        foreach(var item in document.Get("models").EnumerateArray())
        {
            var name=item.Str("name",item.Str("model"));
            if(string.IsNullOrWhiteSpace(name))continue;
            bool active=host=="This PC"&&(Active.GetValueOrDefault(name)>0||
                name.EndsWith(":latest",StringComparison.Ordinal)&&Active.GetValueOrDefault(name[..^7])>0);
            models.Add(new(host,name,active?"Generating":"Loaded",item.Dbl("size")/1073741824,
                item.Dbl("size_vram")/1073741824,item.Get("details").Str("quantization_level"),item.Num("context_length"),item.Str("digest")));
        }
        return models;
    }
    public static string Validate(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https")||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!="")throw new InvalidOperationException("Use an HTTP(S) endpoint without credentials, query or fragment.");
        return url.TrimEnd('/');
    }
    public void ApplySnapshot(List<ModelInfo> models,List<ModelInfo> installed,Dictionary<string,string> status,Dictionary<string,int>? active=null){Models=models;Installed=installed;Status=status;Active.Clear();if(active!=null)foreach(var item in active)Active[item.Key]=item.Value;}
    public void Dispose(){client.Dispose();localClient.Dispose();}
}
