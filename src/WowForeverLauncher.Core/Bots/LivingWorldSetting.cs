using System.Text;

namespace WowForeverLauncher.Core.Bots;

/// <summary>How well this PC's memory fits Living world.</summary>
public enum LivingWorldFit
{
    /// <summary>The memory could not be read.</summary>
    Unknown,
    /// <summary>Under <see cref="LivingWorldSetting.MinRamGb"/>: not offered.</summary>
    TooSmall,
    /// <summary>From <see cref="LivingWorldSetting.MinRamGb"/> to under <see cref="LivingWorldSetting.ComfortRamGb"/>: works, but other big programs should be closed.</summary>
    Tight,
    /// <summary><see cref="LivingWorldSetting.ComfortRamGb"/> or more.</summary>
    Fine,
}

/// <summary>
/// Living world: the bots fill the whole continent the players are on (Eastern Kingdoms or Kalimdor), not only the area around them.
/// About 600 bots stay awake and keep levelling, travelling and standing in towns far from the player. The server then uses about 6 to 7 GB
/// of memory (Normal: 4 to 5 GB).
/// <para>
/// The bot numbers stay in the launcher's own block (Bots.* in zz-9-local.conf, see <see cref="BotCountSetting.LivingValues"/>). The
/// world-wide filler keys live in a file of their own, <see cref="FileName"/>: the realm's zz-forever-bots.conf sets
/// Playerbot.World.GlobalFill = 0 and is read after zz-9-local.conf, so the keys must come from a file read later still. The name sorts after
/// zz-forever-*.conf and before zz-zzz-local.conf, so a player's own zz-zzz-local.conf still wins. Updates never copy *.conf files, so the
/// file stays until the player picks another bot setting.
/// </para>
/// </summary>
public sealed class LivingWorldSetting(string confDir)
{
    public const string FileName = "zz-zz-living-world.conf";

    /// <summary>Under this much memory Living world is not offered.</summary>
    public const int MinRamGb = 16;

    /// <summary>From this much memory on, Living world needs no word of warning.</summary>
    public const int ComfortRamGb = 24;

    /// <summary>The filler keys the file sets (the bot module's names; the server ships them in 0.1.42 with FollowContinent = 0).</summary>
    public static readonly IReadOnlyList<string> Keys =
    [
        "Playerbot.World.GlobalFill",
        "Playerbot.World.GlobalPerTick",
        "Playerbot.World.FollowContinent",
        "Playerbot.World.FollowContinentDrainPerTick",
        "Playerbot.World.FollowContinentMaxGrids",
    ];

    /// <summary>The values the setting was tested with.</summary>
    public static readonly IReadOnlyList<string> Values = ["1", "8", "1", "2", "400"];

    private static readonly UTF8Encoding Utf8 = new(false);

    public string FilePath => Path.Combine(confDir, FileName);

    public bool IsOn => File.Exists(FilePath);

    public static LivingWorldFit Fit(int ramGb)
        => ramGb <= 0 ? LivingWorldFit.Unknown
            : ramGb < MinRamGb ? LivingWorldFit.TooSmall
            : ramGb < ComfortRamGb ? LivingWorldFit.Tight
            : LivingWorldFit.Fine;

    /// <summary>The whole file, as the launcher writes it.</summary>
    public static string Text()
    {
        var text = new StringBuilder();
        text.Append("[worldserver]\n");
        text.Append("# Living world (written by the launcher's Bots window; pick another bot setting there to turn it off, or delete this file).\n");
        text.Append("# The bots fill the whole continent the players are on, not only the area around them: about 600 stay awake and keep\n");
        text.Append("# levelling far from you. Bots on a continent nobody is on log out a few at a time, so the other continent fills when you travel.\n");
        text.Append("# Needs 16 GB of memory or more: the server uses about 6 to 7 GB. The bot numbers are in zz-9-local.conf.\n");
        for (var i = 0; i < Keys.Count; i++)
            text.Append(Keys[i]).Append(" = ").Append(Values[i]).Append('\n');
        return text.ToString();
    }

    public void TurnOn()
    {
        Directory.CreateDirectory(confDir);
        File.WriteAllText(FilePath, Text(), Utf8);
    }

    /// <summary>Removes the file; true when there was one.</summary>
    public bool TurnOff()
    {
        if (!File.Exists(FilePath))
            return false;
        File.Delete(FilePath);
        return true;
    }
}
