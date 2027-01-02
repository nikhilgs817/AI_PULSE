using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace AiPulse.Tests;

/// <summary>The new interface: its schedule, its clean-up, and that it never changes the data of the AI Pulse it reads.</summary>
public sealed class WebTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"aip-web-"+Guid.NewGuid().ToString("N"));
    public WebTests()=>Directory.CreateDirectory(root);
    public void Dispose(){Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
    static DateTimeOffset At(int year,int month,int day,int hour,int minute=0){var t=new DateTime(year,month,day,hour,minute,0);return new(t,TimeZoneInfo.Local.GetUtcOffset(t));}

    [Fact]
    public void ScheduleFindsTheLastAndNextTime()
    {
        var now=At(2026,12,23,13,30); // a Wednesday
        Assert.Equal(At(2026,12,23,2),new JobSchedule("day",0,120).Due(now));
        Assert.Equal(At(2026,12,22,14),new JobSchedule("day",0,840).Due(now));
        Assert.Equal(At(2026,12,20,3),new JobSchedule("week",0,180).Due(now));
        Assert.Equal(At(2026,12,1,4),new JobSchedule("month",0,240).Due(now));
        Assert.Equal(At(2026,11,1,4),new JobSchedule("month",0,240).Due(At(2026,12,1,3)));
        Assert.Equal(At(2027,1,1,4),new JobSchedule("month",0,240).Next(now));
        Assert.Null(new JobSchedule("never").Due(now));
    }

    [Fact]
    public async Task AJobThatDeletesWaitsForApprovalAndIsCaughtUpOnce()
    {
        int runs=0;var job=new JobInfo("tidy","","Tidy","",new("day",0,0),_=>{runs++;return Task.FromResult("Worked");}){NeedsApproval=true};
        using var hub=new JobHub(root,[job]);
        Assert.Empty(hub.DueNow(DateTimeOffset.Now));Assert.Equal(1,hub.NeedsYou);
        Assert.IsType<InvalidDataException>(Record.Exception(()=>{hub.Run("tidy");}));
        hub.Set("tidy",null,null,true);
        Assert.Single(hub.DueNow(DateTimeOffset.Now));
        Assert.True((await hub.Run("tidy")).Ok);
        Assert.Empty(hub.DueNow(DateTimeOffset.Now));Assert.Equal(1,runs);
        using var again=new JobHub(root,[job]);Assert.Empty(again.DueNow(DateTimeOffset.Now)); // the history survives a restart
    }

    [Fact]
    public async Task SaysWhenAJobWasMissedAndKeepsTheLastGoodRun()
    {
        bool works=true;var late=DateTimeOffset.Now.AddHours(-3);
        JobInfo[] jobs=[new("copy","","Copy","",new("day",0,(int)late.TimeOfDay.TotalMinutes),_=>works?Task.FromResult("Worked"):throw new WebDataException("No room")){OnByDefault=true},
            new("other","","Other","",new("never"),_=>Task.FromResult("")){Late=3600,RunBy=()=>new(DateTimeOffset.Now.AddHours(-2).ToUnixTimeSeconds(),true,"Worked",0)}];
        using var hub=new JobHub(root,jobs);
        JsonElement Row(string id)=>JsonSerializer.SerializeToElement(hub.View(),new JsonSerializerOptions(JsonSerializerDefaults.Web)).EnumerateArray().First(j=>j.GetProperty("id").GetString()==id);
        Assert.True(Row("copy").GetProperty("missed").GetBoolean());Assert.True(Row("other").GetProperty("missed").GetBoolean());Assert.Equal(2,hub.NeedsYou);
        long good=(await hub.Run("copy")).At;Assert.False(Row("copy").GetProperty("missed").GetBoolean());Assert.True(Row("copy").GetProperty("next").GetInt64()>good);
        works=false;for(int i=0;i<60;i++)await hub.Run("copy");
        Assert.Equal(good,Row("copy").GetProperty("lastOk").GetInt64());Assert.False(Row("copy").GetProperty("recent")[0].GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void TheReviewListsExactlyWhatTheCleanUpTakes()
    {
        string exports=Path.Combine(root,"exports");Directory.CreateDirectory(Path.Combine(exports,"on-hold"));var now=DateTime.UtcNow;
        void Old(string name,int days){string f=Path.Combine(exports,name);File.WriteAllText(f,"x");File.SetLastWriteTimeUtc(f,now.AddDays(-days));}
        Old("lab-one.md",100);Old("lab-new.md",5);Old("my notes.md",400);Old(Path.Combine("on-hold","lab-gone.md"),8);
        var look=JobHub.LookAtReports(exports,90,now);
        Assert.Equal([("lab-gone.md",true),("lab-one.md",false)],look.Select(f=>(f.Name,f.Held)).Order());
        Assert.Equal(4,Directory.GetFiles(exports,"*",SearchOption.AllDirectories).Length);
        Assert.Equal("1 put on hold for 7 days, 1 deleted",JobHub.CleanReports(exports,90,now));
        Assert.Empty(JobHub.LookAtReports(exports,90,now));
    }

    [Fact]
    public void CleanUpHoldsForAWeekAndTouchesOnlyItsOwnFiles()
    {
        string exports=Path.Combine(root,"exports");Directory.CreateDirectory(exports);var now=DateTime.UtcNow;
        void Old(string name,int days){string f=Path.Combine(exports,name);File.WriteAllText(f,"x");File.SetLastWriteTimeUtc(f,now.AddDays(-days));}
        Old("lab-one.md",100);Old("lab-new.md",5);Old("my notes.md",400);Old("usage-pc.csv",91);
        JobHub.CleanReports(exports,90,now);
        Assert.Equal(["lab-new.md","my notes.md"],Directory.GetFiles(exports).Select(Path.GetFileName).Order());
        Assert.Equal(2,Directory.GetFiles(Path.Combine(exports,"on-hold")).Length);
        JobHub.CleanReports(exports,90,now.AddDays(6));Assert.Equal(2,Directory.GetFiles(Path.Combine(exports,"on-hold")).Length);
        JobHub.CleanReports(exports,90,now.AddDays(8));Assert.Empty(Directory.GetFiles(Path.Combine(exports,"on-hold")));
        Assert.True(File.Exists(Path.Combine(exports,"my notes.md")));
    }

    [Fact]
    public async Task ReadsTheOtherAppsHistoryWithoutChangingIt()
    {
        string source=Path.Combine(root,"current"),own=Path.Combine(root,"new");Directory.CreateDirectory(Path.Combine(source,"data"));
        File.WriteAllText(Path.Combine(source,"settings.json"),"""{"dailyTokenBudget":5000}""");
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();string database=Path.Combine(source,"data","pulse.db");
        using(var store=new Storage(database))store.PutUsage(new("1","Ollama","demo-model","s",now-60,800,200,0,0,0,null,null,"ok"));
        string Print(string f)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
        string before=Print(database),settings=Print(Path.Combine(source,"settings.json"));
        Paths.Initialize(["--data-dir",own]);
        using(var data=WebSource.Create(source,false))using(var api=new WebApi(data,source))
        {
            Assert.Equal("attached",data.Mode);
            var app=WebMode.Build(api,0+Port());await app.StartAsync();
            try
            {
                using var http=new HttpClient{BaseAddress=new(app.Urls.First())};
                var usage=await http.GetFromJsonAsync<JsonElement>("/api/usage?period=24h");
                Assert.Equal(1000,usage.GetProperty("total").GetInt64());Assert.Equal(5000,usage.GetProperty("budgetTokens").GetInt64());
                // Rules, settings and restore belong to the other app until the switch.
                foreach(var (action,body) in new[]{("monitor","""{"settings":{"retentionDays":7}}"""),("restore","""{"file":"x"}"""),("alert","""{"change":{"op":"rule-delete","id":"x"}}""")})
                {
                    using var ask=new HttpRequestMessage(HttpMethod.Post,"/api/do/"+action){Content=new StringContent(body,null,"application/json")};ask.Headers.Add("X-AI-Pulse","1");
                    using var answer=await http.SendAsync(ask);Assert.Equal(HttpStatusCode.BadRequest,answer.StatusCode);Assert.Contains("after the switch",await answer.Content.ReadAsStringAsync());
                }
            }
            finally{await app.StopAsync();await app.DisposeAsync();}
        }
        Assert.Equal(before,Print(database));Assert.Equal(settings,Print(Path.Combine(source,"settings.json")));
    }

    [Fact]
    public async Task CommandCenterSeesTheJobsWhileTheNewLookIsOpenAndClosed()
    {
        string current=Path.Combine(root,"current"),own=current+" new look";
        JsonObjectOf Call(string name,object args)
        {
            Paths.Initialize(["--data-dir",current]);var w=new StringWriter();
            AppControl.Build().ServeStdio(new StringReader(JsonSerializer.Serialize(new{jsonrpc="2.0",id=1,method="tools/call",@params=new{name,arguments=args}})+"\n"),w);
            Paths.Initialize(["--data-dir",own]);return new(JsonDocument.Parse(w.ToString().Trim()).RootElement.GetProperty("result"));
        }
        Assert.DoesNotContain(Call("cc_jobs",new{}).Jobs(),j=>j.GetProperty("id").GetString()!.StartsWith("hub-"));
        Paths.Initialize(["--data-dir",own]);
        using(var data=WebSource.Create(Path.Combine(root,"nothing"),false))using(var api=new WebApi(data,Path.Combine(root,"nothing")))
        {
            int port=Port();var app=WebMode.Build(api,port);await app.StartAsync();File.WriteAllText(Path.Combine(own,"web.port"),port.ToString());
            try
            {
                var clean=Call("cc_jobs",new{}).Job("hub-reports");
                Assert.True(clean.GetProperty("needs_ok").GetBoolean());Assert.False(clean.GetProperty("by_hand").GetBoolean());
                Assert.True(Call("cc_jobs",new{}).Job("hub-restart").GetProperty("by_hand").GetBoolean());
            }
            finally{await app.StopAsync();await app.DisposeAsync();}
        }
        // Closed: the list it left still answers. A time that passed since shows as missed.
        string list=Path.Combine(own,HubControl.ListFile);Assert.Equal("Clean up old reports",Call("cc_jobs",new{}).Job("hub-reports").GetProperty("label").GetString());
        File.WriteAllText(list,$$"""[{"id":"backup","name":"Back up","schedule":{"every":"day","day":0,"time":120},"approved":true,"next":{{DateTimeOffset.UtcNow.ToUnixTimeSeconds()-3600}},"lastOk":1700000000,"recent":[{"at":1700000000,"ok":true,"text":"Worked"}]}]""");
        var missed=Call("cc_jobs",new{}).Job("hub-backup");
        Assert.True(missed.GetProperty("missed").GetBoolean());Assert.Equal("Every day at 02:00",missed.GetProperty("schedule").GetString());Assert.Equal("Worked",missed.GetProperty("recent")[0].GetProperty("text").GetString());
        Assert.Equal(1700000000,DateTimeOffset.Parse(missed.GetProperty("last_ok").GetString()!).ToUnixTimeSeconds());
    }
    sealed record JsonObjectOf(JsonElement Result)
    {
        internal List<JsonElement> Jobs()=>[..Result.GetProperty("structuredContent").GetProperty("jobs").EnumerateArray()];
        internal JsonElement Job(string id)=>Jobs().Single(j=>j.GetProperty("id").GetString()==id);
    }

    [Fact]
    public void ATimeOfYourOwnHasAStartAndAnEnd()
    {
        long day=86400,to=J.Now/day*day,from=to-9*day;
        var (since,until,step,unit)=WebApi.Period($"custom:{from}:{to}",90);
        Assert.Equal(from,since);Assert.Equal(to,until);Assert.Equal("day",unit);Assert.True(step>0);
        Assert.Equal("hour",WebApi.Period($"custom:{to-day}:{to}",90).Unit);
        foreach(var wrong in new[]{$"custom:{to}:{from}","custom:a:b","custom:1"})Assert.ThrowsAny<Exception>(()=>WebApi.Period(wrong,90));
    }

    [Fact]
    public void ServersAreReadOnePerLineAndOnlyAsWebAddresses()
    {
        var list=WebApi.Servers("box | http://192.0.2.10:11434\n\nother | https://ollama.example.com");
        Assert.Equal(2,list.Count);Assert.Contains("192.0.2.10",list[0].Url);
        Assert.ThrowsAny<Exception>(()=>WebApi.Servers("box | file:///etc/passwd"));
    }

    [Fact]
    public async Task AnswersOnlyItsOwnPageOnThisComputer()
    {
        Paths.Initialize(["--data-dir",Path.Combine(root,"guard")]);
        using var data=WebSource.Create(Path.Combine(root,"nothing"),false);using var api=new WebApi(data,Path.Combine(root,"nothing"));
        var app=WebMode.Build(api,Port());await app.StartAsync();
        try
        {
            var url=new Uri(app.Urls.First());Assert.True(url.IsLoopback);using var http=new HttpClient{BaseAddress=url};
            async Task<HttpStatusCode> Send(HttpMethod method,string path,params (string,string)[] headers){using var m=new HttpRequestMessage(method,path);if(method==HttpMethod.Post)m.Content=new StringContent("{}",null,"application/json");foreach(var (k,v) in headers)m.Headers.TryAddWithoutValidation(k,v);using var r=await http.SendAsync(m);return r.StatusCode;}
            Assert.Equal(HttpStatusCode.OK,await Send(HttpMethod.Get,"/"));
            Assert.Equal(HttpStatusCode.Forbidden,await Send(HttpMethod.Get,"/",("Host","attacker.example")));
            Assert.Equal(HttpStatusCode.Forbidden,await Send(HttpMethod.Get,"/api/now",("Origin","https://attacker.example")));
            Assert.Equal(HttpStatusCode.Forbidden,await Send(HttpMethod.Post,"/api/do/stop"));
            Assert.Equal(HttpStatusCode.BadRequest,await Send(HttpMethod.Get,"/api/report?file=..%2Fsettings.json"));
            foreach(var file in new[]{"/pulse.js","/charts.js","/pages.js","/app.js","/app.css","/wordmark.png","/icon.png"})Assert.Equal(HttpStatusCode.OK,await Send(HttpMethod.Get,file));
        }
        finally{await app.StopAsync();await app.DisposeAsync();}
    }
    [Fact]
    public async Task ItsWebAddressLetsOnlyListedPeopleInAndKeepsSomeThingsOnTheComputer()
    {
        const string host="pulse.example.com",team="demo.cloudflareaccess.com",aud="0123456789abcdef0123456789abcdef",me="you@example.com";
        static string B(byte[] b)=>Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
        using var rsa=RSA.Create(2048);using var other=RSA.Create(2048);var open=rsa.ExportParameters(false);int asked=0;
        string certs=JsonSerializer.Serialize(new{keys=new[]{new{kid="k1",kty="RSA",n=B(open.Modulus!),e=B(open.Exponent!)}}});
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string Token(string email=me,string to=aud,long ends=600,string by="https://"+team,string kid="k1",string alg="RS256",RSA? key=null)
        {
            string body=B(JsonSerializer.SerializeToUtf8Bytes(new{alg,kid}))+"."+B(JsonSerializer.SerializeToUtf8Bytes(new{iss=by,aud=new[]{to},exp=now+ends,email}));
            return body+"."+B((key??rsa).SignData(System.Text.Encoding.ASCII.GetBytes(body),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
        }
        WebChoices Choices(string? h=host,string? t=team,string? a=aud,params string[] people)=>new(){PublicHost=h,AccessTeam=t,AccessAudience=a,AllowedEmails=[..people]};
        // A half-set address stays closed.
        Assert.Null(CfAccess.From(new()));Assert.Null(CfAccess.From(Choices()));Assert.Null(CfAccess.From(Choices(a:"",people:me)));Assert.Null(CfAccess.From(Choices(t:"evil.example.com",people:me)));Assert.Null(CfAccess.From(Choices(h:"127.0.0.1:80",people:me)));
        var access=CfAccess.From(Choices(people:me.ToUpperInvariant()),_=>{asked++;return Task.FromResult(certs);})!;
        foreach(var bad in new[]{"","a.b.c",Token("stranger@example.com"),Token(to:"another-app-another-app"),Token(ends:-1),Token(by:"https://evil.cloudflareaccess.com"),Token(key:other),Token(alg:"none"),Token(kid:"k2")})Assert.False(await access.Allows(bad,default),bad);
        Assert.True(await access.Allows(Token(),default));Assert.Equal(1,asked);

        Paths.Initialize(["--data-dir",Path.Combine(root,"address")]);
        using var data=WebSource.Create(Path.Combine(root,"nothing"),false);using var api=new WebApi(data,Path.Combine(root,"nothing"));Assert.Null(api.Access);api.Access=access;
        var app=WebMode.Build(api,Port());await app.StartAsync();
        try
        {
            using var http=new HttpClient{BaseAddress=new(app.Urls.First())};
            async Task<(HttpStatusCode Code,string Text)> Send(HttpMethod method,string path,string? token,string origin="",string body="{}",bool own=true){using var m=new HttpRequestMessage(method,path);if(method==HttpMethod.Post)m.Content=new StringContent(body,null,"application/json");m.Headers.Host=host;if(token!=null)m.Headers.Add("Cf-Access-Jwt-Assertion",token);if(origin!="")m.Headers.Add("Origin",origin);if(own)m.Headers.Add("X-AI-Pulse","1");using var r=await http.SendAsync(m);return(r.StatusCode,await r.Content.ReadAsStringAsync());}
            string good=Token(),here="https://"+host;
            foreach(var path in new[]{"/","/app.js","/health","/api/settings"}){Assert.Equal(HttpStatusCode.Forbidden,(await Send(HttpMethod.Get,path,null)).Code);Assert.Equal(HttpStatusCode.Forbidden,(await Send(HttpMethod.Get,path,Token("stranger@example.com"))).Code);Assert.Equal(HttpStatusCode.OK,(await Send(HttpMethod.Get,path,good)).Code);}
            Assert.Equal(HttpStatusCode.Forbidden,(await Send(HttpMethod.Post,"/api/do/hub",good,"https://attacker.example")).Code);
            Assert.Equal(HttpStatusCode.Forbidden,(await Send(HttpMethod.Post,"/api/do/hub",good,here,own:false)).Code);
            Assert.Equal(HttpStatusCode.OK,(await Send(HttpMethod.Post,"/api/do/hub",good,here,"""{"reportDays":60}""")).Code);
            foreach(var (action,body) in new[]{("stop","{}"),("window","""{"state":"glass"}"""),("delete","{}"),("restore","{}"),("ai-key","{}"),("service-remove","{}"),("job-set","""{"id":"x","approve":true}""")})
            {var answer=await Send(HttpMethod.Post,"/api/do/"+action,good,here,body);Assert.Equal(HttpStatusCode.Forbidden,answer.Code);Assert.Contains("on the computer",answer.Text);}
            // The same page on the computer itself still needs no sign-in, and shows what was changed from outside.
            Assert.Equal(HttpStatusCode.OK,(await http.GetAsync("/api/settings")).StatusCode);Assert.Contains("\"ReportDays\": 60",File.ReadAllText(Path.Combine(root,"address","web.json")));
        }
        finally{await app.StopAsync();await app.DisposeAsync();}
    }
    /// <summary>A made-up sign-in provider. It signs what the test asks for.</summary>
    sealed class Provider:HttpMessageHandler
    {
        internal const string At="https://id.example.com";
        readonly RSA key=RSA.Create(2048);readonly ECDsa curve=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        internal Func<object>? Claims;internal string Alg="RS256",Asked="";
        internal static string B(byte[] b)=>Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
        internal string Token(object claims,string? alg=null)
        {
            alg??=Alg;string body=B(JsonSerializer.SerializeToUtf8Bytes(new{alg,kid=alg}))+"."+B(JsonSerializer.SerializeToUtf8Bytes(claims));var bytes=System.Text.Encoding.ASCII.GetBytes(body);
            return body+"."+B(alg=="ES256"?curve.SignData(bytes,HashAlgorithmName.SHA256):key.SignData(bytes,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            string path=r.RequestUri!.AbsolutePath;object answer;
            if(path.EndsWith("openid-configuration"))answer=new{issuer=At,authorization_endpoint=At+"/auth",token_endpoint=At+"/token",jwks_uri=At+"/keys"};
            else if(path=="/keys"){var p=key.ExportParameters(false);var c=curve.ExportParameters(false);answer=new{keys=new object[]{new{kid="RS256",kty="RSA",n=B(p.Modulus!),e=B(p.Exponent!)},new{kid="ES256",kty="EC",crv="P-256",x=B(c.Q.X!),y=B(c.Q.Y!)}}};}
            else{Asked=Uri.UnescapeDataString(await r.Content!.ReadAsStringAsync(ct));if(Claims==null)return new(HttpStatusCode.BadRequest);answer=new{id_token=Token(Claims())};}
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(answer),null,"application/json")};
        }
    }
    static Dictionary<string,string?> ServerSettings()=>new(){["AIPULSE_PUBLIC_URL"]="https://pulse.example.com",["AIPULSE_ALLOWED_EMAILS"]="Ada@example.com; sam@example.com",["AIPULSE_OIDC_ISSUER"]=Provider.At,["AIPULSE_OIDC_CLIENT_ID"]="client",["AIPULSE_OIDC_CLIENT_SECRET"]="secret",["AIPULSE_SESSION_KEY"]="a-made-up-session-key-for-the-tests"};

    [Fact]
    public void AServerSaysWhatIsMissingAndWhereItsHubIs()
    {
        string Problem(string name,string? value){var s=ServerSettings();s[name]=value;return new ServerDoor(s.GetValueOrDefault).Problem();}
        Assert.Equal("",new ServerDoor(ServerSettings().GetValueOrDefault).Problem());
        foreach(var (name,value) in new[]{("AIPULSE_PUBLIC_URL",""),("AIPULSE_PUBLIC_URL","http://pulse.example.com"),("AIPULSE_ALLOWED_EMAILS",""),("AIPULSE_OIDC_CLIENT_SECRET",""),("AIPULSE_OIDC_ISSUER","http://id.example.com"),("AIPULSE_GATEWAY_AUDIENCE","x")})Assert.Contains(name=="AIPULSE_GATEWAY_AUDIENCE"?"AIPULSE_GATEWAY_JWKS_URL":name,Problem(name,value));
        WebServer At(string address,string network=""){var s=ServerSettings();s["AIPULSE_HUB_ADDRESS"]=address;s["AIPULSE_HUB_NETWORK"]=network;return new(s.GetValueOrDefault);}
        Assert.Equal("https://192.0.2.10:11440",At("192.0.2.10").HubUrl);Assert.Equal("https://hub.example.com:31440",At("hub.example.com:31440").HubUrl);Assert.Equal("https://[2001:db8::1]:11440",At("[2001:db8::1]").HubUrl);
        Assert.Throws<WebDataException>(()=>At("").ForComputers(new()));Assert.Throws<InvalidDataException>(()=>At("https://hub.example.com/x"));Assert.Throws<InvalidDataException>(()=>At("192.0.2.10","Internet"));
        var pair=At("192.0.2.10","VPN").ForComputers(new(){Url="https://127.0.0.1:11440",CertificateSha256="ab",Token="kept here"});Assert.Equal(("https://192.0.2.10:11440","VPN","ab",""),(pair.Url,pair.NetworkType,pair.CertificateSha256,pair.Token));
    }

    [Fact]
    public async Task OnAServerNobodyGetsInWithoutSigningIn()
    {
        var provider=new Provider();var settings=ServerSettings();var server=new WebServer(settings.GetValueOrDefault,new ServerDoor(settings.GetValueOrDefault,provider));
        Paths.Initialize(["--data-dir",Path.Combine(root,"server")]);
        using var data=WebSource.Create(Path.Combine(root,"nothing"),false);using var api=new WebApi(data,Path.Combine(root,"nothing"),server);var app=WebMode.Build(api,Port());await app.StartAsync();
        try
        {
            using var http=new HttpClient(new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false}){BaseAddress=new("http://127.0.0.1:"+new Uri(app.Urls.First()).Port)};
            async Task<(HttpStatusCode Code,string Text,string To,string Cookie)> Ask(string path,string cookie="",string host="pulse.example.com",string? post=null,string origin="",bool page=false)
            {
                using var m=new HttpRequestMessage(post==null?HttpMethod.Get:HttpMethod.Post,path);m.Headers.Host=host;if(cookie!="")m.Headers.Add("Cookie",cookie);if(origin!="")m.Headers.Add("Origin",origin);if(page)m.Headers.Add("Accept","text/html");
                if(post!=null){m.Content=new StringContent(post,null,"application/json");m.Headers.Add("X-AI-Pulse","1");}
                using var r=await http.SendAsync(m);return(r.StatusCode,await r.Content.ReadAsStringAsync(),r.Headers.Location?.ToString()??"",r.Headers.TryGetValues("Set-Cookie",out var set)?string.Join("; ",set.Select(s=>s.Split(';')[0]).Where(s=>!s.EndsWith('='))):"");
            }
            Assert.Equal(HttpStatusCode.OK,(await Ask("/healthz",host:"10.0.0.7")).Code);Assert.Equal(HttpStatusCode.ServiceUnavailable,(await Ask("/readyz")).Code);server.Ready=()=>true;Assert.Equal(HttpStatusCode.OK,(await Ask("/readyz")).Code);
            foreach(var path in new[]{"/","/health","/api/settings","/file/x","/app.js"})Assert.Equal(HttpStatusCode.Unauthorized,(await Ask(path)).Code);
            Assert.Equal(HttpStatusCode.Forbidden,(await Ask("/api/settings",host:"127.0.0.1")).Code);Assert.Equal("/signin",(await Ask("/",page:true)).To);

            // The whole round trip, and what must fail in it.
            async Task<(string State,string Nonce,string Flow)> Begin(){var go=await Ask("/signin",page:true);var q=go.To.Split('?')[1].Split('&').Select(x=>x.Split('=')).ToDictionary(x=>x[0],x=>Uri.UnescapeDataString(x[1]));Assert.StartsWith(Provider.At+"/auth?",go.To);Assert.Equal("https://pulse.example.com/signin/callback",q["redirect_uri"]);return(q["state"],q["nonce"],go.Cookie);}
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            async Task<(HttpStatusCode Code,string Text,string To,string Cookie)> Come(Func<string,object> claims,Func<string,string>? state=null){var (s,n,flow)=await Begin();provider.Claims=()=>claims(n);return await Ask("/signin/callback?code=abc&state="+(state?.Invoke(s)??s),flow,page:true);}
            object Claims(string nonce,string email="ada@example.com",string aud="client",string iss=Provider.At,long ends=300,bool verified=true)=>new{iss,aud,exp=now+ends,nonce,email,email_verified=verified};
            string session="";
            foreach(var alg in new[]{"RS256","ES256"}){provider.Alg=alg;var came=await Come(n=>Claims(n));Assert.Equal((HttpStatusCode.Redirect,"/"),(came.Code,came.To));session=came.Cookie;}
            Assert.Contains("code_verifier=",provider.Asked);Assert.Contains("client_secret=secret",provider.Asked);
            foreach(var bad in new Func<string,object>[]{n=>Claims("other"),n=>Claims(n,"eve@example.com"),n=>Claims(n,aud:"other"),n=>Claims(n,iss:"https://evil.example"),n=>Claims(n,ends:-60),n=>Claims(n,verified:false)})Assert.Equal(HttpStatusCode.Forbidden,(await Come(bad)).Code);
            Assert.Equal(HttpStatusCode.Forbidden,(await Come(n=>Claims(n),_=>"other")).Code);Assert.Equal(HttpStatusCode.Forbidden,(await Ask("/signin/callback?code=a&state=b",page:true)).Code);

            var page=await Ask("/api/settings",session);Assert.Equal(HttpStatusCode.OK,page.Code);Assert.Contains("\"server\":true",page.Text);
            Assert.Equal(HttpStatusCode.Unauthorized,(await Ask("/api/settings",session[..^2]+"00")).Code);
            Assert.Equal(HttpStatusCode.Unauthorized,(await Ask("/api/settings","aipulse_session="+server.Door.SessionFor("eve@example.com"))).Code);
            Assert.Equal(HttpStatusCode.Forbidden,(await Ask("/api/do/hub",session,post:"{}",origin:"https://evil.example")).Code);Assert.Equal(HttpStatusCode.OK,(await Ask("/api/do/hub",session,post:"{}",origin:"https://pulse.example.com")).Code);
            foreach(var action in new[]{"stop","delete","ai-key","hub-create","agent-install","open-folder","restore"})Assert.Equal(HttpStatusCode.Forbidden,(await Ask("/api/do/"+action,session,post:"{}")).Code);
            File.WriteAllText(Path.Combine(Paths.Root,"exports","report.txt"),"made here");Assert.Equal("made here",(await Ask("/file/report.txt",session)).Text);Assert.Equal(HttpStatusCode.NotFound,(await Ask("/file/..%2Fsettings.json",session)).Code);
        }
        finally{await app.StopAsync();await app.DisposeAsync();}
    }

    [Fact]
    public async Task AServerTakesAGatewaysWordOnlyWhenItIsSigned()
    {
        var provider=new Provider();var settings=ServerSettings();settings["AIPULSE_GATEWAY_JWKS_URL"]=Provider.At+"/keys";settings["AIPULSE_GATEWAY_AUDIENCE"]="app";settings["AIPULSE_GATEWAY_ISSUER"]="https://gate.example.com";
        var door=new ServerDoor(settings.GetValueOrDefault,provider);long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        async Task<string?> Who(string token){var c=new Microsoft.AspNetCore.Http.DefaultHttpContext();c.Request.Headers["Cf-Access-Jwt-Assertion"]=token;c.Request.Headers.Cookie="aipulse_session="+door.SessionFor("ada@example.com");return await door.Who(c.Request,default);}
        object Claims(string email="ada@example.com",string aud="app",string iss="https://gate.example.com",long ends=60)=>new{iss,aud=new[]{aud},exp=now+ends,email};
        Assert.Equal("ada@example.com",await Who(provider.Token(Claims())));
        foreach(var bad in new[]{"","a.b.c",provider.Token(Claims("eve@example.com")),provider.Token(Claims(aud:"other")),provider.Token(Claims(iss:"https://evil.example")),provider.Token(Claims(ends:-60)),provider.Token(Claims(),"none"),provider.Token(Claims())+"x"})Assert.Null(await Who(bad));
    }
    static async Task Serve(WebSource data,string current,Func<Func<string,Task<JsonElement>>,Func<string,object,Task<(bool Ok,string Text)>>,Task> check)
    {
        using var api=new WebApi(data,current);var app=WebMode.Build(api,Port());await app.StartAsync();
        try
        {
            using var http=new HttpClient{BaseAddress=new(app.Urls.First())};
            await check(path=>http.GetFromJsonAsync<JsonElement>("/api/"+path),async(action,body)=>
            {
                using var ask=new HttpRequestMessage(HttpMethod.Post,"/api/do/"+action){Content=JsonContent.Create(body)};ask.Headers.Add("X-AI-Pulse","1");
                using var answer=await http.SendAsync(ask);return(answer.IsSuccessStatusCode,await answer.Content.ReadAsStringAsync());
            });
        }
        finally{await app.StopAsync();await app.DisposeAsync();}
    }

    [Fact]
    public async Task OneFilterCountsTheSameOnEveryPageAndLogsCoverAllComputers()
    {
        Paths.Initialize(["--data-dir",Path.Combine(root,"demo")]);using var data=WebSource.Create(root,true);data.Start();
        await Serve(data,root,async(get,act)=>
        {
            var filters=await get("filters?host=workstation");string model=filters.GetProperty("models")[0].GetString()!;Assert.True(filters.GetProperty("labs").GetArrayLength()>0);
            long all=(await get("usage?period=30d&host=workstation")).GetProperty("total").GetInt64(),sum=0;
            foreach(var m in filters.GetProperty("models").EnumerateArray())sum+=(await get($"usage?period=30d&host=workstation&model={Uri.EscapeDataString(m.GetString()!)}")).GetProperty("total").GetInt64();
            Assert.True(all>0);Assert.InRange(sum,1,all);
            Assert.All((await get($"agents?host=workstation&days=30&q=&model={Uri.EscapeDataString(model)}")).GetProperty("sessions").EnumerateArray(),s=>Assert.Equal(model,s.GetProperty("model").GetString()));
            long now=J.Now;var logs=await get($"logs?host=all&from={now-86400}&to={now}&text=&level=&limit=300");
            Assert.True(logs.EnumerateArray().Select(l=>l.GetProperty("hostId").GetString()).Distinct().Count()>1);
            var net=(await get("now?host=workstation")).GetProperty("network");string other=net.GetProperty("list").EnumerateArray().First(n=>n.GetProperty("id").GetString()!=net.GetProperty("id").GetString()).GetProperty("id").GetString()!;
            Assert.True((await act("adapter",new{id=other,host="workstation"})).Ok);Assert.Equal(other,(await get("now?host=workstation")).GetProperty("network").GetProperty("id").GetString());
            Assert.False((await act("adapter",new{id="no-such-adapter",host="workstation"})).Ok);
        });
    }

    [Fact]
    public async Task FoldersSignInAndPairingFilesAreCheckedBeforeTheyAreSaved()
    {
        string own=Path.Combine(root,"own");Paths.Initialize(["--data-dir",own]);using var data=WebSource.Create(own,false);
        await Serve(data,own,async(get,act)=>
        {
            Task<(bool Ok,string Text)> Save(string key,string value)=>act("monitor",new{settings=new Dictionary<string,string>{[key]=value}});
            Assert.False((await Save("backupFolder","copies")).Ok);Assert.False((await Save("usageRoots","logs/codex")).Ok);
            string copies=Path.Combine(root,"copies");Assert.True((await Save("backupFolder",copies)).Ok);Assert.Equal(copies,data.Settings.BackupDirectory);
            Assert.True((await Save("usageRoots",root+"\n\n"+copies)).Ok);Assert.Equal([root,copies],data.Settings.UsageRoots);
            Assert.False((await act("drive-client",new{id="not-a-client",secret="abc"})).Ok);
            const string secret="a-made-up-secret";
            if(!OperatingSystem.IsWindows())Assert.False((await act("drive-client",new{id="1-demo.apps.googleusercontent.com",secret})).Ok);
            Assert.DoesNotContain(Directory.GetFiles(own,"*.json",SearchOption.AllDirectories),f=>File.ReadAllText(f).Contains(secret));
            Assert.False((await act("agent-install",new{pairing="not a pairing file",history=false,tokens=false})).Ok);
            Assert.False((await act("hub-connect",new{url="http://192.0.2.10:11440",fingerprint="",token="x",network="Internet"})).Ok);
            Assert.False(data.Settings.FleetDashboard);
            Assert.Contains((await get("automation")).GetProperty("jobs").EnumerateArray(),j=>j.GetProperty("id").GetString()=="shrink");
        });
    }
    static int Port(){using var l=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);l.Start();return ((IPEndPoint)l.LocalEndpoint).Port;}
}
