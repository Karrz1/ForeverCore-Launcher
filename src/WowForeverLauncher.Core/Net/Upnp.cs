using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;

namespace WowForeverLauncher.Core.Net;

/// <summary>A router's UPnP Internet Gateway service. A router refuses with <see cref="UpnpException"/> or does not answer at all (<see cref="HttpRequestException"/>).</summary>
public interface IUpnpGateway
{
    /// <summary>The LAN address TCP <paramref name="port"/> is forwarded to, or null when the router has no mapping for it.</summary>
    Task<string?> GetInternalClientAsync(int port, CancellationToken cancel);

    Task AddMappingAsync(int port, string internalClient, string description, CancellationToken cancel);

    Task DeleteMappingAsync(int port, CancellationToken cancel);

    /// <summary>The router's address on the internet side (null when it does not tell).</summary>
    Task<string?> GetExternalAddressAsync(CancellationToken cancel);
}

public sealed class UpnpException(string message, int code = 0) : Exception(message)
{
    /// <summary>The UPnP error code (714 = no such mapping), 0 when none was sent.</summary>
    public int Code { get; } = code;
}

/// <summary>The ports a run mapped to this PC, and the router's internet address.</summary>
public sealed record UpnpMapResult(IReadOnlyList<int> Mapped, string? External);

/// <summary>
/// The router's port forwarding through UPnP, only when hosting is switched on or off (the original used Windows' own NAT helper; this talks
/// to the router itself, so it works on every OS). Many routers allow it; when one does not, the host window names the three ports to forward by hand.
/// </summary>
public sealed class Upnp
{
    public static readonly IReadOnlyList<int> Ports = [1119, 8081, 8085];
    public const string Description = "WoW Forever Bots";

    private const int FindAttempts = 4;
    private readonly Func<CancellationToken, Task<IUpnpGateway?>> discover;

    /// <param name="discover">Finds the router; tests pass a fake. Null searches the local network (SSDP).</param>
    public Upnp(Func<CancellationToken, Task<IUpnpGateway?>>? discover = null) => this.discover = discover ?? DiscoverAsync;

