using System.Text.Json;

namespace WowForeverLauncher.Core.News;

/// <summary>The version of an installed server package: <c>version.json</c> (<c>{"version": "0.1.35"}</c>) in the package root, as the original launcher reads it.</summary>
public static class PackageVersion
{
    public const string FileName = "version.json";

    /// <summary>
    /// The version found next to <paramref name="serverDir"/> (the package root, which holds the server folder) or in it; null when there is
    /// no such file, it is unreadable, or it has no version.
    /// </summary>
    public static string? Read(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir))
            return null;
        var trimmed = serverDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidates = new List<string> { Path.Combine(trimmed, FileName) };
        if (Path.GetDirectoryName(trimmed) is { Length: > 0 } parent)
            candidates.Insert(0, Path.Combine(parent, FileName));
        foreach (var file in candidates)
        {
            try
            {
                if (!File.Exists(file))
                    continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (doc.RootElement.ValueKind == JsonValueKind.Object && ReleaseFeed.Str(doc.RootElement, "version", "") is { Length: > 0 } version)
                    return version;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
            }
        }
        return null;
    }
}
