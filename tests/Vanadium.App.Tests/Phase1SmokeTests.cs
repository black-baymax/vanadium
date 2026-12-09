using CuiSharp.Testing;
using ServiceLib.Enums;
using ServiceLib.Handler.Fmt;
using Vanadium.App;
using Xunit;

namespace Vanadium.App.Tests;

public sealed class Phase1SmokeTests
{
    [Fact]
    public void HeadlessCuiAppRendersCleanlyWithZeroFaults()
    {
        using var app = TestApp.Start(new AppRootComponent(), 1024, 720);

        Assert.Empty(app.Faults);
        Assert.True(app.PaintedAnything());
    }

    [Fact]
    public void ServiceLibProtocolParserParsesVlessUri()
    {
        const string sampleVless = "vless://11111111-1111-1111-1111-111111111111@example.com:443?encryption=none&security=tls&type=ws#TestNode";
        var item = FmtHandler.ResolveConfig(sampleVless, out var msg);

        Assert.NotNull(item);
        Assert.Equal(EConfigType.VLESS, item!.ConfigType);
        Assert.Equal("example.com", item.Address);
        Assert.Equal(443, item.Port);
        Assert.Equal("TestNode", item.Remarks);
        Assert.StartsWith("vless://", FmtHandler.GetShareUri(item));
    }
}
