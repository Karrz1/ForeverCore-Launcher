using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.App.Main;

namespace WowForeverLauncher.App.Tabs;

/// <summary>
/// The AI BOTS tab in the original's look and layout (MainForm.BuildAi / PaintAi): pick a tier (by video memory), turn the local model chat on
/// or off, remove the models; progress under the buttons. It also keeps the AI program and Ollama running while the server runs, for as long
/// as the instance lives: create one and give it to <see cref="MainWindow.SetTabContent"/>, dispose it with the window.
/// The Log link at the bottom right shows the activity and the AI program's log (the original had none); while a job runs the Remove
/// models button turns into Stop. The AI service... button (0.1.37) picks who answers instead: this PC (the tiers and the Model list),
/// another PC with Ollama (the same tiers and list; the models are downloaded onto that PC and this tab watches it), the player's own AI
/// service (address, model, key) or the player's own program on the bridge (<see cref="AiServiceWindow"/>). <see cref="Box"/> is what the
/// main window's AI BOTS box shows.
/// </summary>
public sealed class AiBotsTab : Canvas, ITabContent, IDisposable
{
    private enum JobKind { On, Off, Remove }

    private static Localizer L => Localizer.Current;

    private readonly AiBotsServices _services;
    private readonly IReadOnlyList<AiTier> _tiers;
    private readonly IReadOnlyList<AiTier> _extras;
    private readonly DispatcherTimer _animTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _lookTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _superviseTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly List<string> _activity = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly LogTail _log = new();

