using Xunit;

namespace AiPulse.Tests;

/// <summary>A server without a desktop joins a hub with one pairing file and one command.</summary>
public sealed class JoinHubTests
{
    static HostAgentConfig Pairing()=>new(){Name="server1",PairingCode="code",Connection=new(){Url="https://hub-pc:11440",CertificateSha256=new string('a',64),NetworkType="Private LAN"}};

    [Fact]
    public void AnotherAddressKeepsThePortAndTheFingerprint()
    {
        string id=Pairing().InstallationId;var config=FleetJoin.Prepare(Pairing(),"192.0.2.10",null);
        Assert.Equal("https://192.0.2.10:11440",config.Connection.Url);Assert.Equal(new string('a',64),config.Connection.CertificateSha256);
        Assert.NotEqual(id,config.InstallationId);Assert.Empty(config.UsageRoots);Assert.Equal("server1",config.Name);
        Assert.Equal("https://hub-pc:11440",FleetJoin.Prepare(Pairing(),null,null).Connection.Url);
    }
    [Fact]
    public void AUsedFileOrABrokenAddressIsRefused()
    {
        var used=Pairing();used.PairingCode="";Assert.Throws<InvalidDataException>(()=>FleetJoin.Prepare(used,null,null));
        foreach(string bad in new[]{"https://192.0.2.10","192.0.2.10:11440","a b","x/y"})Assert.Throws<InvalidDataException>(()=>FleetJoin.Prepare(Pairing(),bad,null));
    }
    [Fact]
    public void TokensAreCountedForThePersonBehindSudoOnly()
    {
        string[] passwd=["root:x:0:0:root:/root:/bin/bash","demo:x:1000:1000:Demo:/home/demo:/bin/bash"];
        Assert.Equal("/home/demo",FleetJoin.HomeOf("1000",passwd));Assert.Null(FleetJoin.HomeOf("0",passwd));Assert.Null(FleetJoin.HomeOf(null,passwd));Assert.Null(FleetJoin.HomeOf("7",passwd));
        Assert.Equal(2,FleetJoin.Prepare(Pairing(),null,"/home/demo").UsageRoots.Count);
    }
}
