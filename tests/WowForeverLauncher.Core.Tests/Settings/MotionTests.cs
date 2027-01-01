using System.Text.Json;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Tests.Settings;

public sealed class MotionTests
{
    [Theory]
    [InlineData(true, 1, 2, false)]     // the player's choice wins on a slow PC
    [InlineData(false, 16, 32, true)]   // and on a fast one
    [InlineData(null, 8, 16, false)]    // a normal PC moves
    [InlineData(null, 2, 16, true)]     // 2 cores or fewer: still
    [InlineData(null, 4, 4, true)]      // under 6 GB: still
    [InlineData(null, 4, 6, false)]     // 6 GB is enough
    [InlineData(null, 4, 0, false)]     // memory unknown does not count as slow
    public void IsStill(bool? moving, int cores, int ramGb, bool still)
        => Assert.Equal(still, Motion.IsStill(moving, cores, ramGb));

    [Fact]
    public void OldSettingsHaveNoChoice()
    {
        var settings = JsonSerializer.Deserialize<LauncherSettings>("{\"Look\":\"ember\"}")!;
        Assert.Null(settings.MovingBackground);
    }
}
