using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AiPulse;

internal static class GeminiApps
{
    static readonly ProviderQuota Empty = new(null, null, null);

    // Query only the Gemini desktop accessibility tree and return only meter labels.
    const string Query = """
        $ErrorActionPreference='Stop'
        Add-Type -AssemblyName UIAutomationClient
        Add-Type -AssemblyName UIAutomationTypes
        $scope=[Windows.Automation.TreeScope]::Descendants
        $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,'Current usage')
        foreach($p in (Get-Process Gemini -ErrorAction SilentlyContinue)){
            if(!$p.MainWindowHandle.ToInt64()){continue}
            $w=[Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
            $label=$w.FindFirst($scope,$condition)
            if(!$label -or $label.Current.IsOffscreen){continue}
            $node=$label
            for($i=0;$i -lt 10;$i++){
                $node=[Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($node)
                if(!$node -or $node.Equals($w)){break}
                $names=@($node.FindAll($scope,[Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.Name} | Where-Object {$_ -match '^(Usage limits( PLUS)?|Current usage|Weekly limit|Updated (just now|now|\d+ (min|minute|minutes|seconds|sec) ago)|Resets (at|on) [a-zA-Z0-9 :,]+|\d+(\.\d+)?% used)$'})
                if($names -contains 'Weekly limit' -and $names -match '^Updated ' -and $names -match '^Usage limits'){
                    $names
                    exit
                }
            }
        }
        """;

    internal static ProviderQuota Read()
    {
        if (!OperatingSystem.IsWindows()) return Empty;
        var processes = Process.GetProcessesByName("Gemini");
        try { if (!processes.Any(p => p.MainWindowHandle != IntPtr.Zero)) return Empty; }
        finally { foreach (var p in processes) p.Dispose(); }
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", Query }
        };
        using var process = Process.Start(info);
        if (process == null) return Empty;
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(6500)) { process.Kill(); return Empty; }
        return process.ExitCode == 0 ? Parse(output.GetAwaiter().GetResult(), DateTimeOffset.Now) : Empty;
    }

    // A frozen UI can keep reporting "just now". Only a changed meter or a
    // decrease in the displayed age is evidence of another provider update.
    internal sealed class Tracker
    {
        ProviderQuota previous = Empty;
        int lastAge = -1;
        internal ProviderQuota Accept(ProviderQuota reading, DateTimeOffset now)
        {
            if (reading.ObservedAt is not { } seen || (reading.FiveHour == null && reading.Weekly == null)) return previous;
            int age = (int)Math.Round((now - seen).TotalSeconds);
            bool Same(QuotaWindow? a, QuotaWindow? b) => a?.UsedPercent == b?.UsedPercent && a?.ResetsAt == b?.ResetsAt;
            if (age >= lastAge && Same(previous.FiveHour, reading.FiveHour) && Same(previous.Weekly, reading.Weekly)
                && previous.ObservedAt is { } earlier && earlier < seen)
                reading = previous;
            lastAge = age;
            return previous = reading;
        }
    }

    internal static ProviderQuota Parse(string text, DateTimeOffset now)
    {
        if (text.Length > 4096) return Empty;
        var panel = Regex.Replace(text, @"\s+", " ").Trim();
        var age = Regex.Match(panel, @"\bUpdated (?:just now|now|(\d{1,3}) (min|minutes?|seconds?|sec) ago)\b", RegexOptions.IgnoreCase);
        if (!age.Success || Regex.Matches(panel, @"\bUpdated\b").Count != 1) return Empty;
        int.TryParse(age.Groups[1].Value, out var elapsed);
        var seen = now.ToLocalTime().AddSeconds(-elapsed * (age.Groups[2].Value.StartsWith("s") ? 1 : 60));
        if (now - seen > TimeSpan.FromMinutes(15)) return Empty;
        var parts = Regex.Split(panel, @"\b(?:Current usage|Weekly limit)\b", RegexOptions.IgnoreCase);
        if (parts.Length != 3 || panel.IndexOf("Current usage", StringComparison.OrdinalIgnoreCase) < age.Index ||
            panel.IndexOf("Weekly limit", StringComparison.OrdinalIgnoreCase) < panel.IndexOf("Current usage", StringComparison.OrdinalIgnoreCase)) return Empty;

        QuotaWindow? Meter(string section, bool weekly)
        {
            var usage = Regex.Matches(section, @"(?<![\d.,+-])(\d{1,3}(?:\.\d+)?)\s*% used\b", RegexOptions.IgnoreCase);
            if (usage.Count != 1 || !double.TryParse(usage[0].Groups[1].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var percent) || percent > 100) return null;
            var reset = Regex.Match(section, @"\bResets (?:on (\d{1,2} [A-Za-z]{3,9}|[A-Za-z]{3,9} \d{1,2}),? )?at (\d{1,2}:\d{2}(?: ?[AP]M)?)\b", RegexOptions.IgnoreCase);
            if (!reset.Success || (weekly && !reset.Groups[1].Success) || !TimeOnly.TryParseExact(reset.Groups[2].Value.ToUpperInvariant(),
                ["H:mm","h:mm tt","h:mmtt"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
            var date = seen.Date;
            if (reset.Groups[1].Success)
            {
                if (!DateTime.TryParseExact($"{reset.Groups[1].Value} {seen.Year}", ["d MMM yyyy","MMM d yyyy","d MMMM yyyy","MMMM d yyyy"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return null;
                if (date < seen.Date) date = date.AddYears(1);
            }
            else if (date + time.ToTimeSpan() <= seen.DateTime) date = date.AddDays(1);
            var local = date + time.ToTimeSpan();
            if (TimeZoneInfo.Local.IsInvalidTime(local) || TimeZoneInfo.Local.IsAmbiguousTime(local)) return null;
            var end = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
            if (end <= now || end > seen.AddHours(weekly ? 168 : 5).AddMinutes(1)) return null;
            return new(percent, end, seen);
        }
        return new(Meter(parts[1], false), Meter(parts[2], true), seen);
    }
}
