using System.Text.Json;

namespace AiPulse;

/// <summary>"Look for a new version". Reads the list of releases, because releases/latest answers 404 while every release is a preview.</summary>
internal static class UpdateCheck
{
    internal const string Releases="https://api.github.com/repos/nikhilgs817/AI_PULSE/releases?per_page=100";
    internal const string NoRelease="No release yet",Unreachable="GitHub can't be reached. Try again later.";

    internal static async Task<string> Ask(HttpClient http,string have,bool previews,CancellationToken ct)
    {
        try
        {
            using var answer=await http.GetAsync(Releases,ct);if(!answer.IsSuccessStatusCode)throw new WebDataException(Unreachable);
            using var doc=JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct));
            return Say(doc.RootElement,have,previews);
        }
        // A time-out cancels without the person having asked for it.
        catch(Exception e)when(e is HttpRequestException or IOException or JsonException||e is OperationCanceledException&&!ct.IsCancellationRequested){throw new WebDataException(Unreachable);}
    }

    /// <summary>The newest release the setting allows. Drafts never count, previews only when asked for.</summary>
    static string Say(JsonElement releases,string have,bool previews)
    {
        if(releases.ValueKind!=JsonValueKind.Array)throw new WebDataException(Unreachable);
        bool Is(JsonElement release,string flag)=>release.TryGetProperty(flag,out var v)&&v.ValueKind==JsonValueKind.True;
        Version? newest=null;
        foreach(var release in releases.EnumerateArray())
            if(!Is(release,"draft")&&(previews||!Is(release,"prerelease"))&&Version.TryParse(release.Str("tag_name").TrimStart('v'),out var v)&&(newest==null||v>newest))newest=v;
        if(newest==null)return NoRelease;
        return Version.TryParse(have,out var mine)&&newest>mine?$"Version {newest} is available":$"Version {have} is the newest";
    }
}
