using System.Net;
using System.Net.Sockets;
using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tests.Net;

public class LoginPortProbeTests
{
    private static readonly TimeSpan Connect = TimeSpan.FromSeconds(2), Handshake = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task AnAnsweringPortCountsAsUpEvenWhenItIsNotTls()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accepted = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await Task.Delay(600);   // never answers the handshake
        });
        var ms = await LoginPortProbe.MeasureAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, Connect, Handshake);
        Assert.InRange(ms, 0, 2000);
        await accepted;
    }

    [Fact]
    public async Task AClosedPortIsMinusOne()
    {
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        Assert.Equal(-1, await LoginPortProbe.MeasureAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(500), Handshake));
        Assert.False(await LoginPortProbe.IsOpenAsync("127.0.0.1", port));
    }

    [Fact]
    public async Task APortThatClosesAtOnceStillCountsAsUp()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(async () => (await listener.AcceptTcpClientAsync()).Dispose());
        Assert.True(await LoginPortProbe.MeasureAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, Connect, Handshake) >= 0);
    }
}
