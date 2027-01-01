using System.Runtime.InteropServices;

namespace WowForeverLauncher.Core.Memory;

/// <summary>
/// Whether the game runs under Wine or Proton. The original launcher asked its own ntdll for <c>wine_get_version</c> (it ran inside Wine
/// then). Here the launcher is a native Linux or macOS program in the usual case, and every Windows game it starts is under a compatibility layer.
/// </summary>
public static class WineDetector
{
    private static readonly Lazy<bool> LauncherInWine = new(DetectLauncherInWine);

    /// <summary>The launcher itself is a Windows program running under Wine (Steam Deck, Proton).</summary>
    public static bool LauncherUnderWine => LauncherInWine.Value;

    /// <summary>
    /// The game is a Wine process: always on Linux, on Windows only when the launcher runs under Wine, and on macOS only when the game process
    /// that was opened last is a Wine process (the native macOS client is not: see <see cref="MacGameUnderWine"/>). Wine's records can differ
    /// from Windows' (byte 37 of a key record is 1) and its heap can show up as mapped memory with no file behind it.
    /// </summary>
    public static bool GameUnderWine => OperatingSystem.IsLinux() || (OperatingSystem.IsMacOS() && MacGameUnderWine) || LauncherUnderWine;

    private static volatile bool _macGameUnderWine;

    /// <summary>
    /// macOS only: the game process opened last is a Wine loader (set by <see cref="Game.MacGameProcessFinder"/> when it opens the
    /// process, before anything reads <see cref="GameUnderWine"/> for it). False for the native client and before any process was opened.
    /// </summary>
    internal static bool MacGameUnderWine
    {
        get => _macGameUnderWine;
        set => _macGameUnderWine = value;
    }

    private static bool DetectLauncherInWine()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            return NativeLibrary.TryLoad("ntdll.dll", out var ntdll) && NativeLibrary.TryGetExport(ntdll, "wine_get_version", out _);
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
