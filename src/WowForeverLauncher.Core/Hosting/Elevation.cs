using System.ComponentModel;
using System.Diagnostics;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>Runs the launcher itself again with administrator rights and the given arguments (see <see cref="ElevatedCommands"/>).</summary>
public interface IElevatedRunner
{
    /// <summary>The exit code of the elevated run; <see cref="ElevatedCommands.ExitDenied"/> when the prompt was refused.</summary>
    Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancel = default);
}

/// <summary>
/// Windows: starts this program with the "runas" verb, which shows the UAC prompt.
/// <para>
/// The prompt is tied to <see cref="OwnerWindow"/>. Started with no owner window (0.1.42), Windows may show the prompt only as a flashing
/// button in the taskbar instead of in front of the launcher: a 0.1.42 check pressed "Trust on this PC", saw no prompt, and the
/// certificate never reached the store, while the launcher waited for an answer that never came (INFERRED from that check; the steps are
/// now in launcher.log through <see cref="ElevationDiagnostics"/>).
/// </para>
/// </summary>
public sealed class WindowsElevatedRunner : IElevatedRunner
{
    /// <summary>ERROR_CANCELLED: the user pressed No on the UAC prompt.</summary>
    private const int ErrorCancelled = 1223;

    /// <summary>The launcher window the UAC prompt belongs to (its native handle, 0 for none). The program sets it once at start-up.</summary>
    public static Func<nint>? OwnerWindow { get; set; }

    public async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancel = default)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("The launcher's own path is unknown."))
        {
            Verb = "runas",
            UseShellExecute = true,
            ErrorDialogParentHandle = OwnerWindow?.Invoke() ?? 0,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        var what = arguments.Count > 0 ? arguments[0] : "(no command)";
        ElevationDiagnostics.Write($"Elevation: asking Windows for administrator rights for {what} (owner window {(info.ErrorDialogParentHandle != 0 ? "set" : "none")}).");
        try
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException("The elevated process did not start.");
            await process.WaitForExitAsync(cancel);
            ElevationDiagnostics.Write($"Elevation: {what} ended with exit code {process.ExitCode}.");
            return process.ExitCode;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            ElevationDiagnostics.Write($"Elevation: {what}: the UAC prompt was refused.");
            return ElevatedCommands.ExitDenied;
        }
        catch (Win32Exception e)
        {
            // not a refusal (a policy that blocks elevation, a missing program file...): reported as a failure with Windows' own reason
            ElevationDiagnostics.Write($"Elevation: {what} could not start as administrator: {e.Message} (Windows error {e.NativeErrorCode}).");
            return ElevatedCommands.ExitFailed;
        }
    }
}

/// <summary>
/// Where the steps that need administrator rights write what happened (trusting a certificate, the hosts file, the firewall): the launcher
/// points it at launcher.log. Before, only the window's own log showed them, and that log is gone once the window closes.
/// </summary>
public static class ElevationDiagnostics
{
    public static Action<string>? Log { get; set; }

    public static void Write(string line)
    {
        try
        {
            Log?.Invoke(line);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
