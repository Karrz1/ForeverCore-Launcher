using Avalonia;
using Avalonia.Headless;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Tests;

/// <summary>The launcher's own App, headless: no screen, the real windows, styles and handlers.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<global::WowForeverLauncher.App.App>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
}

/// <summary>
/// One headless UI session for all UI tests. The launcher's settings and data folders point into a folder of the test (never the player's
/// real ones) before any window or setting is made.
/// </summary>
public sealed class UiFixture : IDisposable
{
    public string Home { get; }
    public HeadlessUnitTestSession Session { get; }

    public UiFixture()
    {
        Home = Directory.CreateTempSubdirectory("forever-ui-").FullName;
        Environment.SetEnvironmentVariable(LauncherSettings.ConfigDirVariable, Path.Combine(Home, "config"));
        Environment.SetEnvironmentVariable(BotPaths.DataDirVariable, Path.Combine(Home, "data"));
        Directory.CreateDirectory(Path.Combine(Home, "config"));
        Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));
    }

    public string ConfigDir => Path.Combine(Home, "config");

    /// <summary>
    /// Runs <paramref name="test"/> on the UI thread of the session (the only thread that may touch windows), with a time limit, and waits for
    /// all of it. The session has no Dispatch overload for a plain Func&lt;Task&gt;: one passed as it is binds to Dispatch&lt;Task&gt;, which only
    /// waits until the test has started and drops its failures (the first PC run passed everything that way). Func&lt;Task&lt;bool&gt;&gt; is awaited.
    /// </summary>
    public async Task Run(Func<Task> test)
    {
        var done = await Session.Dispatch(async () =>
        {
            await test();
            return true;
        }, new CancellationTokenSource(TimeSpan.FromMinutes(3)).Token);
        Assert.True(done);
    }

    public void Dispose()
    {
        Session.Dispose();
        try
        {
            Directory.Delete(Home, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

[CollectionDefinition(Name)]
public sealed class UiCollection : ICollectionFixture<UiFixture>
{
    public const string Name = "ui";
}
