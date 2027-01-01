using WowForeverLauncher.Core.Client.Mac;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Tests.Client.Mac;

public class MacClientProfileTests
{
    [Fact]
    public void KnownBuildsCarryExactReviewedHashes()
    {
        var p = MacClientProfile.KnownFor("1.60.1.70959");
        Assert.NotNull(p);
        Assert.Equal("f6b107cb617ef0b68cb3fdd88019342b788f4223f03a2c2190f8a4530810bb3d", p.SourceSha256);
        Assert.Equal("729349cbcf1ed8ddc7a74541b3b3a54012030f4ec2d1adefc5ffe09400225314", p.AnalysisArm64Sha256);
        Assert.Equal("4faf9df471160a16e6805e114da09b2ceda6b2dc3fb82397afe2cdced3c5d205", p.PreparedBinarySha256);
        Assert.Equal("ad887adcf63b8746155dd40e1930b80f", p.BuildKey);
        Assert.Equal("4831465d4b6a7db3302338ab0f1ac231", p.CdnKey);
        Assert.Equal("57048e8fc42a9c612d214d3614cb3f6eb5d9768d486e33a2e1bdab58a337ca72", p.TrustBridgeSha256);
    }

    [Fact]
    public void UnknownBuildHasNoReviewedProfile()
    {
        Assert.Null(MacClientProfile.KnownFor("1.60.1.99999"));
    }

    [Fact]
    public void ProfileRoundTripsThroughJson()
    {
        var original = MacClientProfile.KnownFor("1.60.1.70938")!;
        var round = MacClientProfile.FromJson(original.ToJson());
        Assert.Equal(original.Version, round.Version);
        Assert.Equal(original.SourceSha256, round.SourceSha256);
        Assert.Equal(original.AnalysisArm64Sha256, round.AnalysisArm64Sha256);
        Assert.Equal(original.BuildKey, round.BuildKey);
        Assert.Equal(original.CdnKey, round.CdnKey);
        Assert.Equal(original.TrustLeafNotAfter, round.TrustLeafNotAfter);
    }
}

public class MacClientWorkspaceTests
{
    private static readonly string? RealInstall = Directory.Exists("/Applications/World of Warcraft/_forever_/World of Warcraft.app")
        ? "/Applications/World of Warcraft/_forever_"
        : null;

    [Fact]
    public void PrepareRunsTheFullPipelineAgainstTheInstalledClient()
    {
        if (RealInstall is null) return;   // no real install: the pipeline is exercised by the workspace's own verification
        using var configDir = new TempDir();
        var server = new ServerEntry();
        var info = MacClientWorkspace.Prepare(RealInstall, "World of Warcraft.app/Contents/MacOS/World of Warcraft", server, configDir.Path, m => { });
        Assert.True(Directory.Exists(info.GameDir));
        Assert.Equal("World of Warcraft.app/Contents/MacOS/World of Warcraft", info.ExeName);
        Assert.Matches(@"^\d+\.\d+\.\d+\.\d+$", info.Version);   // version is a numeric build like 1.60.1.70959
        Assert.True(info.Env.ContainsKey("DYLD_INSERT_LIBRARIES"));
        Assert.True(info.Env.ContainsKey("FOREVER_CONSTRUCTION_EXPERIMENT"));
        Assert.True(File.Exists(Path.Combine(info.WorkspaceDir, "forever-construction.dylib")));
        Assert.True(File.Exists(Path.Combine(info.WorkspaceDir, "forever-trust.dylib")));
        Assert.True(File.Exists(Path.Combine(info.WorkspaceDir, "experiment.json")));
        var config = Path.Combine(info.GameDir, "WTF", "Config.wtf");
        Assert.True(File.Exists(config));
        Assert.Contains("SET portal", File.ReadAllText(config));
    }

    [Fact]
    public void PrepareIsIdempotentOnASecondCall()
    {
        if (RealInstall is null) return;
        using var configDir = new TempDir();
        var server = new ServerEntry();
        var first = MacClientWorkspace.Prepare(RealInstall, "World of Warcraft.app/Contents/MacOS/World of Warcraft", server, configDir.Path, m => { });
        var second = MacClientWorkspace.Prepare(RealInstall, "World of Warcraft.app/Contents/MacOS/World of Warcraft", server, configDir.Path, m => { });
        Assert.Equal(first.WorkspaceDir, second.WorkspaceDir);
    }
}
