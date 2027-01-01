using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Hosting;

public enum MacRunOutcome { Ok, Cancelled, Failed }

/// <param name="ExitCode">The exit status of the elevated command itself (osascript reports it in its error text); 127 when osascript did not start.</param>
/// <param name="Message">What the command or osascript said, without osascript's "execution error" framing.</param>
public sealed record MacRun(MacRunOutcome Outcome, int ExitCode, string Message)
{
    public bool IsOk => Outcome == MacRunOutcome.Ok;
}

/// <summary>
/// macOS: runs one fixed shell command as root. The system's own way is <c>osascript -e 'do shell script "..." with administrator privileges'</c>,
/// which shows the administrator password dialog once (there is no pkexec). The command is a program plus arguments that are all quoted for
/// <c>/bin/sh</c> and then escaped for AppleScript, so no argument can end up being code.
/// </summary>
public static partial class MacAdministrator
{
    public const string Osascript = "/usr/bin/osascript";

    /// <summary>The error number AppleScript gives when the player closes the password dialog.</summary>
    public const int UserCancelled = -128;

    /// <summary>
    /// Shell prelude for scripts that take a file the launcher wrote as <c>$1</c> and its SHA-256 as <c>$2</c>: copies it into a folder only root can
    /// reach and stops with exit code 4 when the copy is not what the launcher wrote. Without it any other program of the same user could swap the
    /// file between the launcher writing it and root reading it, and so put its own certificate or hosts file in place. The verified copy is <c>$d/in</c>.
    /// </summary>
    public const string VerifiedCopy =
        "set -e; d=$(mktemp -d); trap 'rm -rf \"$d\"' EXIT; cp \"$1\" \"$d/in\"; " +
        "[ \"$(/usr/bin/shasum -a 256 < \"$d/in\" | cut -d' ' -f1)\" = \"$2\" ] || exit 4; ";

    /// <summary>The exit code <see cref="VerifiedCopy"/> stops with.</summary>
    public const int ExitFileChanged = 4;

    /// <summary>The text single-quoted for /bin/sh.</summary>
    public static string ShellQuote(string text) => "'" + text.Replace("'", "'\\''") + "'";

    public static string ShellCommand(IReadOnlyList<string> argv) => string.Join(' ', argv.Select(ShellQuote));

    /// <summary>An AppleScript string literal: backslash and double quote are escaped, line breaks and tabs written as escapes.</summary>
    public static string AppleScriptString(string text)
    {
        var literal = new StringBuilder("\"");
        foreach (var c in text)
        {
            literal.Append(c switch
            {
                '\\' => "\\\\",
                '"' => "\\\"",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => c.ToString(),
            });
        }
        return literal.Append('"').ToString();
    }

    /// <summary>The AppleScript that runs the command as administrator.</summary>
    public static string Script(IReadOnlyList<string> argv) => "do shell script " + AppleScriptString(ShellCommand(argv)) + " with administrator privileges";

    public static IReadOnlyList<string> OsascriptArgv(IReadOnlyList<string> argv) => [Osascript, "-e", Script(argv)];

    /// <summary>Runs the program and arguments as root through osascript; one password dialog.</summary>
    public static async Task<MacRun> RunAsync(ICommandRunner runner, IReadOnlyList<string> argv, CancellationToken cancel = default) =>
        Interpret(await runner.RunAsync(OsascriptArgv(argv), null, cancel));

    /// <summary>
    /// osascript exits 0 when the command did; otherwise it prints <c>execution error: &lt;the command's error output&gt; (&lt;number&gt;)</c>, where the
    /// number is the command's exit status, or -128 for a cancelled dialog.
    /// </summary>
    public static MacRun Interpret(CommandResult result)
    {
        if (result.ExitCode == 0)
            return new MacRun(MacRunOutcome.Ok, 0, result.Output);
        var number = ErrorNumber().Match(result.Output);
        if (!number.Success)
            return new MacRun(MacRunOutcome.Failed, result.ExitCode, result.Output);
        var code = int.Parse(number.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var message = ErrorFraming().Replace(result.Output, "").Trim();
        return new MacRun(code == UserCancelled ? MacRunOutcome.Cancelled : MacRunOutcome.Failed, code, message);
    }

    [GeneratedRegex(@"\((-?\d+)\)\s*$")]
    private static partial Regex ErrorNumber();

    [GeneratedRegex(@"^\s*(\d+:\d+: )?(execution error: )?|\s*\(-?\d+\)\s*$")]
    private static partial Regex ErrorFraming();
}
