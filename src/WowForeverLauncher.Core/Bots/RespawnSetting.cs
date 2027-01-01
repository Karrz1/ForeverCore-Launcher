namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// Fast respawns (0.1.38): the worldserver's <c>Respawn.DynamicMode</c>. On (1) makes quest mobs, gathering nodes and the open-world mobs of
/// spawn groups 901035/901036 come back sooner the more players are in the zone; off (0) keeps every respawn at its normal time. The realm
/// conf (zz-1-wow-forever-realm.conf, replaced by every update) ships it off since 0.1.38; no file at all means the server's own default,
/// on. The launcher writes the player's choice into its conf block "# Fast respawns: " in zz-9-local.conf, which updates never touch and
/// which is read after the realm conf, so the choice survives updates. The server reads it at start or after <c>.reload config</c>.
/// </summary>
public sealed class RespawnSetting(IConfEditor conf)
{
    public const string Key = "Respawn.DynamicMode";
    public const string Mark = "# Fast respawns: ";

    /// <summary>
    /// The low-level speed-up (percent of the normal respawn time by mob level, 100 = normal), part of the same switch since 0.1.38:
    /// on is the old 50/70/85/100, off is normal time everywhere.
    /// </summary>
    public static readonly IReadOnlyList<string> LevelKeys =
        ["Classic.Respawn.Level1to10Pct", "Classic.Respawn.Level11to20Pct", "Classic.Respawn.Level21to30Pct", "Classic.Respawn.Level31to60Pct"];

    public static readonly IReadOnlyList<string> LevelOn = ["50", "70", "85", "100"];
    public static readonly IReadOnlyList<string> LevelOff = ["100", "100", "100", "100"];

    /// <summary>The file the launcher writes (zz-9-local.conf).</summary>
    public string LocalConfPath => conf.LocalConfPath;

    /// <param name="On">What the server will use: true unless a file sets 0.</param>
    /// <param name="LaterFile">Another conf file sets it too and wins.</param>
    public sealed record State(bool On, string? LaterFile);

    public State Read()
    {
        var read = conf.Read([Key, .. LevelKeys]);
        return new State(IsOn(read.Values[0]), read.LaterFile);
    }

    /// <summary>No line (or a value the server cannot read, which it replaces by its default 1) is on; only 0 is off.</summary>
    public static bool IsOn(string? value) => value is null || value.Trim() != "0";

    /// <summary>Writes the dynamic respawns and the low-level speed-up together; the same keys elsewhere in zz-9-local.conf are replaced.</summary>
    public ConfWriteResult Write(bool on)
        => conf.Write(new ConfBlock(Mark, (on ? "on" : "off") + " (set by the launcher's Fast respawns button on the Settings tab)",
            [Key, .. LevelKeys], [on ? "1" : "0", .. on ? LevelOn : LevelOff]));
}
