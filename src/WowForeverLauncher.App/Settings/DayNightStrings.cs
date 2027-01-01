using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Settings;

/// <summary>Texts of the Day and night speed window (0.1.37; marked experimental in 0.1.40: live only sends normal speed, and a faster
/// clock does not move the sky on every client, a player 2026-11-22) and its button on the Settings tab. English and Russian; the shared texts ("Close", "Could not save: ...") come from the <see cref="LocalizationTable"/>.</summary>
internal static class DayNightStrings
{
    private static readonly Dictionary<string, (string En, string Ru)> Table = new()
    {
        ["btn.daycycle"] = ("Day and night...", "День и ночь..."),
        ["day.title"] = ("Day and night speed (experimental)", "Скорость дня и ночи (эксперимент)"),
        ["day.what"] = ("Experimental: this speeds up the realm's in-game clock, but the sky in the game may not follow it (the clock runs fast while it does not get lighter or darker). 1x (normal) is the default, as on live. Events, resets and respawns keep the real clock.",
            "Эксперимент: ускоряет игровые часы мира, но небо в игре может за ними не успевать (часы идут быстро, а светлее или темнее не становится). 1x (обычно) стоит по умолчанию, как на live. События, сбросы и возрождение идут по настоящему времени."),
        ["day.x1"] = ("1x (normal)", "1x (обычно)"),
        ["day.x2"] = ("2x", "2x"),
        ["day.x3"] = ("3x", "3x"),
        ["day.x5"] = ("5x", "5x"),
        ["day.x10"] = ("10x", "10x"),
        ["day.now"] = ("Now: {0}. One day takes {1} hours.", "Сейчас: {0}. Один день длится {1} ч."),
        ["day.own"] = ("Now: your own speed = {0}. Choosing one above replaces it.", "Сейчас: ваша скорость = {0}. Выбор выше заменит её."),
        ["day.later"] = ("But {0} sets the speed too and wins: take that line out of it.", "Но {0} тоже задаёт скорость и побеждает: уберите оттуда эту строку."),
        ["day.time"] = ("In the game you can also type .time day, .time night or .time auto for your own character.",
            "В игре можно также набрать .time day, .time night или .time auto для своего персонажа."),
        ["day.saved"] = ("Saved: {0}.", "Сохранено: {0}."),
        ["day.restart"] = ("A running server restarts when you close this window, so the new speed takes effect.",
            "Работающий сервер перезапустится, когда вы закроете это окно, чтобы новая скорость заработала."),
    };

    private static readonly string[] SpeedKeys = ["day.x1", "day.x2", "day.x3", "day.x5", "day.x10"];

    public static string T(string key)
    {
        return Table.TryGetValue(key, out var entry) ? Localizer.Pick("DayNightStrings.cs", key, entry) : Localizer.Current.T(key);
    }

    public static string T(string key, params object[] args)
    {
        var text = T(key);
        try
        {
            return string.Format(text, args);
        }
        catch (FormatException)
        {
            return text;
        }
    }

    /// <summary>"1x (normal)", "2x" or "3x" (index into <see cref="DayCycleSetting.Values"/>) in the UI language.</summary>
    public static string SpeedName(int index) => T(SpeedKeys[index]);
}
