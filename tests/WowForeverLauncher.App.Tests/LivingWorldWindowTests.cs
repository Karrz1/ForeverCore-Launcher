using System.Reflection;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.App.Tests;

/// <summary>The Living world button of the Bots window: off under 16 GB, and on a big PC one click writes the preset and the continent file.</summary>
[Collection(UiCollection.Name)]
public sealed class LivingWorldWindowTests(UiFixture ui)
{
    private (string ConfDir, Window Window) Open(int ramGb)
    {
        var server = Path.Combine(ui.Home, "living-" + Guid.NewGuid().ToString("N"));
        var confDir = Path.Combine(server, "worldserver.conf.d");
        Directory.CreateDirectory(confDir);
        File.WriteAllText(Path.Combine(server, "worldserver.conf"), "[worldserver]\n");
        var ctor = typeof(BotCountWindow).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
        var window = (Window)ctor.Invoke([new LocalConfEditor(server), ramGb, null]);
        return (confDir, window);
    }

    private static FButton Pick(Window window, int preset)
        => window.GetLogicalDescendants().OfType<FButton>().Single(b => b.Text == BotStrings.BotCountName(preset));

    private static async Task Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    [Fact]
    public Task Small_pcs_cannot_pick_it() => ui.Run(async () =>
    {
        var (_, window) = Open(8);
        try
        {
            window.Show();
            await Settle();
            Assert.False(Pick(window, BotCountSetting.Living).IsEnabled);
            Assert.True(Pick(window, 0).IsEnabled);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task A_big_pc_picks_it_with_one_click_and_another_pick_takes_it_away() => ui.Run(async () =>
    {
        var (confDir, window) = Open(32);
        try
        {
            window.Show();
            await Settle();
            var living = Pick(window, BotCountSetting.Living);
            Assert.True(living.IsEnabled);
            living.PerformClick();
            await Settle();
            Assert.True(File.Exists(Path.Combine(confDir, LivingWorldSetting.FileName)));
            Assert.Contains("Bots.ActiveCap = 600", File.ReadAllText(Path.Combine(confDir, "zz-9-local.conf")));
            Assert.True(living.IsSelected);

            Pick(window, 1).PerformClick();
            await Settle();
            Assert.False(File.Exists(Path.Combine(confDir, LivingWorldSetting.FileName)));
            Assert.False(living.IsSelected);
        }
        finally
        {
            window.Close();
        }
    });
}
