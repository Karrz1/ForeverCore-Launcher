namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// The AI service as picked in the tab and not saved yet: the tab's Turn on button checks it and saves it, as it does a tier.
/// </summary>
/// <param name="KeyChanged">The player typed another key in the AI service window; false: the key in api.txt is kept as it is.</param>
/// <param name="PullAll">Also download every tier's model onto the other PC at the next turn-on.</param>
public sealed record AiServicePick(
    string Service = AiService.Ollama, string ApiUrl = "", string ApiModel = "", bool KeyChanged = false, string RemoteUrl = "", bool PullAll = false)
{
    /// <summary>The saved choice's service, nothing changed yet.</summary>
    public static AiServicePick Of(AiChoice saved) => new(saved.Service, saved.ApiUrl, saved.ApiModel, false, saved.RemoteUrl);

    public bool IsOllamaKind => AiService.IsOllamaKind(Service);

    /// <summary>Everything the service needs is filled in (<paramref name="model"/> is the one in the tab's Model box).</summary>
    public bool IsReady(string model) => Service switch
    {
        AiService.Ollama => AiTiers.ValidModel(model),
        AiService.Remote => AiTiers.ValidModel(model) && RemoteUrl.Length > 0 && AiService.NormalizeRemote(RemoteUrl) == RemoteUrl,
        AiService.Api => AiService.ValidUrl(ApiUrl) && AiService.ValidApiModel(ApiModel),
        _ => true,
    };

    /// <summary>The pick is the saved choice's service with the same address, model and (for another PC) nothing more to download.</summary>
    public bool SameService(AiChoice saved)
        => saved.Service == Service
           && (Service != AiService.Api || (saved.ApiUrl == ApiUrl && saved.ApiModel == ApiModel && !KeyChanged))
           && (Service != AiService.Remote || (saved.RemoteUrl == RemoteUrl && !PullAll));
}