    private readonly Skin.Lamp _lamp = new() { Radius = 5 };
    private readonly TextBlock _state = new()
    {
        FontFamily = SkinFonts.Display,
        FontWeight = FontWeight.Bold,
        FontSize = 15,
        LineHeight = 19,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Brushes.White,
    };
    private readonly PanelNote _run = new() { Color = SkinPalette.Txt2 };
    private readonly PanelNote _what = new() { Color = SkinPalette.Txt };
    private readonly PanelNote _pc = new() { Color = SkinPalette.Txt2 };
    private readonly List<FButton> _tierButtons = [];
    private readonly FCheck _swear = new() { Width = 402, Height = 36 };   // two lines in French and Spanish
    private readonly FButton _on = new() { Width = 166, Height = 34 };
    private readonly FButton _off = new() { Width = 104, Height = 34 };
    private readonly FButton _remove = new() { Width = 120, Height = 34 };
    private readonly FButton _service = new() { Width = 104, Height = 19 };
    private readonly AiProgress _bar = new() { Width = 402, Height = 16 };
    private readonly PanelNote _detail = new() { Color = SkinPalette.Txt2 };
    private readonly PanelNote _result = new() { Color = SkinPalette.Txt2 };
    private readonly PanelNote _tail = new() { Color = SkinPalette.Txt2 };
    private readonly LinkLabel _guide = new();
    private readonly LinkLabel _logLink = new();
    private readonly OutlineText _modelLabel = new() { PointSize = 9, Color = SkinPalette.Txt };
    private readonly ComboBox _modelBox = new()
    {
        IsEditable = true,
        MinHeight = 22,
        Padding = new Thickness(6, 0, 0, 0),
        FontSize = SkinFonts.Px(8.5),
        MaxDropDownHeight = 14 * 22,
    };
    private readonly PanelNote _info1 = new() { Color = SkinPalette.Txt2 };
    private readonly PanelNote _info2 = new() { Color = SkinPalette.Txt2 };
    private readonly TextBox _logBox = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = SkinFonts.Mono,
        FontSize = SkinFonts.Px(8.5),
        Background = SkinPalette.Brush(SkinPalette.PanelMid),
        Foreground = SkinPalette.Brush(SkinPalette.Txt2),
        IsVisible = false,
    };

    private AiChoice _saved;
    private string _selected;
    private bool _selectionTouched;
    private HardwareInfo _hardware = new(0, 0);
    private AiSnapshot _snapshot = new(false, false, "", false, null, false);
    private bool _worldRunning;
    private bool _looking, _supervising, _visible;
    private AiJobStatus? _status;
    private CancellationTokenSource? _jobCancel;
    private string _done = "", _error = "", _later = "";
    private int _frame;
    private string _shownLog = "";
    private string _model = "";                   // the model picked or typed in the box, not saved yet
    private bool _filling;                        // the list is being refilled: its events are not the player's
    private string _listShown = "";               // what the list holds now, to refill it only when that changes
    private AiServicePick _pick;                  // the AI service picked in the tab (AI service...), not saved yet
    private string? _apiKey;                      // the key typed in the AI service window; null: the key in api.txt stays as it is
    private bool _lookAgain;                      // the service picked changed while a look was running: look once more

    protected override Type StyleKeyOverride => typeof(Canvas);

    /// <summary>Raised after a successful change while the server runs and the player agreed to restart it.</summary>
    public event EventHandler? RestartServerRequested;

    /// <summary>The tab on the launcher's own server, with the real Ollama, Python and conf.</summary>
    public AiBotsTab(LauncherSettings settings)
        : this(AiBotsServices.Create(BotPaths.Default(settings), new PortBotServerState("127.0.0.1", settings.Current.WorldPort)))
    {
    }

    /// <summary>The tab on given services (another server state or conf, or fakes).</summary>
    public AiBotsTab(AiBotsServices services)
    {
        Width = MainWindow.TabBodyWidth;
        Height = MainWindow.TabBodyHeight;
        _services = services;
        _tiers = AiTiers.Load(services.Paths.ModelsFile);
        _extras = AiTiers.LoadExtras(services.Paths.ModelsFile, _tiers);
        _saved = AiChoiceStore.Load(services.Paths);
        _selected = AiTiers.Find(_tiers, _saved.Tier) is not null ? _saved.Tier : AiTiers.Low;
        // the saved model stays picked (also one from before 0.1.36), else the tier's own
        _model = _saved.Model.Length > 0 && _saved.Tier == _selected ? _saved.Model : SelectedTier.Model;
        _swear.IsChecked = _saved.Swearing;
        _pick = AiServicePick.Of(_saved);

        BuildTiers();
        BuildModelBox();
        _swear.Click += (_, _) => RefreshView();
        _service.Click += async (_, _) => await PickServiceAsync();
        _on.Click += async (_, _) => await StartJobAsync(JobKind.On);
        _off.Click += async (_, _) => await StartJobAsync(JobKind.Off);
        _remove.Click += async (_, _) => await OnRemoveOrStopAsync();
        _guide.Clicked += async () =>
        {
            if (TopLevel.GetTopLevel(this) is { } top)
                await BotDialogs.OpenFileAsync(top, _services.Paths.Guide);
        };
        _logLink.Clicked += () =>
        {
            _logBox.IsVisible = !_logBox.IsVisible;
            RefreshView();
        };
        BuildSections();

        _animTimer.Tick += (_, _) => { _frame++; RefreshView(); };
        _lookTimer.Tick += async (_, _) => await LookAsync();
        _superviseTimer.Tick += async (_, _) => await SuperviseAsync();
        _lookTimer.Start();
        _superviseTimer.Start();

        _ = InitAsync();
        RefreshView();
    }

    private static OutlineText Label(double points, Color color) => new() { PointSize = points, Color = color };

    private void Put(Control control, double x, double y, double width = double.NaN, double height = double.NaN)
    {
        SetLeft(control, x);
        SetTop(control, y);
        if (!double.IsNaN(width))
            control.Width = width;
        if (!double.IsNaN(height))
            control.Height = height;
        Children.Add(control);
    }

    /// <summary>A turn-on, turn-off or remove job is running.</summary>
    public bool IsBusy => _status is not null;

    /// <summary>Stops the running job (finished downloads are kept).</summary>
    public void CancelJob() => _jobCancel?.Cancel();

    public void Dispose()
    {
        _animTimer.Stop();
        _lookTimer.Stop();
        _superviseTimer.Stop();
        _lifetime.Cancel();
        _jobCancel?.Cancel();
    }

    // ---- ITabContent ---------------------------------------------------------------------------------------------------------

    public void OnTabSelected(bool selected)
    {
        _visible = selected;
        _lookTimer.Interval = TimeSpan.FromSeconds(selected ? 10 : 30);
        if (selected)
        {
            _animTimer.Start();
            _ = LookAsync();
        }
        else
        {
            _animTimer.Stop();
        }
        RefreshView();
    }

    public void OnLanguageChanged() => RefreshView();

    public void OnSettingsChanged()
    {
    }

    // ---- looking and supervising ---------------------------------------------------------------------------------------------

    private AiTier SelectedTier => AiTiers.Find(_tiers, _selected) ?? _tiers[1];

    private void BuildTiers()
    {
        for (var i = 0; i < _tiers.Count && i < 4; i++)
        {
            var tier = _tiers[i];
            // the tier's need (graphics memory) is the button's second line
            var button = new FButton { Width = 96, Height = 54 };   // room for a wrapped name (French) or need line (Korean)
            button.Click += (_, _) =>
            {
                _selected = tier.Key;
                _model = tier.Model;   // a tier brings its own model; another one can be picked after
                _selectionTouched = true;
                FillModels(true);
                RefreshView();
            };
            _tierButtons.Add(button);
        }
    }

    // the Model list under the tiers (0.1.36): typing a name works too (any model from ollama.com), checked when the button is pressed
    private void BuildModelBox()
    {
        _modelBox.VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center;
        _modelBox.ClipToBounds = true;
        _modelBox.PropertyChanged += (_, e) =>
        {
            if (_filling || e.Property != ComboBox.TextProperty)
                return;
            _model = (_modelBox.Text ?? "").Trim();
            RefreshView();
        };
        _modelBox.SelectionChanged += (_, _) =>
        {
            if (_filling || _modelBox.SelectedItem is not string picked)
                return;
            _model = picked;
            RefreshView();
        };
        FillModels(true);
    }

    /// <summary>
    /// The Model list for the picked tier and what this PC has. <paramref name="force"/>: also when it holds the same names (a tier was
    /// picked: its model goes in the box). Not while the player types in the box or has it open, unless forced.
    /// </summary>
    private void FillModels(bool force)
    {
        var names = AiTiers.ModelList(_tiers, _extras, _selected, _snapshot.OnPc);
        var shown = _selected + "|" + string.Join('|', names);
        if (!force && (shown == _listShown || _modelBox.IsKeyboardFocusWithin || _modelBox.IsDropDownOpen))
            return;
        _filling = true;
        try
        {
            _modelBox.ItemsSource = names;
            _modelBox.Text = _model;
            _listShown = shown;
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>
    /// Two short lines beside the Model list. A known model: "2.7 GB, card 4 GB+", then too big for this PC (a card smaller than it needs,
    /// or none: it runs, slowly, partly on the processor), already on this PC, or its note. A model already on this PC that is none of
    /// ours: just that. A typed name: any model from ollama.com, downloaded when turned on.
    /// </summary>
    private (string Line1, string Line2, Color Color2) ModelInfo(AiTier? entry)
    {
        var here = _snapshot.OnPc is { } pc && OllamaClient.Has(pc, _model);
        var there = _pick.Service == AiService.Remote;
        var hereText = BotStrings.T(there ? "ai.model.there" : "ai.model.here");
        if (!AiTiers.ValidModel(_model))
            return (BotStrings.T(_model.Length == 0 ? "ai.model.empty" : "ai.model.bad"), "", SkinPalette.Bad);
        if (entry is not null)
        {
            var need = entry.MinVram == 0 ? L.T("ai.need.cpu") : L.T("ai.need.card", entry.MinVram);
            var line1 = BotStrings.T("ai.model.size", entry.Gb.ToString("0.0"), need);
            if (!there && entry.MinVram > 0 && (_hardware.VramGb == 0 || entry.MinVram > _hardware.VramGb))
                return (line1, BotStrings.T("ai.model.big"), SkinPalette.Warn);
            if (here)
                return (line1, hereText, SkinPalette.Txt2);
            if (entry.Key != AiTiers.ExtraKey)
                return (line1, BotStrings.T("ai.model.tier", L.T("ai.tier." + entry.Key)), SkinPalette.Txt2);
            return (line1, L.Language == Localizer.Russian && entry.NoteRu.Length > 0 ? entry.NoteRu : entry.Note, SkinPalette.Txt2);
        }
        if (here)
            return (hereText, "", SkinPalette.Txt2);
        return (BotStrings.T("ai.model.any"), BotStrings.T("ai.model.any2"), SkinPalette.Txt2);
    }

    private async Task InitAsync()
    {
        try
        {
            _hardware = await _services.Hardware.DetectAsync(_lifetime.Token);
            var suggested = AiTiers.Suggest(_tiers, _hardware.VramGb);
            if (!_selectionTouched && !_saved.On && !AiChoiceStore.Exists(_services.Paths))
            {
                _selected = suggested;
                _model = SelectedTier.Model;
                FillModels(true);
            }
            await LookAsync();
        }
        catch (OperationCanceledException)
        {
        }
        RefreshView();
    }

    /// <summary>
    /// The other PC's Ollama the Model list and the watch line are about: the one picked in the tab, else the saved one while this tab
    /// still picks the player's own service or program ("" for this PC's Ollama).
    /// </summary>
    private string LookRemote
        => _pick.Service == AiService.Remote ? _pick.RemoteUrl
         : _pick.Service == AiService.Ollama || _saved.Service != AiService.Remote ? ""
         : _saved.RemoteUrl;

    private async Task LookAsync()
    {
        if (IsBusy)
            return;
        if (_looking)
        {
            _lookAgain = true;
            return;
        }
        _looking = true;
        try
        {
            do
            {
                _lookAgain = false;
                try
                {
                    _snapshot = await _services.LookAsync(_model, _lifetime.Token, LookRemote);
                    _worldRunning = await _services.Server.IsWorldRunningAsync(_lifetime.Token);
                    _log.Reload(_services.Paths.LogFile);
                }
                catch (Exception e) when (e is OperationCanceledException or IOException or HttpRequestException)
                {
                }
            }
            while (_lookAgain && !_lifetime.IsCancellationRequested);
        }
        finally
        {
            _looking = false;
        }
        FillModels(false);
        RefreshView();
    }

    private async Task SuperviseAsync()
    {
        if (_supervising || IsBusy || !_saved.On || !_services.Paths.HasServer)
            return;
        _supervising = true;
        try
        {
            await _services.Supervisor.TickAsync(_saved, _snapshot.Other, DateTimeOffset.UtcNow, _lifetime.Token);
        }
        // Win32Exception: Windows could not start the chat helper (error 6, "the handle is invalid", when the launcher has no valid
        // standard handles to pass on); the next tick tries again instead of the launcher closing (a player, 0.1.37)
        catch (Exception e) when (e is OperationCanceledException or IOException or HttpRequestException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AddActivity(BotStrings.T("ai.busy.keep", e.Message));
        }
        finally
        {
            _supervising = false;
        }
    }

    // ---- view ----------------------------------------------------------------------------------------------------------------

    /// <summary>The AI service picked in the tab, with whether the player typed another key.</summary>
    private AiServicePick CurrentPick => _pick with { KeyChanged = _apiKey is not null };

    private AiBoxView _boxShown = new("", "", LampKind.Off, false);

    /// <summary>What the main window's AI BOTS box shows: the saved choice, and red when another PC's Ollama it relies on does not answer.</summary>
    public AiBoxView Box => AiBox.Compute(_saved, _snapshot.BridgeRunning, _snapshot.Other, _worldRunning,
        _snapshot.Remote is { } seen && seen.Url == _saved.RemoteUrl && seen.Down);

    /// <summary>Raised when <see cref="Box"/> changed.</summary>
    public event EventHandler? BoxChanged;

    private void RefreshView()
    {
        var job = _status;
        var tier = SelectedTier;
        var swearing = _swear.IsChecked;
        var picked = new AiTier(tier.Key, _model, tier.Gb, tier.MinVram, tier.Workers);
        var pick = CurrentPick;
        var view = AiPanelView.Compute(_saved, _snapshot, picked, swearing, job?.Step, _worldRunning, _services.Python.IsReady, _services.Server.IsBusy, _services.Paths.HasServer, pick);
        var other = _snapshot.BridgeRunning ? null : _snapshot.Other;

        _lamp.Kind = view.Lamp switch
        {
            WowForeverLauncher.Core.Bots.Lamp.Green => LampKind.Green,
            WowForeverLauncher.Core.Bots.Lamp.Yellow => LampKind.Amber,
            WowForeverLauncher.Core.Bots.Lamp.Red => LampKind.Red,
            _ => LampKind.Off,
        };
        _state.Text = StateText(job, other);
        _run.Text = RunText(job, other);
        _run.IsVisible = !string.IsNullOrWhiteSpace(_run.Text);
        _what.Text = L.T("ai.what");
        var suggestedKey = AiTiers.Suggest(_tiers, _hardware.VramGb);
        var ram = _hardware.RamGb > 0 ? _hardware.RamGb.ToString() : "?";
        (_pc.Text, _pc.Color) = pick.Service == AiService.Remote ? RemoteLine()
            : (_hardware.VramGb > 0
                ? L.T("ai.pc.card", _hardware.VramGb, ram, L.T("ai.tier." + suggestedKey))
                : L.T("ai.pc.nocard", ram, L.T("ai.tier." + suggestedKey)), SkinPalette.Txt2);

        for (var i = 0; i < _tierButtons.Count; i++)
        {
            var t = _tiers[i];
            _tierButtons[i].Text = L.T("ai.tier." + t.Key);
            _tierButtons[i].IsSelected = t.Key == _selected;
            _tierButtons[i].IsEnabled = job is null && pick.IsOllamaKind;
            _tierButtons[i].Sub = t.Key == AiTiers.Cpu ? L.T("ai.need.cpu") : L.T("ai.need.card", t.MinVram);
            _tierButtons[i].Accent = t.Key == suggestedKey;
        }
        _swear.Text = L.T("ai.swear");
        _swear.IsEnabled = job is null;

        var entry = AiTiers.ModelEntry(_tiers, _model) ?? AiTiers.ModelEntry(_extras, _model);
        _modelLabel.Text = BotStrings.T("ai.model");
        _modelBox.IsEnabled = job is null && pick.IsOllamaKind;
        var (info1, info2, info2Color) = pick.IsOllamaKind
            ? ModelInfo(entry)
            : (BotStrings.T("ai.model.notused"), BotStrings.T(pick.Service == AiService.Api ? "ai.box.api" : "ai.box.program"), SkinPalette.Txt2);
        (_info1.Text, _info2.Text, _info2.Color) = (info1, info2, info2Color);

        _on.Text = L.T(view.OnKey);
        _on.IsEnabled = view.OnEnabled;
        _off.Text = L.T("ai.off");
        _off.IsEnabled = view.OffEnabled;
        _remove.Text = job is not null ? BotStrings.T("ai.stop") : L.T("ai.remove");
        _remove.IsEnabled = job is not null || view.RemoveEnabled;

        _bar.IsVisible = _detail.IsVisible = job is not null;
        if (job is not null)
        {
            _bar.Set(job.Progress, _frame);
            _detail.Text = AiTexts.Step(job.Detail);
        }
        var (text, color) = Hint(job, entry);
        _result.IsVisible = job is null && !string.IsNullOrWhiteSpace(text);
        _result.Text = text;
        _result.Color = color;
        _tail.Text = _later.Length > 0 ? L.T("ai.later", _later) : LocalNote();
        _tail.Color = _later.Length > 0 ? SkinPalette.Warn : SkinPalette.Txt2;

        _guide.Text = L.T("ai.guide");
        _guide.IsVisible = File.Exists(_services.Paths.Guide);
        _service.Text = BotStrings.T("ai.service.btn");
        _service.IsEnabled = job is null;
        _logLink.Text = BotStrings.T(_logBox.IsVisible ? "ai.logback" : "ai.log");
        _hardwareHeading.Text = RaidStrings.T("hardware").ToUpperInvariant();
        _actionsHeading.Text = RaidStrings.T("actions").ToUpperInvariant();
        _bodyScroll.IsVisible = !_logBox.IsVisible;
        var log = string.Join('\n', _activity) + (_activity.Count > 0 && _log.Text.Length > 0 ? "\n--- program.log ---\n" : "") + _log.Text;
        if (log != _shownLog)
        {
            _shownLog = log;
            _logBox.Text = log.Length > 0 ? log : BotStrings.T("ai.nolog");
        }

        var box = Box;
        if (box != _boxShown)
        {
            _boxShown = box;
            BoxChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Wrapped body text of the page in the reading face.</summary>
    private sealed class PanelNote : TextBlock
    {
        public Color Color { set => Foreground = SkinPalette.Brush(value); }

        public PanelNote()
        {
            TextWrapping = TextWrapping.Wrap;
            FontFamily = SkinFonts.Reading;
            FontSize = 10;
            LineHeight = 14;
        }
    }

    private readonly ScrollViewer _bodyScroll = new();
    private readonly TextBlock _hardwareHeading = new(), _actionsHeading = new();

    /// <summary>
    /// The layout: the state and what the bots do, then "Model and performance" (this PC, the tiers, the model, swearing) and
    /// "Actions" (on, off, remove, progress); the body scrolls. The guide, AI service... and Log stay in a footer.
    /// </summary>
    private void BuildSections()
    {
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(6, 3, 10, 8) };
        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("18,*") };
        status.Children.Add(_lamp);
        _lamp.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        Grid.SetColumn(_state, 1);
        status.Children.Add(_state);
        body.Children.Add(status);
        body.Children.Add(_run);
        body.Children.Add(_what);

        void Heading(TextBlock label)
        {
            label.FontFamily = SkinFonts.Display;
            label.FontWeight = FontWeight.Bold;
            label.FontSize = 13;
            label.Foreground = SkinPalette.Brush(Color.Parse("#E9C69F"));
            body.Children.Add(new Border
            {
                Margin = new Thickness(0, 4, 0, 0),
                Padding = new Thickness(0, 5, 0, 0),
                BorderThickness = new Thickness(0, 1, 0, 0),
                BorderBrush = SkinPalette.Brush(Color.Parse("#645447")),
                Child = label,
            });
        }

        Grid Columns(string widths, params Control[] controls)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(widths) };
            for (var i = 0; i < controls.Length; i++)
            {
                var c = controls[i];
                c.Width = double.NaN;
                c.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                Grid.SetColumn(c, i * 2);
                grid.Children.Add(c);
            }
            return grid;
        }

        Heading(_hardwareHeading);
        body.Children.Add(_pc);
        body.Children.Add(Columns("*,4,*,4,*,4,*", _tierButtons.ToArray()));
        _modelBox.Height = 27;
        _modelLabel.Height = 25;
        _modelLabel.CenterVertically = true;
        body.Children.Add(Columns("Auto,6,*", _modelLabel, _modelBox));   // the label is as wide as its word (Модель:, Modèle :)
        var info = new StackPanel { Spacing = 2, Margin = new Thickness(6, 0, 0, 0) };
        info.Children.Add(_info1);
        info.Children.Add(_info2);
        body.Children.Add(info);
        _swear.Width = double.NaN;
        body.Children.Add(_swear);

        Heading(_actionsHeading);
        body.Children.Add(Columns("1.5*,4,*,4,1.2*", _on, _off, _remove));
        _bar.Width = double.NaN;
        body.Children.Add(_bar);
        body.Children.Add(_detail);
        body.Children.Add(_result);
        body.Children.Add(_tail);
        _bodyScroll.Content = body;
        _bodyScroll.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;

        var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        panel.Children.Add(_bodyScroll);
        _logBox.Width = double.NaN;
        _logBox.Height = double.NaN;
        panel.Children.Add(_logBox);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,104,6,Auto"), Margin = new Thickness(6, 5, 12, 2) };
        _guide.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        _logLink.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        _service.Height = 24;
        footer.Children.Add(_guide);
        Grid.SetColumn(_service, 2);
        footer.Children.Add(_service);
        Grid.SetColumn(_logLink, 4);
        footer.Children.Add(_logLink);
        Grid.SetRow(footer, 1);
        panel.Children.Add(footer);
        Put(panel, 0, 0, MainWindow.TabBodyWidth, MainWindow.TabBodyHeight);
    }

    private string StateText(AiJobStatus? job, AiOther? other)
    {
        if (job is not null)
            return AiTexts.Step(job.Step);
        if (other is not null)
            return L.T("ai.state.other");
        if (_saved.On && _snapshot.RealmOn)
            return _saved.Service switch
            {
                AiService.Program => BotStrings.T("ai.state.program"),
                AiService.Api => BotStrings.T("ai.state.api", _saved.ApiModel),
                AiService.Remote => BotStrings.T("ai.state.remote", L.T("ai.tier." + _saved.Tier), _saved.Model, AiService.RemoteHost(_saved.RemoteUrl)),
                _ => L.T("ai.state.on", L.T("ai.tier." + _saved.Tier), _saved.Model),
            };
        return _snapshot.OldChatOn ? L.T("ai.state.oldchat", _snapshot.OldChatModel) : L.T("ai.state.off");
    }

    /// <summary>The line under the description when another PC's Ollama is picked: it is watched, every 10 s while this tab is shown.</summary>
    private (string Text, Color Color) RemoteLine()
    {
        var url = _pick.RemoteUrl;
        var host = AiService.RemoteHost(url);
        if (url.Length == 0)
            return (BotStrings.T("ai.remote.none"), SkinPalette.Txt2);
        if (_snapshot.Remote is not { } remote || remote.Url != url)
            return (BotStrings.T("ai.remote.looking", host), SkinPalette.Txt2);
        if (remote.Down)
            return (BotStrings.T("ai.remote.down", host), SkinPalette.Bad);
        if (remote.Loaded.Names.Count == 0)
            return (BotStrings.T("ai.remote.up", host, remote.Version!, remote.ModelCount), SkinPalette.Txt2);
        const double Gib = 1073741824.0;
        var loaded = string.Join(", ", remote.Loaded.Names) + " "
            + BotStrings.T("ai.remote.card", (remote.Loaded.OnCardBytes / Gib).ToString("0.0"), (remote.Loaded.TotalBytes / Gib).ToString("0.0"));
        return (BotStrings.T("ai.remote.busy", host, remote.Version!, remote.ModelCount, loaded), SkinPalette.Txt2);
    }

    private string LocalNote()
    {
        static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "?";
        return _pick.Service switch
        {
            AiService.Program => BotStrings.T("ai.local.program"),
            AiService.Api => BotStrings.T("ai.local.api", HostOf(_pick.ApiUrl)),
            AiService.Remote => BotStrings.T("ai.local.remote", _pick.RemoteUrl.Length > 0 ? AiService.RemoteHost(_pick.RemoteUrl) : "?"),
            _ => L.T("ai.local"),
        };
    }

    private string RunText(AiJobStatus? job, AiOther? other)
    {
        if (job is not null)
            return "";
        if (other is not null)
            return _snapshot.RealmOn
                ? L.T("ai.run.other", other.Model.Length > 0 ? other.Model : "?", other.Workers > 0 ? other.Workers.ToString() : "?")
                : L.T("ai.run.other.realmoff");
        if (_saved.On && _snapshot.RealmOn && _saved.Service == AiService.Program)
            return BotStrings.T(_worldRunning ? "ai.run.program" : "ai.run.withserver");
        if (_saved.On && _snapshot.RealmOn)
            return _snapshot.BridgeRunning ? L.T("ai.run.on")
                : _worldRunning ? L.T(_services.Python.IsReady ? "ai.run.starting" : "ai.run.nopython")
                : L.T("ai.run.withserver");
        return _saved.On ? L.T("ai.run.realmoff") : "";
    }

    private (string Text, Color Color) Hint(AiJobStatus? job, AiTier? entry)
    {
        if (job is not null)
            return ("", SkinPalette.Txt2);
        if (_error.Length > 0)
            return (_error, SkinPalette.Bad);
        if (_done.Length > 0)
            return (_done, SkinPalette.Ok);
        if (_snapshot.Other is not null && !_snapshot.BridgeRunning)
            return (L.T("ai.other.note"), SkinPalette.Ok);
        if (!_services.Paths.HasServer)
            return (BotStrings.T("ai.noserver"), SkinPalette.Warn);
        if (!_saved.On)
        {
            var gb = entry?.Gb.ToString("0.0") ?? "?";
            var windows = OperatingSystem.IsWindows();
            return (_pick.Service switch
            {
                AiService.Remote => BotStrings.T(windows ? "ai.download.remote" : "ai.download.remote.unix", gb),
                AiService.Api => BotStrings.T(windows ? "ai.download.api" : "ai.download.api.unix"),
                AiService.Program => BotStrings.T("ai.download.program"),
                _ => windows ? L.T("ai.download", gb) : BotStrings.T("ai.download.unix", gb),
            }, SkinPalette.Txt2);
        }
        return (L.T("ai.kept"), SkinPalette.Txt2);
    }

    private void AddActivity(string line)
    {
        _activity.Add($"{DateTime.Now:HH:mm:ss}  {line}");
        if (_activity.Count > 200)
            _activity.RemoveAt(0);
    }

    // ---- jobs ----------------------------------------------------------------------------------------------------------------

    private Window? Owner() => TopLevel.GetTopLevel(this) as Window;

    private async Task OnRemoveOrStopAsync()
    {
        if (IsBusy)
        {
            CancelJob();
            return;
        }
        if (await BotDialogs.ConfirmAsync(Owner(), L.T("ai.ask.remove")))
            await StartJobAsync(JobKind.Remove);
    }

    private async Task StartJobAsync(JobKind kind)
    {
        if (IsBusy)
            return;
        if (_services.Server.IsBusy)
        {
            await BotDialogs.MessageAsync(Owner(), L.T("task.busy"));
            return;
        }
        var pick = CurrentPick;
        // the player's own program is meant to be the one that answers: a bridge program started by hand does not stop turning it on
        var theirs = kind == JobKind.On && pick.Service == AiService.Program;
        if (kind != JobKind.Off && !theirs && await _services.Bridge.FindOtherAsync(_lifetime.Token) is not null)
        {
            await BotDialogs.MessageAsync(Owner(), L.T("ai.other.ask"));
            await LookAsync();
            return;
        }

        if (kind == JobKind.On && pick.IsOllamaKind && !AiTiers.ValidModel(_model))
        {
            await BotDialogs.MessageAsync(Owner(), BotStrings.T("ai.err.model"));
            return;
        }
        if (kind == JobKind.On && !pick.IsReady(_model))
        {
            await BotDialogs.MessageAsync(Owner(), BotStrings.T(pick.Service == AiService.Remote ? "ai.err.remote.addr" : "ai.err.service.url"));
            return;
        }

        // on: the tier and model picked here; off and remove: the saved choice stays as it was (its tier and model come back on the next on).
        // The models this launcher downloaded are always carried over (Remove models deletes them).
        var choice = new AiChoice
        {
            On = _saved.On, Tier = _selected, Model = AiTiers.ValidModel(_model) ? _model : "", Workers = AiTiers.WorkersFor(_tiers, _extras, _selected, _model),
            Swearing = _swear.IsChecked, Pulled = [.. _saved.Pulled],
            Service = pick.Service, ApiUrl = pick.ApiUrl, ApiModel = pick.ApiModel, RemoteUrl = pick.RemoteUrl,
        };
        if (kind == JobKind.On && pick.Service == AiService.Api)
            (choice.ApiKey, choice.Workers) = (_apiKey ?? _services.ApiFile.ReadKey(), 2);
        if (kind == JobKind.On && pick.Service == AiService.Remote && pick.PullAll)
            choice.PullAlso.AddRange(_tiers.Select(t => t.Model));
        if (kind != JobKind.On && _saved.Model.Length > 0)
            (choice.Tier, choice.Model, choice.Workers, choice.Swearing) = (_saved.Tier, _saved.Model, _saved.Workers, _saved.Swearing);
        if (kind != JobKind.On)
            (choice.Service, choice.ApiUrl, choice.ApiModel, choice.RemoteUrl) = (_saved.Service, _saved.ApiUrl, _saved.ApiModel, _saved.RemoteUrl);

        var job = _services.NewJob();
        _status = job.Status;
        _jobCancel = new CancellationTokenSource();
        (_done, _error, _later) = ("", "", "");
        var lastStep = "";
        job.Status.Changed += () => Dispatcher.UIThread.Post(() =>
        {
            if (job.Status.Step != lastStep)
            {
                lastStep = job.Status.Step;
                AddActivity(AiTexts.Step(lastStep));
            }
            RefreshView();
        });
        RefreshView();

        AiJobResult result;
        try
        {
            result = kind switch
            {
                JobKind.On => await Task.Run(() => job.TurnOnAsync(choice, _jobCancel.Token)),
                JobKind.Off => await Task.Run(() => job.TurnOffAsync(choice, _jobCancel.Token)),
                _ => await Task.Run(() => job.RemoveAllAsync(choice, _tiers, _jobCancel.Token)),
            };
        }
        finally
        {
            _jobCancel.Dispose();
            _jobCancel = null;
        }
        _status = null;
        _saved = AiChoiceStore.Load(_services.Paths);
        _later = string.Join(", ", result.LaterOff);
        if (result.Ok)
        {
            if (kind == JobKind.On)
            {
                _model = _saved.Model;
                FillModels(true);
                (_apiKey, _pick) = (null, _pick with { PullAll = false });
            }
            await FinishAsync(kind);
        }
        else
        {
            _error = AiTexts.Error(result.Error);
            AddActivity(_error);
        }
        await LookAsync();
        RefreshView();
    }

    /// <summary>
    /// The AI service window: the pick takes effect with the tab's Turn on button, as a tier does. The other PC (if picked) is looked at
    /// at once: its models fill the list and the tab says whether it answers.
    /// </summary>
    private async Task PickServiceAsync()
    {
        if (IsBusy || Owner() is not { } owner)
            return;
        var key = _apiKey ?? _services.ApiFile.ReadKey();
        var allGb = _tiers.Sum(t => t.Gb);
        if (await AiServiceWindow.Open(owner, _services.Paths, CurrentPick, key, allGb) is not { } picked)
            return;
        _pick = picked.Pick;
        _apiKey = picked.Key == key && _apiKey is null ? null : picked.Key;
        FillModels(true);
        RefreshView();
        await LookAsync();
    }

    private async Task FinishAsync(JobKind kind)
    {
        _done = kind switch
        {
            JobKind.Off => L.T("ai.done.off"),
            JobKind.On => _saved.Service switch
            {
                AiService.Api => BotStrings.T("ai.done.api", _saved.ApiModel),
                AiService.Program => BotStrings.T("ai.done.program"),
                AiService.Remote => BotStrings.T("ai.done.remote", L.T("ai.tier." + _saved.Tier), _saved.Model, AiService.RemoteHost(_saved.RemoteUrl)),
                _ => L.T("ai.done.on", L.T("ai.tier." + _saved.Tier), _saved.Model),
            },
            _ => L.T("ai.done.removed"),
        };
        AddActivity(_done);
        var running = await _services.Server.IsWorldRunningAsync(_lifetime.Token);
        if (running && !_services.Server.IsBusy && await BotDialogs.ConfirmAsync(Owner(), L.T("ai.ask.restart")))
            RestartServerRequested?.Invoke(this, EventArgs.Empty);
        else
            _done += " " + L.T(running ? "ai.done.next.restart" : "ai.done.next");
    }

    /// <summary>
    /// For the window that closes while a download may be running: false when the player chose to keep it open. Yes stops the job
    /// (what is downloaded so far is kept).
    /// </summary>
    public async Task<bool> ConfirmClosingAsync()
    {
        if (!IsBusy)
            return true;
        if (!await BotDialogs.ConfirmAsync(Owner(), L.T("ai.ask.cancel")))
            return false;
        CancelJob();
        return true;
    }
}

