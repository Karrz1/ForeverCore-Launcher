using System.Net.Http.Headers;

namespace WowForeverLauncher.Core.Bots;

public enum ServiceCheckStatus
{
    /// <summary>It answered (some services have no model list, so any status but a refused key counts).</summary>
    Answers,
    /// <summary>HTTP 401 or 403.</summary>
    KeyRefused,
    /// <summary>Nothing answered: refused, no such host, timed out.</summary>
    NoAnswer,
}

/// <param name="Code">The HTTP status (0 when nothing answered).</param>
/// <param name="Why">What went wrong when nothing answered.</param>
public sealed record ServiceCheckResult(ServiceCheckStatus Status, int Code, string Why = "");

/// <summary>
/// Asks the player's own AI service for its model list once (<c>GET {address}/models</c>, 10 s): no answer at all, or the key refused (401,
/// 403), stops the turn-on. The <see cref="HttpClient"/> comes from the caller so tests can hand in a fake handler.
/// </summary>
public sealed class AiServiceCheck(HttpClient http)
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>A client with the system's proxy settings (the service may be online) and no timeout of its own.</summary>
    public static AiServiceCheck Create(HttpMessageHandler? handler = null)
        => new(new HttpClient(handler ?? new SocketsHttpHandler()) { Timeout = Timeout.InfiniteTimeSpan });

    public static Uri ModelsUrl(string address) => new(address.TrimEnd('/') + "/models");

    public async Task<ServiceCheckResult> CheckAsync(string address, string key, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(Limit);
        using var request = new HttpRequestMessage(HttpMethod.Get, ModelsUrl(address));
        if (key.Length > 0)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var code = (int)response.StatusCode;
            return code is 401 or 403 ? new ServiceCheckResult(ServiceCheckStatus.KeyRefused, code) : new ServiceCheckResult(ServiceCheckStatus.Answers, code);
        }
        catch (HttpRequestException e)
        {
            return new ServiceCheckResult(ServiceCheckStatus.NoAnswer, 0, e.Message);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new ServiceCheckResult(ServiceCheckStatus.NoAnswer, 0, $"no answer in {(int)Limit.TotalSeconds} s");
        }
    }
}
