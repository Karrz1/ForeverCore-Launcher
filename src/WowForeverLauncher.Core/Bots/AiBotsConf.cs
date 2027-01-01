using System.Globalization;

namespace WowForeverLauncher.Core.Bots;

/// <summary>The worldserver settings that switch the bridge and the model on or off, kept in the launcher's conf block "# AI bots: ".</summary>
public sealed class AiBotsConf(IConfEditor conf)
{
    public const string Mark = "# AI bots: ";
    public const string FallbackModel = "llama3.2:3b";
    public const string LocalHost = "127.0.0.1";

    private static readonly string[] Keys =
    [
        "Playerbot.Bridge.Enable", "Playerbot.Bridge.Actions.Enable", "Playerbot.Bridge.Swearing",
        "Playerbot.ChatModel.Enable", "Playerbot.ChatModel.Model",
        "Playerbot.ChatModel.Host", "Playerbot.ChatModel.Port",
    ];

    private static readonly string[] OldMarks = ["# Bot chat (set by the launcher's Bot chat button)"];

    /// <summary>
    /// Writes the block for the choice: the bridge with its actions, swearing as chosen, and the server's own chat model with the same model
    /// (when the program is not running the server asks the model itself, so chat goes on, without actions). The server's own chat model asks an
    /// Ollama (<c>Playerbot.ChatModel.Host/Port</c>): this PC's, or another PC's with that choice; with the player's own service or program it
    /// stays off. Returns files whose same lines were turned off.
    /// </summary>
    public IReadOnlyList<string> Write(AiChoice choice)
    {
        var remote = choice.On && choice.Service == AiService.Remote;
        var ollama = AiService.IsOllamaKind(choice.Service);
        var model = Quote(choice.Model.Length > 0 ? choice.Model : FallbackModel);
        var host = Quote(remote ? AiService.RemoteHost(choice.RemoteUrl) : LocalHost);
        var port = (remote ? AiService.RemotePort(choice.RemoteUrl) : AiService.OllamaPort).ToString(CultureInfo.InvariantCulture);
        string[] values = choice.On
            ? ["1", "1", choice.Swearing ? "1" : "0", ollama ? "1" : "0", model, host, port]
            : ["0", "0", "0", "0", model, host, port];
        var who = choice.Service switch
        {
            AiService.Api => "your own AI service, " + choice.ApiModel,
            AiService.Program => "your own program",
            AiService.Remote => $"{choice.Model} on {choice.RemoteUrl}",
            _ => choice.Model,
        };
        var note = choice.On
            ? $"on, {who}{(choice.Swearing ? ", swearing allowed" : "")} (set by the launcher's AI BOTS tab; change it there)"
            : "off (set by the launcher's AI BOTS tab; change it there)";
        return conf.Write(new ConfBlock(Mark, note, Keys, values) { OldMarks = OldMarks }).LaterOff;
    }

    /// <summary>The realm has the bridge on, and the model it names.</summary>
    public (bool On, string Model) ReadRealm()
    {
        var values = conf.Read(Keys).Values;
        return (IsOn(values[0]), values[4] ?? "");
    }

    /// <summary>The older bot chat (no bridge) is on instead of the bridge: the realm's ChatModel keys, with the model name it uses.</summary>
    public (bool On, string Model) ReadOldChat()
    {
        var values = conf.Read([Keys[3], Keys[4]]).Values;
        return (IsOn(values[0]), values[1] ?? FallbackModel);
    }

    private static bool IsOn(string? value) => value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static string Quote(string model) => $"\"{model}\"";
}
