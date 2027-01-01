namespace WowForeverLauncher.Core.Bots;

/// <summary>The master switch (Playerbot.Enable) and the lines that make the server a plain one while it is off.</summary>
public sealed class BotSwitchSetting(IConfEditor conf)
{
    public const string Key = "Playerbot.Enable";
    private const string OnMark = "# Bots on or off: the launcher's Bots window changes this";
    public const string OffMark = "# Bots off: plain server, no auction house bot, stock pathing (the launcher's Bots window takes these out when the bots are on)";
    private const string Yours = " | yours before: ";
    private const string BackMark = "# Your own lines, back after the bots were turned on again in the launcher";

    public static readonly IReadOnlyList<string> OffKeys =
    [
        "AuctionHouseBot.Seller.Enabled", "AuctionHouseBot.Buyer.Enabled", "AuctionHouseBot.Account",
        "Pathfinding.SlopeCoefficient", "HandcraftedRoads.Enable", "RoadGraph.Enable",
    ];

    private static readonly IReadOnlyList<string> OffStock = ["0", "0", "0", "0.0", "0", "0"];

    public static bool IsOffValue(string? value)
        => value?.Trim().Trim('"').Trim().ToLowerInvariant() is "0" or "n" or "no" or "off" or "false";

    /// <param name="LaterFile">Another conf file sets Playerbot.Enable too and wins.</param>
    public sealed record State(bool On, string? LaterFile);

    public State Read()
    {
        var read = conf.Read([Key]);
        return new State(!IsOffValue(read.Values[0]), read.LaterFile);
    }

    public bool IsOn => Read().On;

    public ConfWriteResult Write(bool on)
    {
        var result = conf.SetInPlace(OnMark, [Key], [on ? "1" : "0"]);
        var tidied = result.Tidied;
        var laterOff = result.LaterOff.ToList();
        if (on)
        {
            var kept = Kept(conf.RemoveBlock(OffMark, OffKeys));
            if (kept.Count > 0)
            {
                var keys = kept.Select(l => l[..l.IndexOf('=')].Trim()).ToList();
                var values = kept.Select(l => l[(l.IndexOf('=') + 1)..].Trim()).ToList();
                tidied += conf.Write(new ConfBlock(BackMark, "", keys, values)).Tidied;
            }
        }
        else
        {
            var previous = conf.ReadLocalLines().FirstOrDefault(l => l.StartsWith(OffMark, StringComparison.Ordinal));
            var kept = Kept(previous);
            foreach (var line in conf.OwnLines(OffMark, OffKeys))
                if (!kept.Contains(line))
                    kept.Add(line);
            var note = kept.Count > 0 ? Yours + string.Join("; ", kept) : "";
            var off = conf.Write(new ConfBlock(OffMark, note, OffKeys, OffStock));
            tidied += off.Tidied;
            laterOff.AddRange(off.LaterOff.Where(f => !laterOff.Contains(f)));
        }
        return new ConfWriteResult(tidied, laterOff);
    }

    /// <summary>The player's own lines the off block remembers in its comment, so turning the bots on again can give them back.</summary>
    private static List<string> Kept(string? note)
    {
        var kept = new List<string>();
        if (note is null)
            return kept;
        var at = note.IndexOf(Yours, StringComparison.Ordinal);
        if (at < 0)
            return kept;
        kept.AddRange(note[(at + Yours.Length)..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        return kept;
    }
}
