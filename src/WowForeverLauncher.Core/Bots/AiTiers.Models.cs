using System.Globalization;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

// The AI BOTS tab's Model list (0.1.36): the tier's own model, other tiers' and extras, models already on this PC, or any name typed in.
public static partial class AiTiers
{
    private const int MaxNote = 40;

    /// <summary>
    /// An Ollama model name as a player may type it in the Model list: name[:tag], user/name[:tag] from ollama.com, or
    /// hf.co/user/repo[:quant] from Hugging Face.
    /// </summary>
    public static bool ValidModel(string? model)
        => model is { Length: > 0 and <= 80 } && ModelName().IsMatch(model);

    /// <summary>
    /// models.txt lines <c>extra = model | GB | video memory GB | workers | note | note in Russian</c>: more entries of the Model list
    /// after the tiers' own. A model already named by a tier (or by an earlier extra) is left out.
    /// </summary>
    public static List<AiTier> Extras(IEnumerable<string> modelsFileLines, IReadOnlyList<AiTier> tiers)
    {
        var list = new List<AiTier>();
        foreach (var line in modelsFileLines)
        {
            if (ExtraLine().Match(line) is not { Success: true } m || !ValidModel(m.Groups[1].Value))
                continue;
            var model = m.Groups[1].Value;
            if (ModelEntry(tiers, model) is not null || ModelEntry(list, model) is not null)
                continue;
            list.Add(new AiTier(ExtraKey, model, double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                Math.Clamp(int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture), 1, 16))
            {
                Note = Shorten(m.Groups[5]),
                NoteRu = Shorten(m.Groups[6]),
            });
        }
        return list;
    }

    /// <summary>The extras of the repack's models.txt; none when the file is missing or unreadable.</summary>
    public static List<AiTier> LoadExtras(string modelsFile, IReadOnlyList<AiTier> tiers)
    {
        try
        {
            return File.Exists(modelsFile) ? Extras(File.ReadAllLines(modelsFile), tiers) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            return [];
        }
    }

    private static string Shorten(Group group)
    {
        var note = group.Success ? group.Value.Trim() : "";
        return note.Length > MaxNote ? note[..MaxNote] : note;
    }

    /// <summary>The tier or extra entry for a model name (Ollama's names are not case sensitive), null when it is none of ours.</summary>
    public static AiTier? ModelEntry(IEnumerable<AiTier> list, string model)
        => list.FirstOrDefault(t => string.Equals(t.Model, model, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The Model list for a tier: that tier's model first, then the other tiers' and the extras, smallest first, then the models already on
    /// this PC (Ollama's list) that are none of these. Embedding models cannot chat and are left out.
    /// </summary>
    public static List<string> ModelList(IReadOnlyList<AiTier> tiers, IReadOnlyList<AiTier> extras, string tierKey, IEnumerable<string>? onPc)
    {
        var names = new List<string>();
        var own = Find(tiers, tierKey);
        if (own is not null)
            names.Add(own.Model);
        var rest = tiers.Where(t => !ReferenceEquals(t, own)).Concat(extras).ToList();
        rest.Sort((a, b) =>
        {
            var bySize = a.Gb.CompareTo(b.Gb);
            return bySize != 0 ? bySize : string.CompareOrdinal(a.Model, b.Model);
        });
        foreach (var tier in rest)
            if (!OllamaClient.Has(names, tier.Model))
                names.Add(tier.Model);
        if (onPc is not null)
        {
            var mine = new List<string>();
            foreach (var model in onPc)
                if (!OllamaClient.Has(names, model) && !OllamaClient.Has(mine, model) && !model.Contains("embed", StringComparison.OrdinalIgnoreCase))
                    mine.Add(model);
            mine.Sort(StringComparer.OrdinalIgnoreCase);
            names.AddRange(mine);
        }
        return names;
    }

    /// <summary>Workers for a chosen model: its own entry's, else the tier's (a model the player typed or had already).</summary>
    public static int WorkersFor(IReadOnlyList<AiTier> tiers, IReadOnlyList<AiTier> extras, string tierKey, string model)
        => (ModelEntry(tiers, model) ?? ModelEntry(extras, model))?.Workers ?? Find(tiers, tierKey)?.Workers ?? 2;

    [GeneratedRegex(@"^([A-Za-z0-9][A-Za-z0-9._-]*/){0,2}[A-Za-z0-9][A-Za-z0-9._-]*(:[A-Za-z0-9._-]+)?$")]
    private static partial Regex ModelName();

    [GeneratedRegex(@"^\s*extra\s*=\s*([^|#\s]+)\s*\|\s*([\d.]+)\s*\|\s*(\d+)\s*\|\s*(\d+)\s*(?:\|\s*([^|#]*?))?\s*(?:\|\s*([^|#]*?))?\s*(#.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ExtraLine();
}
