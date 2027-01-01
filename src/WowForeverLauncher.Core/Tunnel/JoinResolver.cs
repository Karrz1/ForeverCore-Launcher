using System.Security.Authentication;
using System.Security.Cryptography;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tunnel;

public enum JoinRoute { Direct, Lan, Vpn, Tunnel }

/// <summary>The way to reach the host that worked, with the host's certificate authority as it checked out against the code.</summary>
public sealed record JoinResolution(JoinRoute Route, string Address, string? Tunnel, string? Token, ServerCa? Ca = null);

public sealed class JoinException(string message) : Exception(message);

/// <summary>Network operations a join needs; replaced in tests.</summary>
public interface IJoinNetwork
{
    Task<bool> IsOpenAsync(string host, int port, TimeSpan timeout, CancellationToken cancel);
    Task<TunnelPing?> PingTunnelAsync(TunnelEndpoint endpoint, string token, TimeSpan timeout, CancellationToken cancel);
}

public sealed class SystemJoinNetwork : IJoinNetwork
{
    public Task<bool> IsOpenAsync(string host, int port, TimeSpan timeout, CancellationToken cancel) =>
        PortProbe.IsOpenAsync(host, port, timeout, cancel);

    public async Task<TunnelPing?> PingTunnelAsync(TunnelEndpoint endpoint, string token, TimeSpan timeout, CancellationToken cancel)
    {
        try
        {
            return await endpoint.PingAsync(token, timeout, cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or AuthenticationException)
        {
            return null;
        }
    }
}

/// <summary>
/// The host's certificate authority as the host's login port sends it, checked against the join code (the original's FetchChain + PickCa):
/// the CA whose hash starts with the code's bytes, limited to names under actual.battle.net, signer of the server certificate. Throws with the reason.
/// </summary>
public interface IJoinCertificates
{
    Task<ServerCa> FetchAsync(string address, JoinCode code, TimeSpan timeout, CancellationToken cancel);

    /// <summary>The same through the host's tunnel (a WebSocket to its login port).</summary>
    Task<ServerCa> FetchThroughTunnelAsync(TunnelEndpoint endpoint, string token, JoinCode code, TimeSpan timeout, CancellationToken cancel);
}

public sealed class SystemJoinCertificates : IJoinCertificates
{
    public async Task<ServerCa> FetchAsync(string address, JoinCode code, TimeSpan timeout, CancellationToken cancel)
    {
        var chain = await ServerCertificateProbe.FetchChainAsync(address, 1119, CertificateGenerator.DefaultPortal, timeout, cancel).ConfigureAwait(false);
        return ServerCertificateProbe.PickCa(chain, code.CaHash);
    }

    public async Task<ServerCa> FetchThroughTunnelAsync(TunnelEndpoint endpoint, string token, JoinCode code, TimeSpan timeout, CancellationToken cancel)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout);
        try
        {
            await using var socket = await endpoint.ConnectAsync(token, 1119, timeout, deadline.Token).ConfigureAwait(false);
            var chain = await ServerCertificateProbe.ReadChainAsync(socket, CertificateGenerator.DefaultPortal, deadline.Token).ConfigureAwait(false);
            return ServerCertificateProbe.PickCa(chain, code.CaHash);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("no answer");
        }
    }
}

/// <summary>
/// Finds out which of the ways a join code offers actually works: LAN, public address, tunnel, VPN, in that order
/// (a tunnel-only code goes straight to the tunnel). A way counts only when the host's certificate matches the code.
/// </summary>
public sealed class JoinResolver(IJoinNetwork? network = null, IJoinCertificates? certificates = null)
{
    private const int LoginPort = 1119;
    private static readonly int[] OtherPorts = [8081, 8085];
    private static readonly TimeSpan CertificateTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan TunnelCertificateTimeout = TimeSpan.FromSeconds(10);

    private readonly IJoinNetwork network = network ?? new SystemJoinNetwork();
    private readonly IJoinCertificates certificates = certificates ?? new SystemJoinCertificates();

    public int TunnelPingAttempts { get; init; } = 4;
    public TimeSpan TunnelRetryDelay { get; init; } = TimeSpan.FromSeconds(3);

    private static string T(string key, params object[] args) => Localizer.Current.T(key, args);

    private static bool IsCertificateProblem(Exception e) =>
        e is IOException or System.Net.Sockets.SocketException or AuthenticationException or InvalidOperationException or CryptographicException;

