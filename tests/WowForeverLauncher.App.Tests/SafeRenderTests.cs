using WowForeverLauncher.App;

namespace WowForeverLauncher.App.Tests;

public sealed class SafeRenderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fl-render-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void A_first_start_draws_on_the_GPU()
    {
        var choice = SafeRender.Decide(_dir, []);
        Assert.False(choice.Software);
        Assert.Equal("", choice.Log);
        Assert.False(File.Exists(Path.Combine(_dir, SafeRender.SoftwareName)));
    }

    [Fact]
    public void The_flag_draws_in_software_once()
    {
        Assert.True(SafeRender.Decide(_dir, [SafeRender.Flag]).Software);
        Assert.False(File.Exists(Path.Combine(_dir, SafeRender.SoftwareName)));
        Assert.False(SafeRender.Decide(_dir, []).Software);
    }

    [Fact]
    public void A_start_that_got_its_window_up_leaves_no_mark()
    {
        SafeRender.Starting(_dir);
        SafeRender.Started(_dir);
        Assert.False(SafeRender.Decide(_dir, []).Software);
    }

    [Fact]
    public void A_start_that_died_turns_software_on_for_good()
    {
        SafeRender.Starting(_dir);   // ... and the process ended before Started
        var choice = SafeRender.Decide(_dir, []);
        Assert.True(choice.Software);
        Assert.Contains("software", choice.Log);
        Assert.True(File.Exists(Path.Combine(_dir, SafeRender.SoftwareName)));

        SafeRender.Starting(_dir);
        SafeRender.Started(_dir);
        Assert.True(SafeRender.Decide(_dir, []).Software);   // stays in software after a good start too

        File.Delete(Path.Combine(_dir, SafeRender.SoftwareName));
        Assert.False(SafeRender.Decide(_dir, []).Software);   // deleting the file tries the GPU again
    }

    [Fact]
    public void Started_without_a_mark_or_folder_is_fine()
    {
        SafeRender.Started(_dir);
        Assert.False(SafeRender.Decide(_dir, []).Software);
    }
}
