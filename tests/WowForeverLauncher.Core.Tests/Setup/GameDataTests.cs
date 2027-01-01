using WowForeverLauncher.Core.Setup;
using WowForeverLauncher.Core.Tests.Bots;

namespace WowForeverLauncher.Core.Tests.Setup;

public class GameDataTests : IDisposable
{
    private static readonly string[] Tiles = ["0000_43_31", "0000_48_32", "0001_33_39", "0000_28_28", "0001_12_30", "0001_37_32"];

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>An install folder next to the others, with version.json and game data: complete (marker and start zones) or not.</summary>
    private string Install(string name, bool complete, string? marker = "", int mmaps = 0, string dataVersion = "1")
    {
        var root = Path.Combine(_dir.Path, name);
        var data = GameData.OwnDir(root);
        Directory.CreateDirectory(Path.Combine(data, "maps"));
        Directory.CreateDirectory(Path.Combine(data, "dbc"));
        Directory.CreateDirectory(Path.Combine(data, "mmaps"));
        File.WriteAllText(Path.Combine(root, "version.json"), $$"""{ "dataVersion": "{{dataVersion}}" }""");
        File.WriteAllText(Path.Combine(data, "maps", "0000_10_10.map"), "x");
        for (var i = 0; i < mmaps; i++)
            File.WriteAllText(Path.Combine(data, "mmaps", $"{i:D4}.mmap"), "x");
        if (complete)
        {
            foreach (var map in new[] { "0000", "0001" })
            {
                Directory.CreateDirectory(Path.Combine(data, "vmaps", map));
                File.WriteAllText(Path.Combine(data, "vmaps", map, map + ".vmtree"), "x");
            }
            foreach (var tile in Tiles)
            {
                File.WriteAllText(Path.Combine(data, "maps", tile + ".map"), "x");
                File.WriteAllText(Path.Combine(data, "vmaps", tile[..4], tile + ".vmtile"), "x");
            }
        }
        if (marker is not null)
            File.WriteAllText(Path.Combine(data, GameData.CompleteMarker), marker);
        return root;
    }

    [Fact]
    public void A_folder_is_complete_only_with_the_marker_and_every_start_zone_file()
    {
        var complete = Install("a", complete: true);
        var noMarker = Install("b", complete: true, marker: null);
        var noTiles = Install("c", complete: false);

        Assert.Equal(GameDataState.Complete, GameData.Inspect(GameData.OwnDir(complete), complete).State);
        Assert.Equal(GameDataState.Partial, GameData.Inspect(GameData.OwnDir(noMarker), noMarker).State);
        Assert.Equal(GameDataState.Partial, GameData.Inspect(GameData.OwnDir(noTiles), noTiles).State);   // a marker alone is not believed
        Assert.Equal(GameDataState.None, GameData.Inspect(Path.Combine(_dir.Path, "nothing"), complete).State);
    }

    [Fact]
    public void Data_stamped_for_another_data_version_is_stale_and_an_unstamped_marker_is_accepted()
    {
        var stamped = Install("old", complete: true, marker: "2026-11-19T10:00:00\ndataVersion=1\n");
        var unstamped = Install("older", complete: true, marker: "2026-11-19T10:00:00\n");
        var newer = Install("new", complete: false, dataVersion: "2");

        var stale = GameData.Inspect(GameData.OwnDir(stamped), newer);
        Assert.Equal(GameDataState.Stale, stale.State);
        Assert.Contains("2", stale.Note);
        Assert.Equal(GameDataState.Complete, GameData.Inspect(GameData.OwnDir(unstamped), newer).State);
        Assert.Equal(GameDataState.Complete, GameData.Inspect(GameData.OwnDir(stamped), unstamped).State);
    }

    [Fact]
    public void Earlier_installs_next_to_the_package_are_found_complete_first_then_by_pathfinding_maps_and_never_the_package_itself()
    {
        var target = Install("target", complete: false);
        Install("partial-big", complete: false, marker: null, mmaps: 9);
        Install("partial-small", complete: false, marker: null, mmaps: 2);
        Install("complete", complete: true, mmaps: 1);
        Directory.CreateDirectory(Path.Combine(_dir.Path, "unrelated", "server"));

        var found = GameData.Find(target);

        Assert.Equal(["complete", "partial-big", "partial-small"], found.Select(f => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(f.Dir)))!));
        Assert.Equal([GameDataState.Complete, GameDataState.Partial, GameDataState.Partial], found.Select(f => f.State));
    }

    [Fact]
    public void A_folder_the_player_picked_is_the_only_place_looked_in_and_may_be_an_install_or_a_data_folder()
    {
        var target = Install("target", complete: false);
        Install("sibling", complete: true);
        var elsewhere = Install(Path.Combine("far", "away"), complete: true, mmaps: 3);

        var byInstall = GameData.Find(target, elsewhere);
        var byData = GameData.Find(target, GameData.OwnDir(elsewhere));

        Assert.Equal([GameData.OwnDir(elsewhere)], byInstall.Select(f => f.Dir));
        Assert.Equal([GameData.OwnDir(elsewhere)], byData.Select(f => f.Dir));
        Assert.Empty(GameData.Find(target, Path.Combine(_dir.Path, "no-such-folder")));
    }
}
