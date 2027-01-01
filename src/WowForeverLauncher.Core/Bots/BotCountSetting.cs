using System.Globalization;

namespace WowForeverLauncher.Core.Bots;

/// <summary>What the bot count is set to now.</summary>
/// <param name="Preset">0..2 = Low/Normal/High, <see cref="BotCountSetting.Off"/>, <see cref="BotCountSetting.Living"/>, <see cref="BotCountSetting.Custom"/> (own numbers) or <see cref="BotCountSetting.NoLines"/> (no Bots lines at all).</param>
/// <param name="Numbers">Reserve, active cap, per zone, in city.</param>
/// <param name="LaterFile">Another conf file sets bot numbers too and wins.</param>
/// <param name="LivingFile">The Living world file (<see cref="LivingWorldSetting.FileName"/>) is there, whatever the numbers are.</param>
public sealed record BotCountState(int Preset, IReadOnlyList<string> Numbers, string? LaterFile, bool LivingFile = false);

/// <summary>The launcher asks the player to pick a smaller bot count: this PC has too little memory for the one in use.</summary>
/// <param name="Key">Stable id of the setting that was warned about, so the question is asked once per setting.</param>
/// <param name="Setting">Human name of the setting, e.g. "Normal".</param>
public sealed record BotCountWarning(string Key, string Setting)
{
    public string Message(int ramGb)
        => $"This PC has {ramGb} GB of memory. Bots are set to {Setting}, which is made for 16 GB or more: the server, its bots and the game together can fill the memory and make the whole PC freeze.";
}

/// <summary>
/// How many wandering bots live in the world (Bots.* keys), as presets Low, Normal, High, Living world, or Off. Living world is High's
/// numbers with 600 awake, plus the <see cref="LivingWorldSetting"/> file that spreads them over the whole continent.
/// </summary>
public sealed class BotCountSetting(IConfEditor conf)
{
    public const string SizeKey = "Bots.Size";
    public const string Mark = "# Bots (";
    public const int Off = 3, Living = 4, Custom = -1, NoLines = -2;
    public const string OffWord = "Off";

    public static readonly IReadOnlyList<string> Keys = ["Bots.Reserve", "Bots.ActiveCap", "Bots.PerZone", "Bots.InCity"];

    public static readonly IReadOnlyList<IReadOnlyList<string>> Values =
    [
        ["600", "120", "15-25", "50"],
        ["1500", "250", "30-45", "80"],
        ["3000", "500", "50-70", "120"],
    ];

    public static readonly IReadOnlyList<string> Names = ["Low", "Normal", "High"];

    /// <summary>Living world's numbers: as High, with 600 awake (bots all over the continent).</summary>
    public static readonly IReadOnlyList<string> LivingValues = ["3000", "600", "50-70", "120"];

    public const string LivingName = "Living world";

    private readonly LivingWorldSetting _living = new(Path.GetDirectoryName(conf.LocalConfPath) ?? ".");

    /// <summary>The Living world file next to the launcher's conf.</summary>
    public LivingWorldSetting LivingWorld => _living;

    /// <summary>The four numbers of a preset (Low, Normal, High or Living world).</summary>
    public static IReadOnlyList<string> NumbersOf(int preset) => preset == Living ? LivingValues : Values[preset];

    public static readonly IReadOnlyList<string> OldKeys =
    [
        "Playerbot.World.MaxBots", "Playerbot.World.BotsPerPlayer", "Playerbot.World.CityBots", "Playerbot.World.ZoneBots",
        "Playerbot.World.PoolMax", "Playerbot.World.RssBudgetMb",
    ];

    private static readonly IReadOnlyList<string> OldMarks = ["# Bot numbers: "];

    private static readonly int[][] OldValues =
    [
        [120, 60, 60, 20, 300, 3500],
        [250, 150, 120, 32, 700, 6000],
        [450, 300, 250, 56, 1500, 9000],
    ];

    private static IReadOnlyList<string> AllKeys => [SizeKey, .. Keys];

    public static string Name(int preset) => preset == Off ? "Off" : preset == Living ? LivingName : Names[preset];

    public static bool IsOff(string? value)
        => value?.Trim().Trim('"').Trim().ToLowerInvariant() is "off" or "none" or "0" or "zero";

    /// <summary>The preset that fits the memory: Low under 16 GB, Normal to 30 GB, High above. Normal when the memory is unknown.</summary>
    public static int Recommended(int ramGb) => ramGb <= 0 ? 1 : ramGb < 16 ? 0 : ramGb < 30 ? 1 : 2;

