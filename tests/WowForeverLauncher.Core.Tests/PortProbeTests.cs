using System.Net;
using System.Net.Sockets;
using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tests;

public class PortProbeTests
{
    [Fact]
    public async Task MeasureReturnsMillisecondsForAnOpenPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var ms = await PortProbe.MeasureAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, TimeSpan.FromSeconds(2));
        Assert.InRange(ms, 0, 2000);
    }

    [Fact]
    public async Task MeasureReturnsMinusOneForAClosedPort()
    {
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        Assert.Equal(-1, await PortProbe.MeasureAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task AFiredCancellationThrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PortProbe.MeasureAsync("127.0.0.1", 9, TimeSpan.FromSeconds(1), cts.Token));
    }
}
