using System.Text;
using System.Text.Json;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Settings;

/// <summary>What <see cref="LegacyLauncherImport"/> took over.</summary>
/// <param name="Servers">Servers added to the list (the player's own and the friends' servers).</param>
public sealed record LegacyImportResult(int Servers);

/// <summary>
/// Moving over from the earlier Windows launcher of the repack, which kept its setup in the package's <c>config</c> folder:
/// <c>launcher-settings.txt</c> (tray, check for updates, start the server, look, language, the bot warning), <c>launcher-servers.json</c>
/// (the friends' servers with their certificate and tunnel, and the chosen one), <c>server.json</c> (the player's own server), <c>client.txt</c>
/// (the game folder), <c>ai-bots.txt</c> (the AI bots choice) and <c>bot-chat.txt</c> (the mark of an Ollama the old launcher installed). On the first start without settings of its own this copies what is there, so
/// nobody sets anything up again. Nothing in the old folder is changed or deleted, and the first-run wizard is skipped.
/// </summary>
public static class LegacyLauncherImport
{
    /// <summary>The note written beside the new settings: what came over from the old launcher, and why a server did not.</summary>
    public const string ReportName = "legacy-import.txt";

    /// <summary>The folder of the launcher program, the settings file this launcher writes, and the folder of the AI bots files.</summary>
    public static LegacyImportResult? Run() => Run(
        LauncherSettings.DefaultPath,
        Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory,
        Path.Combine(Bots.BotPaths.DataRoot(), "ai-bots"),
        JoinedServerStore.DefaultPath);

