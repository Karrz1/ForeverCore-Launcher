namespace WowForeverLauncher.Core.Tests.Client;

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("fl-client-").FullName;
    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);
    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}

internal static class ClientFixture
{
    public const string Header = "Branch!STRING:0|Active!DEC:1|Tags!STRING:0|Version!STRING:0|Product!STRING:0";

    /// <summary>A client folder: <c>.build.info</c> with one row per (product, version, tags), and the game folder with a fake exe of that version for each known product.</summary>
    public static string MakeClient(string dir, params (string Product, string Version, string Tags)[] rows)
    {
        Directory.CreateDirectory(dir);
        var lines = new List<string> { Header };
        foreach (var (product, version, tags) in rows)
        {
            lines.Add($"eu|1|{tags}|{version}|{product}");
            var layout = WowForeverLauncher.Core.Client.ClientLayout.All.FirstOrDefault(l => l.Product == product);
            if (layout is not null)
                FakePe.Write(System.IO.Path.Combine(dir, layout.Folder, layout.Exe), version);
        }
        File.WriteAllLines(System.IO.Path.Combine(dir, ".build.info"), lines);
        return dir;
    }

    public static WowForeverLauncher.Core.Client.BuildCatalog Catalog(string configDir, params string[] knownBuilds)
    {
        string? file = null;
        if (knownBuilds.Length > 0)
        {
            file = System.IO.Path.Combine(configDir, "client-builds.txt");
            Directory.CreateDirectory(configDir);
            File.WriteAllLines(file, ["# comment", .. knownBuilds, ""]);
        }
        return WowForeverLauncher.Core.Client.BuildCatalog.Load(new(configDir, file, RealmVersion: "1.60.1"));
    }
}
