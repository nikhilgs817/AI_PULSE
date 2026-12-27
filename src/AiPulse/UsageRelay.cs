using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace AiPulse;

public sealed class UsageRelayConfig
{
    public int ListenPort{get;set;}=11434;
    public int BackendPort{get;set;}=11436;
    public string OllamaExecutable{get;set;}="";
    public bool LaunchBackend{get;set;}
    public string ReadKey{get;set;}=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}
public record RelayBatch(string Stream,List<SyncEvent> Events,long FirstSequence,long LatestSequence);
public record RelayBackfill(BaselineCursor Cursor,long ThroughSequence);

// A separate, unprivileged process owns the canonical Ollama port and durable metadata
// ledger. It never shares a writable pulse.db with the dashboard or stores request bodies.
public static class UsageRelay
{
    public static string ConfigFile=>Path.Combine(Paths.Root,"usage-relay.json");
    public static UsageRelayConfig? Load()=>File.Exists(ConfigFile)?JsonSerializer.Deserialize<UsageRelayConfig>(File.ReadAllText(ConfigFile)):null;
    public static int? ConfiguredPort()
    {
        try{return Load()?.ListenPort;}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){Paths.Log("relay-config",e);return null;}
    }
    public static int Run()
    {
        var config=Load()??throw new InvalidOperationException("Create usage-relay.json before starting the relay.");
        if(config.ListenPort is <1024 or >65535||config.BackendPort is <1024 or >65535||config.ListenPort==config.BackendPort||config.ReadKey.Length!=64)throw new InvalidDataException("Invalid local relay configuration.");
        FileStream lockFile;
        // The watchdog task launches the relay every few minutes; an already-running relay is success, not a fault.
        try{lockFile=new FileStream(Path.Combine(Paths.Root,"usage-relay.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException)when(OllamaRuntimeProbe.Inspect(config,CancellationToken.None).GetAwaiter().GetResult().Primary is {Verified:true}){return 0;}
        using var instance=lockFile;
        using var stop=new CancellationTokenSource();Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;stop.Cancel();};
        using var db=new Storage(Path.Combine(Paths.Root,"relay","usage.db"),365,replication:true,durable:true);db.QueueBudgetBytes=256L*1024*1024;
        using var ollama=new Ollama();var settings=new AppSettings{EnableGateway=true,GatewayPort=config.ListenPort,OllamaUrl=OllamaRuntimeProbe.BackendUrl(config)};
        var gateway=new Gateway(db,ollama,settings,fullPassthrough:true);
        bool Auth(HttpContext c)
        {
            string supplied=c.Request.Headers[OllamaRuntimeProbe.ReadKeyHeader].ToString();
            return !c.Request.Headers.ContainsKey("Origin")&&supplied.Length==64&&CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(supplied),System.Text.Encoding.ASCII.GetBytes(config.ReadKey));
        }
        bool AuthLedger(HttpContext c)=>Auth(c)&&(!c.Request.Headers.TryGetValue(OllamaRuntimeProbe.LedgerHeader,out var store)||store==db.StoreId);
        RelayBackendSupervisor? supervisor=null;
        if(config.LaunchBackend&&(!Path.IsPathFullyQualified(config.OllamaExecutable)||!File.Exists(config.OllamaExecutable)))
            throw new InvalidDataException("Use the installed Ollama executable's absolute path.");
        gateway.Configure=app=>
        {
            app.Lifetime.ApplicationStopping.Register(stop.Cancel);
            app.MapGet(OllamaRuntimeProbe.RuntimePath,async (HttpContext c)=>
            {
                if(!Auth(c))return Results.StatusCode(403);
                bool ready=await OllamaRuntimeProbe.BackendReady(settings.OllamaUrl,c.RequestAborted);
                return Results.Json(new RelayRuntimeStatus(gateway.InstanceId,db.StoreId,settings.OllamaUrl,ready,
                    supervisor?.State??(config.LaunchBackend?"Starting":"External")));
            });
            app.MapGet("/aipulse/metadata",(HttpContext c)=>{if(!Auth(c))return Results.StatusCode(403);c.Response.Headers[OllamaRuntimeProbe.LedgerHeader]=db.StoreId;c.Response.Headers[BackendHeader]=supervisor?.State??(config.LaunchBackend?"Starting":"External");c.Response.Headers[InFlightHeader]=JsonSerializer.Serialize(gateway.InFlight.Values.OrderBy(r=>r.StartMs).Take(50));var range=db.JournalRange();return Results.Json(new RelayBatch(db.StoreId,db.Events(),range.First,range.Latest));});
            app.MapPost("/aipulse/baseline",async(HttpContext c)=>{if(!AuthLedger(c))return Results.StatusCode(403);var cursor=await c.Request.ReadFromJsonAsync<BaselineCursor>();return Results.Json(db.Baseline(cursor??new()));});
            app.MapPost("/aipulse/ack",async(HttpContext c)=>
            {if(!AuthLedger(c))return Results.StatusCode(403);var ids=await c.Request.ReadFromJsonAsync<List<long>>();if(ids==null||ids.Count>1000)return Results.BadRequest();db.Acknowledge(ids);return Results.Ok();});
        };
        try
        {
            // Bind first: never launch a backend if the canonical port belongs to somebody else.
            gateway.Start(stop.Token).GetAwaiter().GetResult();
            if(!gateway.IsListening){Paths.Note("relay-start",gateway.Status+". Capture resumes when a route is available.");return 2;}
            if(gateway.Status.Contains("unavailable:"))Paths.Note("relay-start",gateway.Status+". Existing workloads continue.");
            if(config.LaunchBackend)
            {
                var backendLog=new BackendLogWriter(OllamaServerLog.RelayBackendLog);
                supervisor=new RelayBackendSupervisor(()=>OllamaRuntimeProbe.BackendReady(settings.OllamaUrl,CancellationToken.None).GetAwaiter().GetResult(),()=>
                {
                    var psi=new ProcessStartInfo(config.OllamaExecutable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};psi.ArgumentList.Add("serve");psi.Environment["OLLAMA_HOST"]="127.0.0.1:"+config.BackendPort;
                    var process=Process.Start(psi);if(process==null)return null;backendLog.Attach(process);return new ProcessRelayBackend(process);
                },()=>OllamaRuntimeProbe.BackendAvailable(config.BackendPort));
            }
            long maintain=0;
            var retryAt=DateTime.UtcNow.AddSeconds(10);
            while(!stop.IsCancellationRequested)
            {
                var now=DateTime.UtcNow;
                supervisor?.Tick(now);
                if(now>=retryAt&&gateway.Status.Contains("unavailable:"))
                {
                    gateway.Start(stop.Token).GetAwaiter().GetResult();
                    retryAt=now.AddSeconds(10);
                }
                if(J.Now-maintain>3600){db.Retain(J.Now);maintain=J.Now;}
                stop.Token.WaitHandle.WaitOne(1000);
            }
            return 0;
        }
        finally
        {
            gateway.DisposeAsync().AsTask().GetAwaiter().GetResult();
            supervisor?.Dispose();
        }
    }
    public const string BackendHeader="X-AIPULSE-Backend";
    public const string InFlightHeader="X-AIPULSE-InFlight";

}

