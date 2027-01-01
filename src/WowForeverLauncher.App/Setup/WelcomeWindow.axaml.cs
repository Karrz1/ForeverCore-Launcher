using Avalonia.Controls;
using Avalonia.Interactivity;
using WowForeverLauncher.App.Join;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Setup;

/// <summary>What the player picked on the Welcome form.</summary>
public enum WelcomeChoice
{
    /// <summary>The window was closed without a choice.</summary>
    None,
    /// <summary>"Set up my server": the setup wizard from the game folder on, for a server on this PC.</summary>
    SetUpServer,
    /// <summary>"Join a friend's server": the Join window.</summary>
    Join,
    /// <summary>"Use my own server": the setup wizard at the server folder.</summary>
    OwnServer,
}

/// <summary>
/// The first thing a first run shows: the original's "WELCOME / How do you want to play?" form (StartForm) with its three choices, in the
/// original's look (the setup art, EN/RU buttons). <see cref="Open"/> shows it and carries out the choice.
/// </summary>
public sealed partial class WelcomeWindow : ForeverWindow
{
    private readonly string? _installRoot = InstallOffer.PendingRoot();

    public WelcomeWindow()
    {
        InitializeComponent();
        // the form keeps its 680 x 520 coordinates; RaidDialogFrame shows it under a short header, without the empty top
        var page = (Canvas)Content!;
        Content = null;   // the canvas must leave the window before the frame can hold it
        Content = RaidDialogFrame.CompactPage(page);
        FontFamily = SkinFonts.Reading;
        SetupButton.Click += (_, _) => Close(WelcomeChoice.SetUpServer);
        JoinButton.Click += (_, _) => Close(WelcomeChoice.Join);
        OwnButton.Click += (_, _) => Close(WelcomeChoice.OwnServer);
        ApplyTexts();
    }

    protected override void OnLanguageChanged() => ApplyTexts();

    private void ApplyTexts()
    {
        Title = SetupText.T("start.title");
        TitleText.Text = SetupText.T("start.title");
        HeadText.Text = SetupText.T("start.head");
        SetupButton.Text = SetupText.T(_installRoot is null ? "welcome.setup" : "welcome.install");
        JoinButton.Text = SetupText.T("start.join");
        OwnButton.Text = SetupText.T("start.own");
        SetupWhat.Text = SetupText.T(_installRoot is null ? "welcome.setup.what" : "welcome.install.what");
        JoinWhat.Text = SetupText.T("start.join.what");
        OwnWhat.Text = SetupText.T("welcome.own.what");
    }

    /// <summary>
    /// Shows the Welcome form over <paramref name="owner"/> and does what the player picked: the setup wizard (from the game folder, or at
    /// the server folder) or the Join window. True when the first-run setup is finished: the wizard ended, or a friend's server was added
    /// (<see cref="LauncherSettings.SetupDone"/> is then true and saved). False when the form was closed without a choice or the choice was
    /// left unfinished: the form then shows again at the next start.
    /// </summary>
    public static async Task<bool> Open(Window owner, LauncherSettings settings)
    {
        // the friend download has one way to play: straight to Join a friend
        if (owner is WowForeverLauncher.App.Main.MainWindow { IsFriendMode: true })
            return await Carry(owner, settings, WelcomeChoice.Join);
        while (true)
        {
            var window = new WelcomeWindow();
            var choice = await window.ShowDialog<WelcomeChoice>(owner);
            if (choice == WelcomeChoice.SetUpServer && window._installRoot is { } root)
            {
                // a package that was never installed: the first choice asks which bots (BotInstall) and installs it; Back or closing the install shows this form again,
                // as does a path the install refuses (told first), so the player can still join a friend's server
                if (!await InstallOffer.RefusedAsync(owner, root) && await BotInstall.InstallAsync(owner, settings, root, fromWelcome: true))
                    return true;
                continue;
            }
            return await Carry(owner, settings, choice);
        }
    }

    private static async Task<bool> Carry(Window owner, LauncherSettings settings, WelcomeChoice choice)
    {
        switch (choice)
        {
            case WelcomeChoice.SetUpServer:
                return await SetupWizardWindow.Open(owner, settings, SetupEntry.Game);
            case WelcomeChoice.OwnServer:
                return await SetupWizardWindow.Open(owner, settings, SetupEntry.Server);
            case WelcomeChoice.Join:
                var servers = settings.Servers.Count;
                var selected = settings.SelectedServer;
                await JoinWindow.Open(owner, settings);
                if (settings.Servers.Count <= servers && settings.SelectedServer == selected)
                    return false;
                return SetupWizardWindow.CreateEngine(settings).Skip(settings).IsOk;
            default:
                return false;
        }
    }
}