    /// <summary>
    /// Only once (<paramref name="settingsPath"/> missing) and only when the launcher sits in a package that has a <c>config</c> folder with
    /// the old files. Returns what was imported, or null when nothing was.
    /// </summary>
    public static LegacyImportResult? Run(string settingsPath, string launcherDir, string aiHomeDir, string joinStorePath)
    {
        try
        {
            if (File.Exists(settingsPath) || FindConfig(launcherDir) is not { } config)
                return null;

            var settings = new LauncherSettings { SetupDone = true };
            var found = ReadSettings(Path.Combine(config, "launcher-settings.txt"), settings, out var botWarned);
            found |= ReadOwnServer(Path.Combine(config, "server.json"), settings.Servers[0]);
            var store = JoinedServerStore.Load(joinStorePath);
            var report = new List<string> { $"Taken over from {config} on {DateTime.Now:yyyy-MM-dd HH:mm}" };
            var added = ReadServers(Path.Combine(config, "launcher-servers.json"), settings, store, report);
            if (added > 0)
                store.Save(joinStorePath);

            var settingsDir = Path.GetDirectoryName(settingsPath)!;
            var game = SavedClient.Load(config);
            if (game is not null && Directory.Exists(game.Dir) && SavedClient.Load(settingsDir) is null)
            {
                SavedClient.Save(settingsDir, game.Dir, game.Picked);
                report.Add($"game folder: {game.Dir}");
                found = true;
            }
            found |= CopyIfMissing(Path.Combine(config, "ai-bots.txt"), Path.Combine(aiHomeDir, "ai-bots.txt"));
            // the old launcher installed Ollama itself (it then runs only while the server runs): the marker moves over with the choice
            found |= CopyIfMissing(Path.Combine(config, "bot-chat.txt"), Path.Combine(aiHomeDir, "bot-chat.txt"));
            if (botWarned.Length > 0 && !File.Exists(Path.Combine(aiHomeDir, "bots-warned.txt")))
            {
                Directory.CreateDirectory(aiHomeDir);
                File.WriteAllText(Path.Combine(aiHomeDir, "bots-warned.txt"), botWarned + "\n");
            }
            if (!found && added == 0)
                return null;

            settings.Save(settingsPath);
            // what was taken over and every server that was left out, with the reason: the one place to look when a server is missing
            report.Add($"servers taken over: {added}; selected: {settings.SelectedServer}");
            try
            {
                File.WriteAllLines(Path.Combine(settingsDir, ReportName), report);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            return new LegacyImportResult(added);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The package's config folder: beside the launcher program (a package root has a repack folder), or beside the folder the program sits in when that is repack.</summary>
    public static string? FindConfig(string launcherDir)
    {
        var dir = launcherDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(Path.GetFileName(dir), "repack", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(dir) is { Length: > 0 } parent)
            dir = parent;
        var config = Path.Combine(dir, "config");
        return Directory.Exists(Path.Combine(dir, "repack")) && Directory.Exists(config) ? config : null;
    }

    // ---- launcher-settings.txt -----------------------------------------------------------------------------------------------

    /// <summary>The old "key=value" lines; unknown keys and values are ignored as the old launcher did. True when any setting was taken.</summary>
    private static bool ReadSettings(string file, LauncherSettings settings, out string botWarned)
    {
        botWarned = "";
        var any = false;
        foreach (var line in ReadLines(file))
        {
            var eq = line.IndexOf('=');
            if (eq < 1)
                continue;
            string key = line[..eq].Trim().ToLowerInvariant(), value = line[(eq + 1)..].Trim();
            var on = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
            switch (key)
            {
                case "tray":
                    settings.HideToTray = on;
                    break;
                case "checkupdate":
                    settings.CheckForUpdates = on;
                    break;
                case "autostart":
                    settings.AutoStartServer = on;
                    break;
                // the look of the old launcher ("theme") is not taken over: everybody starts on the Night Elf look, Horde and Alliance
                // stay in Settings
                case "lang" when value is "en" or "ru":
                    settings.Language = value;
                    break;
                case "ramwarned":
                    botWarned = value;
                    break;
                default:
                    continue;
            }
            any = true;
        }
        return any;
    }

    // ---- server.json: the player's own server ---------------------------------------------------------------------------------

    private static bool ReadOwnServer(string file, ServerEntry own)
    {
        if (ReadObject(file) is not { } json)
            return false;
        using (json)
        {
            var e = json.RootElement;
            own.Address = Str(e, "host") ?? own.Address;
            own.Portal = Str(e, "portal") ?? own.Portal;
            own.PublicKey = (Str(e, "publicKey") ?? own.PublicKey).ToUpperInvariant();
            own.RegionGroup = Int(e, "regionGroup", own.RegionGroup);
            own.LoginPort = Int(e, "loginPort", own.LoginPort);
            own.WorldPort = Int(e, "worldPort", own.WorldPort);
            if (own.Validate() is not null)
            {
                var fresh = new ServerEntry();
                (own.Address, own.Portal, own.PublicKey, own.RegionGroup, own.LoginPort, own.WorldPort) =
                    (fresh.Address, fresh.Portal, fresh.PublicKey, fresh.RegionGroup, fresh.LoginPort, fresh.WorldPort);
                return false;
            }
            return true;
        }
    }

    // ---- launcher-servers.json ------------------------------------------------------------------------------------------------

    private static int ReadServers(string file, LauncherSettings settings, JoinedServerStore store, List<string> report)
    {
        if (ReadObject(file) is not { } json)
        {
            report.Add(File.Exists(file) ? $"{Path.GetFileName(file)}: not readable as a JSON object, no servers taken over" : $"{Path.GetFileName(file)}: not there");
            return 0;
        }
        using (json)
        {
            var root = json.RootElement;
            var names = new HashSet<string>(settings.Servers.Select(s => s.Name), StringComparer.Ordinal);
            var added = 0;
            if (root.TryGetProperty("servers", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in list.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object)
                        continue;
                    string? name = Str(e, "name"), address = Str(e, "address"), portal = Str(e, "portal");
                    if (name is null || address is null || portal is null)
                    {
                        report.Add($"left out \"{name ?? "(no name)"}\": name, address and portal are all needed");
                        continue;
                    }
                    if (names.Contains(name))
                    {
                        report.Add($"left out \"{name}\": a server of that name is already there");
                        continue;
                    }
                    var entry = new ServerEntry
                    {
                        Name = name,
                        Address = address,
                        Portal = portal,
                        PublicKey = (Str(e, "publicKey") ?? ServerEntry.DefaultPublicKey).ToUpperInvariant(),
                        RegionGroup = Int(e, "regionGroup", 8),
                        LoginPort = Int(e, "loginPort", 1119),
                        WorldPort = Int(e, "worldPort", 8085),
                    };
                    if (entry.Validate() is { } why)
                    {
                        report.Add($"left out \"{name}\": {why}");
                        continue;
                    }
                    string tunnel = Str(e, "tunnel") ?? "", token = Str(e, "token") ?? "", ca = (Str(e, "ca") ?? "").ToLowerInvariant();
                    // a tunnel entry with a bad label or token would throw when used; the old launcher dropped it too
                    if (tunnel.Length > 0 && (!TunnelEndpoint.IsValidLabel(tunnel) || !JoinCode.IsValidToken(token)))
                    {
                        report.Add($"left out \"{name}\": its tunnel name or token is not valid");
                        continue;
                    }
                    settings.Servers.Add(entry);
                    names.Add(name);
                    added++;
                    report.Add($"server \"{name}\": {address}, {portal}");
                    if (tunnel.Length > 0 || ca.Length >= 32)
                        store.Set(name, new JoinedServerInfo { Tunnel = tunnel, Token = token, CaHash = ca.Length >= 32 ? ca[..32] : "" });
                }
            }
            if (Str(root, "selected") is { } selected && names.Contains(selected))
                settings.SelectedServer = selected;
            return added;
        }
    }

    // ---- helpers -------------------------------------------------------------------------------------------------------------

    private static bool CopyIfMissing(string from, string to)
    {
        if (!File.Exists(from) || File.Exists(to))
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to);
        return true;
    }

    private static IEnumerable<string> ReadLines(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static JsonDocument? ReadObject(string file)
    {
        try
        {
            if (!File.Exists(file))
                return null;
            var document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return document;
            document.Dispose();
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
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

    private static int Int(JsonElement entry, string name, int fallback) =>
        Str(entry, name) is { } text && int.TryParse(text, out var number) ? number : fallback;
}
