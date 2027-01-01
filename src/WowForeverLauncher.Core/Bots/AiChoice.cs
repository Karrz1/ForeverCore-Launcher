using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

/// <summary>What the player picked in the AI bots panel; kept in a small key=value file.</summary>
public sealed class AiChoice
{
    public bool On { get; set; }
    public string Tier { get; set; } = AiTiers.Low;
    public string Model { get; set; } = "";
    public int Workers { get; set; } = 2;
    public bool Swearing { get; set; }

    /// <summary>Who answers: <see cref="AiService.Ollama"/> (this PC), <see cref="AiService.Remote"/>, <see cref="AiService.Api"/> or <see cref="AiService.Program"/>.</summary>
    public string Service { get; set; } = AiService.Ollama;

    /// <summary>The player's own AI service: its address and model (the key is only in api.txt).</summary>
    public string ApiUrl { get; set; } = "";
    public string ApiModel { get; set; } = "";

    /// <summary>Another PC's Ollama as <c>http://host:port</c>.</summary>
    public string RemoteUrl { get; set; } = "";

    /// <summary>Not kept: the key to write to api.txt at this turn-on.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Not kept: more models to download onto the other PC at this turn-on.</summary>
    public List<string> PullAlso { get; set; } = [];

    /// <summary>Models this launcher downloaded (Remove models deletes them, and only them besides the tiers' own).</summary>
    public List<string> Pulled { get; set; } = [];

    public AiChoice Clone()
    {
        var copy = (AiChoice)MemberwiseClone();
        copy.Pulled = [.. Pulled];
        copy.PullAlso = [.. PullAlso];
        return copy;
    }
}

public static partial class AiChoiceStore
{
    public static bool Exists(BotPaths paths) => File.Exists(paths.ChoiceFile);

    public static AiChoice Load(BotPaths paths)
    {
        var choice = new AiChoice();
        try
        {
            foreach (var line in File.ReadLines(paths.ChoiceFile))
            {
                var m = Entry().Match(line);
                if (!m.Success)
                    continue;
                var value = m.Groups[2].Value;
                switch (m.Groups[1].Value.ToLowerInvariant())
                {
                    case "on": choice.On = value == "1"; break;
                    case "tier" when AiTiers.Keys.Contains(value): choice.Tier = value; break;
                    case "model" when AiTiers.ValidModel(value): choice.Model = value; break;
                    case "workers" when int.TryParse(value, out var workers): choice.Workers = Math.Clamp(workers, 1, 16); break;
                    case "swearing": choice.Swearing = value == "1"; break;
                    case "service" when AiService.All.Contains(value): choice.Service = value; break;
                    case "apiurl" when AiService.ValidUrl(value): choice.ApiUrl = value; break;
                    case "apimodel" when AiService.ValidApiModel(value): choice.ApiModel = value; break;
                    case "remoteurl" when AiService.NormalizeRemote(value) == value: choice.RemoteUrl = value; break;
                    case "pulled":
                        foreach (var part in value.Split(','))
                            if (AiTiers.ValidModel(part.Trim()) && !OllamaClient.Has(choice.Pulled, part.Trim()))
                                choice.Pulled.Add(part.Trim());
                        break;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return choice;
    }

    public static void Save(BotPaths paths, AiChoice choice)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(paths.ChoiceFile)!);
        var text = string.Join('\n',
            "# AI bots, set by the launcher's AI BOTS tab (change it there).",
            $"on={(choice.On ? 1 : 0)}",
            $"tier={choice.Tier}",
            $"model={choice.Model}",
            $"workers={choice.Workers}",
            $"swearing={(choice.Swearing ? 1 : 0)}",
            $"pulled={string.Join(',', choice.Pulled)}",
            $"service={choice.Service}",
            $"apiurl={choice.ApiUrl}",
            $"apimodel={choice.ApiModel}",
            $"remoteurl={choice.RemoteUrl}") + "\n";
        File.WriteAllText(paths.ChoiceFile, text, new UTF8Encoding(false));
        PackageChoice.Mirror(paths, choice);
    }

    [GeneratedRegex(@"^\s*(\w+)\s*=\s*(.*?)\s*$")]
    private static partial Regex Entry();
}
