using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.Core.Client;

/// <summary>Where a <see cref="BuildCatalog"/> reads from. Every part but <see cref="ConfigDir"/> is optional.</summary>
/// <param name="ConfigDir">Holds untested-builds.txt (the builds the player agreed to play) and client-builds-latest.txt.</param>
/// <param name="ClientBuildsFile">client-builds.txt: one build per line, the preferred first. Missing: <see cref="BuildCatalog.DefaultKnownBuilds"/>.</param>
/// <param name="ServerRoot">A server package on this machine; its realm build, version and AlsoAcceptBuilds join the list.</param>
/// <param name="RealmVersion">The version (like 1.60.1) untested builds must have. Missing: the one of <paramref name="ServerRoot"/>, else none (no build can be added).</param>
/// <param name="InstalledVersion">The package version installed, to tell whether a newer package exists.</param>
public sealed record BuildCatalogOptions(string ConfigDir, string? ClientBuildsFile = null, string? ServerRoot = null, string? RealmVersion = null, string? InstalledVersion = null);

public enum UntestedCheckKind { NotABuild, AlreadyAccepted, NotNewer, Candidate }

/// <summary>What typing a build number in the untested-builds list means. <see cref="Message"/> is null for a <see cref="UntestedCheckKind.Candidate"/>.</summary>
public sealed record UntestedCheck(UntestedCheckKind Kind, int Build, string? Message);

/// <summary>
/// The client builds this launcher works with, preferred first, and the rules around them: which folder holds an accepted build, and
/// which newer build the player may play untested (at their own risk).
/// </summary>
public sealed class BuildCatalog
{
    public const string DefaultRealmVersion = "1.60.1";

    public const string InstallHint =
        "Update the game with Battle.net (WoW Forever), then choose its folder: the one with _forever_ (Wow.exe) or _classic_beta_ (WowB.exe).";

    /// <summary>Used when no client-builds.txt and no server package says better; the same list as repack/client-builds.txt.</summary>
    public static readonly IReadOnlyList<string> DefaultKnownBuilds =
        ["71619", "71542", "71427", "71346", "71309", "71139", "71091", "71037", "70959", "70938", "70888", "70862", "70840", "70790", "70755", "70707", "70685", "70658", "70634", "70630", "70532"];

    private readonly BuildCatalogOptions options;
    private readonly UntestedBuildStore store;

    private BuildCatalog(BuildCatalogOptions options)
    {
        this.options = options;
        store = new UntestedBuildStore(options.ConfigDir);
    }

    /// <summary>Builds the release knows, preferred first.</summary>
    public IReadOnlyList<string> KnownBuilds { get; private set; } = [];

    /// <summary>The builds a server lets in plus the known ones plus the untested ones, preferred first; what <see cref="Rank"/> ranks by.</summary>
    public IReadOnlyList<string> AcceptedBuilds { get; private set; } = [];

    public IReadOnlyList<UntestedBuild> Untested { get; private set; } = [];
    public string? RealmVersion { get; private set; }
    public IReadOnlyList<string> LatestBuilds { get; private set; } = [];
    public string? LatestVersion { get; private set; }
    public string? InstalledVersion => options.InstalledVersion;
    public int KnownMax { get; private set; }

    public static BuildCatalog Load(BuildCatalogOptions options)
    {
        var catalog = new BuildCatalog(options);
        catalog.Reload();
        return catalog;
    }

    /// <summary>The catalog for the launcher's own config folder; untested builds need a realm version, so this one defaults to <see cref="DefaultRealmVersion"/>.</summary>
    public static BuildCatalog ForLauncher(string? configDir = null)
    {
        configDir ??= Path.GetDirectoryName(LauncherSettings.DefaultPath)!;
        var file = Path.Combine(configDir, "client-builds.txt");
        return Load(new BuildCatalogOptions(configDir, File.Exists(file) ? file : null, RealmVersion: DefaultRealmVersion));
    }

