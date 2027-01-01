using Avalonia.Controls;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// The original's "Create account": name and password of a login for the own server. The original ran its Create-Account script; here
/// <see cref="SetupEngine.CreateAccountAsync(SetupState, string, string, bool, CancellationToken)"/> types the account command into the
/// running world server's console; with "Game Master" ticked the account gets the GM rights right after. GM rights opens
/// <see cref="GmRightsWindow"/> and Password <see cref="PasswordWindow"/> for accounts that exist already.
/// </summary>
public sealed class CreateAccountWindow : ServerFriendWindow
{
    private readonly LauncherSettings _settings;
    private readonly OutlineText _status, _what, _nameLabel, _passLabel, _pass2Label, _result;
    private readonly TextBox _name, _pass, _pass2;
    private readonly FCheck _gm = new() { Width = 592, Height = 26 };
    private readonly FButton _create, _rights, _password, _close;
    private CancellationTokenSource? _work;
    private bool _made;

    /// <summary>Shows the window; true when an account was made in it.</summary>
    public static async Task<bool> Open(Window owner, LauncherSettings settings)
    {
        var window = new CreateAccountWindow(settings);
        await window.ShowDialog(owner);
        return window._made;
    }

    public CreateAccountWindow() : this(new LauncherSettings())
    {
    }

    private CreateAccountWindow(LauncherSettings settings)
    {
        _settings = settings;
        _status = AddStatusLine();
        _what = AddText("", 44, 226, 592, 44, 10);
        _nameLabel = AddText("", 44, 278, 220, 18, 9, SkinPalette.Txt2);
        _passLabel = AddText("", 44, 312, 220, 18, 9, SkinPalette.Txt2);
        _pass2Label = AddText("", 44, 346, 220, 18, 9, SkinPalette.Txt2);
        _name = AddBox(270, 274, 366, 26);
        _pass = AddBox(270, 308, 366, 26);
        _pass2 = AddBox(270, 342, 366, 26);
        _pass.PasswordChar = _pass2.PasswordChar = '*';
        // off by default: a launcher account is a player account unless the player ticks it (a player, 1 Dec 2026)
        Place(_gm, 44, 374);
        _result = AddText("", 44, 404, 592, 50, 9);
        _create = AddButton("", 44, 458, 170, 40, async (_, _) => await OnCreate());
        _rights = AddButton("", 222, 458, 170, 40, async (_, _) => await GmRightsWindow.Open(this, _settings, (_name.Text ?? "").Trim()));
        _password = AddButton("", 400, 458, 140, 40, async (_, _) => await PasswordWindow.Open(this, _settings, true, (_name.Text ?? "").Trim()));
        _close = AddButton("", 548, 458, 88, 40, (_, _) => Close());
        Opened += (_, _) => _name.Focus();
        Closing += (_, e) =>
        {
            _work?.Cancel();
        };
        OnLanguageChanged();
    }

    protected override void OnLanguageChanged()
    {
        FrameTitle = ServerStrings.T("acct.title");
        if (_work is null)
            _status.Text = ServerStrings.T("acct.head");
        _what.Text = ServerStrings.T("acct.what");
        _gm.Text = ServerStrings.T("acct.gmbox");
        _rights.Text = ServerStrings.T("gm.open");
        _password.Text = ServerStrings.T("pw.open");
        _nameLabel.Text = ServerStrings.T("acct.name");
        _passLabel.Text = ServerStrings.T("acct.pass");
        _pass2Label.Text = ServerStrings.T("acct.pass2");
        _create.Text = ServerStrings.T("acct.create");
        _close.Text = Localizer.Current.T("chat.close");
    }

    private void Show(string text, Color color)
    {
        _result.Text = text;
        _result.Color = color;
    }

    private async Task OnCreate()
    {
        if (_work is not null)
            return;
        var password = _pass.Text ?? "";
        if (password != (_pass2.Text ?? ""))
        {
            Show(ServerStrings.T("acct.differ"), SkinPalette.Bad);
            return;
        }
        _work = new CancellationTokenSource();
        _create.IsEnabled = _gm.IsEnabled = false;
        _status.Text = ServerStrings.T("acct.working");
        Show("", SkinPalette.Txt2);
        try
        {
            var engine = new SetupEngine(SetupServices.CreateDefault(_settings));
            var state = engine.CreateState(_settings);
            state.Server = ServerSession.Settings;
            var result = await engine.CreateAccountAsync(state, (_name.Text ?? "").Trim(), password, _gm.IsChecked, _work.Token);
            var color = result.Status switch { SetupStatus.Ok => SkinPalette.Ok, SetupStatus.Warning => SkinPalette.Warn, _ => SkinPalette.Bad };
            Show(result.Message + (result.Advice is { Length: > 0 } advice ? "\n" + advice : ""), color);
            if (result.Status is SetupStatus.Ok or SetupStatus.Warning)
            {
                _made = true;
                _pass.Text = _pass2.Text = "";
            }
            _status.Text = result.Status is SetupStatus.Ok or SetupStatus.Warning ? ServerStrings.T("acct.head") : ServerStrings.T("acct.failed");
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _work.Dispose();
            _work = null;
            _create.IsEnabled = _gm.IsEnabled = true;
        }
    }
}
