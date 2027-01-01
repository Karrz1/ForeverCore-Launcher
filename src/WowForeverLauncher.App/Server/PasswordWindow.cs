using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// Account passwords from the launcher (10 Dec 2026). Two kinds:
/// <list type="bullet">
/// <item>The host (the own server of this PC): pick any account or type its name, give it a new password. It goes through the world
/// server's own console command (<see cref="SetupEngine.SetPasswordAsync"/>), so the server must be online.</item>
/// <item>A friend (a server on another PC, or the friend download): the launcher has no console there, so it makes the game's own chat
/// command (<see cref="AccountCommand.ChatPasswordCommand"/>) from the old and new password and copies it; the friend pastes it into the
/// chat box in the game. The server checks the old password, so only the account's owner can change it.</item>
/// </list>
/// A Battle.net login cannot be renamed by the server's commands (the password check is made from the name), so there is no rename:
/// a new name is a new account.
/// </summary>
public sealed class PasswordWindow : ServerFriendWindow
{
    /// <summary>How long a copied chat command (with both passwords in it) stays in the clipboard before the launcher empties it.</summary>
    public static readonly TimeSpan ClipboardLife = TimeSpan.FromMinutes(3);

    private readonly LauncherSettings _settings;
    private readonly bool _own;
    private readonly OutlineText _status, _what, _pickLabel, _nameLabel, _oldLabel, _passLabel, _pass2Label, _result;
    private readonly ComboBox _pick = new() { Width = 366, Height = 30, FontSize = SkinFonts.Px(9), Padding = new Avalonia.Thickness(6, 0, 0, 0) };
    private readonly TextBox _name, _old, _pass, _pass2;
    private readonly FButton _set, _refresh, _close;
    private IReadOnlyList<GameAccount> _accounts = [];
    private CancellationTokenSource? _work;

    /// <summary>
    /// Shows the window. <paramref name="own"/>: the selected server is this PC's own (host kind); else the friend kind, for the
    /// server named <paramref name="serverName"/>.
    /// </summary>
    public static async Task Open(Window owner, LauncherSettings settings, bool own, string name = "", string serverName = "")
    {
        var window = new PasswordWindow(settings, own, serverName);
        window._name.Text = name;
        await window.ShowDialog(owner);
    }

    public PasswordWindow() : this(new LauncherSettings(), true, "")
    {
    }

    private PasswordWindow(LauncherSettings settings, bool own, string serverName)
    {
        _settings = settings;
        _own = own;
        ServerName = serverName;
        _status = AddStatusLine();
        _what = AddText("", 44, 226, 592, 44, 10);
        // host: account (list or name), new, again; friend: old, new, again (the name is the one the friend is logged in with)
        _pickLabel = AddText("", 44, 280, 220, 18, 9, SkinPalette.Txt2);
        Place(_pick, 270, 274);
        _pick.SelectionChanged += (_, _) => OnPicked();
        _nameLabel = AddText("", 44, 312, 220, 18, 9, SkinPalette.Txt2);
        _name = AddBox(270, 308, 366, 26);
        _oldLabel = AddText("", 44, 280, 220, 18, 9, SkinPalette.Txt2);
        _old = AddBox(270, 276, 366, 26);
        _passLabel = AddText("", 44, own ? 346 : 314, 220, 18, 9, SkinPalette.Txt2);
        _pass = AddBox(270, own ? 342 : 310, 366, 26);
        _pass2Label = AddText("", 44, own ? 380 : 348, 220, 18, 9, SkinPalette.Txt2);
        _pass2 = AddBox(270, own ? 376 : 344, 366, 26);
        _old.PasswordChar = _pass.PasswordChar = _pass2.PasswordChar = '*';
        _result = AddText("", 44, own ? 408 : 378, 592, own ? 48 : 78, 9);
        _set = AddButton("", 44, 458, 190, 40, async (_, _) => await (_own ? OnSet() : OnCopy()));
        _refresh = AddButton("", 242, 458, 150, 40, async (_, _) => await LoadAsync());
        _close = AddButton("", 548, 458, 88, 40, (_, _) => Close());

        _pick.IsVisible = _pickLabel.IsVisible = _name.IsVisible = _nameLabel.IsVisible = _refresh.IsVisible = own;
        _old.IsVisible = _oldLabel.IsVisible = !own;
        Opened += async (_, _) =>
        {
            if (_own)
                await LoadAsync();
            else
                _old.Focus();
        };
        Closing += (_, _) => _work?.Cancel();
        OnLanguageChanged();
    }

    /// <summary>The friend's server as the launcher lists it ("" for the host kind).</summary>
    public string ServerName { get; }

    protected override void OnLanguageChanged()
    {
        FrameTitle = ServerStrings.T(_own ? "pw.title" : "pw.my.title");
        if (_work is null)
            _status.Text = _own ? ServerStrings.T("pw.head") : ServerStrings.T("pw.my.head", ServerName.Length > 0 ? ServerName : "?");
        _what.Text = ServerStrings.T(_own ? "pw.what" : "pw.my.what");
        _pickLabel.Text = ServerStrings.T("gm.pick");
        _nameLabel.Text = ServerStrings.T("gm.name");
        _oldLabel.Text = ServerStrings.T("pw.old");
        _passLabel.Text = ServerStrings.T("pw.new");
        _pass2Label.Text = ServerStrings.T("acct.pass2");
        _set.Text = ServerStrings.T(_own ? "pw.set" : "pw.copy");
        _refresh.Text = ServerStrings.T("gm.refresh");
        _close.Text = Localizer.Current.T("chat.close");
        FillList();
    }

