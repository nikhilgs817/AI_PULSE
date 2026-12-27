using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

namespace AiPulse;

public sealed record OllamaCaptureRoute(string Url, string State, string? Store = null, string? Relay = null,
    bool Ready = false, bool Direct = false)
{
    internal bool Verified => Relay != null;
    internal bool Legacy => Store != null && Relay == null;
}

public sealed record OllamaCaptureRuntime(int Port, DateTime CheckedAt, IReadOnlyList<OllamaCaptureRoute> Routes)
{
    internal OllamaCaptureRoute? Primary => Routes.FirstOrDefault(route => route.Verified && route.Ready)
        ?? Routes.FirstOrDefault(route => route.Verified) ?? Routes.FirstOrDefault(route => route.Legacy);
    internal bool FullCoverage => Primary is { Ready: true, Verified: true } primary &&
        Routes.All(route => route.Ready && route.Relay == primary.Relay && route.Store == primary.Store);
    internal bool Fresh => DateTime.UtcNow - CheckedAt <= TimeSpan.FromSeconds(20);

    public string Select(string configured)
    {
        if (!Fresh || !UsesCanonicalPort(configured, Port)) return configured;
        var uri = new Uri(configured);
        if (Primary is { } primary)
        {
            var explicitRoute = Routes.FirstOrDefault(route => route.Url == uri.GetLeftPart(UriPartial.Authority));
            return explicitRoute is { Verified: true } && explicitRoute.Relay == primary.Relay && explicitRoute.Store == primary.Store
                ? explicitRoute.Url : primary.Url;
        }

        // Pick one direct listener for localhost so forwarding and model polling use the same host.
        return uri.Host == "localhost" ? Routes.FirstOrDefault(route => route.Direct)?.Url ?? configured : configured;
    }

    internal static bool UsesCanonicalPort(string url, int port) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "http" && uri.IsLoopback &&
        uri.Port == port && uri.AbsolutePath == "/" && uri.UserInfo == "" && uri.Query == "" && uri.Fragment == "";
}

internal sealed record RelayHealth(string? Service, string? Store, string? Relay);
internal sealed record RelayRuntimeStatus(string Relay, string Store, string Backend, bool Ready, string BackendState);

internal static class OllamaRuntimeProbe
{
    internal const string RelayService = "AI Pulse observation gateway";
    internal const string ReadKeyHeader = "X-AIPULSE-Read-Key";
    internal const string LedgerHeader = "X-AIPULSE-Store";
    internal const string RuntimePath = "/aipulse/runtime";
    // No connection is kept: while the relay restarts, a new one reaches Ollama itself, and a kept one would stay there.
    static readonly HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, PooledConnectionLifetime = TimeSpan.Zero })
    {
        Timeout = TimeSpan.FromSeconds(1.5),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    public static string BackendUrl(UsageRelayConfig config) => Gateway.LocalUrl(IPAddress.Loopback, config.BackendPort);

    public static async Task<bool> BackendReady(string url, CancellationToken ct)
    {
        try
        {
            using var version = await client.GetAsync(url + "/api/version", ct);
            if (!version.IsSuccessStatusCode) return false;
            using var versionJson = JsonDocument.Parse(await version.Content.ReadAsStringAsync(ct));
            if (!versionJson.RootElement.TryGetProperty("version", out var value) ||
                value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString())) return false;
            using var models = await client.GetAsync(url + "/api/ps", ct);
            if (!models.IsSuccessStatusCode) return false;
            using var modelsJson = JsonDocument.Parse(await models.Content.ReadAsStringAsync(ct));
            return modelsJson.RootElement.TryGetProperty("models", out var list) && list.ValueKind == JsonValueKind.Array;
        }
        catch (Exception e) when (ProbeFailed(e, ct)) { return false; }
    }

    public static bool BackendAvailable(int port)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try { socket.Bind(new IPEndPoint(IPAddress.Loopback, port)); return true; }
        catch (SocketException) { return false; }
    }

    public static async Task<OllamaCaptureRuntime> Inspect(UsageRelayConfig config, CancellationToken ct)
    {
        var routes = await Task.WhenAll(Gateway.Loopbacks.Select(address => InspectRoute(Gateway.LocalUrl(address, config.ListenPort), config, ct)));
        return new(config.ListenPort, DateTime.UtcNow, Array.AsReadOnly(routes));
    }

    static async Task<OllamaCaptureRoute> InspectRoute(string url, UsageRelayConfig config, CancellationToken ct)
    {
        try
        {
            using var response = await client.GetAsync(url + "/health", ct);
            RelayHealth? health = null;
            if (response.IsSuccessStatusCode)
            {
                try { health = await response.Content.ReadFromJsonAsync<RelayHealth>(cancellationToken: ct); }
                catch (JsonException) { }
            }

            if (health is { Service: RelayService, Store.Length: 32 })
            {
                if (health.Relay is null) return new(url, "Relay version cannot verify route identity", health.Store);

                using var request = new HttpRequestMessage(HttpMethod.Get, url + RuntimePath);
                request.Headers.Add(ReadKeyHeader, config.ReadKey);
                using var result = await client.SendAsync(request, ct);
                if (!result.IsSuccessStatusCode) return new(url, "Relay could not be authenticated");
                var runtime = await result.Content.ReadFromJsonAsync<RelayRuntimeStatus>(cancellationToken: ct);
                if (runtime is null || runtime.Relay != health.Relay || runtime.Store != health.Store || runtime.Backend != BackendUrl(config))
                    return new(url, "Relay or backend identity does not match");
                return new(url, runtime.Ready ? "Captured" : "Backend unavailable (" + runtime.BackendState + ")",
                    runtime.Store, runtime.Relay, runtime.Ready);
            }

            return await BackendReady(url, ct)
                ? new(url, "Direct Ollama listener · capture bypassed", Direct: true)
                : new(url, "Port occupied by another listener");
        }
        catch (HttpRequestException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            return new(url, "No listener");
        }
        catch (Exception e) when (ProbeFailed(e, ct)) { return new(url, "Listener could not be verified"); }
    }

    static bool ProbeFailed(Exception e, CancellationToken ct) =>
        e is HttpRequestException or JsonException or InvalidOperationException or IOException ||
        e is OperationCanceledException && !ct.IsCancellationRequested;
}
