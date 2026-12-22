using EtabsMcp.Server;
using Xunit;
namespace EtabsMcp.Tests;
public sealed class NoAutoAttachTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoAutoAttachKeepsStatusAndReadDisconnected(bool safe)
    {
        var adapter=new FakeEtabsAdapter { IsConnected=false };
        if(safe)
        {
            var h=new SafeToolHandlers(adapter,autoAttach:false);
            Assert.Contains("\"connected\":false",h.GetStatus());
            Assert.Contains("Automatic attachment disabled",h.GetAllPoints());
        }
        else
        {
            var h=new EtabsToolHandlers(adapter,autoAttach:false);
            Assert.Contains("\"connected\":false",h.GetStatus());
            Assert.Contains("Automatic attachment disabled",h.GetAllPoints());
        }
        Assert.Equal(0,adapter.AttachCalls);Assert.Empty(adapter.ComCalls);
    }
}
