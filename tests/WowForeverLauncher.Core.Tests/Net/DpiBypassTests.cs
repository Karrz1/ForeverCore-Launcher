using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tests.Net;

public class DpiBypassTests
{
    [Fact]
    public void Nothing_is_found_among_ordinary_programs()
    {
        Assert.Empty(DpiBypass.Detect(["bash", "WoW", "Forever Launcher", "cloudflared", ""]));
        Assert.Empty(DpiBypass.Detect([]));
    }

    [Theory]
    [InlineData("winws", "zapret")]
    [InlineData("winws.exe", "zapret")]
    [InlineData("WinWS.EXE", "zapret")]
    [InlineData("nfqws", "zapret")]
    [InlineData("zapret", "zapret")]
    [InlineData("goodbyedpi.exe", "GoodbyeDPI")]
    [InlineData("ciadpi", "ByeDPI")]
    [InlineData("ByeDPI.exe", "ByeDPI")]
    [InlineData("spoofdpi", "SpoofDPI")]
    public void A_running_tool_is_named_whatever_the_case_or_exe_suffix(string process, string tool) =>
        Assert.Equal(new[] { tool }, DpiBypass.Detect(["explorer.exe", process]).ToArray());

    [Fact]
    public void A_tool_with_two_processes_is_named_once_and_all_running_tools_are_named()
    {
        var found = DpiBypass.Detect(["ciadpi", "byedpi", "winws.exe", "GoodbyeDPI.exe"]);

        Assert.Equal(new[] { "zapret", "GoodbyeDPI", "ByeDPI" }, found.ToArray());
    }

    [Fact]
    public void Every_listed_process_name_is_detected()
    {
        Assert.Contains("winws", DpiBypass.ProcessNames);
        Assert.Contains("nfqws", DpiBypass.ProcessNames);
        foreach (var name in DpiBypass.ProcessNames)
            Assert.Single(DpiBypass.Detect([name]));
    }

    [Fact]
    public void Scanning_this_pc_does_not_throw()
    {
        var found = DpiBypass.Detect();

        Assert.NotNull(found);
    }
}
