using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiPulse;

/// <summary>
/// The page's own address on the internet, behind Cloudflare Access. Cloudflare asks for the sign-in. This checks Cloudflare's
/// signed token and the list of people again on every request, so the page stays shut when Access is ever set up wrong.
/// </summary>
internal sealed class CfAccess
{
    internal string Host {get;}
    readonly string team,audience;
    readonly HashSet<string> people;
    readonly Func<CancellationToken,Task<string>> readKeys;
    readonly SemaphoreSlim gate=new(1,1);
    readonly TimeProvider clock;
    Dictionary<string,RSAParameters> keys=[];
    DateTimeOffset fetched=DateTimeOffset.MinValue;

    CfAccess(string host,string team,string audience,IEnumerable<string> people,Func<CancellationToken,Task<string>>? readKeys,TimeProvider? clock)
    {
        Host=host;this.team=team;this.audience=audience;this.people=new(people,StringComparer.OrdinalIgnoreCase);this.readKeys=readKeys??Download;this.clock=clock??TimeProvider.System;
    }

    /// <summary>Null unless all four settings are there and look right: a half-set address stays closed.</summary>
    internal static CfAccess? From(WebChoices c,Func<CancellationToken,Task<string>>? readKeys=null,TimeProvider? clock=null)
    {
        string host=(c.PublicHost??"").Trim().ToLowerInvariant(),team=(c.AccessTeam??"").Trim().ToLowerInvariant(),audience=(c.AccessAudience??"").Trim();
        var people=(c.AllowedEmails??[]).Select(e=>(e??"").Trim()).Where(e=>e.IndexOf('@')>0).ToList();
        if(!Regex.IsMatch(host,@"\A([a-z0-9-]+\.)+[a-z]{2,}\z")||!Regex.IsMatch(team,@"\A[a-z0-9-]+\.cloudflareaccess\.com\z")||audience.Length<16||people.Count==0)return null;
        return new(host,team,audience,people,readKeys,clock);
    }

    /// <summary>Anything that can't be read or checked is a no.</summary>
    internal async Task<bool> Allows(string token,CancellationToken ct)
    {
        try
        {
            var parts=token.Split('.');if(parts.Length!=3||token.Length>16384)return false;
            using var head=JsonDocument.Parse(Bytes(parts[0]));
            if(head.RootElement.Str("alg")!="RS256"||head.RootElement.Str("kid") is not {Length:>0} kid||await Key(kid,ct) is not {} key)return false;
            using var rsa=RSA.Create(key);
            if(!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0]+"."+parts[1]),Bytes(parts[2]),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))return false;
            using var body=JsonDocument.Parse(Bytes(parts[1]));var claims=body.RootElement;
            if(claims.Str("iss")!="https://"+team||!claims.TryGetProperty("aud",out var aud)||!claims.TryGetProperty("exp",out var exp))return false;
            bool forUs=aud.ValueKind==JsonValueKind.Array?aud.EnumerateArray().Any(a=>a.GetString()==audience):aud.GetString()==audience;
            return forUs&&exp.GetInt64()>clock.GetUtcNow().ToUnixTimeSeconds()&&claims.Str("email") is {Length:>0} email&&people.Contains(email);
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
        catch(Exception e)when(e is JsonException or FormatException or InvalidOperationException or CryptographicException or HttpRequestException or TaskCanceledException or ArgumentException){return false;}
    }

    /// <summary>Cloudflare's public keys, kept an hour. An unknown one asks again, but not more than once a minute.</summary>
    async Task<RSAParameters?> Key(string id,CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var age=clock.GetUtcNow()-fetched;
            if(age>TimeSpan.FromHours(1)||!keys.ContainsKey(id)&&age>TimeSpan.FromMinutes(1))
            {
                // Counted before the download, so an address that doesn't answer isn't asked with every request.
                fetched=clock.GetUtcNow();keys=[];var next=new Dictionary<string,RSAParameters>();
                using var all=JsonDocument.Parse(await readKeys(ct));
                foreach(var k in all.RootElement.GetProperty("keys").EnumerateArray())
                    if(k.Str("kid") is {Length:>0} kid&&k.Str("n") is {Length:>0} n&&k.Str("e") is {Length:>0} e)next[kid]=new(){Modulus=Bytes(n),Exponent=Bytes(e)};
                keys=next;
            }
            return keys.TryGetValue(id,out var key)?key:null;
        }
        finally{gate.Release();}
    }
    async Task<string> Download(CancellationToken ct)
    {
        using var http=new HttpClient(new SocketsHttpHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=256*1024};
        return await http.GetStringAsync("https://"+team+"/cdn-cgi/access/certs",ct);
    }
    internal static byte[] Bytes(string base64Url)
    {
        string s=base64Url.Replace('-','+').Replace('_','/');return Convert.FromBase64String(s+new string('=',(4-s.Length%4)%4));
    }

    /// <summary>
    /// What only the computer itself may do: windows and folders open on its screen, and removing, restoring, installing and keys
    /// stay with the person who sits there. Closing AI Pulse would also close this address.
    /// </summary>
    static readonly HashSet<string> OnlyHere=
    [
        "window","open-folder","show-folder","stop","delete","restore","task-add","task-remove","sensors","ai-key","drive-connect","drive-disconnect","drive-client",
        "claude-connect","pair","phone-link","phone-revoke","hub-create","hub-use","hub-connect","hub-alone","agent-install","service-remove"
    ];
    internal static bool Refuses(string action,JsonElement body)=>OnlyHere.Contains(action)||action=="job-set"&&body.Get("approve").ValueKind==JsonValueKind.True;
}
