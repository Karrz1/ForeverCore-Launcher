using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.Core.Tests.Setup;

public sealed class VcRuntimeTests : IDisposable
{
    private static readonly string[] All = ["vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "msvcp140_atomic_wait.dll"];
    private readonly string _root = Directory.CreateTempSubdirectory("vcrt").FullName;
    private string SystemDir => Path.Combine(_root, "System32");

    public VcRuntimeTests()
    {
        Directory.CreateDirectory(SystemDir);
        Directory.CreateDirectory(Path.Combine(_root, "server"));
        Directory.CreateDirectory(Path.Combine(_root, "repack"));
    }

    public void Dispose() => Directory.Delete(_root, true);

    /// <summary>The files hold their own version as text, which the reader below gives back.</summary>
    private void Put(string folder, string version, params string[] files)
    {
        foreach (var file in files)
            File.WriteAllText(Path.Combine(folder, file), version);
    }

    private VcRuntimeReport? Check() => VcRuntime.Check(_root, SystemDir, p => Version.TryParse(File.ReadAllText(p), out var v) ? v : null);

    [Theory]
    [InlineData("14.36.32532", VcRuntimeState.Old)]
    [InlineData("14.39.33519", VcRuntimeState.Old)]
    [InlineData("14.40.33810", VcRuntimeState.Ok)]
    [InlineData("14.50.35710", VcRuntimeState.Ok)]
    [InlineData("unreadable", VcRuntimeState.Ok)]
    public void The_version_decides(string version, VcRuntimeState expected)
    {
        Put(SystemDir, version, All);
        Assert.Equal(expected, Check()!.State);
    }

    [Fact]
    public void A_missing_file_is_named()
    {
        Put(SystemDir, "14.44.35211", "vcruntime140.dll", "msvcp140.dll", "msvcp140_atomic_wait.dll");
        Assert.Equal(new VcRuntimeReport(VcRuntimeState.Missing, "vcruntime140_1.dll"), Check());
    }

    [Fact]
    public void A_copy_next_to_the_server_counts_first()
    {
        Put(SystemDir, "14.29.30133", All);
        Assert.Equal(new VcRuntimeReport(VcRuntimeState.Old, "14.29.30133"), Check());
        Put(Path.Combine(_root, "server"), "14.44.35211", All);
        Assert.Equal(VcRuntimeState.Ok, Check()!.State);
    }

    [Fact]
    public void No_system_folder_says_nothing()
    {
        Assert.Null(VcRuntime.Check(_root, "", _ => null));
        if (!OperatingSystem.IsWindows())
            Assert.Null(VcRuntime.Check(_root));
    }

    [Fact]
    public void Installs_only_with_a_package_that_can()
    {
        Assert.False(VcRuntime.CanInstall(_root));
        var helpers = Path.Combine(_root, "repack", "mysql-helpers.ps1");
        File.WriteAllText(helpers, "function Start-OurMySql { }");
        Assert.False(VcRuntime.CanInstall(_root));
        File.WriteAllText(helpers, "function Update-VcRuntime([string]$Root) { }");
        Assert.True(VcRuntime.CanInstall(_root));
    }

    [Fact]
    public void The_install_command_survives_a_quote_in_the_folder()
    {
        var command = VcRuntime.InstallStart("/games/Bob's server").ArgumentList[^1];
        Assert.Contains("Update-VcRuntime '/games/Bob''s server'", command);
        Assert.StartsWith(". '/games/Bob''s server", command);
    }
}
