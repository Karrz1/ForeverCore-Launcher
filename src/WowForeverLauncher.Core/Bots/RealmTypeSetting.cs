namespace WowForeverLauncher.Core.Bots;

/// <summary>The realm's GameType (normal, PvP, RP, RP-PvP, FFA), kept in the launcher's conf block "# Realm type: ".</summary>
public sealed class RealmTypeSetting(IConfEditor conf)
{
    public const string Key = "GameType";
    public const string Mark = "# Realm type: ";
    public const int Unknown = -1;

    /// <summary>GameType numbers in display order.</summary>
    public static readonly IReadOnlyList<int> Values = [0, 1, 6, 8, 16];
    public static readonly IReadOnlyList<string> Names = ["Normal", "PvP", "RP", "RP-PvP", "FFA PvP"];

    public static readonly IReadOnlyList<string> Descriptions =
    [
        "Players of the other faction can attack you only when you turn PvP on yourself.",
        "In contested zones and enemy lands players of the other faction can attack you at any time.",
        "Role-play realm; fighting players works as on Normal.",
        "Role-play realm; fighting players works as on PvP.",
        "Everyone can attack everyone outside cities and inns, your own faction too. The realm list shows it as PvP.",
    ];

    /// <param name="Index">Position in <see cref="Values"/>, or <see cref="Unknown"/> for a GameType the launcher does not offer.</param>
    /// <param name="GameType">The number the server uses (0 when no file sets it).</param>
    /// <param name="LaterFile">Another conf file sets GameType too and wins.</param>
    public sealed record State(int Index, int GameType, string? LaterFile);

    public State Read()
    {
        var read = conf.Read([Key]);
        var gameType = 0;
        if (read.Values[0] is { } text && !int.TryParse(text, out gameType))
            return new State(Unknown, 0, read.LaterFile);
        // 4 is the old name of the normal type
        return new State(gameType == 4 ? 0 : IndexOf(gameType), gameType, read.LaterFile);
    }

    /// <summary>A new character must belong to the account's faction here (PvP, RP-PvP and FFA realms).</summary>
    public static bool OneFaction(int index) => Values[index] is 1 or 8 or 16;

    public static int IndexOf(int gameType)
    {
        for (var i = 0; i < Values.Count; i++)
            if (Values[i] == gameType)
                return i;
        return Unknown;
    }

    public ConfWriteResult Write(int index)
        => conf.Write(new ConfBlock(Mark, Note(index), [Key], [Values[index].ToString(System.Globalization.CultureInfo.InvariantCulture)]));

    /// <summary>If a later file also sets GameType, takes its value into the launcher's block and turns the later line off.</summary>
    public IReadOnlyList<string> Adopt()
        => conf.Adopt(Mark, have => Note(int.TryParse(have[0] ?? "", out var type) ? (type == 4 ? 0 : IndexOf(type)) : Unknown), [Key]);

    private static string Note(int index)
        => $"{(index >= 0 ? Names[index] : "your own GameType")} (set by the launcher's Realm type button; choose there to change it)";
}
