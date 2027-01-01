using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Client;

/// <summary>
/// The original's UntestedForm: builds newer than the package knows that the server lets in anyway, at the players' own risk.
/// Add (after a warning) and remove; the rules live in <see cref="BuildCatalog"/>.
/// </summary>
public sealed class UntestedWindow : SettingsFriendWindow
{
    private static Localizer L => Localizer.Current;

    private readonly BuildCatalog _catalog;
    private readonly OutlineText _what, _yourGame, _listLabel, _buildLabel, _noteText;
    private readonly ListBox _list = new();
    // the yellow "your game is build ..." line on a bar of its own (0.1.38 drew it over the end of the text above)
    private readonly Border _yourGameBar = new()
    {
        Background = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(150, 60, 46, 20)),
        BorderBrush = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(200, 200, 160, 70)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(3.5),
        IsHitTestVisible = false,
    };
    private readonly TextBox _build;
    private readonly FButton _add, _remove, _done;
    private string? _note;
    private Color? _noteColor;
    private int? _gameBuild;
    private string? _gameDir;

    public bool Changed { get; private set; }

    private UntestedWindow(BuildCatalog catalog, int? gameBuild, string? gameDir)
    {
        _catalog = catalog;
        _gameBuild = gameBuild;
        _gameDir = gameDir;

        // the text keeps to its own box (it is made smaller to fit), the bar below it starts where the box ends
        _what = Label(44, 198, 592, 52, 10, SkinPalette.Txt);
        Place(_yourGameBar, 44, 252, 592, 24);
        _yourGame = Label(50, 254, 584, 20, 9, SkinPalette.Gold, centerVertically: true);
        _listLabel = Label(44, 280, 360, 18, 9, SkinPalette.Txt2);
        _buildLabel = Label(414, 280, 222, 18, 9, SkinPalette.Txt2);

        _list.FontFamily = SkinFonts.Ui;
        _list.FontWeight = FontWeight.SemiBold;
        _list.FontSize = SkinFonts.Px(10);
        _list.Background = SkinPalette.Brush(SkinPalette.PanelMid);
        _list.BorderBrush = SkinPalette.Brush(Color.FromRgb(92, 76, 52));
        _list.BorderThickness = new Thickness(1);
        _list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(MinHeightProperty, 20.0), new Setter(PaddingProperty, new Thickness(6, 1)) },
        });
        Place(_list, 44, 300, 360, 110);

        _build = Box(414, 300, 110, 32, 10);
        _build.MaxLength = 16;
        _build.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            _ = AddAsync();
        };
        _add = Button("", 532, 300, 104, 32);
        _add.Click += async (_, _) => await AddAsync();
        _remove = Button("", 414, 378, 222, 32);
        _remove.Click += (_, _) => RemoveBuild();
        _list.SelectionChanged += (_, _) => _remove.IsEnabled = _catalog.Untested.Count > 0;
        _noteText = Label(44, 416, 592, 38, 9, SkinPalette.Txt2);
        _done = Button("", 548, 458, 88, 40);
        _done.Click += (_, _) => Close();
        ApplyTexts();
        Fill();
    }

    /// <summary>Opens the list for the launcher's own config folder; completes when the window closes.</summary>
    public static async Task Open(Window owner, LauncherSettings settings) => await Show(owner, settings);

    /// <summary>Like <see cref="Open"/>; the result says whether the list changed (a running server must restart to let in its builds).</summary>
    public static async Task<bool> Show(Window owner, LauncherSettings settings)
    {
        var catalog = BuildCatalog.ForLauncher();
        catalog.PruneStale();
        int? gameBuild = null;
        string? gameDir = null;
        if (ClientBuildInfo.GameDirIn(settings.GameDir, catalog) is { } game)
        {
            gameDir = game.Dir;
            var candidate = catalog.UntestedCandidate(game.Version);
            if (candidate >= 0 && catalog.Rank(game.Version) < 0)
                gameBuild = candidate;
        }
        var window = new UntestedWindow(catalog, gameBuild, gameDir);
        await window.ShowDialog(owner);
        return window.Changed;
    }

    /// <summary>
    /// The warning before an untested build is let in, with the answer recorded when it is yes. <paramref name="gameDir"/> is null when the
    /// host allows a friend's build. False when the player said no, or the file could not be written (the player is told why).
    /// </summary>
    public static async Task<bool> Ask(Window owner, BuildCatalog catalog, string? gameDir, int build)
    {
        var known = string.Join(" / ", catalog.KnownBuilds);
        var text = gameDir is null ? L.T("build.untested.host", build, known) : L.T("build.untested", gameDir, build, known);
        if (!await ConfirmWindow.Ask(owner, L.T("build.untested.title"), text, BotStrings.T("yes"), BotStrings.T("no")))
            return false;
        try
        {
            catalog.Allow(build);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await ConfirmWindow.Tell(owner, L.T("app"), e.Message, BotStrings.T("ok"));
            return false;
        }
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        ApplyTexts();
        Fill();
    }

    private void ApplyTexts()
    {
        SetTitle(L.T("untested.title"));
        _buildLabel.Text = L.T("untested.build");
        _add.Text = L.T("untested.add");
        _remove.Text = L.T("untested.remove");
        _done.Text = L.T("chat.close");
    }

    private void Fill()
    {
        _what.Text = L.T("untested.what", _catalog.RealmVersion ?? "?", KnownRange(_catalog.KnownBuilds));
        _list.ItemsSource = _catalog.Untested.Select(u => u.Version).ToList();
        _listLabel.Text = _catalog.Untested.Count > 0 ? L.T("untested.list") : L.T("untested.none");
        _remove.IsEnabled = _catalog.Untested.Count > 0;
        if (_gameBuild is { } build)
        {
            _yourGame.Text = BotStrings.T("untested.yourgame", _gameDir ?? "", build);
            _yourGame.IsVisible = _yourGameBar.IsVisible = true;
            if (string.IsNullOrEmpty(_build.Text))
                _build.Text = build.ToString();
        }
        else
        {
            _yourGame.IsVisible = _yourGameBar.IsVisible = false;
        }
        _noteText.Text = _note ?? L.T("untested.restart");
        _noteText.Color = _noteColor ?? SkinPalette.Txt2;
    }

    /// <summary>
    /// The builds the repack knows, short: "70532 - 70959 (13)" instead of all thirteen, which wrapped over three lines (21 Nov 2026).
    /// One build is shown as it is.
    /// </summary>
    internal static string KnownRange(IReadOnlyCollection<string> builds)
    {
        var numbers = builds.Select(b => int.TryParse(b, out var n) ? n : (int?)null).Where(n => n is not null).Select(n => n!.Value).ToList();
        if (numbers.Count == 0)
            return string.Join(" / ", builds);
        return numbers.Count == 1 ? numbers[0].ToString() : $"{numbers.Min()} - {numbers.Max()} ({numbers.Count})";
    }

    private void Say(string text, Color color)
    {
        _note = text;
        _noteColor = color;
        Fill();
    }

    private async Task AddAsync()
    {
        var text = (_build.Text ?? "").Trim();
        var check = _catalog.Check(text);
        switch (check.Kind)
        {
            case UntestedCheckKind.NotABuild:
                Say(L.T("untested.bad", text), SkinPalette.Bad);
                break;
            case UntestedCheckKind.AlreadyAccepted:
                Say(L.T("untested.have", check.Build), SkinPalette.Ok);
                break;
            case UntestedCheckKind.NotNewer:
                Say(check.Build == 0 ? check.Message! : L.T("untested.notnewer", check.Build, _catalog.RealmVersion ?? "?", string.Join(" / ", _catalog.KnownBuilds)), SkinPalette.Bad);
                break;
            default:
                if (await Ask(this, _catalog, null, check.Build))
                {
                    Changed = true;
                    _build.Text = "";
                    _gameBuild = null;
                    Say(L.T("untested.added", check.Build), SkinPalette.Warn);
                }
                break;
        }
    }

    private void RemoveBuild()
    {
        var item = _list.SelectedItem as string ?? (_catalog.Untested.Count == 1 ? _catalog.Untested[0].Version : null);
        if (item is null || _catalog.Untested.FirstOrDefault(u => u.Version == item) is not { } build)
            return;
        try
        {
            _catalog.Remove(build.Build);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(ex.Message, SkinPalette.Bad);
            return;
        }
        Changed = true;
        Say(L.T("untested.removed", build.Build), SkinPalette.Ok);
    }
}
