using Avalonia.Controls;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Bots;

/// <summary>
/// The two bot-count checks the original's main window makes outside the Bots window. Call <see cref="OnLauncherStart"/> once when the
/// launcher opens, before any server start, and <see cref="WarnTooManyAsync"/> right before the launcher starts the server.
/// </summary>
public static class BotStartup
{
    private static BotStartupChecks? Checks(LauncherSettings settings)
    {
        var paths = BotPaths.Default(settings);
        return paths.HasServer ? new BotStartupChecks(paths, new LocalConfEditor(paths.ServerDir)) : null;
    }

    /// <summary>The old six bot numbers become the plain Bots lines; a realm with no numbers on a PC under 16 GB gets Low.</summary>
    public static void OnLauncherStart(LauncherSettings settings)
        => Checks(settings)?.OnLauncherStart(HardwareProbe.RamGb());

    /// <summary>
    /// A PC under 16 GB with more bots than Low: asked once per setting before a start, Yes writes Low. The server starts either way
    /// (the caller starts it after this returns): the player may know better, and the Bots button changes it later.
    /// </summary>
    public static async Task WarnTooManyAsync(Window? owner, LauncherSettings settings)
    {
        if (Checks(settings) is not { } checks)
            return;
        var ramGb = HardwareProbe.RamGb();
        if (checks.DueWarning(ramGb) is not { } warning)
            return;
        checks.MarkWarned(warning);
        var l = Localizer.Current;
        var message = l.T("bots.toomany", ramGb, SettingName(warning));
        if (await BotDialogs.ConfirmAsync(owner, message, BotStrings.T("yes"), BotStrings.T("no")))
            checks.SwitchToLow();
    }

    /// <summary>The warned-about setting in the UI language: Normal, High, the server's default, or "your own numbers (up to N awake)".</summary>
    private static string SettingName(BotCountWarning warning)
    {
        var l = Localizer.Current;
        var preset = BotCountSetting.Names.ToList().IndexOf(warning.Key);
        if (preset >= 0)
            return BotStrings.BotCountName(preset);
        if (warning.Key == BotCountSetting.LivingName)
            return BotStrings.BotCountName(BotCountSetting.Living);
        if (warning.Key == "default")
            return l.T("bots.default");
        return warning.Key.StartsWith("own", StringComparison.Ordinal) && int.TryParse(warning.Key.AsSpan(3), out var awake)
            ? l.T("bots.ownsize", awake)
            : warning.Setting;
    }
}