    /// <summary>Reads every file again.</summary>
    public void Reload()
    {
        var serverBuilds = new List<string>();
        var known = new List<string>();
        string? realmVersion = options.RealmVersion;
        if (options.ServerRoot is { } root)
        {
            try
            {
                var realm = ServerBuildSource.RealmBuild(root);
                if (realm is not null)
                    known.Add(realm);
                realmVersion ??= ServerBuildSource.RealmVersion(root, realm);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            foreach (var b in ServerBuildSource.ServerBuilds(root))
                AddOnce(serverBuilds, b);
        }
        foreach (var b in ReadBuildsFile(options.ClientBuildsFile))
        {
            AddOnce(serverBuilds, b);
            AddOnce(known, b);
        }
        if (known.Count == 0)
        {
            foreach (var b in DefaultKnownBuilds)
                AddOnce(known, b);
            foreach (var b in DefaultKnownBuilds)
                AddOnce(serverBuilds, b);
        }

        KnownBuilds = known;
        KnownMax = known.Select(b => int.TryParse(b, out var n) ? n : 0).DefaultIfEmpty(0).Max();
        RealmVersion = realmVersion;
        Untested = store.ReadAll().Where(IsStillUntested).ToList();
        var accepted = new List<string>(serverBuilds);
        foreach (var u in Untested)
            AddOnce(accepted, u.Build.ToString());
        AcceptedBuilds = accepted;
        ReadLatest();
    }

    private bool IsStillUntested(UntestedBuild u) => u.Build > KnownMax && (RealmVersion is null || VersionPrefix(u.Version) == RealmVersion);

    private static void AddOnce(List<string> list, string value)
    {
        if (!list.Contains(value))
            list.Add(value);
    }

    private static IEnumerable<string> ReadBuildsFile(string? path)
    {
        if (path is null)
            return [];
        try
        {
            return File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && l.All(char.IsAsciiDigit)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>client-builds-latest.txt: the version of the newest package in a first <c># comment</c> line, then the builds it works with.</summary>
    private void ReadLatest()
    {
        var builds = new List<string>();
        string? version = null;
        try
        {
            foreach (var line in File.ReadAllLines(Path.Combine(options.ConfigDir, "client-builds-latest.txt")))
            {
                var t = line.Trim();
                if (version is null && t.StartsWith('#'))
                    version = t.TrimStart('#', ' ');
                else if (t.Length > 0 && t.All(char.IsAsciiDigit))
                    builds.Add(t);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        LatestBuilds = builds;
        LatestVersion = version;
    }

    /// <summary>"1.60.1" of "1.60.1.70900".</summary>
    public static string VersionPrefix(string version) => version[..version.LastIndexOf('.')];

    private static string Normalize(string version) => version.Replace(',', '.').Replace(" ", "");

    /// <summary>Place of a version (a full version or a plain build) in <see cref="AcceptedBuilds"/>: 0 is the preferred; -1 when it is not accepted.</summary>
    public int Rank(string? version)
    {
        if (string.IsNullOrEmpty(version))
            return -1;
        var text = Normalize(version);
        for (int i = 0; i < AcceptedBuilds.Count; i++)
        {
            if (text == AcceptedBuilds[i] || text.EndsWith("." + AcceptedBuilds[i], StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    /// <summary>The build when <paramref name="version"/> is of the realm's version and newer than every known build, else -1.</summary>
    public int UntestedCandidate(string? version)
    {
        if (string.IsNullOrEmpty(version))
            return -1;
        var m = Regex.Match(Normalize(version), @"^(\d+\.\d+\.\d+)\.(\d+)$");
        if (!m.Success || !int.TryParse(m.Groups[2].Value, out var build))
            return -1;
        return RealmVersion is null || m.Groups[1].Value != RealmVersion || build <= KnownMax ? -1 : build;
    }

    /// <summary>
    /// The build this release is made for (the first of <see cref="KnownBuilds"/>) when <paramref name="version"/> is an older build that
    /// is still let in, else null. The game then starts, but a launcher update can need the newer game (a player, 21 Nov 2026: a
    /// certificate disconnect after the launcher updated and the game stayed on its older build, with nothing saying so).
    /// </summary>
    public string? NewerThan(string? version)
    {
        if (KnownBuilds.Count == 0 || Rank(version) < 0 || ClientBuildInfo.BuildNumber(version) is not { } build
            || !int.TryParse(KnownBuilds[0], out var newest))
            return null;
        return build < newest ? KnownBuilds[0] : null;
    }

    /// <summary>The best (lowest) rank of any product row in the client folder's <c>.build.info</c>; -1 when none is accepted.</summary>
    public int FolderRank(string clientDir)
    {
        int best = -1;
        foreach (var row in BuildInfoFile.Read(clientDir)?.Rows ?? [])
        {
            if (row.Version is null)
                continue;
            int rank = Rank(row.Version);
            if (rank >= 0 && (best < 0 || rank < best))
                best = rank;
        }
        return best;
    }

    /// <summary>The highest untested candidate build in the client folder's <c>.build.info</c>; -1 when none.</summary>
    public int FolderUntested(string clientDir)
    {
        int best = -1;
        foreach (var row in BuildInfoFile.Read(clientDir)?.Rows ?? [])
            best = Math.Max(best, UntestedCandidate(row.Version));
        return best;
    }

    /// <summary>The first accepted build (preferred first) that a product of the client folder has, with its game folder there.</summary>
    public ClientProduct? SelectProduct(string clientDir)
    {
        var rows = ClientBuildInfo.Products(clientDir).Where(p => p.Dir is not null).ToList();
        foreach (var accepted in AcceptedBuilds)
        {
            if (rows.FirstOrDefault(r => r.Build?.ToString() == accepted) is { } hit)
                return hit;
        }
        return null;
    }

    /// <summary>Null when the client folder has a usable client, else a message saying what is there and what is needed.</summary>
    public string? ValidateClientFolder(string clientDir)
    {
        if (AcceptedBuilds.Count == 0 || SelectProduct(clientDir) is not null)
            return null;
        var have = string.Join(", ", ClientBuildInfo.Products(clientDir).Select(p => $"{p.Product} build {p.Build}"));
        if (have.Length == 0)
            have = "no WoW client";
        return $"The game in {clientDir} is {have}, but this server needs build {string.Join(" or ", AcceptedBuilds)}. {InstallHint}";
    }

    /// <summary><see cref="InstallHint"/> in the selected language.</summary>
    public static string InstallHintText => Localizer.Current.T("build.hint");

    /// <summary>Why the player should update (or wait), for a game folder whose build is not accepted. In the selected language.</summary>
    public string BuildAdvice(string? build)
    {
        var l = Localizer.Current;
        var number = build is null ? "" : ClientBuildInfo.BuildNumber(build)?.ToString() ?? "";
        if (LatestVersion is not null && LatestVersion != InstalledVersion && LatestBuilds.Contains(number))
            return l.T("build.newer.update", LatestVersion, number);
        int max = AcceptedBuilds.Select(b => int.TryParse(b, out var n) ? n : 0).DefaultIfEmpty(0).Max();
        if (int.TryParse(number, out var n) && n > max)
            return l.T("build.newer.wait", number);
        return l.T("build.older", AcceptedBuilds.Count > 0 ? AcceptedBuilds[0] : "");
    }

    /// <summary>The question shown when the folder's build is not accepted; <paramref name="question"/> is the final yes/no line (<c>build.ask.play</c> / <c>build.ask.folder</c>).</summary>
    public string AskOtherBuild(string gameDir, string? build, string question) =>
        Localizer.Current.T("build.ask", gameDir, build ?? "?", string.Join(" / ", AcceptedBuilds), BuildAdvice(build), question);

    /// <summary>The warning shown before an untested build is allowed, in the selected language. <paramref name="gameDir"/> is null when the host allows a friend's build.</summary>
    public string UntestedPrompt(string? gameDir, int build)
    {
        var known = string.Join(" / ", KnownBuilds);
        return gameDir is null
            ? Localizer.Current.T("build.untested.host", build, known)
            : Localizer.Current.T("build.untested", gameDir, build, known);
    }

    /// <summary>Classifies what the player typed in the untested-builds list: the last number of a version (70700), or a full version (1.60.1.70700).</summary>
    public UntestedCheck Check(string? input)
    {
        var text = (input ?? "").Trim();
        int build;
        if (RealmVersion is null)
            return NotABuild(text);
        if (Regex.IsMatch(text, @"^\d+\.\d+\.\d+\.\d+$"))
        {
            if (VersionPrefix(text) != RealmVersion)
                return new UntestedCheck(UntestedCheckKind.NotNewer, 0, $"{text} is not a {RealmVersion} build; only a newer {RealmVersion} build can be played untested.");
            build = int.Parse(text[(text.LastIndexOf('.') + 1)..]);
        }
        else if (!int.TryParse(text, out build) || build < 0)
        {
            return NotABuild(text);
        }

        if (Rank($"{RealmVersion}.{build}") >= 0)
            return new UntestedCheck(UntestedCheckKind.AlreadyAccepted, build, $"Build {build} is already let in.");
        if (UntestedCandidate($"{RealmVersion}.{build}") < 0)
        {
            return new UntestedCheck(UntestedCheckKind.NotNewer, build,
                $"Build {build} can't be added: only {RealmVersion} builds newer than {KnownMax} can be played untested. Older builds: update the game with Battle.net.");
        }
        return new UntestedCheck(UntestedCheckKind.Candidate, build, null);

        static UntestedCheck NotABuild(string t) => new(UntestedCheckKind.NotABuild, 0,
            $"\"{t}\" is not a build number. Type only the last number of the game version, for example 70700.");
    }

    /// <summary>Records that the player plays <paramref name="build"/> at their own risk. Throws <see cref="InvalidOperationException"/> when it is not a candidate.</summary>
    public void Allow(int build)
    {
        if (RealmVersion is null || UntestedCandidate($"{RealmVersion}.{build}") < 0)
            throw new InvalidOperationException($"Build {build} cannot be played untested.");
        if (Untested.All(u => u.Build != build))
            store.Add($"{RealmVersion}.{build}");
        Reload();
    }

    public void Remove(int build)
    {
        var all = store.ReadAll();
        if (all.Any(u => u.Build == build))
            store.Replace(all.Where(u => u.Build != build).ToList());
        Reload();
    }

    /// <summary>Drops lines a release knows by now (or of another version) from the file.</summary>
    public void PruneStale()
    {
        var all = store.ReadAll();
        var keep = all.Where(IsStillUntested).ToList();
        if (keep.Count != all.Count)
            store.Replace(keep);
        Reload();
    }
}
