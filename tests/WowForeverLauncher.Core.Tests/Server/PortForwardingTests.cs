using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

public class PortForwardingTests
{
    [Fact]
    public void A_rule_is_read_from_its_registry_value()
    {
        var rule = PortForwarding.Parse("v4tov4", "0.0.0.0/8085", "192.168.1.9/8086");

        Assert.Equal(new PortForwardingRule("v4tov4", "0.0.0.0", 8085, "192.168.1.9:8086"), rule);
        Assert.Equal("netsh interface portproxy delete v4tov4 listenport=8085 listenaddress=0.0.0.0", rule!.RemoveCommand);
        Assert.Equal("::1", PortForwarding.Parse("v6tov4", "::1/1119", "127.0.0.1/1119")!.ListenAddress);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0.0.0.0")]
    [InlineData("/8085")]
    [InlineData("0.0.0.0/x")]
    public void Other_values_are_not_rules(string name) => Assert.Null(PortForwarding.Parse("v4tov4", name, "1.2.3.4/1"));

    [Fact]
    public void The_message_names_the_rule_and_the_command_instead_of_svchost()
    {
        var rule = PortForwarding.Parse("v4tov4", "0.0.0.0/8085", "192.168.1.9/8086")!;

        var message = new PortBusyException(8085, "svchost", 1234, false, rule).Message;

        Assert.Contains(rule.Text, message);
        Assert.Contains(rule.RemoveCommand, message);
        Assert.DoesNotContain("svchost", message);
        Assert.Contains("mysqld (pid 7)", new PortBusyException(3307, "mysqld", 7, false).Message);
    }

    [Fact]
    public void Looking_for_a_rule_never_fails() => Assert.Null(PortForwarding.Find(1));
}
