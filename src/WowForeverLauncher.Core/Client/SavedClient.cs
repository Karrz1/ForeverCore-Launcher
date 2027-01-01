using System.Text;

namespace WowForeverLauncher.Core.Client;

/// <summary>client.txt in the config folder: the client folder on the first line, then <c>picked</c> when the player chose it (it is then never replaced).</summary>
public sealed record SavedClient(string Dir, bool Picked)
{
    public const string FileName = "client.txt";

    public static SavedClient? Load(string configDir)
    {
        try
        {
            var lines = File.ReadAllLines(Path.Combine(configDir, FileName));
            if (lines.Length == 0 || lines[0].Trim().Length == 0)
                return null;
            return new SavedClient(lines[0].Trim(), lines.Length > 1 && lines[1].Trim() == "picked");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save(string configDir, string dir, bool picked)
    {
        if (Load(configDir) is { Picked: true } old && SameDir(old.Dir, dir))
            picked = true; // the player's own choice stays marked
        Directory.CreateDirectory(configDir);
        File.WriteAllText(Path.Combine(configDir, FileName), dir + (picked ? "\npicked" : "") + "\n", Encoding.ASCII);
    }

    public static bool SameDir(string? a, string? b) =>
        a is not null && b is not null &&
        // Windows and macOS (APFS default) file systems ignore case: two spellings of one folder are the same folder.
        string.Equals(Trim(a), Trim(b), OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string Trim(string p) => p.Length > 1 ? p.TrimEnd('/', '\\') : p;
}
