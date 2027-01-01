using WowForeverLauncher.Core.Hosting;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class PortalHostsTests
{
    [Theory]
    [InlineData("192.168.1.20", "192.168.1.20")]
    [InlineData("127.0.0.1", "127.0.0.1")]
    public void AnAddressAsTypedIsUsedAsIs(string address, string expected) => Assert.Equal(expected, PortalHosts.ResolveIPv4(address));

    [Fact]
    public void ANameThatDoesNotResolveIsNull() => Assert.Null(PortalHosts.ResolveIPv4("no-such-host.invalid"));
}
