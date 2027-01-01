using System.Globalization;

namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// Day and night speed (0.1.37): how fast the realm's sky runs, 1x (a day takes 24 h), 2x (12 h), 3x (8 h),
/// 5x (4.8 h) or 10x (2.4 h) (5x and 10x since 18 Nov). The worldserver's
/// <c>Forever.DayCycle.Speed</c> sits in the launcher's conf block "# Day and night speed: ", the same way the realm type's GameType does.
/// No line means 1. The server takes 1-24 and reads it only at start, so a running realm restarts after a change. Everyone sees the same
/// sky; events, resets and respawns keep the real clock. Players can also type .time day, .time night or .time auto for their own character.
/// </summary>
public sealed class DayCycleSetting(IConfEditor conf)
{
    public const string Key = "Forever.DayCycle.Speed";
    public const string Mark = "# Day and night speed: ";
    public const int Unknown = -1;

    /// <summary>Speeds the launcher offers, in display order.</summary>
    public static readonly IReadOnlyList<int> Values = [1, 2, 3, 5, 10];

    public static readonly IReadOnlyList<string> Names = ["1x (normal)", "2x", "3x", "5x", "10x"];

    /// <param name="Index">Position in <see cref="Values"/>, or <see cref="Unknown"/> for a speed the launcher does not offer.</param>
    /// <param name="Speed">The speed the server will use at its next start (1 when no file sets it; 0 when the value is not a number).</param>
    /// <param name="LaterFile">Another conf file sets the speed too and wins.</param>
    public sealed record State(int Index, int Speed, string? LaterFile);

    public State Read()
    {
        var read = conf.Read([Key]);
        var speed = 1;
        if (read.Values[0] is { } text && !int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out speed))
            return new State(Unknown, 0, read.LaterFile);
        return new State(IndexOf(speed), speed, read.LaterFile);
    }

    public static int IndexOf(int speed)
    {
        for (var i = 0; i < Values.Count; i++)
            if (Values[i] == speed)
                return i;
        return Unknown;
    }

    /// <summary>Hours one day takes at this speed, as shown: "24", "12", "8", "4.8", "2.4".</summary>
    public static string Hours(int index) => (24.0 / Values[index]).ToString("0.#", CultureInfo.InvariantCulture);

    public ConfWriteResult Write(int index)
        => conf.Write(new ConfBlock(Mark, Note(index), [Key], [Values[index].ToString(CultureInfo.InvariantCulture)]));

    private static string Note(int index)
        => $"{(index >= 0 ? Names[index] : "your own speed")} (set by the launcher's Day and night button; choose there to change it)";
}
