using System.Net;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Net;

/// <summary>Asks public "what is my IP" services for this PC's internet address (needed to hand friends an address to join).</summary>
public sealed partial class PublicIpLookup : IDisposable
{
    public static readonly IReadOnlyList<string> DefaultServices = ["https://api.ipify.org", "https://checkip.amazonaws.com"];

    private readonly HttpClient _http;
    private readonly IReadOnlyList<string> _services;
    private readonly TimeSpan _timeout;

    /// <param name="handler">Message handler to send requests with; tests pass a fake. Null uses the default one.</param>
    public PublicIpLookup(HttpMessageHandler? handler = null, IReadOnlyList<string>? services = null, TimeSpan? timeoutPerService = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("wow-forever-launcher");
        _services = services ?? DefaultServices;
        _timeout = timeoutPerService ?? TimeSpan.FromSeconds(8);
    }

    /// <summary>The first dotted IPv4 answer of the services, tried in order; null when none answers in time with one.</summary>
    public async Task<string?> LookupAsync(CancellationToken cancel = default)
    {
        foreach (var service in _services)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(_timeout);
            try
            {
                var text = (await _http.GetStringAsync(service, timeout.Token)).Trim();
                if (IsDottedIpv4(text))
                    return text;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException)
            {
                cancel.ThrowIfCancellationRequested();
            }
        }
        return null;
    }

    public static bool IsDottedIpv4(string text) => DottedQuad().IsMatch(text) && IPAddress.TryParse(text, out _);

    public void Dispose() => _http.Dispose();

    [GeneratedRegex(@"^\d{1,3}(\.\d{1,3}){3}$")]
    private static partial Regex DottedQuad();
}
