using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tests;

public class UpnpTests
{
    private sealed class FakeGateway : IUpnpGateway
    {
        public Dictionary<int, string> Mappings { get; } = [];
        public HashSet<int> Refused { get; } = [];
        public List<string> Added { get; } = [];
        public string? External { get; set; } = "203.0.113.9";

        public Task<string?> GetInternalClientAsync(int port, CancellationToken cancel) =>
            Task.FromResult(Mappings.TryGetValue(port, out var owner) ? owner : null);

        public Task AddMappingAsync(int port, string internalClient, string description, CancellationToken cancel)
        {
            if (Refused.Contains(port))
                throw new UpnpException("refused", 718);
            Mappings[port] = internalClient;
            Added.Add($"{port}:{description}");
            return Task.CompletedTask;
        }

        public Task DeleteMappingAsync(int port, CancellationToken cancel)
        {
            Mappings.Remove(port);
            return Task.CompletedTask;
        }

        public Task<string?> GetExternalAddressAsync(CancellationToken cancel) => Task.FromResult(External);
    }

    private static Upnp With(IUpnpGateway? gateway) => new(_ => Task.FromResult(gateway));

    [Fact]
    public async Task Map_forwards_the_three_game_ports_to_this_pc_and_reports_the_routers_address()
    {
        var gateway = new FakeGateway();

        var result = await With(gateway).MapAsync("192.168.1.20");

        Assert.Equal([1119, 8081, 8085], result.Mapped);
        Assert.Equal("203.0.113.9", result.External);
        Assert.All(gateway.Mappings.Values, owner => Assert.Equal("192.168.1.20", owner));
        Assert.All(gateway.Added, entry => Assert.EndsWith(":WoW Forever Bots", entry));
    }

    [Fact]
    public async Task Map_leaves_a_port_another_pc_has_and_keeps_one_that_is_already_ours()
    {
        var gateway = new FakeGateway();
        gateway.Mappings[1119] = "192.168.1.99";
        gateway.Mappings[8081] = "192.168.1.20";

        var result = await With(gateway).MapAsync("192.168.1.20");

        Assert.Equal([8081, 8085], result.Mapped);
        Assert.Equal("192.168.1.99", gateway.Mappings[1119]);
        Assert.Equal(["8085:WoW Forever Bots"], gateway.Added);
    }

    [Fact]
    public async Task Map_skips_a_port_the_router_refuses()
    {
        var gateway = new FakeGateway();
        gateway.Refused.Add(8081);

        var result = await With(gateway).MapAsync("192.168.1.20");

        Assert.Equal([1119, 8085], result.Mapped);
    }

    [Fact]
    public async Task Without_a_router_nothing_is_mapped_and_nothing_throws()
    {
        var result = await With(null).MapAsync("192.168.1.20");

        Assert.Empty(result.Mapped);
        Assert.Null(result.External);
        await With(null).UnmapAsync("192.168.1.20", Upnp.Ports);
    }

    [Fact]
    public async Task Unmap_removes_only_the_ports_that_point_at_this_pc()
    {
        var gateway = new FakeGateway();
        gateway.Mappings[1119] = "192.168.1.20";
        gateway.Mappings[8081] = "192.168.1.99";
        gateway.Mappings[8085] = "192.168.1.20";

        await With(gateway).UnmapAsync("192.168.1.20", Upnp.Ports);

        Assert.Equal(new Dictionary<int, string> { [8081] = "192.168.1.99" }, gateway.Mappings);
    }

    [Fact]
    public async Task Unmap_without_an_address_removes_every_mapping()
    {
        var gateway = new FakeGateway();
        gateway.Mappings[1119] = "192.168.1.99";

        await With(gateway).UnmapAsync(null, [1119, 8081]);

        Assert.Empty(gateway.Mappings);
    }

    [Fact]
    public void The_location_header_of_an_ssdp_answer_is_found_in_any_case()
    {
        const string answer = "HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=120\r\nlocation: http://192.168.1.1:49152/rootDesc.xml\r\nST: urn:schemas-upnp-org:device:InternetGatewayDevice:1\r\n\r\n";

        Assert.Equal(new Uri("http://192.168.1.1:49152/rootDesc.xml"), Upnp.ParseLocation(answer));
        Assert.Null(Upnp.ParseLocation("HTTP/1.1 200 OK\r\nST: x\r\n\r\n"));
        Assert.Null(Upnp.ParseLocation("LOCATION: file:///etc/passwd\r\n"));
    }

