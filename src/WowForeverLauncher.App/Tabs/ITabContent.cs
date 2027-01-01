using WowForeverLauncher.App.Main;

namespace WowForeverLauncher.App.Tabs;

/// <summary>The tabs of the main window, in the original's numbering. The left column shows them News, Patch notes, Server, AI bots, Settings.</summary>
public enum TabId { News = 0, Notes = 1, Server = 2, Settings = 3, Ai = 4 }

/// <summary>
/// Optional interface of a control given to <see cref="MainWindow.SetTabContent"/>. The window lays the control out in the tab body
/// (<see cref="MainWindow.TabBodyWidth"/> x <see cref="MainWindow.TabBodyHeight"/> design units, below the framed header) and calls these hooks.
/// </summary>
public interface ITabContent
{
    /// <summary>The tab was selected (true) or left (false).</summary>
    void OnTabSelected(bool selected);

    /// <summary>The UI language changed; re-set every text that was set from code.</summary>
    void OnLanguageChanged();

    /// <summary>Something outside the tab changed the launcher settings (the server dropdown, the setup wizard, a join); re-read <see cref="MainWindow.Settings"/>.</summary>
    void OnSettingsChanged();
}
