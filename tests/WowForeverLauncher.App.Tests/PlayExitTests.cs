using WowForeverLauncher.App.Main;

namespace WowForeverLauncher.App.Tests;

/// <summary>The play session's wait for the key patcher after the game closed: it never keeps the window in the tray for good.</summary>
public sealed class PlayExitTests
{
    [Fact]
    public async Task A_patcher_that_stops_in_time_counts_as_finished()
    {
        Assert.True(await MainWindow.FinishedWithinAsync(Task.Delay(50), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_patcher_that_never_stops_is_left_behind_after_the_limit()
    {
        var never = new TaskCompletionSource().Task;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(await MainWindow.FinishedWithinAsync(never, TimeSpan.FromMilliseconds(200)));
        Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_patcher_error_is_still_thrown_as_before()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MainWindow.FinishedWithinAsync(Task.FromException(new InvalidOperationException("x")), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void The_limit_leaves_the_patcher_time_for_its_longest_step()
    {
        Assert.InRange(MainWindow.PatcherAfterGameLimit, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60));
    }
}
