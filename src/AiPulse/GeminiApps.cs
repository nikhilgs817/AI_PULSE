using System.Globalization;
using System.Text.RegularExpressions;

namespace AiPulse;

internal static class GeminiApps
{
    static readonly ProviderQuota Empty = new(null, null, null);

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
            var reset = Regex.Match(section, @"\bResets (?:(?:on )?(\d{1,2} [A-Za-z]{3,9}|[A-Za-z]{3,9} \d{1,2}),? )?at (\d{1,2}:\d{2}(?: ?[AP]M)?)\b", RegexOptions.IgnoreCase);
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
