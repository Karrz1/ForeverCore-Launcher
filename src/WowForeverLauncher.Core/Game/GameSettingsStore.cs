using System.Globalization;
using WowForeverLauncher.Core.Config;

namespace WowForeverLauncher.Core.Game;

/// <summary>A server rate the player can change: shown under <paramref name="LabelKey"/> (Localizer key), applied to every one of <paramref name="Keys"/>.</summary>
public sealed record RateSetting(string LabelKey, float Default, float Min, params string[] Keys);

/// <summary>What the Game settings window shows. <see cref="RateTexts"/> has "" where the keys of one rate disagree (mixed).</summary>
/// <param name="SkillPreset">Index into <see cref="GameSettingsStore.SkillPresets"/>, or -1 when the skill chances are the player's own.</param>
/// <param name="OverriddenBy">A conf file applied after the launcher's drop-in that sets one of the keys, so saving would not take effect without turning it off.</param>
public sealed record GameSettingsState(IReadOnlyList<string> RateTexts, int SkillPreset, IReadOnlyList<string> SkillValues, bool MailInstant, string? OverriddenBy);

/// <summary>What the player typed/picked. <see cref="RateTexts"/> are in the order of <see cref="GameSettingsStore.Rates"/>.</summary>
public sealed record GameSettingsEdit(IReadOnlyList<string> RateTexts, int SkillPreset, bool MailInstant);

public enum GameSettingsSaveStatus { Saved, NothingChanged, InvalidNumber }

/// <param name="BadRate">Index into <see cref="GameSettingsStore.Rates"/> of the first rate that is not a valid number, when <see cref="Status"/> is InvalidNumber.</param>
public sealed record GameSettingsSaveResult(GameSettingsSaveStatus Status, int BadRate, ConfChange? Change);

/// <summary>
/// The server rates of the Game settings window (XP, drops, gold, reputation, auction house, mail, crafting skill chances), kept in
/// the launcher's worldserver drop-in. (The client's own CVars are <see cref="ClientConfig"/>.)
/// </summary>
public sealed class GameSettingsStore(ConfFile conf)
{
    public const float MaxRate = 100f;
    public const string MailKey = "MailDeliveryDelay", MailNormal = "3600", MailInstantValue = "0";
    public const string Mark = "# Game settings, set in the launcher (Server > Bots / settings > Game settings)";

    public static IReadOnlyList<RateSetting> Left { get; } =
    [
        new("game.xp", 1f, 0f, "Rate.XP.Kill", "Rate.XP.Quest", "Rate.XP.Explore"),
        new("game.drops", 1f, 0f, "Rate.Drop.Item.Poor", "Rate.Drop.Item.Normal", "Rate.Drop.Item.Uncommon", "Rate.Drop.Item.Rare",
            "Rate.Drop.Item.Epic", "Rate.Drop.Item.Legendary", "Rate.Drop.Item.Artifact", "Rate.Drop.Item.Referenced"),
        new("game.gold", 1f, 0f, "Rate.Drop.Money"),
        new("game.rep", 1f, 0f, "Rate.Reputation.Gain"),
        new("game.honor", 1f, 0f, "Rate.Honor"),
        new("game.discovery", 1f, 0f, "Rate.Skill.Discovery"),
    ];

    public static IReadOnlyList<RateSetting> Right { get; } =
    [
        new("game.mining", 1f, 0f, "Rate.Mining.Amount"),
        new("game.deposit", 1f, 0f, "Rate.Auction.Deposit"),
        new("game.cut", 1f, 0f, "Rate.Auction.Cut"),
        new("game.auctiontime", 1f, 0.01f, "Rate.Auction.Time"),
    ];

    /// <summary>Left column followed by right column; the order of every <c>RateTexts</c> list.</summary>
    public static IReadOnlyList<RateSetting> Rates { get; } = [.. Left, .. Right];

    /// <summary>Chance (%) to gain a skill point crafting an orange / yellow / green / grey recipe.</summary>
    public static IReadOnlyList<string> SkillKeys { get; } = ["SkillChance.Orange", "SkillChance.Yellow", "SkillChance.Green", "SkillChance.Grey"];

