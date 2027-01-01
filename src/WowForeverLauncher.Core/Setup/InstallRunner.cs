using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Update;

namespace WowForeverLauncher.Core.Setup;

/// <summary>One step of the package install: <c>[4/8] Game data (maps) from your own client</c>.</summary>
public sealed record InstallStep(int Number, int Total, string Title);

public enum InstallOutcome { Finished, Failed, Cancelled }

/// <param name="Outcome">Finished: the script ended with 0 and the package now has its own server.</param>
/// <param name="ExitCode">The script's exit code; -1 when it could not be started or was cancelled.</param>
/// <param name="FailedStep">The last step that began (0 when none did).</param>
/// <param name="Reason">Why it stopped, in the script's own words ("Install stopped: ..."), else the last line it printed, else why it did not start.</param>
public sealed record InstallResult(InstallOutcome Outcome, int ExitCode, int FailedStep, string Reason);

/// <summary>
/// Runs the package's install (<c>repack/install.ps1</c>) for the launcher and follows it: the steps it announces, every line it prints, a
/// cancel that stops it. The script is started as the normal user on every system, so its output can be read here. Linux and macOS: the few steps
/// that need more rights (the certificate, the hosts line, an add-on copy into a protected game folder) ask for them one at a time themselves.
/// Windows: install.ps1 starts itself again as administrator (one question) and passes the lines on (repack\elevate.ps1 -Relay).
/// <para>
/// Linux and macOS start <c>Install.sh</c> (it makes the programs executable, takes the macOS quarantine mark off and starts the package's own
/// PowerShell); Windows starts <c>install.ps1</c> with Windows PowerShell. <c>-Gui</c> tells the script that no one types an answer and nothing
/// waits for a key; <c>-Client</c> is the game folder the player confirmed.
/// </para>
/// </summary>
public static partial class InstallRunner
{
    public const string ScriptName = "install.ps1", LogName = "install.log", StoppedPrefix = "Install stopped:";

    [GeneratedRegex(@"^\[(\d+)/(\d+)\]\s*(.+?)\s*$")]
    private static partial Regex StepLine();

    /// <summary>The <c>-Data</c> parameter of install.ps1 (<c>$Data</c> alone, not <c>$DataFrom</c> or <c>$dataDone</c>).</summary>
    [GeneratedRegex(@"\$Data\b", RegexOptions.IgnoreCase)]
    private static partial Regex DataParameter();

    /// <summary>The step a line announces, or null for any other line.</summary>
    public static InstallStep? ParseStep(string? line)
    {
        if (line is null || StepLine().Match(line) is not { Success: true } m)
            return null;
        return new InstallStep(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), m.Groups[3].Value);
    }

    /// <summary>repack/install.log of the package: what the script wrote, kept after the run for a bug report.</summary>
    public static string LogPath(string root) => Path.Combine(root, "repack", LogName);

    /// <summary>
    /// How to start the install of the package at <paramref name="root"/> for the game in <paramref name="gameDir"/>. <paramref name="data"/>
    /// is the player's choice about game data of an earlier install (<c>-Data</c> and <c>-DataFrom</c> of install.ps1); none: the script decides.
    /// </summary>
    public static ProcessStartInfo CreateStart(string root, string gameDir, bool windows, GameDataPlan? data = null)
    {
        ProcessStartInfo start;
        if (windows)
        {
            start = new ProcessStartInfo(PackageUpdate.WindowsPowerShell());
            foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(root, "repack", ScriptName) })
                start.ArgumentList.Add(arg);
        }
        else
        {
            start = new ProcessStartInfo("bash");
            start.ArgumentList.Add(Path.Combine(root, "Install.sh"));
        }
        start.ArgumentList.Add("-Gui");
        start.ArgumentList.Add("-Client");
        start.ArgumentList.Add(gameDir);
        if (data is { Choice: not GameDataChoice.Auto } && (!windows || TakesDataChoice(Path.Combine(root, "repack", ScriptName))))
        {
            start.ArgumentList.Add("-Data");
            start.ArgumentList.Add(data.Choice.ToString().ToLowerInvariant());
            if (data.From is { Length: > 0 })
            {
                start.ArgumentList.Add("-DataFrom");
                start.ArgumentList.Add(data.From);
            }
        }
        start.WorkingDirectory = root;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.StandardOutputEncoding = start.StandardErrorEncoding = windows ? OemEncoding() : Encoding.UTF8;
        return start;
    }

    /// <summary>
    /// False when the package's install.ps1 is there but has no <c>-Data</c> parameter (packages whose script predates the game data choice):
    /// passing it would stop the script at once with NamedParameterNotFound. The script then decides about game data itself.
    /// </summary>
    public static bool TakesDataChoice(string script)
    {
        try
        {
            if (!File.Exists(script))
                return true;
            return DataParameter().IsMatch(File.ReadAllText(script));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Windows PowerShell writes to a pipe in the console's OEM code page.</summary>
    private static Encoding OemEncoding()
    {
        try
        {
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return Encoding.UTF8;
        }
    }

    /// <summary>
    /// Runs the install and returns when it has ended. <paramref name="onStep"/> and <paramref name="onLine"/> are called from other threads, in the
    /// order the script printed. Cancelling stops the script and what it started (the steps that are done stay done; a second run goes on from there).
    /// </summary>
    public static async Task<InstallResult> RunAsync(string root, string gameDir, Action<InstallStep> onStep, Action<string> onLine, CancellationToken cancel,
        bool? windows = null, GameDataPlan? data = null)
    {
        var step = 0;
        string? stopped = null, last = null;
        void Handle(string? line)
        {
            if (line is null)
                return;
            onLine(line);
            if (ParseStep(line) is { } s)
            {
                step = s.Number;
                onStep(s);
            }
            else if (line.StartsWith(StoppedPrefix, StringComparison.Ordinal))
                stopped ??= line[StoppedPrefix.Length..].Trim();
            if (line.Trim().Length > 0)
                last = line.Trim();
        }

        Process process;
        try
        {
            process = Process.Start(CreateStart(root, gameDir, windows ?? OperatingSystem.IsWindows(), data)) ?? throw new InvalidOperationException("The install did not start.");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new InstallResult(InstallOutcome.Failed, -1, 0, e.Message);
        }
        using (process)
        {
            process.OutputDataReceived += (_, e) => Handle(e.Data);
            process.ErrorDataReceived += (_, e) => Handle(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try
            {
                process.StandardInput.Close();   // nothing is asked: the script sees no terminal
            }
            catch (IOException)
            {
            }
            try
            {
                await process.WaitForExitAsync(cancel);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
                {
                    // AggregateException: a part that runs as administrator cannot be ended from here; it ends itself when this side is gone
                }
                await process.WaitForExitAsync(CancellationToken.None);
                return new InstallResult(InstallOutcome.Cancelled, -1, step, "");
            }
            await process.WaitForExitAsync(CancellationToken.None);   // the readers have their last lines when this returns
            if (process.ExitCode == 0 && !PackageCheck.NeedsInstall(root))
                return new InstallResult(InstallOutcome.Finished, 0, step, "");
            var reason = stopped ?? last ?? $"The install ended with exit code {process.ExitCode}.";
            return new InstallResult(InstallOutcome.Failed, process.ExitCode, step, reason);
        }
    }
}
