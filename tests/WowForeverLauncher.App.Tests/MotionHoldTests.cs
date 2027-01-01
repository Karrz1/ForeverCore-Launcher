using WowForeverLauncher.App.Skin;

namespace WowForeverLauncher.App.Tests;

/// <summary>
/// a player, 0.1.40.2 (30 Nov 2026): the launcher alone kept the CPU busy. The moving scene is drawn 30 times a second, so it is held while the
/// game runs and while no launcher window is in front; the player's own Moving background choice is kept apart from both.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class MotionHoldTests(UiFixture ui)
{
    [Fact]
    public Task TheMotionIsHeldWhileAwayOrInTheGameAndTheChoiceIsKept() => ui.Run(() =>
    {
        try
        {
            ElfClock.SetStill(false);
            ElfClock.SetPaused(false);
            ElfClock.SetAway(false);
            Assert.False(ElfClock.Still);

            ElfClock.SetAway(true);
            Assert.True(ElfClock.Still);
            Assert.False(ElfClock.ChosenStill);   // Settings still shows Moving background on
            ElfClock.SetPaused(true);
            ElfClock.SetAway(false);
            Assert.True(ElfClock.Still);          // the game still runs
            ElfClock.SetPaused(false);
            Assert.False(ElfClock.Still);

            ElfClock.SetStill(true);
            Assert.True(ElfClock.Still);
            Assert.True(ElfClock.ChosenStill);
        }
        finally
        {
            ElfClock.SetStill(false);
            ElfClock.SetPaused(false);
            ElfClock.SetAway(false);
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task AWindowInFrontLetsItMoveAndClosingTheLastOneHoldsIt() => ui.Run(() =>
    {
        var window = new ForeverWindow();
        try
        {
            ElfClock.SetStill(false);
            ElfClock.SetPaused(false);
            window.Show();
            // what Activated does on a real desktop: the headless platform does not always raise it (with windows of earlier tests open,
            // Activate on a new one raised nothing), so the window is put in front the way the Activated handler does it
            ForeverWindow.InFront(window, true);
            Assert.Contains(window, ForeverWindow.InFrontNow);
            Assert.False(ElfClock.Still);
            window.Close();   // the real Closed handler takes it out
            Assert.DoesNotContain(window, ForeverWindow.InFrontNow);
            // windows other tests left open may still count as in front (the session runs them all); with none, the motion is held
            Assert.Equal(ForeverWindow.InFrontNow.Count == 0, ElfClock.Still);
        }
        finally
        {
            ElfClock.SetAway(false);
        }
        return Task.CompletedTask;
    });
}
