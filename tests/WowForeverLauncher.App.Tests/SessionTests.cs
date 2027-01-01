using Avalonia.Controls;

namespace WowForeverLauncher.App.Tests;

/// <summary>The UI tests can fail: a failing test body reaches xunit, and touching a control off the UI thread throws here as it does for players.</summary>
[Collection(UiCollection.Name)]
public sealed class SessionTests(UiFixture ui)
{
    [Fact]
    public async Task AFailureInsideTheSessionFailsTheTest()
    {
        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => ui.Run(async () =>
        {
            await Task.Delay(10);
            throw new InvalidOperationException("from the UI test");
        }));
        Assert.Contains("from the UI test", thrown.ToString());
    }

    [Fact]
    public Task ReadingATextBoxOffTheUiThreadThrows() => ui.Run(async () =>
    {
        var box = new TextBox { Text = "trinity.actual.battle.net" };
        // the shape of the 0.1.37 bug: a text box read inside Task.Run
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Task.Run(() => box.Text));
    });
}
