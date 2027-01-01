using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>
/// Linux: /etc/hosts belongs to root. Tries a plain write first (works when the player made the file writable); else runs one fixed
/// command through polkit: <c>pkexec /bin/sh -c SCRIPT sh /etc/hosts</c>, with the new file content on its standard input. The script
/// keeps a copy of the original as hosts.wowforever.bak once and overwrites the file in place (so symlinks and bind mounts survive).
/// </summary>
public sealed class PkexecHostsWriter(string? pkexecPath = null) : IHostsWriter
{
    private const string Script = "f=$1; if [ -e \"$f\" ] && [ ! -e \"$f.wowforever.bak\" ]; then cp -p \"$f\" \"$f.wowforever.bak\"; fi; cat > \"$f\"";
    private readonly DirectHostsWriter _direct = new();

    public async Task<HostsWrite> WriteAsync(string path, string content, CancellationToken cancel)
    {
        var direct = await _direct.WriteAsync(path, content, cancel);
        if (direct.Outcome != HostsOutcome.Denied)
            return direct;
        var pkexec = pkexecPath ?? FindOnPath("pkexec");
        if (pkexec is null)
            return new HostsWrite(HostsOutcome.ManualRequired, "pkexec (polkit) is not installed.");

        var info = new ProcessStartInfo(pkexec)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "/bin/sh", "-c", Script, "sh", path })
            info.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException("pkexec did not start.");
            var errors = process.StandardError.ReadToEndAsync(cancel);
            try
            {
                await process.StandardInput.BaseStream.WriteAsync(Encoding.Latin1.GetBytes(content), cancel);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // pkexec exits without reading its input when the authentication is refused: the exit code below says why.
            }
            await process.WaitForExitAsync(cancel);
            return process.ExitCode switch
            {
                0 => new HostsWrite(HostsOutcome.Ok),
                126 or 127 => new HostsWrite(HostsOutcome.Denied, "The authentication was cancelled or refused."),
                var code => new HostsWrite(HostsOutcome.Failed, $"pkexec exited with {code}: {(await errors).Trim()}"),
            };
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return new HostsWrite(HostsOutcome.ManualRequired, e.Message);
        }
    }

    private static string? FindOnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, name)).FirstOrDefault(File.Exists);
}

/// <summary>
/// macOS: /etc/hosts belongs to root. Tries a plain write first; else runs one fixed script as administrator through
/// <c>osascript ... with administrator privileges</c> (one password dialog, see <see cref="MacAdministrator"/>). The new content is handed over in
/// a temporary file together with its SHA-256, which the script checks on a root-only copy before it keeps one copy of the original as
/// hosts.wowforever.bak, overwrites the file in place and flushes the DNS caches (macOS caches lookups, so the new line would otherwise not be seen).
/// </summary>
public sealed class OsascriptHostsWriter(ICommandRunner? runner = null, string? tempFolder = null) : IHostsWriter
{
    private const string Script = MacAdministrator.VerifiedCopy +
        "f=$3; if [ -e \"$f\" ] && [ ! -e \"$f.wowforever.bak\" ]; then cp -p \"$f\" \"$f.wowforever.bak\"; fi; cat \"$d/in\" > \"$f\"; " +
        "/usr/bin/dscacheutil -flushcache || true; /usr/bin/killall -HUP mDNSResponder || true";

    private readonly DirectHostsWriter _direct = new();
    private readonly ICommandRunner _runner = runner ?? new ProcessCommandRunner();

    public async Task<HostsWrite> WriteAsync(string path, string content, CancellationToken cancel)
    {
        var direct = await _direct.WriteAsync(path, content, cancel);
        if (direct.Outcome != HostsOutcome.Denied)
            return direct;

        var bytes = Encoding.Latin1.GetBytes(content);
        var file = System.IO.Path.Combine(tempFolder ?? System.IO.Path.GetTempPath(), $"wow-forever-hosts-{Guid.NewGuid():N}");
        await File.WriteAllBytesAsync(file, bytes, cancel);
        try
        {
            var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var run = await MacAdministrator.RunAsync(_runner, ["/bin/sh", "-c", Script, "sh", file, sha256, path], cancel);
            return run.Outcome switch
            {
                MacRunOutcome.Ok => new HostsWrite(HostsOutcome.Ok),
                MacRunOutcome.Cancelled => new HostsWrite(HostsOutcome.Denied, "The administrator password was cancelled or refused."),
                _ when run.ExitCode == 127 => new HostsWrite(HostsOutcome.ManualRequired, $"{MacAdministrator.Osascript} could not be started."),
                _ when run.ExitCode == MacAdministrator.ExitFileChanged => new HostsWrite(HostsOutcome.Failed, "The new hosts file changed while the password was asked for, so nothing was written."),
                _ => new HostsWrite(HostsOutcome.Failed, $"The administrator command exited with {run.ExitCode}: {run.Message}"),
            };
        }
        finally
        {
            File.Delete(file);
        }
    }
}

/// <summary>
/// Windows: tries to edit the file as the current user; when that is refused, asks for administrator rights by starting the launcher
/// with <c>--apply-hosts</c> / <c>--remove-hosts</c> (handled by <see cref="ElevatedCommands"/>).
/// </summary>
public sealed class ElevatingHostsFile(IHostsFile direct, IElevatedRunner elevated) : IHostsFile
{
    public string Path => direct.Path;

