using System.Text.Json;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Settings;

/// <summary>
/// Moving over from ForeverLauncher (the launcher this one replaces, retired in 0.1.36).
/// <para>
/// ForeverLauncher's last update installs this launcher in its place, started with "--updated &lt;version&gt;". On the first start without
/// settings of its own, this copies what the player had there, so nothing has to be set up again: the servers (servers.json next to the
/// program, else the ForeverLauncher folder in the user's application data), the chosen server (server.txt), the game folder
/// (gamedir.txt) and the language (lang.txt; Spanish becomes English). Nothing there is changed or deleted. The first-run wizard is
/// skipped (launcher only, "join"), since the player already plays on those servers.
/// </para>
/// </summary>
public static partial class ForeverImport
{
    public const string Description = " server(s) from ForeverLauncher";

    [GeneratedRegex("^[0-9A-F]{64}$")]
    private static partial Regex KeyPattern();

    public static string OldDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ForeverLauncher");

    /// <summary>Imports for the launcher program beside <see cref="AppContext.BaseDirectory"/> and the default settings file.</summary>
    public static string? Run() => Run(LauncherSettings.DefaultPath, AppContext.BaseDirectory, OldDir);

    /// <summary>
    /// Only for the launcher alone (no "repack" folder beside it) and only once (<paramref name="settingsPath"/> missing). Returns what was
    /// imported for the first status line ("2 server(s) from ForeverLauncher"), or null when nothing was.
    /// </summary>
    public static string? Run(string settingsPath, string launcherDir, string oldDir)
    {
        try
        {
            if (Directory.Exists(Path.Combine(launcherDir, "repack")) || File.Exists(settingsPath))
                return null;
            var list = Path.Combine(launcherDir, "servers.json");
            if (!File.Exists(list))
                list = Path.Combine(oldDir, "servers.json");
            if (!File.Exists(list))
                return null;

            using var document = JsonDocument.Parse(File.ReadAllText(list), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("servers", out var old) || old.ValueKind != JsonValueKind.Array)
                return null;

            var servers = new List<ServerEntry>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in old.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object)
                    continue;
                string? name = Str(e, "name"), portal = Str(e, "portal");
                if (name is null || portal is null || portal == "logon.example.com" || !names.Add(name))
                    continue;
                var key = (Str(e, "publicKey") ?? ServerEntry.DefaultPublicKey).ToUpperInvariant();
                if (!KeyPattern().IsMatch(key))
                    key = ServerEntry.DefaultPublicKey;
                int group = Int(e, "regionGroup", 8);
                if (group is < 1 or > 12)
                    group = 8;
                // ForeverLauncher puts the portal straight into the game's config (no hosts entry): the address is the portal
                servers.Add(new ServerEntry
                {
                    Name = name,
                    Address = portal,
                    Portal = portal,
                    PublicKey = key,
                    RegionGroup = group,
                    LoginPort = Int(e, "loginPort", 1119),
                    WorldPort = Int(e, "worldPort", 8085),
                });
            }
            if (servers.Count == 0)
                return null;

            var settings = new LauncherSettings { Servers = servers, SetupDone = true };
            var chosen = ReadLine(Path.Combine(oldDir, "server.txt"));
            settings.SelectedServer = chosen is not null && names.Contains(chosen) ? chosen : servers[0].Name;
            var gameDir = ReadLine(Path.Combine(oldDir, "gamedir.txt"));
            if (gameDir is not null && Directory.Exists(gameDir))
                settings.GameDir = gameDir;
            settings.Language = ReadLine(Path.Combine(oldDir, "lang.txt")) == "ru" ? "ru" : "en";
            settings.Save(settingsPath);
            return servers.Count + Description;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? ReadLine(string file)
    {
        try
        {
            if (!File.Exists(file))
                return null;
            var text = File.ReadAllText(file).Trim();
            return text.Length > 0 ? text : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement entry, string name)
    {
        if (!entry.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        var text = (value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString())?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static int Int(JsonElement entry, string name, int fallback)
    {
        if (!entry.TryGetProperty(name, out var value))
            return fallback;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var parsed) ? parsed : fallback;
    }
}