    public static IReadOnlyList<string> SkillPresetNameKeys { get; } = ["game.skill.normal", "game.skill.easy", "game.skill.veryeasy"];

    public static IReadOnlyList<IReadOnlyList<string>> SkillPresets { get; } =
    [
        ["100", "75", "25", "0"],
        ["100", "100", "75", "0"],
        ["100", "100", "100", "25"],
    ];

    /// <summary>Every conf key the window reads or writes.</summary>
    public static IReadOnlyList<string> AllKeys { get; } = [.. Rates.SelectMany(r => r.Keys), .. SkillKeys, MailKey];

    public static string Format(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Parses a rate typed with '.' or ','; false when it is not a number or lies outside [<paramref name="min"/>, <see cref="MaxRate"/>].</summary>
    public static bool TryParseRate(string? text, float min, out float value)
    {
        var normalized = (text ?? "").Trim().Replace(',', '.');
        return float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= min && value <= MaxRate;
    }

    /// <summary>The texts the window starts with after "Standard values".</summary>
    public static GameSettingsEdit Standard() => new([.. Rates.Select(r => Format(r.Default))], 0, false);

    public GameSettingsState Load()
    {
        var read = conf.Read(AllKeys);
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < AllKeys.Count; i++)
            values[AllKeys[i]] = read.Values[i];

        var texts = new List<string>();
        foreach (var rate in Rates)
        {
            var perKey = rate.Keys.Select(k => values[k] is { } v && TryParseRate(v, 0f, out var number) ? Format(number) : Format(rate.Default)).ToList();
            texts.Add(perKey.All(t => t == perKey[0]) ? perKey[0] : "");
        }

        var skill = SkillKeys.Select((k, i) => values[k] ?? SkillPresets[0][i]).ToList();
        int preset = -1;
        for (int p = 0; p < SkillPresets.Count && preset < 0; p++)
            if (SkillPresets[p].SequenceEqual(skill))
                preset = p;

        bool mailInstant = (values[MailKey] ?? MailNormal).Trim() == MailInstantValue;
        return new GameSettingsState(texts, preset, skill, mailInstant, read.OverriddenBy);
    }

    /// <summary>
    /// The conf lines an edit changes against what <paramref name="shown"/> displayed: untouched and emptied boxes are left alone,
    /// the skill preset and mail switch only when they differ. BadRate is the index of the first invalid typed rate (lists empty), else -1.
    /// </summary>
    public static (List<string> Keys, List<string> Values, int BadRate) Diff(GameSettingsState shown, GameSettingsEdit edit)
    {
        var keys = new List<string>();
        var values = new List<string>();
        for (int i = 0; i < Rates.Count; i++)
        {
            var text = edit.RateTexts[i].Trim();
            if (text == shown.RateTexts[i] || text.Length == 0)
                continue;
            if (!TryParseRate(text, Rates[i].Min, out var number))
                return ([], [], i);
            foreach (var key in Rates[i].Keys)
            {
                keys.Add(key);
                values.Add(Format(number));
            }
        }
        if (edit.SkillPreset != shown.SkillPreset && edit.SkillPreset >= 0 && edit.SkillPreset < SkillPresets.Count)
        {
            keys.AddRange(SkillKeys);
            values.AddRange(SkillPresets[edit.SkillPreset]);
        }
        if (edit.MailInstant != shown.MailInstant)
        {
            keys.Add(MailKey);
            values.Add(edit.MailInstant ? MailInstantValue : MailNormal);
        }
        return (keys, values, -1);
    }

    public GameSettingsSaveResult Save(GameSettingsState shown, GameSettingsEdit edit)
    {
        var (keys, values, bad) = Diff(shown, edit);
        if (bad >= 0)
            return new GameSettingsSaveResult(GameSettingsSaveStatus.InvalidNumber, bad, null);
        if (keys.Count == 0)
            return new GameSettingsSaveResult(GameSettingsSaveStatus.NothingChanged, -1, null);
        return new GameSettingsSaveResult(GameSettingsSaveStatus.Saved, -1, conf.SetInPlace(Mark, keys, values));
    }
}
