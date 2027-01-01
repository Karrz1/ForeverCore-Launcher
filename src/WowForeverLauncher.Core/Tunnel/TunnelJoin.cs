using System.Net;
using System.Net.Sockets;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// Joiner side of a tunnel: listens on the local game ports (the game client connects to 127.0.0.1) and relays each
/// connection through the friend's tunnel. One instance serves one tunnel at a time.
/// </summary>
public sealed class TunnelJoin : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(5);

    private readonly object gate = new();
    private readonly Dictionary<string, Probe> probes = [];
    private readonly IReadOnlyList<int> ports;
    private List<TcpListener> listeners = [];
    private CancellationTokenSource? running;
    private string? runningFor;

    private sealed class Probe
    {
        public DateTime At = DateTime.MinValue;
        public TunnelPing? Result;
        public bool Asking;
    }

    public TunnelJoin(IReadOnlyList<int>? listenPorts = null) => ports = listenPorts ?? TunnelBridge.GamePorts;

    private static string Key(TunnelEndpoint endpoint, string token) => $"{endpoint.Host}:{endpoint.Port}/{token}";

    public bool IsRunningFor(TunnelEndpoint endpoint, string token)
    {
        lock (gate)
            return runningFor == Key(endpoint, token);
    }

    /// <summary>Binds the local ports and starts relaying. Throws <see cref="PortBusyException"/> when a port is taken.</summary>
    public void Start(TunnelEndpoint endpoint, string token)
    {
        var key = Key(endpoint, token);
        lock (gate)
        {
            if (runningFor == key)
                return;
            StopLocked();

            var bound = new List<TcpListener>();
            try
            {
                foreach (var port in ports)
                {
                    var listener = new TcpListener(IPAddress.Loopback, port);
                    if (OperatingSystem.IsWindows())
                        listener.ExclusiveAddressUse = true;
                    try
                    {
                        listener.Start();
                    }
                    catch (SocketException e)
                    {
                        var denied = e.SocketErrorCode == SocketError.AccessDenied;
                        throw new PortBusyException(port, denied, denied ? null : OwnerOf(port));
                    }
                    bound.Add(listener);
                }
            }
            catch
            {
                foreach (var listener in bound)
                    listener.Stop();
                throw;
            }

            listeners = bound;
            runningFor = key;
            running = new CancellationTokenSource();
            foreach (var listener in bound)
                _ = AcceptLoopAsync(listener, endpoint, token, running.Token);
        }
    }

    // the program that listens on the port, when it can be told (the original's PortOwner: netstat there, /proc on Linux, lsof on macOS)
    private static string? OwnerOf(int port)
    {
        if (OperatingSystem.IsMacOS())
            return MacPortOwner.Find(port, new WowForeverLauncher.Core.Bots.SystemProcessRunner());
        try
        {
            return WowForeverLauncher.Core.Server.PortInspectors.Create().Inspect(port).OwnerName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    public void Stop()
    {
        lock (gate)
            StopLocked();
    }

    public void Dispose() => Stop();

    private void StopLocked()
    {
        running?.Cancel();
        running?.Dispose();
        running = null;
        foreach (var listener in listeners)
            listener.Stop();
        listeners = [];
        runningFor = null;
    }

    private static async Task AcceptLoopAsync(TcpListener listener, TunnelEndpoint endpoint, string token, CancellationToken cancel)
    {
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        while (!cancel.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
            {
                return;
            }
            _ = RelayAsync(client, endpoint, token, port, cancel);
        }
    }

    private static async Task RelayAsync(TcpClient client, TunnelEndpoint endpoint, string token, int port, CancellationToken cancel)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                await using var remote = await endpoint.ConnectAsync(token, port, ConnectTimeout, cancel).ConfigureAwait(false);
                await StreamPump.RunAsync(client.GetStream(), remote, cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
            {
            }
        }
    }

    /// <summary>
    /// Last known state of a tunnel (null until the first probe answers). Calling it refreshes the probe in the
    /// background at most every five seconds, so it is cheap to call from a UI timer.
    /// </summary>
    public TunnelPing? Status(TunnelEndpoint endpoint, string token)
    {
        var key = Key(endpoint, token);
        Probe probe;
        lock (probes)
        {
            if (!probes.TryGetValue(key, out probe!))
                probes[key] = probe = new Probe();
            if (probe.Asking || DateTime.UtcNow - probe.At <= ProbeInterval)
                return probe.Result;
            probe.Asking = true;
        }

        _ = Task.Run(async () =>
        {
            TunnelPing? ping = null;
            try
            {
                ping = await endpoint.PingAsync(token, PingTimeout).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
            {
            }
            lock (probes)
            {
                probe.Result = ping;
                probe.At = DateTime.UtcNow;
                probe.Asking = false;
            }
        });
        lock (probes)
            return probe.Result;
    }
}
