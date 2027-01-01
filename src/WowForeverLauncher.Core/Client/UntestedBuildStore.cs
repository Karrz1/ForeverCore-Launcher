using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Client;

/// <summary>A client build the player agreed to play although no release knows it yet: its full version (1.60.1.70900) and build.</summary>
public sealed record UntestedBuild(string Version, int Build);

/// <summary><c>untested-builds.txt</c> in the config folder: one full client version per line.</summary>
public sealed partial class UntestedBuildStore(string configDir)
{
    public const string FileName = "untested-builds.txt";

    public string Path { get; } = System.IO.Path.Combine(configDir, FileName);

    /// <summary>Every well-formed line, in file order, with no filtering by release.</summary>
    public IReadOnlyList<UntestedBuild> ReadAll()
    {
        var result = new List<UntestedBuild>();
        string[] lines;
        try
        {
            lines = File.ReadAllLines(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return result;
        }
        foreach (var line in lines)
        {
            var t = line.Trim();
            if (FullVersion().IsMatch(t) && int.TryParse(t[(t.LastIndexOf('.') + 1)..], out var build) && result.All(r => r.Build != build))
                result.Add(new UntestedBuild(t, build));
        }
        return result;
    }

    public void Add(string version)
    {
        Directory.CreateDirectory(configDir);
        File.AppendAllText(Path, version + "\n");
    }

    /// <summary>Rewrites the file with <paramref name="keep"/>, or deletes it when none is left.</summary>
    public void Replace(IReadOnlyCollection<UntestedBuild> keep)
    {
        if (keep.Count == 0)
        {
            File.Delete(Path);
            return;
        }
        File.WriteAllLines(Path, keep.Select(k => k.Version));
    }

    [GeneratedRegex(@"^\d+\.\d+\.\d+\.\d+$")]
    private static partial Regex FullVersion();
}
