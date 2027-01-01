namespace WowForeverLauncher.Core.Settings;

/// <summary>Whether the launcher's animations run: the player's choice, else off on a slow PC.</summary>
public static class Motion
{
    /// <summary>At or under this many processor cores a PC counts as slow.</summary>
    public const int SlowCores = 2;

    /// <summary>Under this much memory (GB) a PC counts as slow.</summary>
    public const int SlowRamGb = 6;

    /// <summary>
    /// True when nothing should move: the player turned the moving background off, or never chose and the PC has
    /// <see cref="SlowCores"/> cores or fewer, or less than <see cref="SlowRamGb"/> GB of memory. <paramref name="ramGb"/> 0 means
    /// unknown and does not count as slow.
    /// </summary>
    public static bool IsStill(bool? moving, int cores, int ramGb)
        => moving is { } chosen ? !chosen : cores <= SlowCores || (ramGb > 0 && ramGb < SlowRamGb);
}
