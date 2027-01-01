using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Game;

namespace WowForeverLauncher.Core.Client;

public enum LanguageKind { Text, Speech }

/// <summary>The text and speech languages Battle.net downloaded for a game folder, and how the launcher picks the locales to start the game with.</summary>
public static partial class ClientLanguages
{
    /// <summary>
    /// The locales (like <c>enUS</c>) of one kind that Battle.net has for the game in <paramref name="gameDir"/>, from the Tags of its row in
    /// the client folder's <c>.build.info</c>. Null when that cannot be read or lists none: callers then cannot tell what is installed.
    /// </summary>
    public static IReadOnlyList<string>? Read(string gameDir, LanguageKind kind)
    {
        var trimmed = gameDir.TrimEnd('/', '\\');
        var layout = ClientLayout.ForFolderName(Path.GetFileName(trimmed));
        var parent = Path.GetDirectoryName(trimmed);
        if (parent is null || BuildInfoFile.Read(parent) is not { } info)
            return null;
        var word = kind == LanguageKind.Text ? "text" : "speech";
        foreach (var row in info.Rows)
        {
            if (row.Tags is not { } tags)
                continue;
            if (layout is not null && row.Get("Product") is { } product && product.Trim() != layout.Product)
                continue; // another game's row
            var found = Regex.Matches(tags, @"\b([a-z]{2}[A-Z]{2}) " + word + @"\?").Select(m => m.Groups[1].Value).Distinct().ToList();
            return found.Count > 0 ? found : null;
        }
        return null;
    }

    /// <summary>
    /// The locale to keep for a CVar whose value is <paramref name="now"/> (null: not set) when the game has <paramref name="have"/>
    /// (null: unknown). A locale that is not installed is replaced by English, else the first one there; Russian gives way to English when both are there.
    /// </summary>
    public static string KeepLocale(string? now, IReadOnlyList<string>? have)
    {
        if (have is null)
            return now is null or "ruRU" ? "enUS" : now;
        if (now is not null && have.Contains(now) && !(now == "ruRU" && have.Contains("enUS")))
            return now;
        if (have.Contains("enUS"))
            return "enUS";
        if (have.Contains("enGB"))
            return "enGB";
        return have[0];
    }

    /// <summary>
    /// The textLocale and audioLocale to write into ForeverLauncher.wtf: the given one, else the current CVar of ForeverLauncher.wtf (or
    /// Config.wtf) kept by <see cref="KeepLocale"/>.
    /// </summary>
    public static (string Text, string Audio) ResolveLocales(string gameDir, string? text = null, string? audio = null)
    {
        var lines = CurrentConfig(gameDir);
        return (text ?? KeepLocale(ClientConfig.GetCVar(lines, "textLocale"), Read(gameDir, LanguageKind.Text)),
                audio ?? KeepLocale(ClientConfig.GetCVar(lines, "audioLocale"), Read(gameDir, LanguageKind.Speech)));
    }

    private static List<string> CurrentConfig(string gameDir)
    {
        var wtf = Path.Combine(gameDir, "WTF");
        foreach (var name in new[] { ClientConfig.FileName, "Config.wtf" })
        {
            var path = Path.Combine(wtf, name);
            if (File.Exists(path))
                return File.ReadAllLines(path).ToList();
        }
        return [];
    }

    /// <summary>The language of the game's texts, for the server's game tables (<c>data/dbc/&lt;language&gt;</c>) and NPC and quest names; enGB counts as enUS.</summary>
    public sealed record TableLocale(string Locale, string Source, IReadOnlyList<string> Installed);

    /// <summary>
    /// In this order: textLocale in WTF/ForeverLauncher.wtf, then WTF/Config.wtf, when Battle.net has that language for this game (or the list
    /// is not readable); else the text language Battle.net downloaded (English when there, else the first); else enUS.
    /// </summary>
    public static TableLocale ForServerTables(string gameDir)
    {
        var installed = Read(gameDir, LanguageKind.Text) ?? [];
        static string Normalize(string l) => l == "enGB" ? "enUS" : l;
        foreach (var name in new[] { ClientConfig.FileName, "Config.wtf" })
        {
            var path = Path.Combine(gameDir, "WTF", name);
            if (!File.Exists(path))
                continue;
            var m = TextLocaleLine().Match(string.Join('\n', File.ReadAllLines(path)));
            if (!m.Success)
                continue;
            var l = m.Groups[1].Value;
            if (installed.Count == 0 || installed.Contains(l))
                return new TableLocale(Normalize(l), $"textLocale in WTF/{name}", installed);
        }
        if (installed.Count > 0)
        {
            var l = installed.Contains("enUS") ? "enUS" : installed.Contains("enGB") ? "enGB" : installed[0];
            return new TableLocale(Normalize(l), "the text languages installed for this game", installed);
        }
        return new TableLocale("enUS", "nothing found, English", installed);
    }

    [GeneratedRegex(@"^\s*SET\s+textLocale\s+""([a-zA-Z]{4})""", RegexOptions.Multiline)]
    private static partial Regex TextLocaleLine();
}
