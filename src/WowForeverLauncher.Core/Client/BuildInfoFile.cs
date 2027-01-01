namespace WowForeverLauncher.Core.Client;

/// <summary>One product row of Battle.net's <c>.build.info</c>: column name (without the <c>!TYPE:n</c> suffix) to value.</summary>
public sealed class BuildInfoRow(IReadOnlyDictionary<string, string> fields)
{
    public string? Get(string column) => fields.TryGetValue(column, out var v) ? v : null;
    public string Product => Get("Product")?.Trim() ?? "";
    public string? Version => Get("Version")?.Trim();
    public string? Tags => Get("Tags");
    public int? Build => ClientBuildInfo.BuildNumber(Version);
}

/// <summary>The pipe-separated <c>.build.info</c> Battle.net keeps next to the game folders: a header line, then one row per installed product.</summary>
public sealed class BuildInfoFile(IReadOnlyList<BuildInfoRow> rows)
{
    public const string FileName = ".build.info";

    public IReadOnlyList<BuildInfoRow> Rows => rows;

    /// <summary>Null when the file cannot be read or has no data row.</summary>
    public static BuildInfoFile? Read(string clientDir)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(Path.Combine(clientDir, FileName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (lines.Length < 2)
            return null;
        var columns = lines[0].Split('|').Select(c => c.Split('!')[0]).ToArray();
        var rows = new List<BuildInfoRow>();
        foreach (var line in lines.Skip(1).Where(l => l.Trim().Length > 0))
        {
            var cells = line.Split('|');
            var fields = new Dictionary<string, string>();
            for (int i = 0; i < Math.Min(cells.Length, columns.Length); i++)
                fields[columns[i]] = cells[i];
            rows.Add(new BuildInfoRow(fields));
        }
        return new BuildInfoFile(rows);
    }
}