    public string? GetAddress(string portal) => direct.GetAddress(portal);

    public bool HasEntry(string portal, string? address = null) => direct.HasEntry(portal, address);

    public async Task<HostsResult> EnsureEntryAsync(string portal, string address, CancellationToken cancel = default)
    {
        var result = await direct.EnsureEntryAsync(portal, address, cancel);
        return result.Outcome == HostsOutcome.Denied ? await Elevate(["--apply-hosts", portal, address], result.Line, cancel) : result;
    }

    public async Task<HostsResult> RemoveEntryAsync(string portal, CancellationToken cancel = default)
    {
        var result = await direct.RemoveEntryAsync(portal, cancel);
        return result.Outcome == HostsOutcome.Denied ? await Elevate(["--remove-hosts", portal], result.Line, cancel) : result;
    }

    private async Task<HostsResult> Elevate(string[] arguments, string line, CancellationToken cancel)
    {
        var code = await elevated.RunAsync(arguments, cancel);
        var outcome = code == ElevatedCommands.ExitDenied ? HostsOutcome.Denied : Enum.IsDefined((HostsOutcome)code) ? (HostsOutcome)code : HostsOutcome.Failed;
        return new HostsResult(outcome, line);
    }
}

public static class HostsFileFactory
{
    public static string DefaultPath => OperatingSystem.IsWindows()
        ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts")
        : "/etc/hosts";

    public static IHostsFile Create()
    {
        if (OperatingSystem.IsWindows())
        {
            var direct = new HostsFile(DefaultPath, new DirectHostsWriter(HostsFileOptions.Windows), HostsFileOptions.Windows);
            return new ElevatingHostsFile(direct, new WindowsElevatedRunner());
        }
        return new HostsFile(DefaultPath, OperatingSystem.IsMacOS() ? (IHostsWriter)new OsascriptHostsWriter() : new PkexecHostsWriter());
    }
}

/// <summary>Texts for the player when a hosts file edit did not work.</summary>
public static class HostsAdvice
{
    /// <param name="macOS">Names macOS' administrator password and Terminal instead of polkit (default: this system).</param>
    public static string Explain(HostsResult result, bool windows, bool? macOS = null)
    {
        var mac = !windows && (macOS ?? OperatingSystem.IsMacOS());
        return result.Outcome switch
        {
            HostsOutcome.Ok => "The hosts file is up to date.",
            HostsOutcome.Reverted when windows => "The line was written, but something put the old hosts file back right away. That can be Windows Security (it reports a \"HostsFileHijack\" warning) or another antivirus program.\n\n" + Manual(result, windows, mac),
            HostsOutcome.Reverted => "The line was written, but something put the old hosts file back right away.\n\n" + Manual(result, windows, mac),
            HostsOutcome.Denied when windows => "Windows refused the write even with administrator rights. An antivirus program or a \"hosts protection\" setting of a tweak or cleaner tool is blocking the hosts file.\n\n" + Manual(result, windows, mac),
            HostsOutcome.Denied when mac => "The hosts file (/etc/hosts) was not changed: the administrator password was cancelled or refused.\n\n" + Manual(result, windows, mac),
            HostsOutcome.Denied => "The hosts file was not changed: the authentication was cancelled or refused.\n\n" + Manual(result, windows, mac),
            HostsOutcome.InUse => "Another program has the hosts file open and locked (often an antivirus or ad blocker).\n\n" + Manual(result, windows, mac),
            HostsOutcome.ManualRequired when mac => "The launcher could not ask for the administrator password (macOS' osascript did not start).\n\n" + Manual(result, windows, mac),
            HostsOutcome.ManualRequired => "The launcher could not get permission to edit the hosts file (pkexec / polkit is missing).\n\n" + Manual(result, windows, mac),
            HostsOutcome.BadArgs => "That is not a valid portal name or IP address.",
            _ => "The change was not applied." + (result.Detail is null ? "" : " " + result.Detail) + "\n\n" + Manual(result, windows, mac),
        };
    }

    private static string Manual(HostsResult result, bool windows, bool mac)
    {
        if (result.Line.Length == 0)
            return windows
                ? "Remove the line yourself in C:\\Windows\\System32\\drivers\\etc\\hosts (open Notepad as administrator)."
                : mac
                    ? "Remove the line yourself from /etc/hosts: in Terminal run \"sudo nano /etc/hosts\", delete it, save, then run \"sudo dscacheutil -flushcache; sudo killall -HUP mDNSResponder\"."
                    : "Remove the line yourself from /etc/hosts (as root).";
        if (windows)
            return "To fix it: allow the change in your antivirus (in Windows Security: Protection history, the HostsFileHijack entry, Actions, Allow on device), then try again.\n\nOr add this line yourself at the end of C:\\Windows\\System32\\drivers\\etc\\hosts (open Notepad as administrator):\n\n" + result.Line;
        var how = "Add this line to /etc/hosts yourself:\n\n" + result.Line + "\n\nFor example: echo '" + result.Line + "' | sudo tee -a /etc/hosts";
        return mac ? how + "\n\nThen run: sudo dscacheutil -flushcache; sudo killall -HUP mDNSResponder" : how;
    }
}
