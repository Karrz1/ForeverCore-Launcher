namespace WowForeverLauncher.Core.Client;

/// <summary>
/// A Battle.net product a client folder can hold: its <c>.build.info</c> product id, game folder and program. <see cref="Exe"/> is the Windows
/// program; <see cref="MacExe"/> (when the product has a native macOS client) is the Mach-O inside the app bundle, as a path relative to the game folder.
/// </summary>
public sealed record ClientLayout(string Product, string Folder, string Exe)
{
    /// <summary>The app bundle the macOS client is, in the game folder.</summary>
    public const string MacAppName = "World of Warcraft.app";


    public static readonly ClientLayout Forever = new("wowf", "_forever_", "Wow.exe") { MacExe = MacAppName + "/Contents/MacOS/World of Warcraft" };
    public static readonly ClientLayout ClassicBeta = new("wow_classic_beta", "_classic_beta_", "WowB.exe");

    /// <summary>In the order the launcher prefers them when their builds tie.</summary>
    public static readonly IReadOnlyList<ClientLayout> All = [Forever, ClassicBeta];

    /// <summary>The native macOS program, relative to the game folder; null for a product that has none.</summary>
    public string? MacExe { get; init; }

    public static ClientLayout? ForFolderName(string folderName) =>
        All.FirstOrDefault(l => string.Equals(l.Folder, folderName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The program of this product that is in <paramref name="gameDir"/>, as a path relative to it: the Windows program and the macOS app program
    /// are both looked for everywhere (a Windows client also runs on a Mac, under Wine), the one that fits this system first. Null when neither is there.
    /// </summary>
    /// <param name="macFirst">Looks for the macOS program first (default: on macOS).</param>
    public string? FindProgram(string gameDir, bool? macFirst = null)
    {
        string?[] candidates = (macFirst ?? OperatingSystem.IsMacOS()) ? [MacExe, Exe] : [Exe, MacExe];
        foreach (var candidate in candidates)
        {
            if (candidate is not null && File.Exists(Path.Combine(gameDir, candidate)))
                return candidate;
        }
        return null;
    }

    /// <summary>True for a program path inside an app bundle (<c>X.app/Contents/MacOS/X</c>): a native macOS program.</summary>
    public static bool IsMacProgram(string exe) => exe.Replace('\\', '/').Contains(".app/Contents/MacOS/", StringComparison.OrdinalIgnoreCase);
}