public sealed class UsageRelayClient(Storage db) : IDisposable
{
    const string Source = "Persistent Ollama capture";
    readonly HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, PooledConnectionLifetime = TimeSpan.Zero })
    {
        Timeout = TimeSpan.FromSeconds(4),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };
    volatile OllamaCaptureRuntime? runtime;
    public OllamaCaptureRuntime? Runtime => runtime;
    public List<InFlightRequest> InFlight { get; private set; } = [];

    public async Task Poll(CancellationToken ct)
    {
        try
        {
            var config = UsageRelay.Load();
            if (config == null)
            {
                if (runtime != null || db.SourceStates().Any(source => source.Source == Source && source.State != "Not configured"))
                    db.SourceState(Source, "Not configured", "Local Ollama uses its configured endpoint.");
                runtime = null;
                InFlight = [];
                return;
            }

            var capture = await OllamaRuntimeProbe.Inspect(config, ct);
            runtime = capture;
            if (capture.Primary is not { } route)
            {
                InFlight = [];
                Report(capture, "Disconnected");
                return;
            }

            using var request = Request(HttpMethod.Get, route.Url + "/aipulse/metadata", config.ReadKey);
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > 1_000_000) throw new InvalidDataException();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var limited = new MemoryStream();
            byte[] buffer = new byte[16384];
            int n;
            while ((n = await stream.ReadAsync(buffer, ct)) > 0)
            {
                if (limited.Length + n > 1_000_000) throw new InvalidDataException();
                limited.Write(buffer, 0, n);
            }
            var batch = JsonSerializer.Deserialize<RelayBatch>(limited.ToArray(), JsonSerializerOptions.Web) ?? throw new InvalidDataException();
            if (batch.Stream?.Length != 32 || batch.Stream != route.Store || batch.Events == null || batch.Events.Count > 1000)
                throw new InvalidDataException("Relay metadata does not match the verified ledger.");
            try
            {
                InFlight = response.Headers.TryGetValues(UsageRelay.InFlightHeader, out var flight)
                    ? JsonSerializer.Deserialize<List<InFlightRequest>>(flight.First())?.Where(r => AgentLabel.Clean(r.Agent) == r.Agent || r.Agent == "").Take(50).ToList() ?? []
                    : [];
            }
            catch (JsonException) { InFlight = []; }

            string streamKey = "relay:" + batch.Stream, progressKey = "relay-backfill:" + batch.Stream;
            long.TryParse(db.SyncState("applied:" + streamKey), out long applied);
            string progress = db.SyncState(progressKey);
            if (progress != "" || db.SyncState("relay-seeded:" + batch.Stream) != "yes" || applied < batch.FirstSequence - 1)
            {
                var backfill = progress != "" ? JsonSerializer.Deserialize<RelayBackfill>(progress)! : new(new(), batch.LatestSequence);
                for (int page = 0; page < 2; page++)
                {
                    using var query = Request(HttpMethod.Post, route.Url + "/aipulse/baseline", config.ReadKey, batch.Stream);
                    query.Content = JsonContent.Create(backfill.Cursor);
                    using var result = await client.SendAsync(query, ct);
                    result.EnsureSuccessStatusCode();
                    var data = await result.Content.ReadFromJsonAsync<BaselinePage>(cancellationToken: ct) ?? throw new InvalidDataException();
                    db.ApplyBatch("relay-baseline:" + batch.Stream + ":" + backfill.ThroughSequence, data.Events, db.Replication);
                    if (data.Complete)
                    {
                        db.SyncState("applied:" + streamKey, backfill.ThroughSequence.ToString());
                        db.SyncState("relay-seeded:" + batch.Stream, "yes");
                        db.SyncState(progressKey, "");
                        break;
                    }
                    backfill = backfill with { Cursor = data.Next };
                    db.SyncState(progressKey, JsonSerializer.Serialize(backfill));
                    if (page == 1)
                    {
                        Report(capture, "Backfilling", "Recovering retained relay history in bounded pages.");
                        return;
                    }
                }
            }
            db.ApplyBatch(streamKey, batch.Events, db.Replication);
            using var ack = Request(HttpMethod.Post, route.Url + "/aipulse/ack", config.ReadKey, batch.Stream);
            ack.Content = JsonContent.Create(batch.Events.Select(e => e.Sequence).ToList());
            using var accepted = await client.SendAsync(ack, ct);
            accepted.EnsureSuccessStatusCode();

            string state = capture.FullCoverage ? "Connected" : capture.Primary is { Verified: true, Ready: false } ? "Degraded" : "Partial coverage";
            Report(capture, state, observed: batch.Events.Count > 0 ? J.Now : 0);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            InFlight = [];
            Paths.Log("relay-import", e);
            if (runtime is { Fresh: true } capture)
                Report(capture, "Degraded", "Could not import the relay ledger.");
            else
                db.SourceState(Source, "Disconnected", "Could not read the local relay configuration or verify its listener.");
        }
    }

    void Report(OllamaCaptureRuntime capture, string state, string? detail = null, long observed = 0)
    {
        var routes = capture.Routes.Select(route =>
        {
            string routeState = route.State;
            if (route.Verified && capture.Primary is { } primary && (route.Relay != primary.Relay || route.Store != primary.Store))
                routeState = "Different relay identity";
            return route.Url + " · " + routeState;
        });
        string coverage = string.Join(" | ", routes);
        db.SourceState(Source, state, detail is null ? coverage : detail + " " + coverage, observed);
    }

    static HttpRequestMessage Request(HttpMethod method, string url, string readKey, string? store = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add(OllamaRuntimeProbe.ReadKeyHeader, readKey);
        if (store != null) request.Headers.Add(OllamaRuntimeProbe.LedgerHeader, store);
        return request;
    }

    public void Dispose()=>client.Dispose();
}
