using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace AiPulse;

/// <summary>
/// Sign-in for AI Pulse on a server: Google or another OpenID Connect provider, or a gateway's signed token, plus a list of
/// the people who may come in. It works the same way as the shared Python kit ccsignin 1.0.0. Everything comes from the
/// environment, and a half-made set-up lets nobody in and says which setting is missing.
/// </summary>
internal sealed class ServerDoor
{
    internal const string Start="/signin",Back="/signin/callback",Out="/signin/out";
    const string Prefix="AIPULSE_",Session="aipulse_session",Flow="aipulse_flow";
    sealed class SignInException(string message):Exception(message);
    readonly Func<string,string?> env;
    readonly HttpClient http;
    readonly TimeProvider clock;
    readonly byte[] key;
    readonly HashSet<string> people;
    readonly string issuer;
    readonly int hours;
    readonly bool gateway;
    readonly SemaphoreSlim gate=new(1,1);
    readonly Dictionary<string,(DateTimeOffset At,JsonElement Keys)> known=[];
    (DateTimeOffset At,JsonElement Found) provider;
    internal string Url {get;}
    internal string Authority {get;}
    bool Safe=>Url.StartsWith("https:",StringComparison.OrdinalIgnoreCase);

    internal ServerDoor(Func<string,string?> env,HttpMessageHandler? handler=null,TimeProvider? clock=null)
    {
        this.env=env;this.clock=clock??TimeProvider.System;
        http=new(handler??new SocketsHttpHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=1_000_000};
        var given=Encoding.UTF8.GetBytes(Get("SESSION_KEY"));key=given.Length>=32?given:RandomNumberGenerator.GetBytes(32); // a short one is not used
        Url=Get("PUBLIC_URL").TrimEnd('/');Authority=Uri.TryCreate(Url,UriKind.Absolute,out var u)?u.Authority:"";
        people=new(Get("ALLOWED_EMAILS").Split([',',';'],StringSplitOptions.TrimEntries).Where(e=>e.Contains('@')),StringComparer.OrdinalIgnoreCase);
        issuer=(Get("OIDC_ISSUER") is {Length:>0} set?set:"https://accounts.google.com").TrimEnd('/');
        hours=int.TryParse(Get("SESSION_HOURS"),out int h)&&h is >0 and <=8760?h:24;
        gateway=new[]{"GATEWAY_JWKS_URL","GATEWAY_AUDIENCE","GATEWAY_ISSUER"}.Any(n=>Get(n)!="");
    }
    string Get(string name)=>(env(Prefix+name)??"").Trim();
    static bool Secure(string address)=>Uri.TryCreate(address,UriKind.Absolute,out var u)&&u.Host!=""&&(u.Scheme=="https"||u.Scheme=="http"&&u.Host is "localhost" or "127.0.0.1");

    /// <summary>The missing setting, or nothing when sign-in is whole.</summary>
    internal string Problem()
    {
        if(Authority=="")return "Set AIPULSE_PUBLIC_URL to the address people open, such as https://pulse.example.com.";
        if(!Secure(Url))return "AIPULSE_PUBLIC_URL must start with https://.";
        if(people.Count==0)return "Set AIPULSE_ALLOWED_EMAILS to the addresses that may sign in.";
        string[] wanted=gateway?["GATEWAY_JWKS_URL","GATEWAY_AUDIENCE","GATEWAY_ISSUER"]:["OIDC_CLIENT_ID","OIDC_CLIENT_SECRET"];
        var missing=wanted.Where(n=>Get(n)=="").Select(n=>Prefix+n).ToList();if(missing.Count>0)return "Set "+string.Join(" and ",missing)+".";
        // Who someone is, is proved from this address.
        return Secure(gateway?Get("GATEWAY_JWKS_URL"):issuer)?"":Prefix+(gateway?"GATEWAY_JWKS_URL":"OIDC_ISSUER")+" must start with https://.";
    }

