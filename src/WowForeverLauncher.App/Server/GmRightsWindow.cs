using Avalonia.Controls;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// GM rights for the accounts of the own server without the console (StRaFIK's idea and mock-up, 1 Dec 2026: pick the
/// account or type its name, Grant or Remove). The list comes from the login database (<see cref="SetupEngine.ListAccountsAsync"/>), so
/// it needs the database running; Grant and Remove go through the world server's own command (<see cref="SetupEngine.SetGameMasterAsync"/>),
/// so they need the server online.
/// </summary>
public sealed class GmRightsWindow : ServerFriendWindow
{
    private readonly LauncherSettings _settings;
    private readonly OutlineText _status, _what, _pickLabel, _nameLabel, _result;
    private readonly ComboBox _pick = new() { Width = 366, Height = 30, FontSize = SkinFonts.Px(9), Padding = new Avalonia.Thickness(6, 0, 0, 0) };
    private readonly TextBox _name;
    private readonly FButton _grant, _remove, _refresh, _close;
    private IReadOnlyList<GameAccount> _accounts = [];
    private CancellationTokenSource? _work;

    public static async Task Open(Window owner, LauncherSettings settings, string name = "")
    {
        var window = new GmRightsWindow(settings);
        window._name.Text = name;
        await window.ShowDialog(owner);
    }

    public GmRightsWindow() : this(new LauncherSettings())
    {
    }

    private GmRightsWindow(LauncherSettings settings)
    {
        _settings = settings;
        _status = AddStatusLine();
        _what = AddText("", 44, 226, 592, 40, 10);
        _pickLabel = AddText("", 44, 280, 220, 18, 9, SkinPalette.Txt2);
        Place(_pick, 270, 274);
        _pick.SelectionChanged += (_, _) => OnPicked();
        _nameLabel = AddText("", 44, 318, 220, 18, 9, SkinPalette.Txt2);
        _name = AddBox(270, 314, 366, 26);
        _result = AddText("", 44, 352, 592, 100, 9);
        _grant = AddButton("", 44, 458, 150, 40, async (_, _) => await OnSet(true));
        _remove = AddButton("", 202, 458, 150, 40, async (_, _) => await OnSet(false));
        _refresh = AddButton("", 360, 458, 150, 40, async (_, _) => await LoadAsync());
        _close = AddButton("", 548, 458, 88, 40, (_, _) => Close());
        Opened += async (_, _) => await LoadAsync();
        Closing += (_, _) => _work?.Cancel();
        OnLanguageChanged();
    }

    protected override void OnLanguageChanged()
    {
        FrameTitle = ServerStrings.T("gm.title");
        if (_work is null)
            _status.Text = ServerStrings.T("gm.head");
        _what.Text = ServerStrings.T("gm.what");
        _pickLabel.Text = ServerStrings.T("gm.pick");
        _nameLabel.Text = ServerStrings.T("gm.name");
        _grant.Text = ServerStrings.T("gm.grant");
        _remove.Text = ServerStrings.T("gm.remove");
        _refresh.Text = ServerStrings.T("gm.refresh");
        _close.Text = Localizer.Current.T("chat.close");
        FillList();
    }

    /// <summary>"alice  (GM)": the name typed to log in (with the game account when the login has several), and whether it has the rights now.</summary>
    private string Row(GameAccount account) =>
        account.Shown + (Several(account) ? $"  [{account.Name}]" : "") + (account.IsGameMaster ? "  " + ServerStrings.T("gm.is") : "");

    /// <summary>The account's login has more than one game account.</summary>
    private bool Several(GameAccount account) => account.Login.Length > 0 && _accounts.Count(a => a.Login == account.Login) > 1;

    private void FillList()
    {
        var keep = _pick.SelectedIndex;
        _pick.ItemsSource = _accounts.Select(Row).ToList();
        _pick.SelectedIndex = keep < _accounts.Count ? keep : -1;
        _pick.IsEnabled = _accounts.Count > 0;
    }

    private void OnPicked()
    {
        if (_pick.SelectedIndex is var i && i >= 0 && i < _accounts.Count)
        {
            var account = _accounts[i];
            // one login with several game accounts: the name of the game account picked, so only that one changes
            _name.Text = Several(account) ? account.Name : account.Shown;
        }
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
        _grant.IsEnabled = _remove.IsEnabled = _refresh.IsEnabled = !busy;
        _pick.IsEnabled = !busy && _accounts.Count > 0;
    }

    private async Task LoadAsync()
    {
        if (_work is not null)
            return;
        _work = new CancellationTokenSource();
        Busy(true);
        try
        {
            var engine = Engine(out var state);
            var result = await engine.ListAccountsAsync(state, _work.Token);
            if (result.Status == SetupStatus.Ok)
            {
                _accounts = result.Value ?? [];
                Show(_accounts.Count == 0 ? ServerStrings.T("gm.none") : "", SkinPalette.Txt2);
            }
            else
            {
                _accounts = [];
                Show(result.Message + (result.Advice is { Length: > 0 } advice ? "\n" + advice : ""), SkinPalette.Warn);
            }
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

    private async Task OnSet(bool gameMaster)
    {
        if (_work is not null)
            return;
        var name = (_name.Text ?? "").Trim();
        if (name.Length == 0)
        {
            Show(ServerStrings.T("gm.noname"), SkinPalette.Bad);
            return;
        }
        _work = new CancellationTokenSource();
        Busy(true);
        _status.Text = ServerStrings.T("gm.working");
        Show("", SkinPalette.Txt2);
        var changed = false;
        try
        {
            var engine = Engine(out var state);
            var result = await engine.SetGameMasterAsync(state, name, gameMaster, _work.Token);
            var color = result.Status switch { SetupStatus.Ok => SkinPalette.Ok, SetupStatus.Warning => SkinPalette.Warn, _ => SkinPalette.Bad };
            Show(result.Message + (result.Advice is { Length: > 0 } advice ? "\n" + advice : ""), color);
            changed = result.Status is SetupStatus.Ok or SetupStatus.Warning;
            _status.Text = ServerStrings.T("gm.head");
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
        if (changed)
        {
            var shown = _result.Text;
            var color = _result.Color;
            await LoadAsync();
            Show(shown ?? "", color);   // the list shows the new level; the answer stays readable
        }
    }
}
