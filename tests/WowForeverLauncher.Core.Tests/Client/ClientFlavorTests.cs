using WowForeverLauncher.Core.Client;

namespace WowForeverLauncher.Core.Tests.Client;

public class ClientFlavorTests
{
    private static GameFolder Forever(TempDir dir) => new(dir.Combine("_forever_"), "Wow.exe", "1.60.1.71037");

    private static void Flavor(TempDir dir, string product) =>
        File.WriteAllText(dir.Combine("_forever_", ClientFlavor.FileName), "Product Flavor!STRING:0\n" + product + "\n");

    [Fact]
    public void OnlyForeverInstalledIsFineWithOrWithoutTheFile()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wowf", "1.60.1.71037", ""));
        Assert.Null(ClientFlavor.WrongData(Forever(dir), out _));
        Flavor(dir, "wowf");
        Assert.Null(ClientFlavor.WrongData(Forever(dir), out _));
    }

    [Fact]
    public void AnotherWowNextToItNeedsTheFile()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wow", "12.1.5.70077", ""), ("wowf", "1.60.1.71037", ""));
        Assert.NotNull(ClientFlavor.WrongData(Forever(dir), out var loads));
        Assert.Equal("wow", loads);
        Flavor(dir, "wowf");
        Assert.Null(ClientFlavor.WrongData(Forever(dir), out _));
        Assert.Equal("wowf", ClientFlavor.Read(dir.Combine("_forever_")));
    }

    [Fact]
    public void AFileNamingTheOtherProductIsAMiss()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wow", "12.1.5.70077", ""), ("wowf", "1.60.1.71037", ""));
        Flavor(dir, "wow");
        Assert.NotNull(ClientFlavor.WrongData(Forever(dir), out var loads));
        Assert.Equal("wow", loads);
    }

    [Fact]
    public void AnInstallWithoutAForeverRowIsAMiss()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wow", "12.1.5.70077", ""));
        FakePe.Write(dir.Combine("_forever_", "Wow.exe"), "1.60.1.71037");
        Flavor(dir, "wowf");
        Assert.NotNull(ClientFlavor.WrongData(Forever(dir), out var loads));
        Assert.Equal("wow", loads);
    }

    [Fact]
    public void AnUnknownNameOrNoBuildInfoIsLeftToTheGame()
    {
        using var dir = new TempDir();
        ClientFixture.MakeClient(dir.Path, ("wow", "12.1.5.70077", ""), ("wowf", "1.60.1.71037", ""));
        Flavor(dir, "wowf_something_new");
        Assert.Null(ClientFlavor.WrongData(Forever(dir), out _));

        using var bare = new TempDir();
        FakePe.Write(bare.Combine("_forever_", "Wow.exe"), "1.60.1.71037");
        Assert.Null(ClientFlavor.WrongData(Forever(bare), out _));
    }
}
