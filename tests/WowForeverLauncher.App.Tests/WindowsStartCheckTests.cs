using System.Globalization;

namespace WowForeverLauncher.App.Tests;

/// <summary>A "lite" Windows without a system file the launcher needs: a box that names it, not Windows' "Unknown Hard Error" (issue #15).</summary>
public sealed class WindowsStartCheckTests
{
    [Fact]
    public void Every_file_there_starts_without_a_box_or_log_line()
    {
        var boxes = 0;
        Assert.True(WindowsStartCheck.Run(n => n, (_, _) => boxes++, out var report));
        Assert.Equal("", report);
        Assert.Equal(0, boxes);
    }

    [Fact]
    public void A_missing_fontsub_stops_with_a_box_that_names_it()
    {
        string? shown = null;
        Assert.False(WindowsStartCheck.Run(n => n == "fontsub.dll" ? null : n, (text, _) => shown = text, out var report));
        Assert.Contains("fontsub.dll", report);
        Assert.NotNull(shown);
        Assert.Contains("fontsub.dll", shown);
        Assert.Contains("sfc /scannow", shown);
    }

    [Fact]
    public void Missing_gpu_files_are_logged_and_the_launcher_starts()
    {
        var boxes = 0;
        Assert.True(WindowsStartCheck.Run(n => n is "dxgi.dll" or "dcomp.dll" ? null : n, (_, _) => boxes++, out var report));
        Assert.Contains("dxgi.dll", report);
        Assert.Contains("dcomp.dll", report);
        Assert.Contains("software", report);
        Assert.Equal(0, boxes);
    }

    [Fact]
    public void The_box_is_russian_on_a_russian_windows()
    {
        var text = WindowsStartCheck.Message(["fontsub.dll"], CultureInfo.GetCultureInfo("ru-RU"));
        Assert.Contains("fontsub.dll", text);
        Assert.Contains("sfc /scannow", text);
        Assert.Contains("DISM", text);
        Assert.Contains("Лаунчер", text);
    }
}