/// <summary>The job texts the Core job writes in English, in the UI language (the shared table has the same texts under ai.step.*).</summary>
internal static partial class AiTexts
{
    private static readonly string[] FixedKeys = ["ai.step.check", "ai.step.starting", "ai.step.saving", "ai.step.verify", "ai.step.download", "ai.step.install", "ai.step.python"];

    public static string Step(string english)
    {
        if (english.Length == 0)
            return english;
        var l = Localizer.Current;
        foreach (var key in FixedKeys)
        {
            if (english == l.EnglishText(key))
                return l.T(key);
        }
        if (Removing().Match(english) is { Success: true } removing)
            return l.T("ai.step.remove", removing.Groups[1].Value);
        if (Model().Match(english) is { Success: true } model)
            return l.T("ai.step.model", model.Groups[1].Value);
        if (Megabytes().Match(english) is { Success: true } mb)
            return l.T("ai.mb", mb.Groups[1].Value, mb.Groups[2].Value);
        if (Retry().Match(english) is { Success: true } retry)
            return l.T("ai.retry", retry.Groups[2].Value, retry.Groups[3].Value, retry.Groups[4].Value, retry.Groups[1].Value);
        return Translate(english, english);
    }

    public static string Error(string english)
        => AiTexts.Translate(english, english == AiBotsJob.OtherProgramMessage ? Localizer.Current.T("ai.other.ask") : english);

    [GeneratedRegex(@"^Removing (.+)\.\.\.$")]
    private static partial Regex Removing();

    [GeneratedRegex(@"^Downloading the model (.+)\.\.\.$")]
    private static partial Regex Model();

    [GeneratedRegex(@"^(\d+) of (\d+|\?) MB$")]
    private static partial Regex Megabytes();

    [GeneratedRegex(@"^Download stopped \((.+)\): trying again \((\d+) of (\d+)\) in (\d+) s\.\.\.$")]
    private static partial Regex Retry();
}

/// <summary>The last part of the bridge program's log file.</summary>
internal sealed class LogTail
{
    private const int MaxBytes = 32 * 1024;

    public string Text { get; private set; } = "";

    public void Reload(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes)
                stream.Seek(-MaxBytes, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            Text = stream.Position > 0 && stream.Length > MaxBytes ? text[(text.IndexOf('\n') + 1)..] : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Text = "";
        }
    }
}