    private static int SizeIndex(string? value)
        => value is null ? -1 : Array.FindIndex(Names.ToArray(), n => string.Equals(n, value.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string[] InUse(string?[] have)
    {
        var size = SizeIndex(have[0]);
        if (size < 0)
            size = 1;
        return Keys.Select((_, i) => have[i + 1]?.Replace(" ", "") ?? Values[size][i]).ToArray();
    }

    private static int MatchingPreset(IReadOnlyList<string> numbers)
    {
        for (var i = 0; i < Values.Count; i++)
            if (Values[i].SequenceEqual(numbers))
                return i;
        return Custom;
    }

    public BotCountState Read()
    {
        var read = conf.Read(AllKeys);
        if (read.Values.All(v => v is null))
            return new BotCountState(NoLines, Keys.Select(_ => "").ToArray(), read.LaterFile);
        var numbers = InUse(read.Values);
        var living = _living.IsOn;
        var preset = IsOff(read.Values[0]) ? Off : MatchingPreset(numbers);
        if (living && preset == Custom && LivingValues.SequenceEqual(numbers))
            preset = Living;
        return new BotCountState(preset, numbers, read.LaterFile, living);
    }

    public static string Describe(IReadOnlyList<string> numbers)
        => $"up to {(string.IsNullOrEmpty(numbers[1]) ? "?" : numbers[1])} awake, {(string.IsNullOrEmpty(numbers[2]) ? "?" : numbers[2])} per zone, {(string.IsNullOrEmpty(numbers[3]) ? "?" : numbers[3])} in a city";

    public ConfWriteResult Write(int preset)
    {
        if (preset == Living)
        {
            var result = conf.Write(new ConfBlock(Mark, Note(Living), Keys, LivingValues) { Drop = [SizeKey, .. OldKeys], OldMarks = OldMarks });
            _living.TurnOn();
            return result;
        }
        _living.TurnOff();
        if (preset == Off)
            return conf.Write(new ConfBlock(Mark, Note(Off), [SizeKey], [OffWord]) { Drop = [.. Keys, .. OldKeys], OldMarks = OldMarks });
        return conf.Write(new ConfBlock(Mark, Note(preset), Keys, Values[preset]) { Drop = [SizeKey, .. OldKeys], OldMarks = OldMarks });
    }

    private static string Note(int preset)
        => preset == Off
            ? "Off): no world bots; your own, dungeon and battleground bots still come; the launcher's Bots button changes this"
            : preset == Living
                ? $"{LivingName}): the launcher's Bots button changes these four; {LivingWorldSetting.FileName} spreads the bots over the whole continent"
                : $"{(preset >= 0 ? Names[preset] : "your own numbers")}): the launcher's Bots button changes these four";

    /// <summary>If a later file also sets bot numbers, takes them into the launcher's block and turns the later lines off.</summary>
    public IReadOnlyList<string> Adopt()
        => conf.Adopt(Mark, have =>
        {
            if (IsOff(have[0]))
                return Note(Off);
            var numbers = InUse(have);
            var preset = MatchingPreset(numbers);
            return Note(preset == Custom && _living.IsOn && LivingValues.SequenceEqual(numbers) ? Living : preset);
        }, AllKeys);

    /// <summary>
    /// Old Playerbot.World.* numbers become the nearest preset (once: nothing happens when Bots.* lines already exist).
    /// Returns the preset written, or -1 when there was nothing to migrate.
    /// </summary>
    public int MigrateOld()
    {
        if (!File.Exists(conf.LocalConfPath))
            return -1;
        var found = OldKeys.Select(_ => -1).ToArray();
        var any = false;
        var sections = 0;
        foreach (var raw in conf.ReadLocalLines())
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                if (++sections > 1)
                    break;
                continue;
            }
            var eq = line.IndexOf('=');
            if (line.StartsWith('#') || eq <= 0)
                continue;
            var key = line[..eq].Trim();
            if (key.StartsWith("Bots.", StringComparison.OrdinalIgnoreCase))
                return -1;
            var index = OldKeys.ToList().FindIndex(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                continue;
            any = true;
            if (int.TryParse(line[(eq + 1)..].Trim().Trim('"'), CultureInfo.InvariantCulture, out var number))
                found[index] = number;
        }
        if (!any)
            return -1;

        var preset = Array.FindIndex(OldValues, v => v.SequenceEqual(found));
        if (preset < 0)
        {
            preset = 1;
            if (found[0] >= 0)
                for (var i = 0; i < OldValues.Length; i++)
                    if (Math.Abs(OldValues[i][0] - found[0]) < Math.Abs(OldValues[preset][0] - found[0]))
                        preset = i;
        }
        Write(preset);
        return preset;
    }

    /// <summary>A fresh install on a PC with under 16 GB gets Low by itself. True when it was written.</summary>
    public bool PickForPc(int ramGb)
    {
        if (ramGb <= 0 || Recommended(ramGb) != 0 || !File.Exists(conf.LocalConfPath))
            return false;
        if (Read().Preset != NoLines)
            return false;
        if (conf.Read(OldKeys).Values.Any(v => v is not null))
            return false;
        Write(0);
        return true;
    }

    /// <summary>Set when the master switch is on and the bot count is more than a PC with under 16 GB should run.</summary>
    public BotCountWarning? TooMany(int ramGb, BotSwitchSetting master)
    {
        if (ramGb <= 0 || Recommended(ramGb) != 0 || !master.IsOn)
            return null;
        var state = Read();
        switch (state.Preset)
        {
            case 0 or Off:
                return null;
            case 1 or 2:
                return new BotCountWarning(Names[state.Preset], Names[state.Preset]);
            case Living:
                return new BotCountWarning(LivingName, LivingName);
            case NoLines:
                return new BotCountWarning("default", "Normal (the server's default)");
            default:
                if (!int.TryParse(state.Numbers[1], out var awake) || awake <= int.Parse(Values[0][1], CultureInfo.InvariantCulture))
                    return null;
                return new BotCountWarning($"own{awake}", $"your own numbers (up to {awake} awake)");
        }
    }
}
