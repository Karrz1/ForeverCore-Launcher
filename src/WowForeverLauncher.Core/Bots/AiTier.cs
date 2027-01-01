using System.Globalization;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// One model size the launcher offers: which Ollama model, how big it is, how much video memory it wants. An "extra" model of the
/// Model list (models.txt, <see cref="AiTiers.Extras"/>) is one too, Key <see cref="AiTiers.ExtraKey"/>, with a short note shown beside it.
/// </summary>
public sealed record AiTier(string Key, string Model, double Gb, int MinVram, int Workers)
{
    public string Note { get; init; } = "";
    public string NoteRu { get; init; } = "";
}

public static partial class AiTiers
{
    public const string Cpu = "cpu", Low = "low", Medium = "med", High = "high";

    public static readonly IReadOnlyList<string> Keys = [Cpu, Low, Medium, High];

    /// <summary>Models of the older bot chat (BotChat.Better, BotChat.Small); Remove models deletes them too.</summary>
    public static readonly IReadOnlyList<string> LegacyModels = ["llama3.2:3b", "llama3.2:1b"];

    /// <summary>Tier models before 0.1.36 that are none now; Remove models deletes them too, as it did then.</summary>
    public static readonly IReadOnlyList<string> Before0136 = ["qwen2.5:14b"];

    public const string ExtraKey = "extra";

    public static IReadOnlyList<AiTier> Defaults { get; } =
    [
        new(Cpu, "llama3.2:1b", 1.3, 0, 1),
        new(Low, "lfm3:1.7b", 1.7, 4, 2),
        new(Medium, "llama3.1:8b", 4.9, 8, 2),
        new(High, "gemma4:12b", 7.7, 16, 4),
    ];

    /// <summary>Defaults with overrides from the repack's models.txt lines: <c>key = model | GB | minVramGb | workers</c>.</summary>
    public static List<AiTier> WithOverrides(IEnumerable<string> modelsFileLines)
    {
        var tiers = Defaults.ToList();
        foreach (var line in modelsFileLines)
        {
            var m = OverrideLine().Match(line);
            if (!m.Success)
                continue;
            var index = tiers.FindIndex(t => t.Key == m.Groups[1].Value.ToLowerInvariant());
            if (index < 0)
                continue;
            tiers[index] = new AiTier(tiers[index].Key, m.Groups[2].Value,
                double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture),
                Math.Clamp(int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture), 1, 16));
        }
        return tiers;
    }

    public static List<AiTier> Load(string modelsFile)
    {
        try
        {
            return File.Exists(modelsFile) ? WithOverrides(File.ReadAllLines(modelsFile)) : Defaults.ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            return Defaults.ToList();
        }
    }

    public static AiTier? Find(IReadOnlyList<AiTier> tiers, string key) => tiers.FirstOrDefault(t => t.Key == key);

    /// <summary>The biggest tier that fits the video memory; the CPU tier when there is no card.</summary>
    public static string Suggest(IReadOnlyList<AiTier> tiers, int vramGb)
    {
        var result = Cpu;
        if (vramGb > 0)
            foreach (var tier in tiers)
                if (tier.Key != Cpu && tier.MinVram <= vramGb)
                    result = tier.Key;
        return result;
    }

    [GeneratedRegex(@"^\s*(\w+)\s*=\s*([^|#\s]+)\s*\|\s*([\d.]+)\s*\|\s*(\d+)\s*\|\s*(\d+)\s*(#.*)?$")]
    private static partial Regex OverrideLine();
}