    // ---------- signed cookies ----------
    static string Encode(byte[] b)=>Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
    string Mac(string body)=>Convert.ToHexStringLower(HMACSHA256.HashData(key,Encoding.UTF8.GetBytes(body)));
    string Sign(object data){string body=Encode(JsonSerializer.SerializeToUtf8Bytes(data));return body+"."+Mac(body);}
    JsonElement Read(string? value,string kind)
    {
        var parts=(value??"").Split('.');
        if(parts.Length!=2||!Same(parts[1],Mac(parts[0])))return default;
        try{using var d=JsonDocument.Parse(CfAccess.Bytes(parts[0]));var e=d.RootElement;return e.Str("kind")==kind&&e.Num("until")>clock.GetUtcNow().ToUnixTimeSeconds()?e.Clone():default;}
        catch(Exception e)when(e is JsonException or FormatException){return default;}
    }
    static bool Same(string a,string b)=>CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a),Encoding.UTF8.GetBytes(b));
    long Until(int seconds)=>clock.GetUtcNow().ToUnixTimeSeconds()+seconds;
    internal string SessionFor(string email)=>Sign(new{email,until=Until(hours*3600),kind="session"});

    // ---------- who is asking ----------
    /// <summary>The signed-in address, checked against the list on every request. Null when nobody allowed is signed in.</summary>
    internal async Task<string?> Who(HttpRequest request,CancellationToken ct)
    {
        if(Problem()!="")return null;string email;
        if(gateway)
        {
            string token=request.Headers[Get("GATEWAY_HEADER") is {Length:>0} name?name:"Cf-Access-Jwt-Assertion"].ToString();
            try{email=(await Verify(token,Get("GATEWAY_JWKS_URL"),Get("GATEWAY_AUDIENCE"),[Get("GATEWAY_ISSUER")],ct)).Str("email");}catch(SignInException){return null;}
        }
        else email=Read(request.Cookies[Session],"session").Str("email");
        return people.Contains(email)?email.ToLowerInvariant():null;
    }
    /// <summary>The claims of a token that this provider signed for this app and that is still good.</summary>
    async Task<JsonElement> Verify(string token,string jwks,string audience,string[] issuers,CancellationToken ct)
    {
        const string no="The sign-in token wasn't accepted.";
        try
        {
            var parts=token.Split('.');if(parts.Length!=3||token.Length>16384)throw new SignInException(no);
            using var head=JsonDocument.Parse(CfAccess.Bytes(parts[0]));string alg=head.RootElement.Str("alg");
            if(head.RootElement.Str("kid") is not {Length:>0} kid||await SigningKey(jwks,kid,ct) is not {ValueKind:JsonValueKind.Object} k)throw new SignInException(no);
            byte[] signed=Encoding.ASCII.GetBytes(parts[0]+"."+parts[1]),signature=CfAccess.Bytes(parts[2]);bool good=false;
            if(alg=="RS256"&&k.Str("kty")=="RSA"){using var rsa=RSA.Create(new RSAParameters{Modulus=CfAccess.Bytes(k.Str("n")),Exponent=CfAccess.Bytes(k.Str("e"))});good=rsa.VerifyData(signed,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);}
            else if(alg=="ES256"&&k.Str("crv")=="P-256"){using var ec=ECDsa.Create(new ECParameters{Curve=ECCurve.NamedCurves.nistP256,Q=new(){X=CfAccess.Bytes(k.Str("x")),Y=CfAccess.Bytes(k.Str("y"))}});good=ec.VerifyData(signed,signature,HashAlgorithmName.SHA256);}
            if(!good)throw new SignInException(no);
            using var body=JsonDocument.Parse(CfAccess.Bytes(parts[1]));var claims=body.RootElement.Clone();var aud=claims.Get("aud");long now=clock.GetUtcNow().ToUnixTimeSeconds();
            bool forUs=aud.ValueKind==JsonValueKind.Array?aud.EnumerateArray().Any(a=>a.ValueKind==JsonValueKind.String&&a.GetString()==audience):claims.Str("aud")==audience;
            if(!forUs||!issuers.Contains(claims.Str("iss"))||claims.Num("exp")+30<=now||claims.Num("nbf")>now+30)throw new SignInException(no);
            return claims;
        }
        catch(Exception e)when(e is JsonException or FormatException or InvalidOperationException or CryptographicException or HttpRequestException or ArgumentException||e is TaskCanceledException&&!ct.IsCancellationRequested){throw new SignInException(no);}
    }
    /// <summary>A provider's public key. They are kept an hour. An unknown one asks again, at most once a minute.</summary>
    async Task<JsonElement?> SigningKey(string jwks,string id,CancellationToken ct)
    {
        JsonElement? Find(JsonElement keys)=>keys.ValueKind==JsonValueKind.Array&&keys.EnumerateArray().FirstOrDefault(k=>k.Str("kid")==id) is {ValueKind:JsonValueKind.Object} k?k:null;
        await gate.WaitAsync(ct);
        try
        {
            var now=clock.GetUtcNow();bool has=known.TryGetValue(jwks,out var old);var age=now-old.At;
            if(has&&age<TimeSpan.FromHours(1)&&(Find(old.Keys) is {} ready))return ready;
            if(has&&age<TimeSpan.FromMinutes(1))return null;
            known[jwks]=(now,default); // counted before the download, so an address that doesn't answer isn't asked with every request
            var found=await Json(new(HttpMethod.Get,jwks),ct);known[jwks]=(now,found.Get("keys"));return Find(found.Get("keys"));
        }
        finally{gate.Release();}
    }
    async Task<JsonElement> Json(HttpRequestMessage request,CancellationToken ct)
    {
        using(request){request.Headers.Accept.Add(new("application/json"));using var answer=await http.SendAsync(request,ct);answer.EnsureSuccessStatusCode();
            using var d=JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct));return d.RootElement.ValueKind==JsonValueKind.Object?d.RootElement.Clone():throw new JsonException();}
    }

    // ---------- the OpenID Connect round trip ----------
    async Task<JsonElement> Discover(CancellationToken ct)
    {
        if(provider.Found.ValueKind==JsonValueKind.Object&&clock.GetUtcNow()-provider.At<TimeSpan.FromHours(1))return provider.Found;
        JsonElement found;
        try{found=await Json(new(HttpMethod.Get,issuer+"/.well-known/openid-configuration"),ct);}
        catch(Exception e)when(e is HttpRequestException or JsonException||e is TaskCanceledException&&!ct.IsCancellationRequested){throw new SignInException("The sign-in provider couldn't be reached.");}
        if(!new[]{"authorization_endpoint","token_endpoint","jwks_uri"}.All(k=>Secure(found.Str(k))))throw new SignInException("The sign-in provider's addresses aren't secure.");
        provider=(clock.GetUtcNow(),found);return found;
    }
    async Task Begin(HttpContext c)
    {
        string state=FleetFiles.Secret(),nonce=FleetFiles.Secret(),verifier=FleetFiles.Secret();var found=await Discover(c.RequestAborted);
        var query=new Dictionary<string,string>{["client_id"]=Get("OIDC_CLIENT_ID"),["response_type"]="code",["scope"]="openid email",["state"]=state,["nonce"]=nonce,["code_challenge"]=Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),["code_challenge_method"]="S256",["redirect_uri"]=Url+Back,["prompt"]="select_account"};
        c.Response.Cookies.Append(Flow,Sign(new{state,nonce,verifier,until=Until(600),kind="flow"}),Cookie(600));
        c.Response.Redirect(found.Str("authorization_endpoint")+"?"+string.Join('&',query.Select(q=>q.Key+"="+Uri.EscapeDataString(q.Value))));
    }
    async Task<string> Finish(HttpContext c)
    {
        const string late="That sign-in expired. Start again.";string code=c.Request.Query["code"].ToString(),state=c.Request.Query["state"].ToString();var flow=Read(c.Request.Cookies[Flow],"flow");
        if(flow.ValueKind!=JsonValueKind.Object||code==""||!Same(state,flow.Str("state")))throw new SignInException(late);
        var found=await Discover(c.RequestAborted);string token;
        try
        {
            token=(await Json(new(HttpMethod.Post,found.Str("token_endpoint")){Content=new FormUrlEncodedContent(new Dictionary<string,string>{["grant_type"]="authorization_code",["code"]=code,["redirect_uri"]=Url+Back,["client_id"]=Get("OIDC_CLIENT_ID"),["client_secret"]=Get("OIDC_CLIENT_SECRET"),["code_verifier"]=flow.Str("verifier")})},c.RequestAborted)).Str("id_token");
        }
        catch(Exception e)when(e is HttpRequestException or JsonException||e is TaskCanceledException&&!c.RequestAborted.IsCancellationRequested){throw new SignInException("The sign-in provider didn't accept the sign-in.");}
        // Google names itself with or without the https:// in front.
        var claims=await Verify(token,found.Str("jwks_uri"),Get("OIDC_CLIENT_ID"),[found.Str("issuer"),issuer,issuer.Replace("https://","")],c.RequestAborted);
        if(!Same(claims.Str("nonce"),flow.Str("nonce")))throw new SignInException(late);
        var verified=claims.Get("email_verified");string email=claims.Str("email").ToLowerInvariant();
        if(!(verified.ValueKind==JsonValueKind.True||claims.Str("email_verified")=="true")||!people.Contains(email))throw new SignInException("This address isn't on the list of people who may sign in.");
        return email;
    }
    CookieOptions Cookie(int seconds)=>new(){MaxAge=TimeSpan.FromSeconds(seconds),HttpOnly=true,SameSite=SameSiteMode.Lax,Secure=Safe,Path="/"};

    /// <summary>True when the request may go on to the app. Otherwise it has been answered here.</summary>
    internal async Task<bool> Opens(HttpContext c,Func<bool> ready)
    {
        string path=c.Request.Path.Value??"/";var ct=c.RequestAborted;
        if(path=="/healthz"){await c.Response.WriteAsJsonAsync(new{ok=true},ct);return false;}
        if(path=="/readyz"){bool ok=ready();c.Response.StatusCode=ok?200:503;await c.Response.WriteAsJsonAsync(new{ok},ct);return false;}
        if(Problem() is {Length:>0} missing){await Say(c,"Sign-in isn't set up, so nobody can come in. "+missing,503);return false;}
        if(!string.Equals(c.Request.Host.Value,Authority,StringComparison.OrdinalIgnoreCase)){await Say(c,"Open AI Pulse at its public address.",403);return false;}
        if(!gateway&&path is Start or Back or Out)
        {
            try
            {
                if(path==Out){c.Response.Cookies.Delete(Session);await Say(c,"You are signed out.",200);}
                else if(path==Start)await Begin(c);
                else{string email=await Finish(c);c.Response.Cookies.Delete(Flow);c.Response.Cookies.Append(Session,SessionFor(email),Cookie(hours*3600));c.Response.Redirect("/");}
            }
            catch(SignInException e){await Say(c,e.Message,403);}
            return false;
        }
        if(c.Request.Headers.Origin.ToString() is {Length:>0} origin&&!string.Equals(origin,Url,StringComparison.OrdinalIgnoreCase)){await Say(c,"Not from another website.",403);return false;}
        if(await Who(c.Request,ct)!=null)return true;
        if(gateway)await Say(c,"The gateway didn't say who you are, or you aren't on the list.",403);
        else if(HttpMethods.IsGet(c.Request.Method)&&c.Request.Headers.Accept.ToString().Contains("text/html"))c.Response.Redirect(Start);
        else await Say(c,"Signed out. Load the page again to sign in.",401);
        return false;
    }
    async Task Say(HttpContext c,string text,int status)
    {
        c.Response.StatusCode=status;
        if(!c.Request.Headers.Accept.ToString().Contains("text/html")){await c.Response.WriteAsJsonAsync(new{error=text});return;}
        c.Response.ContentType="text/html; charset=utf-8";string again=gateway||Problem()!=""?"":$"<p><a href=\"{Start}\">Sign in</a></p>";
        await c.Response.WriteAsync("<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><meta name=\"color-scheme\" content=\"light dark\"><title>AI Pulse</title><body style=\"font:16px/1.5 system-ui,sans-serif;max-width:32rem;margin:20vh auto;padding:0 1rem\"><h1>AI Pulse</h1><p>"+HtmlEncoder.Default.Encode(text)+"</p>"+again);
    }
}
