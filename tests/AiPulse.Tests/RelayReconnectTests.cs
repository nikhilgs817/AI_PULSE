using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace AiPulse.Tests;

public sealed class RelayReconnectTests
{
    [Fact]
    public async Task TheProbeNeverReusesAConnection()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        int connections = 0;
        var server = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var peer = await listener.AcceptTcpClientAsync(stop.Token);
                    Interlocked.Increment(ref connections);
                    _ = Serve(peer, stop.Token);
                }
            }
            catch (OperationCanceledException) { }
        });
        string url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        Assert.True(await OllamaRuntimeProbe.BackendReady(url, stop.Token));
        Assert.True(await OllamaRuntimeProbe.BackendReady(url, stop.Token));
        // Two requests each. A kept connection would follow whoever answered it first, also after the relay is back.
        Assert.Equal(4, connections);
        stop.Cancel();
        await server;
    }

    static async Task Serve(TcpClient peer, CancellationToken ct)
    {
        using var owned = peer;
        var stream = peer.GetStream();
        var buffer = new byte[4096];
        try
        {
            while (await stream.ReadAsync(buffer, ct) is > 0 and var read)
            {
                string body = Encoding.ASCII.GetString(buffer, 0, read).Contains("/api/ps") ? "{\"models\":[]}" : "{\"version\":\"1\"}";
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}"), ct);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException) { }
    }
}
