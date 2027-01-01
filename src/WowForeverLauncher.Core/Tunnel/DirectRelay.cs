using System.Net;
using System.Net.Sockets;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// A friend's server on another PC reached directly (home network, Radmin VPN, ZeroTier, an address on the internet): the portal name
/// points at 127.0.0.1 and this relays the game ports from there to the server. The 70938 client only loads the key table the launcher
/// writes to when the portal is this PC; pointed straight at another PC's address it closes the connection at once (error 1016).
/// Found and described by assistof (GitHub issue #11), who used Windows' portproxy for it; this does the same inside the launcher, with
/// no administrator rights and nothing left behind on the PC. One instance relays to one server at a time.
/// <para>
/// It listens on 127.0.0.1, or on 127.0.0.2 when this PC's own server holds the game ports on 127.0.0.1, so a server on the home
/// network can be played while this PC's own server runs, and the portal name then points at 127.0.0.2 (a player, 21 Nov 2026: a
/// realm on this PC and one on a homelab box, with one launcher). macOS has only 127.0.0.1 unless the player adds more.
/// </para>
/// </summary>
public sealed class DirectRelay : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    private readonly object gate = new();
    private List<TcpListener> listeners = [];
    private CancellationTokenSource? running;
    private string? runningFor;
    private IPAddress? listeningOn;

    /// <summary>The addresses of this PC the relay may listen on, in order: 127.0.0.1, then (not on macOS) 127.0.0.2.</summary>
    public static IReadOnlyList<IPAddress> ListenChoices { get; } =
        OperatingSystem.IsMacOS() ? [IPAddress.Loopback] : [IPAddress.Loopback, IPAddress.Parse("127.0.0.2")];

    /// <summary>
    /// Relays <paramref name="ports"/> on 127.0.0.1 (or 127.0.0.2, see <see cref="ListenChoices"/>) to the same ports of
    /// <paramref name="address"/> (an IPv4 address), and returns the address it listens on: the one the portal name must point at.
    /// Throws <see cref="PortBusyException"/> for 127.0.0.1 when a port is taken on every choice (this PC's own server, usually).
    /// </summary>
    public IPAddress Start(string address, IReadOnlyList<int> ports) => Start(address, ports, ListenChoices);

    public IPAddress Start(string address, IReadOnlyList<int> ports, IReadOnlyList<IPAddress> listenOn)
    {
        var target = IPAddress.Parse(address);
        var key = $"{address}:{string.Join(',', ports)}";
        lock (gate)
        {
            if (runningFor == key && listeningOn is not null)
                return listeningOn;
            StopLocked();
            PortBusyException? first = null;
            foreach (var local in listenOn)
            {
                try
                {
                    listeners = Bind(local, ports);
                }
                catch (PortBusyException e)
                {
                    first ??= e;
                    continue;
                }
                runningFor = key;
                listeningOn = local;
                running = new CancellationTokenSource();
                foreach (var listener in listeners)
                    _ = AcceptLoopAsync(listener, target, running.Token);
                return local;
            }
            if (first is not null)
                throw first;
            throw new ArgumentException("No address to listen on.", nameof(listenOn));
        }
    }

    /// <summary>The address the relay listens on while it runs, else null.</summary>
    public IPAddress? ListeningOn
    {
        get
        {
            lock (gate)
                return listeningOn;
        }
    }

    // all the ports on one address, or none (a port taken lets go of the ones already bound)
    private static List<TcpListener> Bind(IPAddress local, IReadOnlyList<int> ports)
    {
        var bound = new List<TcpListener>();
        try
        {
            foreach (var port in ports.Distinct())
            {
                var listener = new TcpListener(local, port);
                if (OperatingSystem.IsWindows())
                    listener.ExclusiveAddressUse = true;
                try
                {
                    listener.Start();
                }
                catch (SocketException e)
                {
                    // AddressNotAvailable: 127.0.0.2 on a system that has only 127.0.0.1; the port is not free there either way
                    var denied = e.SocketErrorCode == SocketError.AccessDenied;
                    throw new PortBusyException(port, denied);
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
        return bound;
    }

    public bool IsRunning
    {
        get
        {
            lock (gate)
                return runningFor is not null;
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
        listeningOn = null;
    }

    private static async Task AcceptLoopAsync(TcpListener listener, IPAddress target, CancellationToken cancel)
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
            _ = RelayAsync(client, new IPEndPoint(target, port), cancel);
        }
    }

    private static async Task RelayAsync(TcpClient client, IPEndPoint target, CancellationToken cancel)
    {
        using (client)
        using (var remote = new TcpClient(target.AddressFamily))
        {
            try
            {
                client.NoDelay = remote.NoDelay = true;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(ConnectTimeout);
                await remote.ConnectAsync(target, timeout.Token).ConfigureAwait(false);
                await StreamPump.RunAsync(client.GetStream(), remote.GetStream(), cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
            }
        }
    }
}
