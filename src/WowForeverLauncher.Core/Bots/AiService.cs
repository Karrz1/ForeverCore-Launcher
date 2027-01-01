using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// Who answers for the bots (0.1.37): this PC's Ollama (the default), another PC's Ollama, the player's own AI service (any OpenAI-style
/// address, its model and key) or the player's own program on the bridge. The names are what <c>ai-bots.txt</c> keeps.
/// </summary>
public static partial class AiService
{
    public const string Ollama = "ollama";
    public const string Remote = "remote";
    public const string Api = "api";
    public const string Program = "program";

    /// <summary>In the order the AI service window lists them.</summary>
    public static readonly IReadOnlyList<string> All = [Ollama, Remote, Api, Program];

    public const int OllamaPort = 11434;

    /// <summary>The service runs an Ollama (this PC's or another PC's): the tiers and the Model list apply.</summary>
    public static bool IsOllamaKind(string service) => service is Ollama or Remote;

    /// <summary>An http(s) address without spaces, quotes or # (api.txt reads # as a comment).</summary>
    public static bool ValidUrl(string? url)
        => url is { Length: > 0 and <= 300 } && NoSpaceQuoteOrHash().IsMatch(url)
           && Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme is "http" or "https";

    /// <summary>A service's model name is its own business (gpt-4o-mini, meta-llama/llama-3.1-8b-instruct:free, a path in LM Studio).</summary>
    public static bool ValidApiModel(string? model) => model is { Length: > 0 and <= 120 } && NoSpaceQuoteOrHash().IsMatch(model);

    /// <summary>Empty is fine (a service on the home network often has none).</summary>
    public static bool ValidKey(string? key) => key is { Length: <= 400 } && OptionalNoSpaceQuoteOrHash().IsMatch(key);

    /// <summary>
    /// Another PC's Ollama as typed ("192.168.1.20", "pc2:11434", "http://pc2:11434/v1") to "http://192.168.1.20:11434"; "" when it is not
    /// an address. Ollama's own port when none is given; its OpenAI path (/v1) is ours to add.
    /// </summary>
    public static string NormalizeRemote(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length is 0 or > 200 || !NoSpaceQuoteOrHash().IsMatch(t))
            return "";
        if (!HasScheme().IsMatch(t))
            t = "http://" + t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            return "";
        if (u.Host.Length == 0 || u.UserInfo.Length > 0 || u.Query.Length > 0)
            return "";
        var path = u.AbsolutePath.TrimEnd('/');
        if (path.Length > 0 && !string.Equals(path, "/v1", StringComparison.OrdinalIgnoreCase))
            return "";
        var port = PortGiven().IsMatch(t) ? u.Port : OllamaPort;
        var host = u.HostNameType == UriHostNameType.IPv6 ? "[" + u.DnsSafeHost + "]" : u.Host;
        return $"{u.Scheme}://{host}:{port}";
    }

    /// <summary>The host of a normalized address, without brackets around an IPv6 one ("" when it is not an address).</summary>
    public static string RemoteHost(string remoteUrl) => Uri.TryCreate(remoteUrl, UriKind.Absolute, out var u) ? u.DnsSafeHost : "";

    public static int RemotePort(string remoteUrl) => Uri.TryCreate(remoteUrl, UriKind.Absolute, out var u) ? u.Port : OllamaPort;

    /// <summary>What the bridge program is given as <c>--url</c> for another PC's Ollama: its OpenAI-style path.</summary>
    public static string ApiBaseUrl(string remoteUrl) => remoteUrl.TrimEnd('/') + "/v1";

    [GeneratedRegex(@"^[^\s#""]+$")]
    private static partial Regex NoSpaceQuoteOrHash();

    [GeneratedRegex(@"^[^\s#""]*$")]
    private static partial Regex OptionalNoSpaceQuoteOrHash();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.-]*://")]
    private static partial Regex HasScheme();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.-]*://(\[[^\]]+\]|[^/:]+):\d+")]
    private static partial Regex PortGiven();
}
