using System.Diagnostics;
using WowForeverLauncher.Core.Tests.Certificates;
using WowForeverLauncher.Core.Update;

namespace WowForeverLauncher.Core.Tests.Update;

public class MacProgramSigningTests
{
    [Fact]
    public void CodesignSignsAdHocWithTheProgramsIdentifierAndEntitlements()
    {
        Assert.Equal(["--force", "--sign", "-", "--identifier", "forever-launcher", "/app/forever-launcher.new"],
            MacProgramSigning.CodesignArguments("/app/forever-launcher.new", "/app/forever-launcher", null));
        Assert.Equal(["--force", "--sign", "-", "--entitlements", "/app/forever-launcher.entitlements", "--identifier", "WowForeverLauncher", "/app/WowForeverLauncher.new"],
            MacProgramSigning.CodesignArguments("/app/WowForeverLauncher.new", "/app/WowForeverLauncher", "/app/forever-launcher.entitlements"));
    }

    [Fact]
    public void TheEntitlementsFileIsFoundBesideTheProgramOrInTheBundlesResources()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var dir = new TempDir();
        var macOs = Path.Combine(dir.Path, "WowForeverLauncher.app", "Contents", "MacOS");
        var resources = Path.Combine(dir.Path, "WowForeverLauncher.app", "Contents", "Resources");
        Directory.CreateDirectory(macOs);
        Directory.CreateDirectory(resources);
        var program = Path.Combine(macOs, "WowForeverLauncher");

        Assert.Null(MacProgramSigning.FindEntitlements(program));

        var inResources = Path.Combine(resources, MacProgramSigning.EntitlementsFile);
        File.WriteAllText(inResources, "<plist/>");
        Assert.Equal(inResources, MacProgramSigning.FindEntitlements(program));

        var beside = Path.Combine(macOs, MacProgramSigning.EntitlementsFile);
        File.WriteAllText(beside, "<plist/>");
        Assert.Equal(beside, MacProgramSigning.FindEntitlements(program));
    }

    [Fact]
    public void ASignedProgramCountsAsTheReleaseItCameFromOnlyWhileItIsUnchanged()
    {
        const string asset = "aa11", signed = "bb22";
        var marker = $"{asset} {signed}\n";

        Assert.Equal(asset, MacProgramSigning.EffectiveHash("BB22", marker));
        Assert.Equal("cc33", MacProgramSigning.EffectiveHash("cc33", marker));   // replaced by hand since
        Assert.Equal("bb22", MacProgramSigning.EffectiveHash("bb22", null));
        Assert.Equal("bb22", MacProgramSigning.EffectiveHash("bb22", ""));
        Assert.Equal("bb22", MacProgramSigning.EffectiveHash("bb22", "garbage"));
    }

    [Fact]
    public void TheInstalledNoteIsWrittenAndReadBack()
    {
        using var dir = new TempDir();
        var marker = Path.Combine(dir.Path, "config", "self-update-installed.txt");

        MacProgramSigning.WriteInstalled(marker, "AA11", "BB22");

        Assert.Equal("aa11 bb22\n", File.ReadAllText(marker));
        Assert.Equal("aa11", MacProgramSigning.EffectiveHash("bb22", File.ReadAllText(marker)));
    }

    [Fact]
    public void AFailedPreparationLeavesTheRunningProgramInPlaceAndNothingBehind()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var dir = new TempDir();
        var program = Path.Combine(dir.Path, "forever-launcher");
        File.WriteAllText(program, "old");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var seen = "";
        var failure = Assert.Throws<IOException>(() => SelfUpdate.Replace(program, [1, 2, 3], file =>
        {
            seen = file + ":" + File.ReadAllBytes(file).Length + ":" + File.GetUnixFileMode(file).HasFlag(UnixFileMode.UserExecute);
            throw new IOException("codesign failed");
        }));

        Assert.Equal("codesign failed", failure.Message);
        Assert.Equal(program + ".new:3:True", seen);
        Assert.Equal("old", File.ReadAllText(program));
        Assert.Equal(["forever-launcher"], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void ThePreparedFileIsTheOneThatTakesThePlace()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var dir = new TempDir();
        var program = Path.Combine(dir.Path, "forever-launcher");
        File.WriteAllText(program, "old");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        SelfUpdate.Replace(program, [1, 2, 3], file => File.AppendAllText(file, "+signed"));

        Assert.Equal("\u0001\u0002\u0003+signed", File.ReadAllText(program));
        Assert.Equal("old", File.ReadAllText(program + ".old"));
        Assert.False(File.Exists(program + ".new"));
    }

    [Fact]
    public void PrepareSignsACopyOfASystemProgramAdHoc()
    {
        if (!OperatingSystem.IsMacOS() || !File.Exists(MacProgramSigning.Codesign) || !File.Exists("/usr/bin/true"))
            return;
        using var dir = new TempDir();
        var program = Path.Combine(dir.Path, "forever-launcher");
        var fresh = program + ".new";
        File.Copy("/usr/bin/true", program);
        File.Copy("/usr/bin/true", fresh);

        MacProgramSigning.Prepare(fresh, program);

        var info = new ProcessStartInfo(MacProgramSigning.Codesign) { RedirectStandardError = true, UseShellExecute = false, ArgumentList = { "--verify", "--strict", fresh } };
        using var verify = Process.Start(info)!;
        var errors = verify.StandardError.ReadToEnd();
        verify.WaitForExit();
        Assert.True(verify.ExitCode == 0, errors);
    }
}