    private const string Description =
        "<?xml version=\"1.0\"?><root xmlns=\"urn:schemas-upnp-org:device-1-0\">{BASE}<device><deviceList><device><deviceList><device><serviceList>"
        + "<service><serviceType>urn:schemas-upnp-org:service:WANCommonInterfaceConfig:1</serviceType><controlURL>/ctl/CmnIfCfg</controlURL></service>"
        + "<service><serviceType>urn:schemas-upnp-org:service:WANPPPConnection:1</serviceType><controlURL>/ctl/PppConn</controlURL></service>"
        + "<service><serviceType>urn:schemas-upnp-org:service:WANIPConnection:1</serviceType><controlURL>/ctl/IPConn</controlURL></service>"
        + "</serviceList></device></deviceList></device></deviceList></device></root>";

    [Fact]
    public void The_connection_service_is_taken_from_the_device_description_and_its_url_made_absolute()
    {
        var service = Upnp.ParseDescription(Description.Replace("{BASE}", "<URLBase>http://192.168.1.1:5000/</URLBase>"), new Uri("http://192.168.1.1:49152/rootDesc.xml"));

        Assert.Equal(new Uri("http://192.168.1.1:5000/ctl/IPConn"), service!.ControlUrl);
        Assert.Equal("urn:schemas-upnp-org:service:WANIPConnection:1", service.ServiceType);
    }

    [Fact]
    public void Without_a_base_url_the_location_is_the_base_and_a_ppp_service_is_the_fallback()
    {
        var location = new Uri("http://192.168.1.1:49152/rootDesc.xml");

        var ip = Upnp.ParseDescription(Description.Replace("{BASE}", ""), location);
        var ppp = Upnp.ParseDescription(Description.Replace("{BASE}", "").Replace("WANIPConnection", "Other"), location);
        var none = Upnp.ParseDescription("<root><device/></root>", location);

        Assert.Equal(new Uri("http://192.168.1.1:49152/ctl/IPConn"), ip!.ControlUrl);
        Assert.Equal(new Uri("http://192.168.1.1:49152/ctl/PppConn"), ppp!.ControlUrl);
        Assert.Null(none);
    }

    [Fact]
    public void A_soap_request_names_the_action_and_escapes_its_values()
    {
        var xml = Upnp.BuildSoap("urn:schemas-upnp-org:service:WANIPConnection:1", "AddPortMapping", ("NewExternalPort", "1119"), ("NewPortMappingDescription", "a & <b>"));

        Assert.Contains("<u:AddPortMapping xmlns:u=\"urn:schemas-upnp-org:service:WANIPConnection:1\">", xml);
        Assert.Contains("<NewExternalPort>1119</NewExternalPort>", xml);
        Assert.Contains("<NewPortMappingDescription>a &amp; &lt;b&gt;</NewPortMappingDescription>", xml);
        Assert.Contains("</u:AddPortMapping>", xml);
    }

    [Fact]
    public void Answers_and_faults_are_read()
    {
        const string answer = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><u:GetSpecificPortMappingEntryResponse xmlns:u=\"x\"><NewInternalClient>192.168.1.20</NewInternalClient></u:GetSpecificPortMappingEntryResponse></s:Body></s:Envelope>";
        const string fault = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><s:Fault><detail><UPnPError xmlns=\"urn:schemas-upnp-org:control-1-0\"><errorCode>714</errorCode></UPnPError></detail></s:Fault></s:Body></s:Envelope>";

        Assert.Equal("192.168.1.20", Upnp.ReadValue(answer, "NewInternalClient"));
        Assert.Null(Upnp.ReadValue(answer, "NewMissing"));
        Assert.Null(Upnp.ReadValue("not xml", "x"));
        Assert.Equal(714, Upnp.ReadErrorCode(fault));
        Assert.Equal(0, Upnp.ReadErrorCode(answer));
    }
}
