using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Game;

/// <summary>What <see cref="LoginCheck.Run"/> found: a Lang key (<see cref="LoginCheck.Dns"/> and the others) and, in detail, what was seen.</summary>
public sealed record LoginCheckResult(string Key, string Detail);

/// <summary>
/// Login self-test before Play (2026-11-13, glacier's zhCN 70888 client): the game logs in on the login port (1119), then fetches its
/// login page over HTTPS from the same server name on the login web port (LoginREST.Port, 8081 by default). When that fetch fails, the
/// game ends the login with ERROR_HTTP_FAILED (14003) or sits on "Connecting", with nothing that says why. This makes the same steps
/// the game makes and names the cause: the server name leads elsewhere (hosts, accelerator), the login web port does not answer
/// (another program on the port, bnetserver failed, firewall), the certificate is not trusted (the CA is missing: antivirus blocked the
/// install), or web requests go through a proxy (VPN, game accelerator). Read only: nothing is changed, nothing is sent beyond one TLS
/// handshake.
/// </summary>
public static partial class LoginCheck
{
    public const string Dns = "login.check.dns", Port = "login.check.port", Cert = "login.check.cert", Name = "login.check.name", Proxy = "login.check.proxy";

    /// <summary>The login web port of a server that is not this PC's own (its conf is not known).</summary>
    public const int DefaultRestPort = 8081;

    [GeneratedRegex(@"Could not resolve LoginREST\.\w*Address\s+([A-Za-z0-9.-]+)")]
    private static partial Regex UnresolvedPattern();

    /// <summary>
    /// The login server stops right at its start when the name it serves its login page under does not resolve on this PC (2026-11-13):
    /// Bnet.log ends with "Could not resolve LoginREST.ExternalAddress trinity.actual.battle.net", the world server waits at TC> and Login
    /// never turns green. The fix is the hosts line "127.0.0.1 trinity.actual.battle.net". Returns the name from the newest start in the
    /// log (<c>ServerSettings.LogFilePath(ServerRole.Login)</c>), or null. Read only (the log may be open in bnetserver).
    /// </summary>
    public static string? UnresolvedLoginName(string bnetLogPath)
    {
        try
        {
            if (!File.Exists(bnetLogPath))
                return null;
            string text;
            using (var fs = new FileStream(bnetLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long take = Math.Min(fs.Length, 256 * 1024);
                fs.Seek(-take, SeekOrigin.End);
                var bytes = new byte[take];
                fs.ReadExactly(bytes.AsSpan(0, (int)take));
                text = Encoding.UTF8.GetString(bytes);
            }
            int start = text.LastIndexOf("Using configuration file", StringComparison.Ordinal);
            if (start > 0)
                text = text[start..];
            var match = UnresolvedPattern().Match(text);
            return match.Success ? match.Groups[1].Value : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>
    /// Null when the login page answers with a certificate the game will trust and no proxy is in the way; else the cause.
    /// <paramref name="trust"/> is the store the game reads (the Linux system store, a Wine prefix, the Windows machine store): a chain
    /// the TLS stack of this process does not know is accepted when that store holds one of its certificates. Blocks for up to a few
    /// <paramref name="timeoutMs"/>: call it off the UI thread.
    /// </summary>
    /// <param name="relayed">The game reaches <paramref name="address"/> through the launcher's relay: the portal must point at this PC
    /// (127.0.0.1), and the login page is checked at <paramref name="address"/> itself.</param>
    public static LoginCheckResult? Run(string portal, string address, int port, int timeoutMs, ICertificateTrust? trust = null, bool relayed = false)
    {
        IPAddress[] want, got;
        try
        {
            want = System.Net.Dns.GetHostAddresses(address);
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            want = [];
        }
        try
        {
            got = System.Net.Dns.GetHostAddresses(portal);
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            return new LoginCheckResult(Dns, $"{portal} ({e.Message})");
        }
        IPAddress? target;
        if (relayed)
        {
            if (!got.Any(IPAddress.IsLoopback))
                return new LoginCheckResult(Dns, $"{portal} -> {(got.Length > 0 ? got[0].ToString() : "-")}, not 127.0.0.1");
            target = want.FirstOrDefault(w => w.AddressFamily == AddressFamily.InterNetwork) ?? want.FirstOrDefault();
            if (target is null)
                return new LoginCheckResult(Dns, $"{address} (-)");
        }
        else
        {
            target = got.FirstOrDefault(g => want.Any(w => g.Equals(w)));
            if (target is null)
                return new LoginCheckResult(Dns, $"{portal} -> {(got.Length > 0 ? got[0].ToString() : "-")}, not {address}");
        }

        var errors = SslPolicyErrors.None;
        var chain = new List<X509Certificate2>();
        try
        {
            using var client = new TcpClient(target.AddressFamily);
            if (!client.ConnectAsync(target, port).Wait(timeoutMs))
                return new LoginCheckResult(Port, $"{target}:{port}");
            client.SendTimeout = timeoutMs;
            client.ReceiveTimeout = timeoutMs;
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = portal,
                EnabledSslProtocols = SslProtocols.Tls12,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback = (_, certificate, remoteChain, policy) =>
                {
                    errors = policy;
                    if (remoteChain is not null)
                        foreach (var element in remoteChain.ChainElements)
                            chain.Add(new X509Certificate2(element.Certificate));
                    else if (certificate is not null)
                        chain.Add(new X509Certificate2(certificate));
                    return true;
                },
            };
            using var ssl = new SslStream(client.GetStream(), false);
            ssl.AuthenticateAsClient(options);
        }
        catch (Exception e) when (e is IOException or SocketException or AuthenticationException or AggregateException or InvalidOperationException)
        {
            return new LoginCheckResult(Port, $"{target}:{port} ({(e is AggregateException a ? a.GetBaseException().Message : e.Message)})");
        }
        if ((errors & SslPolicyErrors.RemoteCertificateChainErrors) != 0 && !(trust is not null && chain.Any(c => IsTrusted(trust, c))))
            return new LoginCheckResult(Cert, $"{portal}:{port}");
        if ((errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
            return new LoginCheckResult(Name, $"{portal}:{port}");

        // The game's web requests follow the Windows proxy setting; a VPN or game accelerator often sets one. A Wine game reads Wine's
        // own settings, not the environment variables a native proxy check would see, so only Windows asks.
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var uri = new Uri($"https://{portal}:{port}/bnetserver/login/");
                var proxy = HttpClient.DefaultProxy;
                if (!proxy.IsBypassed(uri) && proxy.GetProxy(uri) is { } via && !string.Equals(via.Authority, uri.Authority, StringComparison.OrdinalIgnoreCase))
                    return new LoginCheckResult(Proxy, via.Authority);
            }
            catch (Exception e) when (e is UriFormatException or InvalidOperationException or NotSupportedException)
            {
            }
        }
        return null;
    }

    public static Task<LoginCheckResult?> RunAsync(string portal, string address, int port, int timeoutMs, ICertificateTrust? trust = null, bool relayed = false) =>
        Task.Run(() => Run(portal, address, port, timeoutMs, trust, relayed));

    private static bool IsTrusted(ICertificateTrust trust, X509Certificate2 certificate)
    {
        try
        {
            return trust.IsTrusted(CertificateInspector.PemFromDer(certificate.RawData));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }
}
