using System.Net;
using Xunit;

namespace AiPulse.Tests;

/// <summary>"Look for a new version" tells apart: a newer one, the same one, no release, only previews and no network.</summary>
public sealed class UpdateCheckTests
{
    sealed class GitHub(HttpStatusCode status,string body,Exception? fails=null):HttpMessageHandler
    {
        internal Uri? Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Asked=request.RequestUri;if(fails!=null)throw fails;
            return Task.FromResult(new HttpResponseMessage(status){Content=new StringContent(body)});
        }
    }
    static string Release(string tag,bool preview=false,bool draft=false)=>$$"""{"tag_name":"{{tag}}","prerelease":{{(preview?"true":"false")}},"draft":{{(draft?"true":"false")}}}""";
    static async Task<string> Ask(string body,bool previews=false,string have="8.0.1")
    {
        var github=new GitHub(HttpStatusCode.OK,body);using var http=new HttpClient(github);
        string said=await UpdateCheck.Ask(http,have,previews,CancellationToken.None);
        Assert.EndsWith("/repos/nikhilgs817/AI_PULSE/releases",github.Asked!.AbsolutePath);
        return said;
    }

    [Fact]
    public async Task OnlyPreviewsCountOnlyWhenAsked()
    {
        string list=$"[{Release("v7.1.0",true)},{Release("v9.0.0",true)}]";
        Assert.Equal("No release yet",await Ask(list));
        Assert.Equal("Version 9.0.0 is available",await Ask(list,previews:true));
    }

    [Fact]
    public async Task NoReleaseSaysSo()
    {
        Assert.Equal("No release yet",await Ask("[]"));
        Assert.Equal("No release yet",await Ask($"[{Release("v9.0.0",draft:true)}]",previews:true));
    }

    [Fact]
    public async Task ANewerOneIsNamedWhateverTheOrderOfTheList()=>
        Assert.Equal("Version 8.10.0 is available",await Ask($"[{Release("v8.2.0")},{Release("v8.10.0")},{Release("v8.0.1")},{Release("v9.0.0",true)}]"));

    [Fact]
    public async Task TheSameOrAnOlderOneMeansThisIsTheNewest()
    {
        Assert.Equal("Version 8.0.1 is the newest",await Ask($"[{Release("v8.0.1")},{Release("v7.1.0",true)}]"));
        Assert.Equal("Version 8.0.1 is the newest",await Ask($"[{Release("v7.1.0")}]"));
    }

    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    [InlineData("refused")]
    [InlineData("not a list")]
    public async Task NoAnswerIsNotTheSameAsNoRelease(string how)
    {
        var github=how switch
        {
            "network"=>new GitHub(HttpStatusCode.OK,"",new HttpRequestException("No such host")),
            "timeout"=>new GitHub(HttpStatusCode.OK,"",new TaskCanceledException()),
            "refused"=>new GitHub(HttpStatusCode.Forbidden,"{}"),
            _=>new GitHub(HttpStatusCode.OK,"<html>sign in to the Wi-Fi</html>")
        };
        using var http=new HttpClient(github);
        var error=await Assert.ThrowsAsync<WebDataException>(()=>UpdateCheck.Ask(http,"8.0.1",false,CancellationToken.None));
        Assert.Equal("GitHub can't be reached. Try again later.",error.Message);
    }
}
