using System.Runtime.Versioning;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Game;

/// <summary>
/// macOS: Wine does not rename its process to the Windows program (there is no prctl comm); the process is <c>wine64-preloader</c> or
/// another <c>wine…</c> loader and the program is in its arguments. See <see cref="Matches"/>. Unlike on Linux every process of the machine
/// counts, not only the launcher's descendants: Wine daemonises and macOS has no subreaper to keep the game in the launcher's tree. The
/// caller tells a new game from an old one by the processes that existed before it started.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MacGameProcessFinder : GameProcessFinder
{
    private const string WinePrefix = "wine";

    public override IEnumerable<int> Find(string exeName) => FindAny([exeName]);

    /// <summary>Pids of the live processes (not this one) that are one of <paramref name="exeNames"/>.</summary>
    public static IEnumerable<int> FindAny(IReadOnlyList<string> exeNames)
    {
        int self = Environment.ProcessId;
        foreach (var pid in MacProcessTree.AllPids())
        {
            if (pid == self || MacProcessTree.InfoOf(pid) is not { IsZombie: false } info)
                continue;
            var path = MacProcessTree.ExePath(pid);
            // argv costs a sysctl per process: only a Wine loader needs it.
            var arguments = IsWineProgram(info.Name, path) ? MacProcessTree.Arguments(pid) : [];
            foreach (var exeName in exeNames)
                if (Matches(exeName, info.Name, path, arguments))
                {
                    yield return pid;
                    break;
                }
        }
    }

    /// <summary>
    /// A process is the game when its own program is the game executable, or when its program is a Wine loader (a file whose name
    /// starts with "wine") that carries the game executable in its arguments. <paramref name="exeName"/> may be a relative path
    /// (<c>World of Warcraft.app/Contents/MacOS/World of Warcraft</c> for the native client); only its last component counts, and a path
    /// counts by its last component, after "/" or "\". The program is the game by its process name (the kernel keeps 16 characters of it
    /// in p_comm, so a name of 15 or more characters that begins the executable's name is that executable too) or by the file behind the process.
    /// The <c>start</c> wrapper (<c>wine start /unix Wow.exe</c>) carries the game's path too, but only starts it and exits: not the game.
    /// </summary>
    internal static bool Matches(string exeName, string? procName, string? exePath, IReadOnlyList<string> argv)
    {
        exeName = FileName(exeName) ?? exeName;
        if (NameMatches(procName, exeName) || string.Equals(FileName(exePath), exeName, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!IsWineProgram(procName, exePath))
            return false;
        bool carriesGame = false;
        foreach (var argument in argv)
        {
            var name = FileName(argument);
            if (string.Equals(name, exeName, StringComparison.OrdinalIgnoreCase))
                carriesGame = true;
            else if (string.Equals(name, "start.exe", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "start", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return carriesGame;
    }

    private const int TruncatedNameLength = 15;

    private static bool NameMatches(string? procName, string exeName) =>
        procName is not null
        && (string.Equals(procName, exeName, StringComparison.OrdinalIgnoreCase)
            || (procName.Length >= TruncatedNameLength && procName.Length < exeName.Length && exeName.StartsWith(procName, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The program is a Wine loader: wine, wine64, wine-preloader, wine64-preloader, wineloader (CrossOver).</summary>
    internal static bool IsWineProgram(string? procName, string? exePath) =>
        (FileName(exePath) ?? procName)?.StartsWith(WinePrefix, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The last component of a Unix or Windows path; null for null or empty.</summary>
    internal static string? FileName(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        return name.Length > 0 ? name : null;
    }

    /// <summary>
    /// Opens the process and tells <see cref="WineDetector"/> whether it is a Wine process: the key patch has to know whether the client it
    /// patches is a Windows program under Wine (record quirks, heap in mapped memory) or a native macOS program.
    /// </summary>
    public override IGameProcess Open(int pid)
    {
        WineDetector.MacGameUnderWine = IsWineProgram(MacProcessTree.InfoOf(pid)?.Name, MacProcessTree.ExePath(pid));
        return new MacGameProcess(pid);
    }
}
