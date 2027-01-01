using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.App.Join;

/// <summary>
/// Paste a friend's join code, check the way to their server, and add it to the server list. The original's JoinForm: a friend frame with the
/// status line, a short explanation, the code box and, in the note area, the safety note, the decoded code, the result or the error.
/// </summary>
public sealed class JoinWindow : ServerFriendWindow
{
    private readonly LauncherSettings _settings;
    private readonly ICertificateTrust _trust;
    private readonly JoinedServerStore _store = JoinedServerStore.Load();
    // The layout: status, where to find the code, the code box, the safety note and the decoded code scroll; Join and Close stay below
    private readonly TextBlock _status = new() { FontFamily = SkinFonts.Display, FontWeight = FontWeight.Bold, FontSize = 20, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _help = new() { FontFamily = SkinFonts.Reading, FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _safety = new() { FontFamily = SkinFonts.Reading, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = SkinPalette.Brush(SkinPalette.Txt2) };
    private readonly TextBlock _note = new() { FontFamily = SkinFonts.Reading, FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _codeBox = new()
    {
        FontFamily = SkinFonts.Mono,
        FontSize = 14,
        Height = 36,
        VerticalContentAlignment = VerticalAlignment.Center,
        Padding = new Thickness(10, 0),
        CornerRadius = new CornerRadius(5),
    };
    private readonly FButton _paste = new() { Width = 86, Height = 36 };
    private readonly Button _join = new() { MinWidth = 140, Height = 36 };
    private readonly Button _manual = new() { Height = 26, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly FButton _close = new() { Width = 100, Height = 36 };
    private readonly Grid _info = new() { ColumnDefinitions = new ColumnDefinitions("126,*"), IsVisible = false };
    private readonly List<(TextBlock Label, SelectableTextBlock Value, string Key)> _rows = [];
    private CancellationTokenSource? _work;
    private string _step = "";
    private Func<string>? _error;
    private string? _joinedName;
    private bool _joined, _noGame;

    /// <summary>Shows the window modally. On success the server is in <paramref name="settings"/>, selected, and saved. The host's certificate goes to this OS's store.</summary>
    public static Task Open(Window owner, LauncherSettings settings) => Open(owner, settings, CertificateTrustFactory.CreateDefault());

    /// <summary>The same with another certificate store provider (for example one for a compatibility layer's own store).</summary>
    public static async Task Open(Window owner, LauncherSettings settings, ICertificateTrust trust)
    {
        var window = new JoinWindow(settings, trust);
        await window.ShowDialog(owner);
    }

    public JoinWindow()
        : this(LauncherSettings.Load(), CertificateTrustFactory.CreateDefault())
    {
    }

    private JoinWindow(LauncherSettings settings, ICertificateTrust trust)
    {
        _settings = settings;
        _trust = trust;
        var form = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0) };
        var input = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        input.Children.Add(_codeBox);
        Grid.SetColumn(_paste, 2);
        input.Children.Add(_paste);
        form.Children.Add(_status);
        form.Children.Add(_help);
        form.Children.Add(input);
        form.Children.Add(new Border
        {
            Child = _safety,
            BorderThickness = new Thickness(2, 0, 0, 0),
            BorderBrush = SkinPalette.Brush(Color.Parse("#8B6745")),
            Padding = new Thickness(8, 2, 0, 2),
        });
        BuildInfo();
        form.Children.Add(_info);
        form.Children.Add(_note);

        StyleAction(_join, primary: true);
        StyleAction(_manual, primary: false);
        var footer = new StackPanel { Spacing = 3, Margin = new Thickness(0, 8, 0, 0) };
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        actions.Children.Add(_join);
        Grid.SetColumn(_close, 2);
        actions.Children.Add(_close);
        footer.Children.Add(actions);
        footer.Children.Add(_manual);
        // the form scrolls (long translations, the decoded code); the actions always stay reachable
        var layout = new Grid { Width = 592, Height = 302, RowDefinitions = new RowDefinitions("*,Auto") };
        layout.Children.Add(new ScrollViewer
        {
            Content = form,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        Grid.SetRow(footer, 1);
        layout.Children.Add(footer);
        Place(layout, 44, 196);
        _codeBox.TabIndex = 0;
        _paste.TabIndex = 1;
        _join.TabIndex = 2;
        _manual.TabIndex = 3;
        _close.TabIndex = 4;
        _paste.Click += async (_, _) => await PasteIfCodeAsync(onlyValid: false);
        _join.Click += (_, _) => OnJoin();
        _manual.Click += async (_, _) => await OnManualAsync();
        _close.Click += (_, _) => Close();

        _codeBox.TextChanged += (_, _) => OnCodeChanged();
        _codeBox.KeyDown += OnCodeKeyDown;
        Opened += async (_, _) =>
        {
            _codeBox.Focus();
            await PasteIfCodeAsync(onlyValid: true);
        };
        Closing += (_, _) => _work?.Cancel();
        Refresh();
    }

    /// <summary>Join (a filled bronze button) and Enter it by hand (an underlined link), drawn here so hover, press, focus and disabled show.</summary>
    private static void StyleAction(Button action, bool primary)
    {
        var caption = new TextBlock
        {
            FontFamily = primary ? SkinFonts.Display : SkinFonts.Reading,
            FontSize = primary ? 17 : 12,
            FontWeight = primary ? FontWeight.Bold : FontWeight.Normal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextDecorations = primary ? null : TextDecorations.Underline,
        };
        var frame = new Border { Child = caption, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Padding = new Thickness(primary ? 16 : 3, 0) };
        action.Template = new FuncControlTemplate<Button>((_, _) => frame);
        action.Cursor = new Cursor(StandardCursorType.Hand);
        void Show()
        {
            var hover = action.IsPointerOver;
            var focus = action.IsFocused;
            var enabled = action.IsEnabled;
            caption.Text = action.Content as string;
            var ink = primary ? "#FFF1DB" : hover || focus ? "#FFE8C5" : "#E3BA87";
            caption.Foreground = SkinPalette.Brush(Color.Parse(enabled ? ink : "#A59F97"));
            frame.Background = primary
                ? SkinPalette.Brush(Color.Parse(!enabled ? "#343332" : action.IsPressed ? "#5E3625" : hover || focus ? "#8D5230" : "#77462D"))
                : Brushes.Transparent;
            frame.BorderBrush = focus ? SkinPalette.Brush(Color.Parse("#FFF0CD"))
                : primary ? SkinPalette.Brush(Color.Parse(enabled ? "#D1A36A" : "#71695E")) : Brushes.Transparent;
        }
        action.PropertyChanged += (_, e) =>
        {
            if (e.Property == ContentControl.ContentProperty || e.Property == Button.IsPressedProperty || e.Property == InputElement.IsEnabledProperty
                || e.Property == InputElement.IsPointerOverProperty || e.Property == InputElement.IsFocusedProperty)
                Show();
        };
        Show();
    }

    protected override void OnLanguageChanged() => Refresh();

    private static string T(string key, params object[] args) => Localizer.Current.T(key, args);

    private void BuildInfo()
    {
        string[] keys = ["info.server", "info.address", "info.lan", "info.vpn", "info.tunnel", "info.group", "info.key", "info.ca"];
        foreach (var key in keys)
        {
            var row = _rows.Count;
            _info.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock
            {
                FontFamily = SkinFonts.Reading,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = SkinPalette.Brush(SkinPalette.Txt2),
                Margin = new Thickness(0, 2, 8, 2),
            };
            var value = new SelectableTextBlock
            {
                FontFamily = key is "info.key" or "info.ca" ? SkinFonts.Mono : SkinFonts.Reading,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
                Foreground = SkinPalette.Brush(row == 0 ? SkinPalette.Gold : SkinPalette.Txt),
            };
            Grid.SetRow(label, row);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            _info.Children.Add(label);
            _info.Children.Add(value);
            _rows.Add((label, value, key));
        }
    }

    private static bool LooksLikeAddress(string text) => Regex.IsMatch(text, @"\d+\.\d+\.\d+\.\d+");

    private bool Failed => _error != null && _work == null;

    /// <summary>Paints every text and button from the current state (the original's OnPaint plus Fill).</summary>
    private void Refresh()
    {
        FrameTitle = T("join.title");
        var busy = _work != null;
        _status.Text = busy ? _step : _joinedName != null ? T("join.done", _joinedName) : _error != null ? T("join.failed") : T("join.head");
        _status.Foreground = SkinPalette.Brush(Failed ? SkinPalette.Bad : SkinPalette.Txt);
        // where the friend finds the code, with the menu names in this language
        _help.Text = string.Format(RaidStrings.T("join.code.help"), T("nav.multi"), T("btn.host"));
        _safety.Text = T("join.safety");
        _codeBox.PlaceholderText = RaidStrings.T("join.code.placeholder");
        AutomationProperties.SetName(_codeBox, RaidStrings.T("join.code.placeholder"));

        var code = busy || _joinedName == null && _error == null ? JoinCode.Decode(_codeBox.Text) : null;
        _info.IsVisible = code != null;
        if (code != null)
            FillInfo(code);
        _note.IsVisible = Failed || _joinedName != null;
        _note.Text = Failed ? _error!() : _joinedName != null ? T(_noGame ? "join.nogame" : "join.account") : "";
        _note.Foreground = SkinPalette.Brush(Failed ? SkinPalette.Bad : _noGame ? SkinPalette.Warn : SkinPalette.Txt2);

        _paste.Text = JoinStrings.T("paste");
        _join.Content = T("join.go");
        _manual.Content = T("join.manual");
        _close.Text = T(_joined ? "join.play" : "chat.close");
        _join.IsEnabled = !busy && !_joined;
        _manual.IsEnabled = !busy;
        _paste.IsEnabled = !busy;
        _codeBox.IsReadOnly = busy;
    }

    private void FillInfo(JoinCode code)
    {
        string[] values =
        [
            code.Name.Length > 0 ? code.Name : JoinStrings.T("info.unnamed"),
            code.Tunnel != null && !code.AllWays ? JoinStrings.T("info.viatunnel") : code.Address ?? "-",
            code.Lan ?? "-",
            code.Vpn ?? "-",
            code.Tunnel is { } label ? $"{label}.{TunnelEndpoint.Domain}" : "-",
            code.RegionGroup.ToString(),
            code.PublicKey,
            JoinCode.WithColons(Convert.ToHexString(code.CaHash)),
        ];
        for (var i = 0; i < _rows.Count; i++)
        {
            _rows[i].Label.Text = JoinStrings.T(_rows[i].Key);
            _rows[i].Value.Text = values[i];
        }
    }

    private async Task PasteIfCodeAsync(bool onlyValid)
    {
        try
        {
            string? text = null;
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard && await clipboard.TryGetDataAsync() is { } data)
            {
                using (data)
                    text = await data.TryGetTextAsync();
            }
            if (text != null && (!onlyValid || JoinCode.Decode(text) != null))
                _codeBox.Text = text.Trim();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException)
        {
        }
    }

    private void OnCodeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        OnJoin();
    }

    private void OnCodeChanged()
    {
        if (_work != null)
            return;
        _joined = false;
        _joinedName = null;
        _error = null;
        _noGame = false;
        Refresh();
    }

    /// <summary>The original's "Type the details by hand..." button: the add dialog; a server added there ends the join like a joined one.</summary>
    private async Task OnManualAsync()
    {
        if (_work != null)
            return;
        if (await AddServerWindow.Ask(this, _settings) != null)
        {
            _joined = true;
            Close();
        }
    }

    // Trusts the host's CA (asking first), the way the original's Trust() does; the CA was already checked against the code (limited to actual.battle.net, signer of the
    // server certificate). The CA is kept in the friends folder so removing the server takes the trust back.
    private async Task TrustHostAsync(JoinCode code, JoinResolution resolution)
    {
        if (resolution.Ca is not { } ca)
            return;
        if (!_trust.IsTrusted(ca.Pem))
        {
            var name = code.Name.Length > 0 ? code.Name : resolution.Tunnel ?? code.Address!;
            if (!await FriendMessage.Ask(this, JoinStrings.ForSystem("join.ask.trust", "ask.trust", name, JoinCode.WithColons(ca.Sha256[..32])), FrameTitle))
                throw new JoinException(T("join.err.declined"));
            _step = JoinStrings.ForSystem("join.step.trust", "step.trust");
            Refresh();
            var result = await _trust.TrustAsync(ca.Pem);
            if (!result.IsOk && !_trust.IsTrusted(ca.Pem))
                throw new JoinException(JoinStrings.ForSystem("join.err.trust", "err.trust") + "\n" + result.Message);
        }
        RememberCa(ca);
    }

    private static void RememberCa(ServerCa ca)
    {
        try
        {
            if (ca.Sha256 == OwnCaSha())
                return;   // never taken back: it is this PC's own server's CA
            var file = AddServerWindow.CaFile(ca.Sha256);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, ca.Pem);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string? OwnCaSha()
    {
        try
        {
            var dir = HostingState.Load(HostingState.DefaultPath(LauncherSettings.DefaultPath)).CertsDir;
            return new CertificateFiles(dir.Length > 0 ? dir : Path.Combine(Path.GetDirectoryName(LauncherSettings.DefaultPath)!, "certs")).ReadCaSha256();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private async void OnJoin()
    {
        if (_work != null)
            return;
        if (_joined)
        {
            Close();
            return;
        }

        var text = _codeBox.Text ?? "";
        var code = JoinCode.Decode(text);
        _error = null;
        _joinedName = null;
        if (code == null)
        {
            var key = LooksLikeAddress(text) ? "join.err.address" : "join.err.code";
            _error = () => T(key);
            Refresh();
            return;
        }

        _work = new CancellationTokenSource();
        _step = "";
        Refresh();
        try
        {
            var resolution = await new JoinResolver().ResolveAsync(code, new Progress<string>(step => { _step = step; Refresh(); }), _work.Token);
            await TrustHostAsync(code, resolution);
            var entry = ServerJoiner.Apply(_settings, _store, code, resolution);
            _settings.Save();
            _store.Save();
            _joined = true;
            _joinedName = entry.Name;
            _noGame = string.IsNullOrWhiteSpace(_settings.GameDir);
        }
        catch (JoinException ex)
        {
            _error = () => ex.Message;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _error = () => JoinStrings.T("err.save", ex.Message);
        }
        finally
        {
            _work.Dispose();
            _work = null;
            Refresh();
        }
    }
}
