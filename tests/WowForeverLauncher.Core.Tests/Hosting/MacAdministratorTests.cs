using System.Diagnostics;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class MacAdministratorTests
{
    /// <summary>The inverse of <see cref="MacAdministrator.AppleScriptString"/>: what AppleScript makes of the literal.</summary>
    internal static string Unescape(string literal)
    {
        var text = new System.Text.StringBuilder();
        for (var i = 1; i < literal.Length - 1; i++)
        {
            if (literal[i] != '\\')
            {
                text.Append(literal[i]);
                continue;
            }
            i++;
            text.Append(literal[i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var other => other });
        }
        return text.ToString();
    }

    /// <summary>The shell command inside the script <see cref="MacAdministrator.Script"/> makes.</summary>
    internal static string ShellCommandOf(string script)
    {
        const string prefix = "do shell script ", suffix = " with administrator privileges";
        Assert.StartsWith(prefix, script);
        Assert.EndsWith(suffix, script);
        return Unescape(script[prefix.Length..^suffix.Length]);
    }

    [Fact]
    public void ShellQuoteKeepsEverythingLiteral()
    {
        Assert.Equal("'plain'", MacAdministrator.ShellQuote("plain"));
        Assert.Equal("''", MacAdministrator.ShellQuote(""));
        Assert.Equal(@"'it'\''s'", MacAdministrator.ShellQuote("it's"));
        Assert.Equal("'a b \"c\" $d `e` ; rm -rf /'", MacAdministrator.ShellQuote("a b \"c\" $d `e` ; rm -rf /"));
    }

    [Fact]
    public void AppleScriptStringEscapesBackslashQuoteAndLineBreaks()
    {
        Assert.Equal("\"a\\\"b\\\\c\\nd\\te\\r\"", MacAdministrator.AppleScriptString("a\"b\\c\nd\te\r"));
        Assert.Equal("\"Ünïcode ✓\"", MacAdministrator.AppleScriptString("Ünïcode ✓"));
    }

    [Fact]
    public void ScriptIsOneDoShellScriptWithAdministratorPrivileges()
    {
        var argv = new[] { "/bin/sh", "-c", "echo \"$1\"; echo 'a'", "sh", "/tmp/a b" };
        var script = MacAdministrator.Script(argv);

        Assert.Equal("do shell script \"'/bin/sh' '-c' 'echo \\\"$1\\\"; echo '\\\\''a'\\\\''' 'sh' '/tmp/a b'\" with administrator privileges", script);
        Assert.Equal(MacAdministrator.ShellCommand(argv), ShellCommandOf(script));
        Assert.Equal(["/usr/bin/osascript", "-e", script], MacAdministrator.OsascriptArgv(argv));
    }

    [Fact]
    public void QuotedCommandHandsEveryArgumentToTheProgramUnchanged()
    {
        if (OperatingSystem.IsWindows())
            return;
        string[] arguments = ["a'b", "c d\"e$f", "`id`", "; echo pwned", "", "line\nbreak", "Ünï"];
        var command = MacAdministrator.ShellCommand(["/usr/bin/printf", "%s\\0", .. arguments]);
        var info = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, UseShellExecute = false, ArgumentList = { "-c", command } };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(string.Concat(arguments.Select(a => a + "\0")), output);
    }

    [Fact]
    public void OsascriptRunsTheEscapedCommandWithoutChangingIt()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        // The real AppleScript parser, without the administrator part (that would ask for a password): the escaping must survive it.
        string[] arguments = ["a'b", "c d\"e$f\\g", "; echo pwned"];
        var script = "do shell script " + MacAdministrator.AppleScriptString(MacAdministrator.ShellCommand(["/usr/bin/printf", "%s|", .. arguments]));
        var info = new ProcessStartInfo(MacAdministrator.Osascript) { RedirectStandardOutput = true, UseShellExecute = false, ArgumentList = { "-e", script } };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        // osascript ends what a script returns with a line break
        Assert.Equal(string.Concat(arguments.Select(a => a + "|")), output.TrimEnd('\n'));
    }

    [Fact]
    public void InterpretReadsOsascriptsExitAndErrorText()
    {
        Assert.Equal(new MacRun(MacRunOutcome.Ok, 0, "fine"), MacAdministrator.Interpret(new CommandResult(0, "fine")));

        var cancelled = MacAdministrator.Interpret(new CommandResult(1, "0:93: execution error: User canceled. (-128)"));
        Assert.Equal(MacRunOutcome.Cancelled, cancelled.Outcome);
        Assert.Equal(-128, cancelled.ExitCode);
        Assert.Equal("User canceled.", cancelled.Message);

        var failed = MacAdministrator.Interpret(new CommandResult(1, "0:93: execution error: security: SecKeychainItemImport: boom (44)"));
        Assert.Equal(new MacRun(MacRunOutcome.Failed, 44, "security: SecKeychainItemImport: boom"), failed);

        Assert.Equal(MacAdministrator.ExitFileChanged, MacAdministrator.Interpret(new CommandResult(1, "execution error:  (4)")).ExitCode);
        Assert.Equal(new MacRun(MacRunOutcome.Failed, 127, "No such file"), MacAdministrator.Interpret(new CommandResult(127, "No such file")));
        Assert.Equal(new MacRun(MacRunOutcome.Failed, 1, "something odd"), MacAdministrator.Interpret(new CommandResult(1, "something odd")));
    }
}
