using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Game;

/// <summary>Reads and writes WTF/ForeverLauncher.wtf, the config the game is started with (<c>-config ForeverLauncher.wtf</c>).</summary>
public static class ClientConfig
{
    public const string FileName = "ForeverLauncher.wtf";

    public static string? GetCVar(IEnumerable<string> lines, string name)
    {
        foreach (var line in lines)
        {
            var m = Regex.Match(line, "^SET " + Regex.Escape(name) + " \"([^\"]*)\"");
            if (m.Success)
                return m.Groups[1].Value;
        }
        return null;
    }

    public static void SetCVar(List<string> lines, string name, string value)
    {
        var text = $"SET {name} \"{value}\"";
        bool found = false;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].StartsWith($"SET {name} ", StringComparison.Ordinal))
            {
                lines[i] = text;
                found = true;
            }
        }
        if (!found)
            lines.Add(text);
    }

    /// <summary>
    /// Sets the portal (and, when given, the locales) in WTF/ForeverLauncher.wtf. Starts from that file, else from the player's
    /// Config.wtf, so the player's own settings are kept and Config.wtf itself is never changed.
    /// </summary>
    public static void Write(string gameDir, string portal, string? textLocale = null, string? audioLocale = null)
    {
        var wtf = Path.Combine(gameDir, "WTF");
        var path = Path.Combine(wtf, FileName);
        var config = Path.Combine(wtf, "Config.wtf");
        var lines = new List<string>();
        if (File.Exists(path))
            lines.AddRange(File.ReadAllLines(path));
        else if (File.Exists(config))
            lines.AddRange(File.ReadAllLines(config));
        SetCVar(lines, "portal", portal);
        if (textLocale != null)
            SetCVar(lines, "textLocale", textLocale);
        if (audioLocale != null)
            SetCVar(lines, "audioLocale", audioLocale);
        Directory.CreateDirectory(wtf);
        File.WriteAllLines(path, lines, Encoding.ASCII);
    }
}
