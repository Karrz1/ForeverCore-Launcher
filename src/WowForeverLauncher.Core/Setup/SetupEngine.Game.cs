using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Setup;

/// <summary>The game folder step's findings.</summary>
/// <param name="Game">The game found, when there is one.</param>
/// <param name="Candidates">Folders that fit equally well (<see cref="SetupStatus.NeedsChoice"/>).</param>
/// <param name="Question">Shown with <see cref="SetupStatus.NeedsConfirmation"/>: what the player must agree to.</param>
/// <param name="UntestedBuild">With <see cref="SetupStatus.NeedsConfirmation"/>: the game's build when it is a newer build that may be played untested (see <see cref="SetupEngine.AllowUntested"/>), else -1.</param>
public sealed record GameCheck(GameFolder? Game, IReadOnlyList<string> Candidates, string? Question = null, int UntestedBuild = -1);

public sealed partial class SetupEngine
{
    private static readonly IReadOnlyList<string> None = [];

    /// <summary>
    /// Finds the game: the folder already in <see cref="SetupState.GameDir"/>, else the one saved or recorded by the game's own
    /// installer, else a search of the usual places (up to <see cref="SetupServices.GameSearchBudget"/>).
    /// </summary>
    public Task<SetupResult<GameCheck>> FindGameAsync(SetupState state, CancellationToken cancel = default) => Task.Run(() =>
    {
        if (state.GameDir.Length > 0)
            return Judge(state, state.GameDir, state.GamePicked);

        var finder = services.Finder;
        if (SavedClient.Load(services.ConfigDir) is null)
        {
            // Nothing remembered yet: when the game's installer recorded several equally good clients, the player picks one.
            var recorded = finder.BattleNetClients();
            var recordedTies = GameDirectoryFinder.Ties(finder.SortClients(recorded, recorded));
            if (recordedTies.Count > 1)
            {
                return Result(SetupStatus.NeedsChoice, $"Found {recordedTies.Count} game folders that would work. Choose the one you play with.",
                    new GameCheck(null, recordedTies));
            }
        }
        var known = finder.FindGameDir();
        if (known is not null && ClientBuildInfo.DirRank(known, services.Catalog) >= 0)
            return Judge(state, known, picked: false);

        var clients = finder.FindClients(finder.BattleNetClients(), services.GameSearchBudget, cancel);
        var ties = GameDirectoryFinder.Ties(clients);
        if (ties.Count > 1)
        {
            return Result(SetupStatus.NeedsChoice, $"Found {ties.Count} game folders that would work. Choose the one you play with.",
                new GameCheck(null, ties));
        }
        var pick = clients.FirstOrDefault(c => c.Rank != 99)?.Dir
                   ?? clients.Select(c => c.Dir).FirstOrDefault(d => ClientBuildInfo.GameDirIn(d, services.Catalog) is not null)
                   ?? known;
        if (pick is null)
        {
            return Result(SetupStatus.Failed, "No game folder was found.", new GameCheck(null, None),
                $"Choose the folder by hand. {BuildCatalog.InstallHint}");
        }
        return Judge(state, pick, picked: false);
    }, cancel);

    /// <summary>Judges a folder the player chose by hand; it is kept (and never replaced by an automatic find) when it holds an accepted build.</summary>
    public SetupResult<GameCheck> CheckGameFolder(SetupState state, string folder) => Judge(state, folder.Trim(), picked: true);

    /// <summary>The player agreed to use a game whose build the server is not set up for.</summary>
    public SetupResult<GameCheck> AcceptGameFolder(SetupState state, GameFolder game)
    {
        Choose(state, game, picked: true);
        return Result(SetupStatus.Warning, $"Using the game in {game.Dir} (build {game.Version ?? "unknown"}), which this server is not set up for.",
            new GameCheck(game, None), services.Catalog.BuildAdvice(game.Version));
    }

    /// <summary>
    /// The player agreed to play a newer build untested: records it (the server then lets it in after a restart) and judges the folder again.
    /// </summary>
    public SetupResult<GameCheck> AllowUntested(SetupState state, GameFolder game, int build)
    {
        try
        {
            services.Catalog.Allow(build);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Result(SetupStatus.Failed, $"Build {build} could not be allowed: {e.Message}", new GameCheck(game, None));
        }
        return Judge(state, game.Dir, picked: true);
    }

    private SetupResult<GameCheck> Judge(SetupState state, string folder, bool picked)
    {
        var choice = services.Finder.Evaluate(folder);
        if (choice.Game is not { } game)
        {
            return Result(SetupStatus.Failed, choice.Error ?? $"No game was found in {folder}.", new GameCheck(null, None),
                BuildCatalog.InstallHint);
        }
        if (!choice.NeedsConfirmation)
        {
            Choose(state, game, picked);
            return Result(SetupStatus.Ok, $"Game found: {game.ExePath} (build {game.Version ?? "unknown"}).", new GameCheck(game, None));
        }

        var untested = services.Catalog.UntestedCandidate(game.Version);
        if (untested >= 0)
        {
            var prompt = services.Catalog.UntestedPrompt(game.Dir, untested);
            return Result(SetupStatus.NeedsConfirmation, $"The game in {game.Dir} is build {untested}, newer than this launcher has been tested with.",
                new GameCheck(game, None, prompt, untested));
        }
        return Result(SetupStatus.NeedsConfirmation, $"The game in {game.Dir} is build {game.Version ?? "unknown"}, which this server is not set up for.",
            new GameCheck(game, None, choice.Question));
    }

    private static void Choose(SetupState state, GameFolder game, bool picked)
    {
        state.GameDir = game.Dir;
        state.Game = game;
        state.GamePicked = picked;
    }
}