    public async Task<JoinResolution> ResolveAsync(JoinCode code, IProgress<string>? progress, CancellationToken cancel)
    {
        if (code.Tunnel != null && !code.AllWays)
            return await ResolveTunnelAsync(code, progress, cancel).ConfigureAwait(false);

        var name = code.Name.Length > 0 ? code.Name : code.Address!;
        progress?.Report(T("join.step.find", name));
        string? lastError = null;
        ServerCa? ca = null;

        // true when this address answers on the login port with the host's certificate and on the web login and world ports
        async Task<bool> TryAsync(string address)
        {
            var timeout = TimeSpan.FromMilliseconds(address == code.Lan ? 700 : address == code.Vpn ? 2500 : 4000);
            if (!await network.IsOpenAsync(address, LoginPort, timeout, cancel).ConfigureAwait(false))
            {
                lastError = T("join.err.noanswer", name, address);
                return false;
            }
            try
            {
                ca = await certificates.FetchAsync(address, code, CertificateTimeout, cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (IsCertificateProblem(e) || (e is OperationCanceledException && !cancel.IsCancellationRequested))
            {
                lastError = T("join.err.cert", e.Message);
                ca = null;
                return false;
            }
            progress?.Report(T("join.step.ports"));
            var missing = new List<int>();
            foreach (var port in OtherPorts)
            {
                if (!await network.IsOpenAsync(address, port, TimeSpan.FromSeconds(3), cancel).ConfigureAwait(false))
                    missing.Add(port);
            }
            progress?.Report(T("join.step.find", name));
            if (missing.Count == 0)
                return true;
            lastError = T("join.err.ports", string.Join(", ", missing));
            ca = null;
            return false;
        }

        JoinResolution Found(string address)
        {
            var route = address == code.Lan ? JoinRoute.Lan : address == code.Vpn ? JoinRoute.Vpn : JoinRoute.Direct;
            return new JoinResolution(route, address, null, null, ca);
        }

        if (code.Lan != null && await TryAsync(code.Lan).ConfigureAwait(false))
            return Found(code.Lan);
        if (await TryAsync(code.Address!).ConfigureAwait(false))
            return Found(code.Address!);

        if (code.AllWays && code.Tunnel != null)
        {
            try
            {
                return await ResolveTunnelAsync(code, progress, cancel).ConfigureAwait(false);
            }
            catch (JoinException e)
            {
                lastError = e.Message;
                if (code.Vpn == null)
                    throw new JoinException(T("join.err.allways", name, e.Message));
            }
        }

        if (code.Vpn != null && await TryAsync(code.Vpn).ConfigureAwait(false))
            return Found(code.Vpn);

        if (code.AllWays)
            throw new JoinException(T("join.err.allways", name, lastError ?? T("join.err.noanswer", name, code.Address!)));
        throw new JoinException(lastError ?? T("join.err.noanswer", name, code.Address!));
    }

    // a tunnel code: the host's own report through the tunnel says which game ports answer, and its certificates come through it
    private async Task<JoinResolution> ResolveTunnelAsync(JoinCode code, IProgress<string>? progress, CancellationToken cancel)
    {
        var name = code.Name.Length > 0 ? code.Name : code.Tunnel!;
        progress?.Report(T("join.step.find", name));
        var endpoint = TunnelEndpoint.ForLabel(code.Tunnel!);

        // a brand-new tunnel name can take a few seconds to be known everywhere
        TunnelPing? ping = null;
        for (var attempt = 0; attempt < TunnelPingAttempts && ping == null; attempt++)
        {
            if (attempt > 0)
                await Task.Delay(TunnelRetryDelay, cancel).ConfigureAwait(false);
            ping = await network.PingTunnelAsync(endpoint, code.Token!, TimeSpan.FromSeconds(8), cancel).ConfigureAwait(false);
        }
        if (ping == null)
            throw new JoinException(T("tunnel.err.noanswer", name));

        var missing = TunnelBridge.GamePorts.Where(p => !ping.Ports.TryGetValue(p, out var open) || !open).ToList();
        if (missing.Count == TunnelBridge.GamePorts.Count)
            throw new JoinException(T("tunnel.err.serveroff", name));
        if (missing.Count > 0)
            throw new JoinException(T("tunnel.err.ports", name, string.Join(", ", missing)));

        ServerCa ca;
        try
        {
            ca = await certificates.FetchThroughTunnelAsync(endpoint, code.Token!, code, TunnelCertificateTimeout, cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (IsCertificateProblem(e) || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new JoinException(T("join.err.cert", e.Message));
        }
        return new JoinResolution(JoinRoute.Tunnel, endpoint.Host, code.Tunnel, code.Token, ca);
    }
}
