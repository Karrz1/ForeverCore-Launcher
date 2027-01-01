using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Setup;

/// <summary>The rules for a Battle.net account made through the world server's console, and how to read the server's answer.</summary>
public static partial class AccountCommand
{
    /// <summary>The login server adds this to a name typed without an @, so such an account logs in with the plain name too.</summary>
    public const string DefaultDomain = "@local";

    [GeneratedRegex(@"^[A-Za-z0-9._@+-]{3,60}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("^[\\x21-\\x7E]{6,16}$")]
    private static partial Regex PasswordPattern();

    /// <summary>Null when the name can be used, else a message for the player.</summary>
    public static string? ValidateName(string name) =>
        NamePattern().IsMatch(name.Trim()) ? null : "Use 3 to 60 letters, digits or . _ - + @ for the name (no spaces).";

    /// <summary>Null when the password can be used, else a message. The characters left out would break the console command line.</summary>
    public static string? ValidatePassword(string password) =>
        PasswordPattern().IsMatch(password) && password.IndexOfAny(['\'', '"', '`', ';']) < 0
            ? null
            : "The password needs 6 to 16 characters, no spaces and none of  \" ' ` ;";

    /// <summary>The account name the server stores: the name with <see cref="DefaultDomain"/> when it has no @ (the server wants an email-like name).</summary>
    public static string Normalize(string name) => name.Trim().Contains('@') ? name.Trim() : name.Trim() + DefaultDomain;

    /// <summary>What the player types in the game: the name without the domain this launcher adds.</summary>
    public static string LoginName(string normalized) =>
        normalized.EndsWith(DefaultDomain, StringComparison.OrdinalIgnoreCase) ? normalized[..^DefaultDomain.Length] : normalized;

    public static string Command(string normalizedName, string password) => $"bnetaccount create {normalizedName} {password}";

    public enum Verdict { Created, Refused }

    /// <summary>
    /// Reads console lines the server printed after the command: its "Account created" line, or a refusal (the name is taken, too long,
    /// or the command is unknown). Null while nothing says either.
    /// </summary>
    public static (Verdict Verdict, string Line)? Judge(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;
            if (Refusal().IsMatch(line))
                return (Verdict.Refused, line);
            if (Created().IsMatch(line))
                return (Verdict.Created, line);
        }
        return null;
    }

    /// <summary>The player-readable reason for a refusal line.</summary>
    public static string Explain(string line)
    {
        if (line.Contains("already exist", StringComparison.OrdinalIgnoreCase))
            return "An account with this name already exists. Use another name.";
        if (line.Contains("too long", StringComparison.OrdinalIgnoreCase) || line.Contains("longer than", StringComparison.OrdinalIgnoreCase))
            return "The server says the name or the password is too long.";
        if (line.Contains("no such command", StringComparison.OrdinalIgnoreCase) || line.Contains("unknown command", StringComparison.OrdinalIgnoreCase))
            return "The server does not know the command \"bnetaccount create\". Is this the right server program?";
        return $"The server refused: {line}";
    }

    // ---- password ----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The host's console command that gives the Battle.net account <paramref name="normalizedName"/> a new password (any account, no old
    /// password needed; the console has every right).
    /// </summary>
    public static string SetPasswordCommand(string normalizedName, string password) => $"bnetaccount set password {normalizedName} {password} {password}";

    /// <summary>
    /// What a player types in the game's chat box to change the password of the account they are logged in with: the server checks the old
    /// password first. Every player may use it (TrinityCore's player role has the bnetaccount password command), so it works on a
    /// friend's server where the launcher has no console.
    /// </summary>
    public static string ChatPasswordCommand(string oldPassword, string newPassword) => $".bnetaccount password {oldPassword} {newPassword} {newPassword}";

    public enum PasswordVerdict { Changed, Refused }

    /// <summary>
    /// Reads console lines the server printed after <see cref="SetPasswordCommand"/>: "The password was changed", or a refusal (no such
    /// account, too long, not changed, an unknown command). Null while nothing says either.
    /// </summary>
    public static (PasswordVerdict Verdict, string Line)? JudgePassword(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;
            if (PasswordRefusal().IsMatch(line))
                return (PasswordVerdict.Refused, line);
            if (PasswordChanged().IsMatch(line))
                return (PasswordVerdict.Changed, line);
        }
        return null;
    }

    /// <summary>The player-readable reason for a refusal of the password command.</summary>
    public static string ExplainPassword(string line)
    {
        if (line.Contains("not exist", StringComparison.OrdinalIgnoreCase))
            return "The server says there is no such account. Check the name (pick it from the list).";
        if (line.Contains("too long", StringComparison.OrdinalIgnoreCase) || line.Contains("longer than", StringComparison.OrdinalIgnoreCase))
            return "The server says the password is too long (16 characters at most).";
        if (line.Contains("no such command", StringComparison.OrdinalIgnoreCase) || line.Contains("unknown command", StringComparison.OrdinalIgnoreCase))
            return "The server does not know the command \"bnetaccount set password\". Is this the right server program?";
        return $"The server refused: {line}";
    }

    [GeneratedRegex(@"account .*not exist|too long|longer than|not changed|do not match|no such command|unknown command|incorrect syntax", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordRefusal();

    [GeneratedRegex(@"password (was|has been) changed", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordChanged();

    [GeneratedRegex(@"already exist|(name|password).*(too long|longer than)|not created|no such command|unknown command|incorrect syntax", RegexOptions.IgnoreCase)]
    private static partial Regex Refusal();

    [GeneratedRegex(@"account created", RegexOptions.IgnoreCase)]
    private static partial Regex Created();
}
