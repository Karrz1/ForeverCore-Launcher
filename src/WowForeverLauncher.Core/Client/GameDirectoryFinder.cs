using System.Diagnostics;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Client;

/// <summary>A client folder as ranked for use: the lower <see cref="Rank"/>, the better; 99 is a build the catalog does not accept.</summary>
public sealed record RankedClient(string Dir, int Rank, bool Registered, bool Backup, int Order);

/// <summary>What choosing a folder by hand means: no game there, a game with an accepted build, or a game that needs the player's OK first.</summary>
public sealed record FolderChoice(GameFolder? Game, string? Question, string? Error)
{
    public bool NeedsConfirmation => Question is not null;
}

/// <summary>
/// Finds the game folder to start: the one saved, else one Battle.net recorded, else a search of the usual places.
/// A folder with an accepted build always wins over a better-looking one with another build.
/// </summary>
public sealed partial class GameDirectoryFinder(BuildCatalog catalog, IClientLocator locator, string configDir, IReadOnlyList<string>? userDirs = null)
{
    public static readonly TimeSpan DefaultSearchBudget = TimeSpan.FromSeconds(25);

    private readonly IReadOnlyList<string> userDirs = userDirs ?? [];

    /// <summary>A folder whose name says it is a copy (wow-70532-backup, "World of Warcraft - Copy"): used only when nothing else fits or the player chose it.</summary>
    public static bool IsBackupPath(string? dir) => !string.IsNullOrEmpty(dir) && BackupName().IsMatch(dir);

    /// <summary>The client folders (with <c>.build.info</c>) Battle.net installed, from its product database and the installed paths, each once.</summary>
    public IReadOnlyList<string> BattleNetClients()
    {
        var result = new List<string>();
        foreach (var path in locator.BattleNetProductPaths().Concat(locator.InstalledPaths()))
        {
            if (ClientBuildInfo.ClientBase(path) is { } client && !result.Any(r => SavedClient.SameDir(r, client)))
                result.Add(client);
        }
        return result;
    }

    /// <summary>The game folder of the installed client with the best build; one without an accepted build only when no other is found.</summary>
    public string? FindBattleNetGameDir()
    {
        string? best = null, other = null;
        int bestRank = -1;
        foreach (var path in locator.InstalledPaths().Concat(locator.BattleNetProductPaths()))
        {
            if (ClientBuildInfo.GameDirIn(path, catalog) is not { } game)
                continue;
            int rank = catalog.Rank(game.Version);
            if (rank >= 0 && (bestRank < 0 || rank < bestRank))
            {
                best = game.Dir;
                bestRank = rank;
            }
            else
            {
                other ??= game.Dir;
            }
        }
        return best ?? other;
    }

