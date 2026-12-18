using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiPulse;

public sealed class Gateway(Storage db,Ollama ollama,AppSettings settings,bool fullPassthrough=false,int? relayPort=null,UsageRelayClient? relay=null) : IAsyncDisposable
{
    const string ObservationHeader="X-AIPULSE-Observation";
    public const string AgentHeader="X-Agent-Name",RunHeader="X-Agent-Run";
    // Requests currently streaming through this gateway, for live "agents working now".
    public System.Collections.Concurrent.ConcurrentDictionary<string,InFlightRequest> InFlight {get;}=new();
    public Action<WebApplication>? Configure {get;set;}
    readonly Dictionary<IPAddress,WebApplication> listeners=new();
    readonly HttpClient client=new(new SocketsHttpHandler{AllowAutoRedirect=false}){Timeout=Timeout.InfiniteTimeSpan};
    readonly HttpClient localClient=new(new SocketsHttpHandler{AllowAutoRedirect=false,UseProxy=false}){Timeout=Timeout.InfiniteTimeSpan};
    internal string InstanceId {get;}=Guid.NewGuid().ToString("N");
    public string Status{get;private set;}="Disabled";
    internal bool IsListening=>listeners.Count>0;
    internal static IPAddress[] Loopbacks=>Socket.OSSupportsIPv6?[IPAddress.Loopback,IPAddress.IPv6Loopback]:[IPAddress.Loopback];
    internal static string LocalUrl(IPAddress address,int port)=>new UriBuilder("http",address.ToString(),port).Uri.GetLeftPart(UriPartial.Authority);
    public async Task Start(CancellationToken ct)
    {
        if(!settings.EnableGateway)return;
        var addresses=fullPassthrough?Loopbacks:[IPAddress.Loopback];
        if(addresses.All(listeners.ContainsKey))return;
        foreach(var address in addresses.Where(address=>!listeners.ContainsKey(address)))
        {
            WebApplication? app=null;
            try
            {
                var builder=WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseKestrel(options=>
                {
                    options.Listen(address,settings.GatewayPort);
                    options.Limits.MaxRequestBodySize=fullPassthrough?null:16*1024*1024;
                });
                app=builder.Build();
                app.MapGet("/health",()=>Results.Json(new{service="AI Pulse observation gateway",version=typeof(Gateway).Assembly.GetName().Version?.ToString(3),store=db.StoreId,relay=fullPassthrough?InstanceId:null}));
                Configure?.Invoke(app);
                app.MapFallback("/{**path}",Forward);
                await app.StartAsync(ct);
                listeners.Add(address,app);
            }
            catch(Exception e)
            {
                if(app!=null)await app.DisposeAsync();
                if(e is OperationCanceledException&&ct.IsCancellationRequested)throw;
                if(e is not IOException||Status=="Disabled")Paths.Log("gateway-start",e);
            }
        }
        string previous=Status;
        var listening=addresses.Where(listeners.ContainsKey).Select(address=>LocalUrl(address,settings.GatewayPort)).ToArray();
        var unavailable=addresses.Where(address=>!listeners.ContainsKey(address)).Select(address=>LocalUrl(address,settings.GatewayPort)).ToArray();
        Status=IsListening?"Listening on "+string.Join(", ",listening):"Port unavailable";
        if(unavailable.Length>0)Status+=" · unavailable: "+string.Join(", ",unavailable);
        if(previous!=Status)
            db.SourceState("Ollama gateway",IsListening?(unavailable.Length==0?"Ready":"Degraded"):"Error",Status);
    }
    async Task Forward(HttpContext context)
    {
        if(context.Request.Headers.TryGetValue("Origin",out var origin)&&origin.Count>0&&origin.ToString()!=$"http://127.0.0.1:{settings.GatewayPort}"&&origin.ToString()!=$"http://localhost:{settings.GatewayPort}"&&origin.ToString()!=$"http://[::1]:{settings.GatewayPort}"){context.Response.StatusCode=403;return;}
        string path=context.Request.Path.Value??"";
        var inference=new[]{"/api/chat","/api/generate","/api/embed","/api/embeddings","/v1/chat/completions","/v1/completions","/v1/embeddings","/v1/responses","/v1/messages"};
        bool generation=context.Request.Method=="POST"&&inference.Contains(path);
        var allowed=inference.Concat(new[]{"/api/tags","/api/ps","/api/show","/api/version","/v1/models"});
        if(!fullPassthrough&&(!allowed.Contains(path)||context.Request.Method is not ("GET" or "POST"))){context.Response.StatusCode=404;return;}
        if(generation&&!(context.Request.ContentType??"").StartsWith("application/json",StringComparison.OrdinalIgnoreCase)){context.Response.StatusCode=415;return;}
        string model="",id=Guid.NewGuid().ToString("N"),outcome="Usage unavailable";long start=J.Now,startMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var watch=System.Diagnostics.Stopwatch.StartNew();var usage=new InferenceUsageObserver();bool active=false,observe=true,streaming=false;double? firstChunk=null;int httpStatus=0;
        // Optional attribution from agent frameworks: identifiers only, never content.
        string agent=AgentLabel.Clean(context.Request.Headers[AgentHeader].FirstOrDefault()??context.Request.Headers["X-AIPULSE-Agent"].FirstOrDefault()),run=AgentLabel.Clean(context.Request.Headers[RunHeader].FirstOrDefault()??context.Request.Headers["X-AIPULSE-Run"].FirstOrDefault());
        if(generation&&fullPassthrough)context.Response.Headers[ObservationHeader]="relay";
        try
        {
            string target=relay?.Runtime?.Select(settings.OllamaUrl)??settings.OllamaUrl;
            using var request=new HttpRequestMessage(new HttpMethod(context.Request.Method),Ollama.Validate(target)+path+context.Request.QueryString);
            if(generation)
            {
                using var buffer=new MemoryStream();byte[] bytes=new byte[16384];int n;
                while((n=await context.Request.Body.ReadAsync(bytes,context.RequestAborted))>0){if(buffer.Length+n>16*1024*1024){context.Response.StatusCode=413;return;}buffer.Write(bytes,0,n);}
                byte[] body=buffer.ToArray();
                try
                {
                    var node=JsonNode.Parse(body);model=node?["model"]?.GetValue<string>()??"";
                    // Ollama-native endpoints stream by default; OpenAI-compatible ones only on request.
                    streaming=node?["stream"] is JsonValue s&&s.TryGetValue<bool>(out bool requested)?requested:path is "/api/chat" or "/api/generate";
                    if(path is "/v1/chat/completions" or "/v1/completions"&&node?["stream"]?.GetValue<bool>()==true)
                    {var options=node["stream_options"] as JsonObject??new();options["include_usage"]=true;node["stream_options"]=options;body=System.Text.Encoding.UTF8.GetBytes(node.ToJsonString());}
                }catch(Exception e)when(e is JsonException or InvalidOperationException){}
                request.Content=new ByteArrayContent(body);
                ollama.Active.AddOrUpdate(model,1,(_,n)=>n+1);active=true;InFlight[id]=new(agent,run,model,startMs);
            }
            else if(context.Request.ContentLength>0||context.Request.Headers.ContainsKey("Transfer-Encoding"))request.Content=new StreamContent(context.Request.Body);
            if(request.Content!=null)request.Content.Headers.TryAddWithoutValidation("Content-Type",context.Request.ContentType??"application/json");
            foreach(string name in new[]{"Range","If-None-Match","Accept",AgentHeader,RunHeader})if(context.Request.Headers.TryGetValue(name,out var h))request.Headers.TryAddWithoutValidation(name,h.ToArray());
            // Configured Ollama only. Never forward client account credentials or cookies.
            using var response=await (request.RequestUri!.IsLoopback?localClient:client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,context.RequestAborted);
            // Only the configured loopback relay can take ownership from this gateway.
            // If plain Ollama holds the same port, the desktop gateway still records.
            if(generation&&request.RequestUri is {IsLoopback:true,Scheme:"http"} upstream&&upstream.Port==(relay?.Runtime?.Port??relayPort)&&
               response.Headers.TryGetValues(ObservationHeader,out var markers)&&markers.Contains("relay"))observe=false;
            context.Response.StatusCode=httpStatus=(int)response.StatusCode;context.Response.ContentType=response.Content.Headers.ContentType?.ToString()??"application/json";
            foreach(string name in new[]{"Content-Range","ETag","Location"})if(response.Headers.TryGetValues(name,out var v)||response.Content.Headers.TryGetValues(name,out v))context.Response.Headers[name]=v.ToArray();
            outcome=response.IsSuccessStatusCode?"Usage unavailable":"HTTP "+(int)response.StatusCode;
            using var incoming=await response.Content.ReadAsStreamAsync(context.RequestAborted);var chunk=new byte[16384];int read;
            while((read=await incoming.ReadAsync(chunk,context.RequestAborted))>0)
            {
                if(generation&&observe){firstChunk??=watch.Elapsed.TotalSeconds;usage.Feed(chunk.AsSpan(0,read));}
                await context.Response.Body.WriteAsync(chunk.AsMemory(0,read),context.RequestAborted);await context.Response.Body.FlushAsync(context.RequestAborted);
            }
            if(generation&&observe){usage.Finish();if(response.IsSuccessStatusCode&&usage.HasInput&&(usage.HasOutput||path.Contains("embed")))outcome="Completed";else if(usage.HasInput||usage.HasOutput)outcome="Partial usage";}
        }
        catch(OperationCanceledException){outcome="Cancelled · usage incomplete";}
        catch(Exception e){Paths.Log("gateway-request",e);outcome="Failed · usage unavailable";if(!context.Response.HasStarted){context.Response.StatusCode=502;await context.Response.WriteAsJsonAsync(new{error="AI Pulse could not reach the configured Ollama server."});}}
        finally
        {
            if(active){ollama.Active.AddOrUpdate(model,0,(_,n)=>Math.Max(0,n-1));InFlight.TryRemove(id,out _);}
            if(generation&&observe&&active)
            {
                db.PutUsage(new("ollama:"+id,"Ollama",usage.Model==""?model:usage.Model,"",start,usage.Input,usage.Output,usage.Cached,usage.CacheWrite,usage.Reasoning,watch.Elapsed.TotalMilliseconds,usage.Rate,outcome));
                // Streaming: first body chunk is the first token. Otherwise use server-reported load + prompt time.
                double? ttft=streaming?firstChunk:usage.PromptSeconds is double ps?ps+(usage.LoadSeconds??0):null;
                db.PutTrace(new("ollama:"+id,"Ollama",usage.Model==""?model:usage.Model,agent,run,startMs,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),ttft,usage.PromptSeconds,usage.GenerateSeconds,usage.LoadSeconds,usage.Input,usage.Output,httpStatus,outcome));
                db.SourceState("Ollama gateway",outcome=="Completed"?"Receiving":"Incomplete",outcome=="Completed"?"Provider-reported request counts captured. Unrouted requests remain invisible.":outcome,J.Now);
            }
        }
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            await Task.WhenAll(listeners.Values.Select(async app=>
            {
                try{await app.StopAsync();}
                finally{await app.DisposeAsync();}
            }));
        }
        finally{client.Dispose();localClient.Dispose();}
    }
}

public record InFlightRequest(string Agent,string Run,string Model,long StartMs);
