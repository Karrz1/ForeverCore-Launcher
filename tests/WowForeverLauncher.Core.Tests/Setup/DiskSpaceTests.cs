using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.Core.Tests.Setup;

public class DiskSpaceTests
{
    [Fact]
    public void The_available_column_of_the_last_df_line_is_read_in_bytes()
    {
        const string output = "Filesystem     1024-blocks      Used Available Capacity Mounted on\n/dev/nvme0n1p2  1561327288 100000000 1304000000       8% /data\n";

        Assert.Equal(1304000000L * 1024, DiskSpace.ParseDf(output));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Filesystem 1024-blocks Used Available Capacity Mounted on")]
    [InlineData("a b c notanumber 5% /")]
    public void Output_without_an_available_number_gives_nothing(string output) => Assert.Null(DiskSpace.ParseDf(output));

    [Fact]
    public void Sizes_read_like_a_file_manager_shows_them()
    {
        Assert.Equal("212 GB", DiskSpace.Format(212L * 1024 * 1024 * 1024));
        Assert.Equal("1.3 TB", DiskSpace.Format((long)(1.3 * 1024 * 1024 * 1024 * 1024)));
        Assert.Equal("0 GB", DiskSpace.Format(5));
    }

    [Fact]
    public void A_folder_that_does_not_exist_yet_is_measured_on_the_disk_it_will_be_on()
    {
        var free = DiskSpace.FreeBytes(Path.Combine(Path.GetTempPath(), "forever-no-such-folder", "inside"));

        Assert.True(free > 0);
    }
}
