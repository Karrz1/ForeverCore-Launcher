using System.Diagnostics;
using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>
/// The work that needs administrator rights on Windows, done by a second launcher process started with the "runas" verb.
/// Program.Main calls <see cref="TryRun"/> first: when the arguments are one of these commands it returns true and the process exits
/// with <paramref name="exitCode"/> without opening a window.
/// <list type="bullet">
/// <item><c>--apply-hosts &lt;portal&gt; &lt;ip&gt;</c> / <c>--remove-hosts &lt;portal&gt;</c>: exit code is a <see cref="HostsOutcome"/></item>
/// <item><c>--trust-ca &lt;file&gt; &lt;sha256&gt;</c>: 0 trusted, 1 failed, 3 file does not match the hash, 4 not a CA limited to actual.battle.net</item>
/// <item><c>--untrust-ca &lt;sha256&gt;</c>: 0 or 1</item>
/// <item><c>--firewall-allow &lt;ports&gt;</c> / <c>--firewall-remove</c>: 0 or 1</item>
/// </list>
/// </summary>
public static class ElevatedCommands
{
    public const int ExitOk = 0;
    public const int ExitFailed = 1;
    public const int ExitHashMismatch = 3;
    public const int ExitNotLimitedCa = 4;
    /// <summary>The elevation prompt was refused (the same value pkexec uses).</summary>
    public const int ExitDenied = 126;

    /// <summary>The meaning of an exit code of <c>--trust-ca</c> / <c>--untrust-ca</c>, for launcher.log.</summary>
    public static string Describe(int exitCode) => exitCode switch
    {
        ExitOk => "done",
        ExitFailed => "the Windows store refused it",
        ExitHashMismatch => "the certificate file changed on the way",
        ExitNotLimitedCa => "not a certificate authority limited to " + CertificateGenerator.Domain,
        ExitDenied => "the UAC prompt was refused",
        _ => "unknown",
    };

    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = ExitFailed;
        if (args.Length == 0)
            return false;
        switch (args[0])
        {
            case "--apply-hosts" when args.Length == 3:
                exitCode = (int)HostsFor().EnsureEntryAsync(args[1], args[2]).GetAwaiter().GetResult().Outcome;
                return true;
            case "--remove-hosts" when args.Length == 2:
                exitCode = (int)HostsFor().RemoveEntryAsync(args[1]).GetAwaiter().GetResult().Outcome;
                return true;
            case "--trust-ca" when args.Length == 3:
                exitCode = TrustFile(args[1], args[2]);
                return true;
            case "--untrust-ca" when args.Length == 2:
                exitCode = WindowsCertificateTrust.RemoveFromMachineRoot(args[1]);
                return true;
            case "--firewall-allow" when args.Length == 2:
                exitCode = RunNetsh(FirewallRule.AddArguments(args[1].Split(',').Select(int.Parse)));
                return true;
            case "--firewall-remove" when args.Length == 1:
                exitCode = RunNetsh(FirewallRule.DeleteArguments());
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The hosts file as the elevated process edits it: Windows' options when started with "runas"; elsewhere plain options, for a launcher
    /// started as root by hand (<c>sudo launcher --apply-hosts ...</c>). The launcher itself never starts itself as root on macOS or Linux: it
    /// runs one fixed script instead (<see cref="OsascriptHostsWriter"/>, <see cref="PkexecHostsWriter"/>).
    /// </summary>
    private static HostsFile HostsFor() => OperatingSystem.IsWindows()
        ? new(HostsFileFactory.DefaultPath, new DirectHostsWriter(HostsFileOptions.Windows), HostsFileOptions.Windows)
        : new(HostsFileFactory.DefaultPath, new DirectHostsWriter());

    private static int TrustFile(string file, string sha256)
    {
        var der = File.ReadAllBytes(file);
        if (!string.Equals(CertificateInspector.Sha256Hex(der), sha256, StringComparison.OrdinalIgnoreCase))
            return ExitHashMismatch;
        if (CertificateInspector.CheckCa(der) is not null)
            return ExitNotLimitedCa;
        return WindowsCertificateTrust.AddToMachineRoot(der);
    }

    private static int RunNetsh(IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo("netsh") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info);
        if (process is null)
            return ExitFailed;
        process.WaitForExit();
        return process.ExitCode == 0 ? ExitOk : ExitFailed;
    }
}

/// <summary>The Windows Firewall rule that lets players reach the login, REST and world ports.</summary>
public static class FirewallRule
{
    public const string Name = "WoWForever-Friends";

    public static IReadOnlyList<string> AddArguments(IEnumerable<int> ports) =>
    [
        "advfirewall", "firewall", "add", "rule", $"name={Name}", "dir=in", "action=allow", "protocol=TCP",
        $"localport={string.Join(',', ports)}", "profile=any",
    ];

    public static IReadOnlyList<string> DeleteArguments() => ["advfirewall", "firewall", "delete", "rule", $"name={Name}"];
}
