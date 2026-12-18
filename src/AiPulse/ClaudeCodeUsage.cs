using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AiPulse;

/// <summary>
/// Claude usage that Claude Code already saved on this computer, read without any network call:
/// <c>cachedUsageUtilization</c> in Claude Code's <c>.claude.json</c>, written whenever Claude Code
/// fetches usage (for example after <c>/usage</c>). It complements the status-line feed, which only
/// updates while Claude Code is replying.
/// </summary>
internal static class ClaudeCodeUsage
{
    /// <summary>Claude Code's global state file: <c>~/.claude.json</c>, or <c>.claude.json</c> inside CLAUDE_CONFIG_DIR.</summary>
    internal static string GlobalStatePath()
    {
        var configured = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude.json")
            : Path.Combine(configured, ".claude.json");
    }

    static (string Path, DateTime WrittenUtc, long Length, ProviderQuota? Reading)? savedCache;

    /// <summary>Claude Code's last saved usage reading, re-parsed only when the file changes.</summary>
    internal static ProviderQuota? ReadSaved()
    {
        var path = GlobalStatePath();
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            if (savedCache is { } cached && cached.Path == path && cached.WrittenUtc == info.LastWriteTimeUtc && cached.Length == info.Length)
                return cached.Reading;
            string json;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                json = reader.ReadToEnd();
            var reading = ParseSaved(json);
            savedCache = (path, info.LastWriteTimeUtc, info.Length, reading);
            return reading;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Claude Code may be rewriting the file; the next read gets the finished version.
            return savedCache is { } cached && cached.Path == path ? cached.Reading : null;
        }
    }

    /// <summary>Reads <c>cachedUsageUtilization</c> from the contents of Claude Code's <c>.claude.json</c>.</summary>
    internal static ProviderQuota? ParseSaved(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("cachedUsageUtilization", out var saved) || saved.ValueKind != JsonValueKind.Object ||
            !saved.TryGetProperty("fetchedAtMs", out var fetched) || fetched.ValueKind != JsonValueKind.Number ||
            !fetched.TryGetInt64(out var fetchedAtMs) || fetchedAtMs <= 0 ||
            fetchedAtMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ||
            !saved.TryGetProperty("utilization", out var utilization) || utilization.ValueKind != JsonValueKind.Object)
            return null;
        // Claude Code discards a reading saved for another account; do the same.
        string? savedAccount = saved.TryGetProperty("accountUuid", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        string? currentAccount = root.TryGetProperty("oauthAccount", out var account) && account.ValueKind == JsonValueKind.Object &&
                                 account.TryGetProperty("accountUuid", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
        if (savedAccount is not null && currentAccount is not null && savedAccount != currentAccount) return null;
        // Same shape as the usage endpoint: five_hour / seven_day with utilization and resets_at.
        return ClaudeQuotaReader.Parse(utilization, DateTimeOffset.FromUnixTimeMilliseconds(fetchedAtMs));
    }

    /// <summary>Command-line setup: <c>AiPulse --connect-claude-code</c> or <c>--disconnect-claude-code</c>.</summary>
    internal static int RunCommandLine(bool connect)
    {
        try
        {
            var settings = ClaudeStatusLineSetup.SettingsPath();
            if (connect)
            {
                if (!Directory.Exists(ClaudeQuotaReader.ConfigDirectory()))
                    throw new InvalidOperationException("Claude Code was not found on this computer. Start Claude Code once, then try again.");
                var executable = ExecutablePath() ?? throw new InvalidOperationException("The AI Pulse program path could not be determined.");
                var state = ClaudeStatusLineSetup.Connect(settings, executable, wrapExisting: true);
                switch (state)
                {
                    case ClaudeStatusLineSetup.State.Connected:
                        WriteLine("Connected: Claude Code's status line now runs AI Pulse. Changed " + settings + ". " +
                                  "A backup is at " + settings + ".aipulse-backup. Any status line you had still shows.");
                        return 0;
                    case ClaudeStatusLineSetup.State.Unreadable:
                        WriteLine("Claude Code settings were not changed: " + settings + " is not valid JSON.");
                        return 1;
                    default:
                        WriteLine("Claude Code settings were not changed: a different status line is set and could not be wrapped.");
                        return 1;
                }
            }
            ClaudeStatusLineSetup.Disconnect(settings);
            WriteLine("Disconnected: AI Pulse is no longer Claude Code's status line; your previous status line was restored.");
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        {
            WriteLine("Claude Code settings were not changed: " + e.Message);
            return 1;
        }
    }

    /// <summary>The program Claude Code should run: the AppImage itself when running from one.</summary>
    internal static string? ExecutablePath()
    {
        var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
        return !string.IsNullOrWhiteSpace(appImage) && File.Exists(appImage) ? appImage : Environment.ProcessPath;
    }

    static void WriteLine(string text)
    {
        try
        {
            using var stdout = Console.OpenStandardOutput();
            var bytes = new UTF8Encoding(false).GetBytes(text + Environment.NewLine);
            stdout.Write(bytes, 0, bytes.Length);
        }
        catch (IOException) { }
    }
}
