namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// What the original launcher does about the bot count outside the Bots window: when it starts (the old six bot numbers become the plain
/// Bots lines; a realm with no numbers on a PC under 16 GB gets Low) and before it starts the server (a bot count that is too big for the
/// memory is asked about once per setting).
/// </summary>
public sealed class BotStartupChecks(BotPaths paths, IConfEditor conf)
{
    private readonly BotCountSetting _count = new(conf);
    private readonly BotSwitchSetting _master = new(conf);

    /// <summary>The bot setting the under-16-GB question was last asked for, so it comes once per setting.</summary>
    private string WarnedFile => Path.Combine(paths.HomeDir, "bots-warned.txt");

    /// <summary>
    /// Run at every launcher start, before a server start so the realm reads the result: <see cref="BotCountSetting.MigrateOld"/>, then
    /// <see cref="BotCountSetting.PickForPc"/>. Failures are ignored, as in the original (the file is the player's own).
    /// </summary>
    public void OnLauncherStart(int ramGb)
    {
        try
        {
            _count.MigrateOld();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        try
        {
            _count.PickForPc(ramGb);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The question to ask before a server start, or null when none is due (it fits, or it was asked for this setting already).</summary>
    public BotCountWarning? DueWarning(int ramGb)
    {
        try
        {
            return _count.TooMany(ramGb, _master) is { } warning && warning.Key != Warned() ? warning : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Remembers that the question was asked for this setting.</summary>
    public void MarkWarned(BotCountWarning warning)
    {
        try
        {
            Directory.CreateDirectory(paths.HomeDir);
            File.WriteAllText(WarnedFile, warning.Key + "\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The player agreed to the smaller count: Low is written.</summary>
    public void SwitchToLow()
    {
        try
        {
            _count.Write(0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string Warned()
    {
        try
        {
            return File.Exists(WarnedFile) ? File.ReadAllText(WarnedFile).Trim() : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
