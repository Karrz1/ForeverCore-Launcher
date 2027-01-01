using Avalonia.Controls;
using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Tests;

/// <summary>Switching looks (Alliance, Horde, Night Elf) changes the colours only: 0.1.37 changed the font and the text sizes of the pages too.</summary>
[Collection(UiCollection.Name)]
public sealed class LookTests(UiFixture ui)
{
    private static string Measure(string look)
    {
        SkinPalette.Set(look);
        var text = new TextBlock { Text = "Settings", FontSize = 16 };
        var box = new TextBox { Text = "C:\\Games", FontSize = 15 };
        var button = new FButton { Kind = BtnKind.Small, Text = "Browse" };
        var page = new StackPanel { Children = { text, box, button } };
        ElfPage.Restyle(page, 1.4);
        return $"ui={SkinFonts.Ui} head={SkinFonts.Head.FontFamily}/{SkinFonts.Head.Weight} label={SkinFonts.Label.FontFamily}/{SkinFonts.Label.Weight} "
            + $"text={text.FontSize:0.###} box={box.FontSize:0.###}/{box.FontFamily} button={button.Kind}/{button.RuneTextMax:0.###}";
    }

    [Fact]
    public Task EveryLookHasTheSameLettersAndSizes() => ui.Run(() =>
    {
        try
        {
            var nightElf = Measure(SkinPalette.NightElf);
            Assert.Equal(nightElf, Measure(SkinPalette.Slate));
            Assert.Equal(nightElf, Measure(SkinPalette.Ember));
        }
        finally
        {
            SkinPalette.Set(SkinPalette.Slate);   // the default look
        }
        return Task.CompletedTask;
    });
}