    private void FillList()
    {
        var keep = _pick.SelectedIndex;
        _pick.ItemsSource = _accounts.Select(a => a.Shown + (a.IsGameMaster ? "  " + ServerStrings.T("gm.is") : "")).ToList();
        _pick.SelectedIndex = keep < _accounts.Count ? keep : -1;
        _pick.IsEnabled = _accounts.Count > 0;
    }

    private void OnPicked()
    {
        if (_pick.SelectedIndex is var i && i >= 0 && i < _accounts.Count)
            _name.Text = _accounts[i].Shown;
    }

    private void Show(string text, Color color)
    {
        _result.Text = text;
        _result.Color = color;
    }

    private SetupEngine Engine(out SetupState state)
    {
        var engine = new SetupEngine(SetupServices.CreateDefault(_settings));
        state = engine.CreateState(_settings);
        state.Server = ServerSession.Settings;
        return engine;
    }

    private void Busy(bool busy)
    {
        _set.IsEnabled = _refresh.IsEnabled = !busy;
        _pick.IsEnabled = !busy && _accounts.Count > 0;
    }

    /// <summary>The checks both kinds share; null when the new password can be used.</summary>
    private string? CheckNew()
    {
        var password = _pass.Text ?? "";
        if (password != (_pass2.Text ?? ""))
            return ServerStrings.T("acct.differ");
        return AccountCommand.ValidatePassword(password);
    }

    private async Task LoadAsync()
    {
        if (_work is not null || !_own)
            return;
        _work = new CancellationTokenSource();
        Busy(true);
        try
        {
            var engine = Engine(out var state);
            var result = await engine.ListAccountsAsync(state, _work.Token);
            // one row per Battle.net login: the password belongs to the login, not to its game accounts
            _accounts = result.Status == SetupStatus.Ok
                ? (result.Value ?? []).Where(a => a.Login.Length > 0)
                    .GroupBy(a => a.Login, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.OrderByDescending(a => a.Level).First()).ToList()
                : [];
            if (result.Status == SetupStatus.Ok)
                Show(_accounts.Count == 0 ? ServerStrings.T("gm.none") : "", SkinPalette.Txt2);
            else
                Show(result.Message + (result.Advice is { Length: > 0 } advice ? "\n" + advice : ""), SkinPalette.Warn);
            FillList();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _work.Dispose();
            _work = null;
            Busy(false);
        }
    }

    private async Task OnSet()
    {
        if (_work is not null)
            return;
        var name = (_name.Text ?? "").Trim();
        if (name.Length == 0)
        {
            Show(ServerStrings.T("gm.noname"), SkinPalette.Bad);
            return;
        }
        if (CheckNew() is { } bad)
        {
            Show(bad, SkinPalette.Bad);
            return;
        }
        _work = new CancellationTokenSource();
        Busy(true);
        _status.Text = ServerStrings.T("pw.working");
        Show("", SkinPalette.Txt2);
        try
        {
            var engine = Engine(out var state);
            var result = await engine.SetPasswordAsync(state, name, _pass.Text ?? "", _work.Token);
            var color = result.Status switch { SetupStatus.Ok => SkinPalette.Ok, SetupStatus.Warning => SkinPalette.Warn, _ => SkinPalette.Bad };
            Show(result.Message + (result.Advice is { Length: > 0 } advice ? "\n" + advice : ""), color);
            if (result.Status == SetupStatus.Ok)
                _pass.Text = _pass2.Text = "";
            _status.Text = ServerStrings.T("pw.head");
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _work.Dispose();
            _work = null;
            Busy(false);
        }
    }

    private async Task OnCopy()
    {
        var old = _old.Text ?? "";
        if (old.Length == 0)
        {
            Show(ServerStrings.T("pw.my.noold"), SkinPalette.Bad);
            return;
        }
        if (CheckNew() is { } bad)
        {
            Show(bad, SkinPalette.Bad);
            return;
        }
        // the old password goes on the same chat line, where a space would split it
        if (old.Any(char.IsWhiteSpace))
        {
            Show(ServerStrings.T("pw.my.oldbad"), SkinPalette.Bad);
            return;
        }
        if (GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;
        var command = AccountCommand.ChatPasswordCommand(old, _pass.Text ?? "");
        try
        {
            await clipboard.SetTextAsync(command);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            Show(ServerStrings.T("pw.my.nocopy"), SkinPalette.Bad);
            return;
        }
        _old.Text = _pass.Text = _pass2.Text = "";
        Show(ServerStrings.T("pw.my.copied", (int)ClipboardLife.TotalMinutes), SkinPalette.Ok);
        _ = ForgetLater(clipboard, command);
    }

    /// <summary>Empties the clipboard after <see cref="ClipboardLife"/> if it still holds the command (both passwords are in it).</summary>
    private static async Task ForgetLater(Avalonia.Input.Platform.IClipboard clipboard, string command)
    {
        try
        {
            await Task.Delay(ClipboardLife);
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
            {
                string? now = null;
                if (await clipboard.TryGetDataAsync() is { } data)
                {
                    using (data)
                        now = await data.TryGetTextAsync();
                }
                if (now == command)
                    await clipboard.ClearAsync();
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException or TaskCanceledException)
        {
            // the clipboard was busy or the launcher is closing: nothing to do
        }
    }
}
