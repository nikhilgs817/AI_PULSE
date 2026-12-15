using System.Text.Json.Nodes;
using Xunit;

namespace AiPulse.Tests;

/// <summary>"AiPulse.exe --mcp": Command Center's control (cc/1) over stdio.</summary>
public sealed class CommandCenterControlTests
{
    static JsonNode[] Serve(params string[] messages)
    {
        var w = new StringWriter();
        AppControl.Build().ServeStdio(new StringReader(string.Join("\n", messages) + "\n"), w);
        return w.ToString().Trim().Split('\n').Select(l => JsonNode.Parse(l)!).ToArray();
    }

    [Fact]
    public void SettingsRoundTripWithoutSecrets()
    {
        string root = Path.Combine(Path.GetTempPath(), "aip-cc-" + Guid.NewGuid().ToString("N"));
        Paths.Initialize(["--data-dir", root]);
        var s = Paths.Load(); s.DriveClientSecret = "shh"; Paths.Save(s);
        var r = Serve(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"cc_settings_get"}}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"cc_settings_set","arguments":{"changes":{"RetentionDays":120,"VllmEndpoints":"http://a:8000, http://b:8000"}}}}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"cc_settings_set","arguments":{"changes":{"GatewayPort":12000}}}}""");
        Assert.True(r[0]["result"]!["structuredContent"]!["values"]!["DriveClientSecret"]!["set"]!.GetValue<bool>());
        Assert.DoesNotContain("shh", r[0].ToJsonString());
        Assert.True(r[1]["result"]!["structuredContent"]!["restart_needed"]!.GetValue<bool>());
        var saved = Paths.Load();
        Assert.Equal(120, saved.RetentionDays);
        Assert.Equal(2, saved.VllmEndpoints.Count);
        Assert.Equal("shh", saved.DriveClientSecret);
        Assert.True(r[2]["result"]!["isError"]!.GetValue<bool>());       // ports ask first
    }

    [Fact]
    public void ListsTheStandardTools()
    {
        Paths.Initialize(["--data-dir", Path.Combine(Path.GetTempPath(), "aip-cc-" + Guid.NewGuid().ToString("N"))]);
        var r = Serve("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        var names = r[0]["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
        Assert.Contains("cc_settings_set", names);
        Assert.Contains("cc_job_run", names);
        Assert.True(CcMcp.CcServer.MarketOpen(new DateTime(2026, 12, 14, 14, 31, 0, DateTimeKind.Utc)));
    }
}
