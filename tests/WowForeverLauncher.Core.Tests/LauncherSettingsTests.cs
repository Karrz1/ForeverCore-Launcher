using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Tests;

public class LauncherSettingsTests
{
    [Fact]
    public void LanguageLookAndTrayRoundTrip()
    {
        var dir = Directory.CreateTempSubdirectory("fl-settings-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            Assert.Null(LauncherSettings.Load(path).Language);
            Assert.Equal("slate", LauncherSettings.Load(path).Look);
            Assert.True(LauncherSettings.Load(path).CheckForUpdates);

            new LauncherSettings { Language = "ru", Look = "ember", HideToTray = true, CheckForUpdates = false }.Save(path);
            var loaded = LauncherSettings.Load(path);
            Assert.Equal("ru", loaded.Language);
            Assert.Equal("ember", loaded.Look);
            Assert.True(loaded.HideToTray);
            Assert.False(loaded.CheckForUpdates);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AnOldSettingsFileWithoutTheNewFieldsStillLoads()
    {
        var dir = Directory.CreateTempSubdirectory("fl-settings-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, """{"GameDir":"/games/wow","SetupDone":true,"Servers":[{"Name":"A","Address":"127.0.0.1"}],"SelectedServer":"A"}""");
            var loaded = LauncherSettings.Load(path);
            Assert.Equal("/games/wow", loaded.GameDir);
            Assert.Null(loaded.Language);
            Assert.Equal("slate", loaded.Look);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void The_look_of_an_older_launcher_opens_Universal_and_a_new_choice_stays()
    {
        // up to 0.1.39 every file had "Look": "nightelf", the old violet look's default; 0.1.40 opens Universal (27 Nov 2026)
        var dir = Directory.CreateTempSubdirectory("fl-settings-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, """{"SetupDone":true,"Servers":[{"Name":"A","Address":"127.0.0.1"}],"Look":"nightelf"}""");
            var loaded = LauncherSettings.Load(path);
            Assert.Equal("slate", loaded.Look);

            loaded.Look = "nightelf";   // Allure picked in 0.1.40
            loaded.Save(path);
            Assert.Equal("nightelf", LauncherSettings.Load(path).Look);
            Assert.Contains("\"LookChoice\"", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AutoStartServerIsOffByDefaultAndRoundTrips()
    {
        var dir = Directory.CreateTempSubdirectory("fl-settings-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            Assert.False(LauncherSettings.Load(path).AutoStartServer);
            new LauncherSettings { AutoStartServer = true }.Save(path);
            Assert.True(LauncherSettings.Load(path).AutoStartServer);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