    /// <summary>
    /// The game folder to use now (null when none is known): the saved client (or a better one that Battle.net installed), else the player's
    /// own folders, else Battle.net's. A folder without an accepted build is returned only when nothing accepted is found.
    /// </summary>
    public string? FindGameDir()
    {
        var saved = SavedClient.Load(configDir)?.Dir;
        if (BetterThanSaved() is { } better && ClientBuildInfo.DirRank(better, catalog) >= 0)
        {
            saved = better;
            try
            {
                SavedClient.Save(configDir, better, picked: false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        var savedGame = ClientBuildInfo.GameDirIn(saved, catalog);
        if (savedGame is not null && catalog.Rank(savedGame.Version) >= 0)
            return savedGame.Dir;

        foreach (var dir in userDirs)
        {
            if (ClientBuildInfo.GameDirIn(dir, catalog) is { } mine && catalog.Rank(mine.Version) >= 0)
                return mine.Dir;
        }
        var bnet = FindBattleNetGameDir();
        if (bnet is not null && ClientBuildInfo.DirRank(bnet, catalog) >= 0)
            return bnet;
        if (savedGame is null)
            return userDirs.Select(d => ClientBuildInfo.GameDirIn(d, catalog)).FirstOrDefault(g => g is not null)?.Dir ?? bnet;
        return savedGame.Dir;
    }

    /// <summary>
    /// A remembered folder that was found automatically, is named like a backup and is not an installed client gives way to an installed
    /// client of an accepted build that is not a backup. Returns that client folder, or null to keep the saved one.
    /// </summary>
    public string? BetterThanSaved()
    {
        if (SavedClient.Load(configDir) is not { Picked: false } saved || !IsBackupPath(saved.Dir))
            return null;
        var clients = BattleNetClients();
        var savedBase = ClientBuildInfo.ClientBase(saved.Dir);
        if (savedBase is not null && clients.Any(c => SavedClient.SameDir(c, savedBase)))
            return null;
        return SortClients(clients, clients).FirstOrDefault(c => c.Rank != 99 && !c.Backup)?.Dir;
    }

    /// <summary>Dirs ordered for use: an accepted build first (the preferred build first), then an installed client, then a folder not named like a backup, then the order found.</summary>
    public IReadOnlyList<RankedClient> SortClients(IReadOnlyList<string> dirs, IReadOnlyList<string> registered)
    {
        var rows = dirs.Select((d, i) =>
        {
            int rank = Rank(d);
            return new RankedClient(d, rank < 0 ? 99 : rank, registered.Any(r => SavedClient.SameDir(r, d)), IsBackupPath(d), i);
        });
        return rows.OrderBy(r => r.Rank).ThenBy(r => r.Registered ? 0 : 1).ThenBy(r => r.Backup ? 1 : 0).ThenBy(r => r.Order).ToList();
    }

    /// <summary>The best rank in the folder's <c>.build.info</c>; for a folder without one (a bare game folder), the rank of its program's build.</summary>
    private int Rank(string dir) => catalog.FolderRank(dir) is >= 0 and var rank ? rank : ClientBuildInfo.DirRank(dir, catalog);

    /// <summary>The folders of a sorted list that are as good as the first one: more than one means the player chooses.</summary>
    public static IReadOnlyList<string> Ties(IReadOnlyList<RankedClient> sorted)
    {
        if (sorted.Count == 0 || sorted[0].Rank == 99)
            return [];
        var first = sorted[0];
        return sorted.Where(c => c.Rank == first.Rank && c.Registered == first.Registered && c.Backup == first.Backup).Select(c => c.Dir).ToList();
    }

    /// <summary>
    /// Walks the usual places for client folders (a folder with <c>.build.info</c> and a game folder or program), stopping after
    /// <paramref name="budget"/>. The folders in <paramref name="registered"/> come first.
    /// </summary>
    public IReadOnlyList<RankedClient> FindClients(IReadOnlyList<string> registered, TimeSpan? budget = null, CancellationToken cancel = default)
    {
        var found = new List<string>();
        foreach (var r in registered)
        {
            if (!found.Any(f => SavedClient.SameDir(f, r)))
                found.Add(r);
        }
        var clock = Stopwatch.StartNew();
        var limit = budget ?? DefaultSearchBudget;
        foreach (var root in locator.SearchRoots())
        {
            var stack = new Stack<(string Dir, int Depth)>();
            stack.Push((root.Path, 0));
            while (stack.Count > 0 && clock.Elapsed < limit)
            {
                cancel.ThrowIfCancellationRequested();
                var (dir, depth) = stack.Pop();
                try
                {
                    if (IsClientFolder(dir))
                    {
                        var client = ClientBuildInfo.ClientBase(dir) ?? dir;
                        if (!found.Any(f => SavedClient.SameDir(f, client)))
                            found.Add(client);
                        continue;
                    }
                    if (depth >= root.MaxDepth)
                        continue;
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                    {
                        if (!locator.SkippedFolders.Contains(Path.GetFileName(sub)) && !IsLink(sub))
                            stack.Push((sub, depth + 1));
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        return SortClients(found, registered);
    }

    private static bool IsLink(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).LinkTarget is not null;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// A client folder: one with a <c>.build.info</c> and a game folder or program; or, by name, a <c>_forever_</c> / <c>_classic_beta_</c>
    /// folder with its program, or a "World of Warcraft" folder holding either.
    /// </summary>
    private static bool IsClientFolder(string dir)
    {
        if (File.Exists(Path.Combine(dir, BuildInfoFile.FileName)))
            return HoldsGame(dir);
        var name = Path.GetFileName(dir);
        if (ClientLayout.ForFolderName(name) is { } layout)
            return layout.FindProgram(dir) is not null;
        return string.Equals(name, "World of Warcraft", StringComparison.OrdinalIgnoreCase) && HoldsGame(dir);
    }

    /// <summary>A game folder holds a Windows program (<c>Wow*.exe</c>) or, on macOS, the client app (<c>World of Warcraft.app</c>); a client folder holds game folders.</summary>
    private static bool HoldsGame(string dir) =>
        ClientLayout.All.Any(l => Directory.Exists(Path.Combine(dir, l.Folder))) ||
        Directory.Exists(Path.Combine(dir, ClientLayout.MacAppName)) ||
        Directory.EnumerateFiles(dir, "Wow*.exe", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).Any();

    /// <summary>
    /// Searches for a client and remembers the best one (not marked as picked). Runs on the thread pool; the result is the saved client folder, or null.
    /// </summary>
    public Task<string?> SearchAsync(TimeSpan? budget = null, CancellationToken cancel = default) => Task.Run(() =>
    {
        try
        {
            if (FindGameDir() is { } known)
                return known;
            var list = FindClients(BattleNetClients(), budget, cancel).Select(c => c.Dir).ToList();
            var pick = list.FirstOrDefault(d => ClientBuildInfo.DirRank(d, catalog) >= 0) ??
                       list.FirstOrDefault(d => ClientBuildInfo.GameDirIn(d, catalog) is not null);
            if (pick is null)
                return null;
            SavedClient.Save(configDir, pick, picked: false);
            return FindGameDir();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }, cancel);

    /// <summary>Judges a folder the player chose: a game there, with an accepted build or with a question to ask first.</summary>
    public FolderChoice Evaluate(string selectedPath)
    {
        if (ClientBuildInfo.GameDirIn(selectedPath, catalog) is not { } game)
            return new FolderChoice(null, null, OperatingSystem.IsMacOS()
                ? "World of Warcraft.app (in _forever_), Wow.exe or WowB.exe was not found in that folder."
                : "Wow.exe (in _forever_) or WowB.exe (in _classic_beta_) was not found in that folder.");
        if (catalog.Rank(game.Version) >= 0)
            return new FolderChoice(game, null, null);
        return new FolderChoice(game, catalog.AskOtherBuild(game.Dir, game.Version, WowForeverLauncher.Core.Localization.Localizer.Current.T("build.ask.folder")), null);
    }

    /// <summary>Remembers the folder the player chose; it is never replaced by an automatic find.</summary>
    public void SavePicked(string gameDir) => SavedClient.Save(configDir, gameDir, picked: true);

    [GeneratedRegex(@"(^|[^a-z])(backups?|bak|old|copy|kopie|sicherung)([^a-z]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex BackupName();
}
