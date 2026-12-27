using System.Text.Json;
using System.Diagnostics;
using Microsoft.Win32;

namespace AiPulse;

internal static class GeminiBridge
{
    internal const string Origin = "chrome-extension://hngiddjpcnphpmackjcmmjliagdpihcg/";
    const string Host = "com.aipulse.gemini";
    static string Cache => Path.Combine(Paths.DefaultRoot, "gemini-limits.json");

    static string SharedRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InstallHub", "subscriptions");
    internal static bool Central => OperatingSystem.IsWindows() && File.Exists(Path.Combine(SharedRoot, Host + ".json"));

    internal static bool SharedProviders => OperatingSystem.IsWindows() && !Program.Arguments.Contains("--ui-test") &&
        File.Exists(Path.Combine(SharedRoot, "providers.json"));

    internal static (ProviderQuota Quota, string Source) ReadShared(bool claude, DateTimeOffset now)
    {
        var path=Path.Combine(SharedRoot,claude?"claude.json":"chatgpt.json");
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length < 4096)
                return ParseShared(File.ReadAllText(path),claude,now);
        }
        catch(Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return (new(null,null,null),"Command Center · waiting for a fresh reading");
    }

    internal static (ProviderQuota Quota,string Source) ParseShared(string json,bool claude,DateTimeOffset now)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        var source=root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Source",out var prop) && prop.ValueKind==JsonValueKind.String ? prop.GetString() : null;
        if ((claude ? source is not ("Claude Code" or "Claude web") : source!="Codex") ||
            !root.TryGetProperty("Schema",out var schema) || schema.ValueKind!=JsonValueKind.Number || !schema.TryGetInt32(out var version) || version!=1)
            return (new(null,null,null),"Command Center · incompatible reading");
        QuotaWindow? Window(string key)
        {
            if (!root.TryGetProperty(key,out var value) || value.ValueKind!=JsonValueKind.Object ||
                !value.TryGetProperty("UsedPercent",out var used) || used.ValueKind!=JsonValueKind.Number ||
                !used.TryGetDouble(out var percent) || percent is < 0 or > 100 ||
                !value.TryGetProperty("ObservedAt",out var at) || at.ValueKind!=JsonValueKind.String ||
                !at.TryGetDateTimeOffset(out var seen) || seen>now) return null;
            DateTimeOffset? reset=null;
            if (value.TryGetProperty("ResetsAt",out var end) && end.ValueKind==JsonValueKind.String && end.TryGetDateTimeOffset(out var time))
                reset=time;
            else if (!claude || key!="FiveHour" || percent!=0 || end.ValueKind!=JsonValueKind.Null) return null;
            return ProviderQuota.FreshWindow(new(percent,reset,seen),now);
        }
        var five=Window("FiveHour");
        var week=Window("Weekly");
        var label=five==null && week==null ? "Command Center · waiting for a fresh reading" : source+" via Command Center";
        return (new(five,week,new[]{five?.ObservedAt,week?.ObservedAt}.Max()), label);
    }

    internal static void Setup(bool reveal = true)
    {
        var extension = Path.Combine(AppContext.BaseDirectory, "GeminiExtension");
        if (!File.Exists(Path.Combine(extension,"manifest.json"))) throw new FileNotFoundException();
        var manifest = JsonSerializer.Serialize(new {
            name = Host, description = "AIPULSE Gemini Apps usage", path = Environment.ProcessPath,
            type = "stdio", allowed_origins = new[] { Origin }
        });
        if (Central)
        {
            // Keep the Command Center receiver registered during desktop upgrades.
            if (reveal) Process.Start(new ProcessStartInfo(extension){UseShellExecute=true});
            return;
        }
        if (OperatingSystem.IsWindows())
        {
            var file = Path.Combine(Paths.DefaultRoot, Host + ".json");
            Directory.CreateDirectory(Paths.DefaultRoot);
            File.WriteAllText(file, manifest);
            foreach (var vendor in new[] { @"Google\Chrome", @"Microsoft\Edge" })
            {
                using var key = Registry.CurrentUser.CreateSubKey($@"Software\{vendor}\NativeMessagingHosts\{Host}");
                key.SetValue("", file);
            }
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var root = OperatingSystem.IsMacOS() ? "Library/Application Support/Google/Chrome" : ".config/google-chrome";
            var directory = Directory.CreateDirectory(Path.Combine(home,root,"NativeMessagingHosts"));
            File.WriteAllText(Path.Combine(directory.FullName,Host + ".json"),manifest);
        }
        if (reveal) Process.Start(new ProcessStartInfo(extension){UseShellExecute=true});
    }

    /// <summary>When the reader of a plan last wrote its file, or 0.</summary>
    internal static long Written(string plan)
    {
        var path=plan=="gemini"&&!Central?Cache:Path.Combine(SharedRoot,plan+".json");
        return File.Exists(path)?new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeSeconds():0;
    }

    internal static ProviderQuota Read()
    {
        var path = Central ? Path.Combine(SharedRoot,"gemini.json") : Cache;
        if (File.Exists(path) && new FileInfo(path).Length < 2048)
            return JsonSerializer.Deserialize<ProviderQuota>(File.ReadAllText(path)) ?? new(null,null,null);
        return new(null,null,null);
    }

    internal static int Receive()
    {
        try
        {
            using var input = new BinaryReader(Console.OpenStandardInput());
            using var output = new BinaryWriter(Console.OpenStandardOutput());
            int size = input.ReadInt32();
            if (size is <= 0 or > 1024) return 1;
            using var message = JsonDocument.Parse(input.ReadBytes(size));
            var settings = Path.Combine(Paths.DefaultRoot,"settings.json");
            bool enabled = File.Exists(settings) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(settings))?.ReadAgentUsage == true;
            bool ok = false;
            if (enabled && message.RootElement.TryGetProperty("limits", out var limits))
            {
                var reading = GeminiApps.Parse(limits.GetString() ?? "", DateTimeOffset.Now);
                ok = reading.FiveHour != null && reading.Weekly != null;
                var temp = Cache + "." + Guid.NewGuid().ToString("N");
                File.WriteAllText(temp, JsonSerializer.Serialize(reading));
                File.Move(temp, Cache, true);
            }
            var result = JsonSerializer.SerializeToUtf8Bytes(new { enabled, ok });
            output.Write(result.Length);
            output.Write(result);
            return 0;
        }
        catch (Exception) { return 1; }
    }
}