    /// <summary>
    /// Maps the game ports to <paramref name="lan"/>. A port another PC already has is left alone; a port already mapped to this PC counts as done.
    /// Never throws for a router that refuses: the ports that did work are returned (none when there is no router or UPnP is off).
    /// </summary>
    public async Task<UpnpMapResult> MapAsync(string lan, CancellationToken cancel = default)
    {
        var done = new List<int>();
        var gateway = await FindAsync(cancel).ConfigureAwait(false);
        if (gateway == null)
            return new UpnpMapResult(done, null);
        string? external = null;
        foreach (var port in Ports)
        {
            try
            {
                var owner = await gateway.GetInternalClientAsync(port, cancel).ConfigureAwait(false);
                if (owner != null && owner != lan)
                    continue;
                if (owner == null)
                    await gateway.AddMappingAsync(port, lan, Description, cancel).ConfigureAwait(false);
                done.Add(port);
                external ??= await gateway.GetExternalAddressAsync(cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (e is UpnpException or HttpRequestException or IOException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
            {
            }
        }
        return new UpnpMapResult(done, external);
    }

    /// <summary>Removes the mappings of <paramref name="ports"/>; only the ones that point at <paramref name="lan"/> when it is given.</summary>
    public async Task UnmapAsync(string? lan, IEnumerable<int> ports, CancellationToken cancel = default)
    {
        var gateway = await FindAsync(cancel).ConfigureAwait(false);
        if (gateway == null)
            return;
        foreach (var port in ports)
        {
            try
            {
                var owner = await gateway.GetInternalClientAsync(port, cancel).ConfigureAwait(false);
                if (owner == null || (lan != null && owner != lan))
                    continue;
                await gateway.DeleteMappingAsync(port, cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (e is UpnpException or HttpRequestException or IOException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
            {
            }
        }
    }

    // the router answers the search a moment after it is sent: give it a few tries
    private async Task<IUpnpGateway?> FindAsync(CancellationToken cancel)
    {
        for (var i = 0; i < FindAttempts; i++)
        {
            try
            {
                if (await discover(cancel).ConfigureAwait(false) is { } gateway)
                    return gateway;
            }
            catch (Exception e) when (e is UpnpException or HttpRequestException or IOException or SocketException or System.Xml.XmlException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
            {
            }
        }
        return null;
    }

    // ---- discovery: SSDP, then the router's device description ---------------------------------------------------------------

    private static readonly string[] SearchTargets =
    [
        "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
        "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
    ];

    private static async Task<IUpnpGateway?> DiscoverAsync(CancellationToken cancel)
    {
        var location = await FindLocationAsync(cancel).ConfigureAwait(false);
        if (location == null)
            return null;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        var description = await http.GetStringAsync(location, cancel).ConfigureAwait(false);
        return ParseDescription(description, location) is { } service ? new SoapGateway(service.ControlUrl, service.ServiceType) : null;
    }

    private static async Task<Uri?> FindLocationAsync(CancellationToken cancel)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        var group = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
        try
        {
            foreach (var target in SearchTargets)
            {
                var request = Encoding.ASCII.GetBytes($"M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: {target}\r\n\r\n");
                await udp.SendAsync(request, group, cancel).ConfigureAwait(false);
            }
        }
        catch (SocketException)
        {
            return null;   // no network, or no multicast
        }

        using var window = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        window.CancelAfter(TimeSpan.FromMilliseconds(1200));
        while (true)
        {
            try
            {
                var answer = await udp.ReceiveAsync(window.Token).ConfigureAwait(false);
                if (ParseLocation(Encoding.ASCII.GetString(answer.Buffer)) is { } location)
                    return location;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return null;
            }
            catch (SocketException)
            {
                return null;
            }
        }
    }

    /// <summary>The LOCATION header of an SSDP answer, or null.</summary>
    internal static Uri? ParseLocation(string answer)
    {
        foreach (var line in answer.Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim().Equals("LOCATION", StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(line[(colon + 1)..].Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp)
                return uri;
        }
        return null;
    }

    internal sealed record GatewayService(Uri ControlUrl, string ServiceType);

    /// <summary>The router's WANIPConnection (or WANPPPConnection) service in its device description; null when it has none.</summary>
    internal static GatewayService? ParseDescription(string xml, Uri location)
    {
        var document = XDocument.Parse(xml);
        var baseUri = location;
        if (document.Descendants().FirstOrDefault(e => e.Name.LocalName == "URLBase")?.Value.Trim() is { Length: > 0 } declared
            && Uri.TryCreate(declared, UriKind.Absolute, out var parsed))
            baseUri = parsed;

        GatewayService? ppp = null;
        foreach (var service in document.Descendants().Where(e => e.Name.LocalName == "service"))
        {
            var type = service.Elements().FirstOrDefault(e => e.Name.LocalName == "serviceType")?.Value.Trim() ?? "";
            var control = service.Elements().FirstOrDefault(e => e.Name.LocalName == "controlURL")?.Value.Trim() ?? "";
            if (control.Length == 0 || !Uri.TryCreate(baseUri, control, out var url))
                continue;
            if (type.StartsWith("urn:schemas-upnp-org:service:WANIPConnection:", StringComparison.Ordinal))
                return new GatewayService(url, type);
            if (type.StartsWith("urn:schemas-upnp-org:service:WANPPPConnection:", StringComparison.Ordinal))
                ppp ??= new GatewayService(url, type);
        }
        return ppp;
    }

    // ---- SOAP -------------------------------------------------------------------------------------------------------------------

    internal static string BuildSoap(string serviceType, string action, params (string Name, string Value)[] arguments)
    {
        var body = new StringBuilder();
        foreach (var (name, value) in arguments)
            body.Append('<').Append(name).Append('>').Append(System.Security.SecurityElement.Escape(value)).Append("</").Append(name).Append('>');
        return "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">"
            + $"<s:Body><u:{action} xmlns:u=\"{serviceType}\">{body}</u:{action}></s:Body></s:Envelope>";
    }

    /// <summary>The text of the first element called <paramref name="name"/> in a SOAP answer, or null.</summary>
    internal static string? ReadValue(string xml, string name)
    {
        try
        {
            return XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>The UPnP error code of a SOAP fault, 0 when there is none.</summary>
    internal static int ReadErrorCode(string xml) => int.TryParse(ReadValue(xml, "errorCode"), out var code) ? code : 0;

    private sealed class SoapGateway(Uri control, string serviceType) : IUpnpGateway
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

        public async Task<string?> GetInternalClientAsync(int port, CancellationToken cancel)
        {
            try
            {
                var answer = await CallAsync("GetSpecificPortMappingEntry", cancel,
                    ("NewRemoteHost", ""), ("NewExternalPort", port.ToString()), ("NewProtocol", "TCP")).ConfigureAwait(false);
                return ReadValue(answer, "NewInternalClient") is { Length: > 0 } client ? client : null;
            }
            catch (UpnpException e) when (e.Code is 714 or 713)
            {
                return null;   // no such entry
            }
        }

        public async Task AddMappingAsync(int port, string internalClient, string description, CancellationToken cancel) =>
            await CallAsync("AddPortMapping", cancel,
                ("NewRemoteHost", ""), ("NewExternalPort", port.ToString()), ("NewProtocol", "TCP"), ("NewInternalPort", port.ToString()),
                ("NewInternalClient", internalClient), ("NewEnabled", "1"), ("NewPortMappingDescription", description), ("NewLeaseDuration", "0")).ConfigureAwait(false);

        public async Task DeleteMappingAsync(int port, CancellationToken cancel) =>
            await CallAsync("DeletePortMapping", cancel, ("NewRemoteHost", ""), ("NewExternalPort", port.ToString()), ("NewProtocol", "TCP")).ConfigureAwait(false);

        public async Task<string?> GetExternalAddressAsync(CancellationToken cancel)
        {
            try
            {
                return ReadValue(await CallAsync("GetExternalIPAddress", cancel).ConfigureAwait(false), "NewExternalIPAddress") is { Length: > 0 } address ? address : null;
            }
            catch (UpnpException)
            {
                return null;
            }
        }

        private async Task<string> CallAsync(string action, CancellationToken cancel, params (string Name, string Value)[] arguments)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, control)
            {
                Content = new StringContent(BuildSoap(serviceType, action, arguments), Encoding.UTF8),
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("text/xml") { CharSet = "utf-8" };
            request.Headers.TryAddWithoutValidation("SOAPACTION", $"\"{serviceType}#{action}\"");
            using var response = await Http.SendAsync(request, cancel).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new UpnpException($"{action}: HTTP {(int)response.StatusCode}", ReadErrorCode(text));
            return text;
        }
    }
}
