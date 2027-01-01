using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace WowForeverLauncher.Core.Bots;

/// <summary>Progress of a model pull, summed over the layers Ollama reports.</summary>
/// <param name="Fraction">0..1; null while Ollama has not named a size yet.</param>
/// <param name="Verifying">The layers are in; Ollama is checking and writing them.</param>
public sealed record PullProgress(long Completed, long Total, double? Fraction, bool Verifying);

/// <summary>Ollama refused the model (unknown name, too new for this Ollama) or the stream ended without success.</summary>
public sealed class OllamaPullException(string model, string reason) : Exception($"The model {model} could not be downloaded: {reason}.")
{
    public string Reason { get; } = reason;
}

/// <summary>The models an Ollama runs now (<c>/api/ps</c>), with the bytes of them in the graphics card's memory and in all.</summary>
public sealed record OllamaLoaded(IReadOnlyList<string> Names, long OnCardBytes, long TotalBytes);

/// <summary>Talks to a local Ollama's HTTP API. The <see cref="HttpClient"/> comes from the caller so tests can hand in a fake handler.</summary>
public sealed class OllamaClient(HttpClient http)
{
    public const string DefaultAddress = "http://127.0.0.1:11434";

    /// <summary>A client for the default address; a no-proxy handler unless one is given, because the API is on this PC.</summary>
    public static OllamaClient Create(HttpMessageHandler? handler = null, string address = DefaultAddress)
        => new(new HttpClient(handler ?? new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri(address), Timeout = Timeout.InfiniteTimeSpan });

    /// <summary>The address this client talks to.</summary>
    public Uri? Address => http.BaseAddress;

    public Task<bool> IsAnsweringAsync(CancellationToken cancel = default) => IsAnsweringAsync(TimeSpan.FromMilliseconds(1500), cancel);

    public async Task<bool> IsAnsweringAsync(TimeSpan limit, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(limit);
        try
        {
            using var response = await http.GetAsync("/api/version", timeout.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Ollama's version ("0.12.3"; "?" when it does not say), null when nothing answers there.</summary>
    public async Task<string?> VersionAsync(TimeSpan limit, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(limit);
        try
        {
            using var response = await http.GetAsync("/api/version", timeout.Token);
            if (!response.IsSuccessStatusCode)
                return null;
            try
            {
                using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
                return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("version", out var version) && version.ToString() is { Length: > 0 } text
                    ? text
                    : "?";
            }
            catch (JsonException)
            {
                return "?";
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<string>> ModelsAsync(CancellationToken cancel = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var response = await http.GetAsync("/api/tags", timeout.Token);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
        var names = new List<string>();
        if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            foreach (var model in models.EnumerateArray())
                if (model.TryGetProperty("name", out var name) && name.GetString() is { } text)
                    names.Add(text);
        return names;
    }

    /// <summary>
    /// The models Ollama has loaded now (<c>/api/ps</c>), with how much of them sits in the graphics card's memory: what the AI BOTS tab
    /// shows of another PC's Ollama.
    /// </summary>
    public async Task<OllamaLoaded> LoadedAsync(CancellationToken cancel = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var response = await http.GetAsync("/api/ps", timeout.Token);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
        var names = new List<string>();
        long onCard = 0, all = 0;
        if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            foreach (var model in models.EnumerateArray())
            {
                if (model.TryGetProperty("name", out var name) && name.GetString() is { } text)
                    names.Add(text);
                if (model.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes))
                    all += bytes;
                if (model.TryGetProperty("size_vram", out var vram) && vram.TryGetInt64(out var onCardBytes))
                    onCard += onCardBytes;
            }
        return new OllamaLoaded(names, onCard, all);
    }

    public static bool Has(IEnumerable<string> models, string model) => models.Any(m => string.Equals(m, model, StringComparison.OrdinalIgnoreCase));

    /// <exception cref="OllamaPullException">Ollama reported an error.</exception>
    /// <exception cref="HttpRequestException">The connection failed or broke; the pull can be tried again.</exception>
    public async Task PullAsync(string model, Action<PullProgress> report, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/pull")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { model, stream = true }), Encoding.UTF8, "application/json"),
        };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!response.IsSuccessStatusCode)
            throw await FailureAsync(model, response, cancel);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel), Encoding.UTF8);

        var layers = new Dictionary<string, (long Done, long Total)>();
        var succeeded = false;
        while (await reader.ReadLineAsync(cancel) is { } line)
        {
            if (line.AsSpan().Trim().IsEmpty)
                continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                continue;
            if (root.TryGetProperty("error", out var error))
                throw new OllamaPullException(model, error.ToString());
            var status = root.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
            if (status == "success")
                succeeded = true;
            if (root.TryGetProperty("digest", out var digest) && root.TryGetProperty("total", out var total) && total.TryGetInt64(out var totalBytes))
            {
                var done = root.TryGetProperty("completed", out var c) && c.TryGetInt64(out var d) ? d : 0;
                layers[digest.ToString()] = (done, totalBytes);
                long sumDone = layers.Values.Sum(l => l.Done), sumTotal = layers.Values.Sum(l => l.Total);
                if (sumTotal > 0)
                    report(new PullProgress(sumDone, sumTotal, (double)sumDone / sumTotal, false));
            }
            else if (status.StartsWith("verifying", StringComparison.Ordinal) || status.StartsWith("writing", StringComparison.Ordinal))
            {
                long sumDone = layers.Values.Sum(l => l.Done), sumTotal = layers.Values.Sum(l => l.Total);
                report(new PullProgress(sumDone, sumTotal, null, true));
            }
        }
        if (!succeeded)
            throw new OllamaPullException(model, "-");
    }

    public async Task DeleteAsync(string model, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/delete") { Content = JsonContent.Create(new { model }) };
        using var response = await http.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// A pull Ollama answered with an error status (an unknown model, one that needs a newer Ollama: 4xx with <c>{"error":"..."}</c>):
    /// Ollama's own words, so the retry rule can tell a model it does not know from a broken connection. Without such a body the plain status error.
    /// </summary>
    private static async Task<Exception> FailureAsync(string model, HttpResponseMessage response, CancellationToken cancel)
    {
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error) && error.ToString() is { Length: > 0 } text)
                return new OllamaPullException(model, text);
        }
        catch (JsonException)
        {
        }
        return new HttpRequestException($"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}).", null, response.StatusCode);
    }
}
