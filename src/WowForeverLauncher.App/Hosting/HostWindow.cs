using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WowForeverLauncher.App.Server;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Net;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.App.Hosting;

/// <summary>
/// "Host for friends", in the original's HostForm look (a 680 x 520 setup frame). Page 1 is the HostForm: status line, server name, the Connection choice (Automatic /
/// Cloudflare tunnel / Port forwarding / Shared VPN, kept as <c>pick=</c> in friends-launcher.txt), the join code with Copy and where it leads, the note, Turn on /
/// Turn off / Settings / Friend kit / Close. Automatic makes one join code for every way in (home network, shared VPN network, router ports through UPnP, a Cloudflare
/// tunnel as a backup); the other choices set up one way only. "Settings..." swaps in a second page with the settings the native launcher has beyond the original:
/// how friends reach this PC (address, VPN, realm id), the folders, and the certificate and hosts file actions. The certificate store the game reads is a parameter
/// (<see cref="ICertificateTrust"/>), so each platform or compatibility layer brings its own provider.
/// </summary>
public sealed class HostWindow : ServerFriendWindow
{
    private static readonly HttpClient Http = new();

    private readonly LauncherSettings _settings;
    private readonly ICertificateTrust _trust;
    private readonly IHostsFile _hosts;
    private readonly IConfEditor _conf = new SimpleConfEditor();
    private readonly string _statePath;
    private readonly HostingState _state;
    private readonly HostState _host;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };

    // page 1 (the original's HostForm)
    private readonly List<Control> _main = [];
    private readonly OutlineText _status, _nameLabel, _nameNote, _what, _sum, _codeLabel, _where, _note, _pickTitle, _pickNote;
    private readonly TextBox _nameBox, _codeBox;
    private readonly FButton _turnOn, _turnOff, _pageSettings, _copy, _kit, _close;
    private readonly FButton[] _picks = new FButton[4];

    // page 2 (other ways)
    private readonly List<Control> _ways = [];
    private readonly List<Control>[] _panels = [[], [], []];
    private readonly FButton[] _tabs = new FButton[3];
    private readonly OutlineText _miniStatus, _serverLabel, _certsLabel, _portalLabel, _portalNote, _vpnLabel, _realmLabel, _certFull, _trustFull, _hostsFull;
    private readonly OutlineText[] _modeNotes = new OutlineText[2];
    private readonly FButton[] _modeButtons = new FButton[3];
    private readonly FButton _browseServer, _browseCerts, _generate, _renew, _trustButton, _untrustButton, _hostsAdd, _hostsRemove, _back;
    private readonly TextBox _serverDirBox, _certsDirBox, _portalBox, _customBox, _vpnBox, _realmBox;

    private AddressMode _mode;
    private bool _busy, _error, _onWays;

    // ---- for the UI tests (tests/WowForeverLauncher.App.Tests): every action runs as the player's click would, with the outside world faked ----

    /// <summary>Runs the launcher elevated (UAC) for the firewall rule; the UI tests put a fake here.</summary>
    internal static Func<IElevatedRunner> Elevated { get; set; } = () => new WindowsElevatedRunner();

    /// <summary>The mysql client for a server folder; the UI tests check the package's own one is found and run a fake instead.</summary>
    internal static Func<string, string> MysqlProgram { get; set; } = MysqlCliRealmListEditor.ProgramFor;

    /// <summary>Every exception an action ended with (also shown in the log); the UI tests fail on any they did not expect.</summary>
    internal List<Exception> Failures { get; } = [];

    private int _running;

    /// <summary>No action is running (they are async void handlers: the UI tests wait for this after a click).</summary>
    internal bool IsIdle => _running == 0;

    internal IReadOnlyList<string> LogLines => _logLines;

    internal FButton TestButton(string name) => name switch
    {
        "TurnOn" => _turnOn, "TurnOff" => _turnOff, "Settings" => _pageSettings, "Copy" => _copy, "FriendKit" => _kit,
        "Generate" => _generate, "Renew" => _renew, "Trust" => _trustButton, "Untrust" => _untrustButton,
        "HostsAdd" => _hostsAdd, "HostsRemove" => _hostsRemove, "Back" => _back,
        "PickAuto" => _picks[(int)HostPick.Auto], "PickTunnel" => _picks[(int)HostPick.Tunnel],
        "PickDirect" => _picks[(int)HostPick.Direct], "PickVpn" => _picks[(int)HostPick.Vpn],
        "ModeAuto" => _modeButtons[0], "ModeLan" => _modeButtons[1], "ModeCustom" => _modeButtons[2],
        "TabAddress" => _tabs[0], "TabFolders" => _tabs[1], "TabCert" => _tabs[2],
        _ => throw new ArgumentException(name),
    };

    /// <summary>The texts the page shows under the Connection choice and in its note.</summary>
    internal IReadOnlyList<string> TestNotes() => [_pickNote.Text ?? "", _noteText];

    internal TextBox TestBox(string name) => name switch
    {
        "ServerDir" => _serverDirBox, "CertsDir" => _certsDirBox, "Portal" => _portalBox, "Vpn" => _vpnBox, "Realm" => _realmBox,
        "Custom" => _customBox, "Name" => _nameBox, "Code" => _codeBox,
        _ => throw new ArgumentException(name),
    };
    private string _step = "", _noteText = "";
    private Color? _noteColor;
    private string _sumText = "";
    private Color _sumColor = SkinPalette.Txt2;
    private readonly List<string> _logLines = [];

    /// <summary>The servers must start again so they use the new settings; the opener restarts them when the window has closed.</summary>
    public bool RestartWanted { get; private set; }

    /// <summary>Opens the window with the built-in certificate store of this OS (Linux system store, Windows machine store).</summary>
    public static Task Open(Window owner, LauncherSettings settings) => Open(owner, settings, CertificateTrustFactory.CreateDefault());

    /// <summary>Opens the window with another certificate store provider (for example one for a compatibility layer's own store). Restarts the servers afterwards when the window asked for it.</summary>
    public static async Task Open(Window owner, LauncherSettings settings, ICertificateTrust trust)
    {
        var window = new HostWindow(settings, trust, HostsFileFactory.Create());
        await window.ShowDialog(owner);
        if (window.RestartWanted)
            await RestartServersAsync();
    }

    private static async Task RestartServersAsync()
    {
        try
        {
            await ServerSession.Controller.RestartAsync();
        }
        // OperationCanceledException: a Stop or another start cancelled the restart while it waited for the ports (a player, 0.1.37 closed)
        catch (Exception e) when (e is WowForeverLauncher.Core.Server.ServerException or WowForeverLauncher.Core.Server.PortBusyException or IOException or OperationCanceledException)
        {
            // the Server tab shows what the servers are doing; a restart that failed shows there
        }
    }

    public HostWindow() : this(LauncherSettings.Load(), CertificateTrustFactory.CreateDefault(), HostsFileFactory.Create())
    {
    }

    internal HostWindow(LauncherSettings settings, ICertificateTrust trust, IHostsFile hosts)
    {
        _settings = settings;
        _trust = trust;
        _hosts = hosts;
        _statePath = HostingState.DefaultPath(LauncherSettings.DefaultPath);
        _state = HostingState.Load(_statePath);
        _host = new HostState(SettingsDir, IsBoundNow);

        // ---- page 1: HostForm's layout (positions are the original's) ----
        _status = Main(AddStatusLine());
        _nameLabel = Main(AddText("", 44, 230, points: 9, color: SkinPalette.Txt2));
        _nameBox = Main(AddBox(44, 248, 360, 26));
        _nameBox.MaxLength = 30;
        _nameNote = Main(AddText("", 414, 246, 222, 34, 9, SkinPalette.Txt2));
        // Connection: one button per way, the picked one lit; Turn on uses it
        _pickTitle = Main(AddText("", 44, 278, 592, 17, 9, SkinPalette.Txt2));
        for (var i = 0; i < _picks.Length; i++)
        {
            var pick = HostPicks.All[i];
            _picks[i] = Main(AddButton("", 44 + i * 150, 296, 142, 32, (_, _) => OnPick(pick)));
        }
        _pickNote = Main(AddText("", 44, 332, 592, 48, 9, SkinPalette.Txt));   // three lines in Spanish
        _what = Main(AddText("", 44, 292, 592, 74, 10));
        _sum = Main(AddText("", 44, 380, 592, 17, 9, SkinPalette.Txt2));
        _codeLabel = Main(AddText("", 44, 297, points: 9, color: SkinPalette.Txt2));
        _codeBox = Main(AddBox(44, 316, 470, 60, readOnly: true, points: 10, mono: true, multiline: true));
        _copy = Main(AddButton("", 524, 330, 112, 32, OnCopy));
        _where = Main(AddText("", 44, 380, 592, 18, 9, SkinPalette.Txt2));
        _note = Main(AddText("", 44, 400, 592, 56, 9, SkinPalette.Txt2));
        _turnOn = Main(AddButton("", 44, 458, 124, 40, OnTurnOn));
        _turnOff = Main(AddButton("", 176, 458, 116, 40, OnTurnOff));
        _pageSettings = Main(AddButton("", 300, 458, 126, 40, OnSettings));
        _kit = Main(AddButton("", 434, 458, 118, 40, OnFriendKit));
        _close = Main(AddButton("", 560, 458, 76, 40, (_, _) => Close()));

        // ---- page 2: how friends reach this PC / folders / certificate and hosts ----
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            _tabs[i] = Ways(AddButton("", 44 + i * 201, 196, 190, 34, (_, _) => ShowPanel(index)));
        }

        // address
        AddressMode[] modes = [AddressMode.Auto, AddressMode.Lan, AddressMode.Custom];
        for (var i = 0; i < 3; i++)
        {
            var mode = modes[i];
            _modeButtons[i] = Panel(0, AddButton("", 44, 238 + i * 40, 200, 34, (_, _) => SetMode(mode)));
        }
        _modeNotes[0] = Panel(0, AddText("", 256, 238, 380, 34, 9, SkinPalette.Txt));
        _modeNotes[1] = Panel(0, AddText("", 256, 278, 380, 34, 9, SkinPalette.Txt));
        _customBox = Panel(0, AddBox(256, 322, 380, 26));
        _vpnLabel = Panel(0, AddText("", 44, 366, 200, 20, 9, SkinPalette.Txt2));
        _vpnBox = Panel(0, AddBox(256, 358, 380, 26));
        _realmLabel = Panel(0, AddText("", 44, 406, 200, 20, 9, SkinPalette.Txt2));
        _realmBox = Panel(0, AddBox(256, 398, 90, 26));

        // folders
        _serverLabel = Panel(1, AddText("", 44, 238, 592, 17, 9, SkinPalette.Txt2));
        _serverDirBox = Panel(1, AddBox(44, 256, 480, 30));
        _browseServer = Panel(1, AddButton("", 532, 256, 104, 30, (_, _) => _ = Browse(_serverDirBox, HostStrings.T("pick.server"))));
        _certsLabel = Panel(1, AddText("", 44, 292, 592, 17, 9, SkinPalette.Txt2));
        _certsDirBox = Panel(1, AddBox(44, 310, 480, 30));
        _browseCerts = Panel(1, AddButton("", 532, 310, 104, 30, (_, _) => _ = Browse(_certsDirBox, HostStrings.T("pick.certs"))));
        _portalLabel = Panel(1, AddText("", 44, 346, 592, 17, 9, SkinPalette.Txt2));
        _portalBox = Panel(1, AddBox(44, 364, 300, 26));
        _portalNote = Panel(1, AddText("", 354, 362, 282, 34, 9, SkinPalette.Txt2));

        // certificate and hosts
        _certFull = Panel(2, AddText("", 44, 236, 592, 50, 9, SkinPalette.Txt));
        _trustFull = Panel(2, AddText("", 44, 288, 592, 34, 9, SkinPalette.Txt));
        _generate = Panel(2, AddButton("", 44, 326, 150, 34, OnGenerate));
        _renew = Panel(2, AddButton("", 202, 326, 180, 34, OnRenew));
        _trustButton = Panel(2, AddButton("", 390, 326, 120, 34, OnTrust));
        _untrustButton = Panel(2, AddButton("", 518, 326, 118, 34, OnUntrust));
        _hostsFull = Panel(2, AddText("", 44, 366, 592, 34, 9, SkinPalette.Txt));
        _hostsAdd = Panel(2, AddButton("", 44, 402, 300, 34, OnHostsAdd));
        _hostsRemove = Panel(2, AddButton("", 352, 402, 200, 34, OnHostsRemove));

        _miniStatus = Ways(AddText("", 44, 438, 466, 18, 9, SkinPalette.Txt2));
        _back = Ways(AddButton("", 520, 458, 116, 40, (_, _) => ShowWays(false)));

        FillFields();
        ApplyTexts();
        ShowWays(false);

        _nameBox.LostFocus += (_, _) => SaveName();
        _nameBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            SaveName();
            e.Handled = true;
        };
        foreach (var box in new[] { _serverDirBox, _certsDirBox, _portalBox })
            box.LostFocus += (_, _) => RefreshStatus();
        _realmBox.TextChanged += (_, _) =>
        {
            var digits = new string((_realmBox.Text ?? "").Where(char.IsAsciiDigit).Take(3).ToArray());
            if (digits != _realmBox.Text)
                _realmBox.Text = digits;
        };

        _timer.Tick += (_, _) => CheckTunnel();
        Opened += async (_, _) =>
        {
            RefreshStatus();
            _timer.Start();
            // the PC restarted since: the tunnel is gone and so is its code
            if (!_host.Direct && _host.Code.Length > 0 && _host.Tunnel == null)
            {
                _host.Code = "";
                _host.Save();
                UpdateUi();
            }
            if (_host.On)
                await RefreshOnOpenAsync();
        };
        Closing += (_, e) =>
        {
            if (_busy)
            {
                e.Cancel = true;
                return;
            }
            _timer.Stop();
            SaveName();
            SaveState();
        };
    }

    // ---- layout helpers ---------------------------------------------------------------------------------------------------------

    private T Main<T>(T control) where T : Control
    {
        _main.Add(control);
        return control;
    }

    private T Ways<T>(T control) where T : Control
    {
        _ways.Add(control);
        return control;
    }

    private T Panel<T>(int index, T control) where T : Control
    {
        _panels[index].Add(control);
        return Ways(control);
    }

    private static string L(string key, params object[] args) => Localizer.Current.T(key, args);

    private int _panel;

    private void ShowWays(bool ways)
    {
        _onWays = ways;
        foreach (var control in _main)
            control.IsVisible = !ways;
        foreach (var control in _ways)
            control.IsVisible = ways;
        if (ways)
        {
            ShowPanel(_panel);
        }
        else
        {
            RefreshStatus();
            UpdateUi();
        }
        FrameTitle = ways ? HostStrings.T("ways.title") : L("host.title");
    }

    private void ShowPanel(int index)
    {
        _panel = index;
        for (var i = 0; i < 3; i++)
        {
            _tabs[i].IsSelected = i == index;
            foreach (var control in _panels[i])
                control.IsVisible = i == index;
        }
        if (index == 0)
            SetMode(_mode);
    }

    protected override void OnLanguageChanged()
    {
        ApplyTexts();
        RefreshStatus();
        UpdateUi();
        FrameTitle = _onWays ? HostStrings.T("ways.title") : L("host.title");
    }

    private void ApplyTexts()
    {
        _nameLabel.Text = L("host.name");
        _nameNote.Text = L("host.name.note");
        _codeLabel.Text = L("host.code");
        _copy.Text = L("host.copy");
        _turnOn.Text = L("host.on");
        _turnOff.Text = L("host.off");
        _pageSettings.Text = HostStrings.T("settings");
        _pickTitle.Text = L("host.pick.title");
        for (var i = 0; i < _picks.Length; i++)
            _picks[i].Text = L("host.pick." + HostPicks.All[i].Key());
        _kit.Text = HostStrings.T("kit");
        ToolTip.SetTip(_kit, HostStrings.T("kit.tip"));
        _close.Text = L("chat.close");

        string[] tabNames = ["tab.address", "tab.folders", "tab.cert"];
        for (var i = 0; i < 3; i++)
            _tabs[i].Text = HostStrings.T(tabNames[i]);
        _modeButtons[0].Text = HostStrings.T("mode.auto");
        _modeButtons[1].Text = HostStrings.T("mode.lan");
        _modeButtons[2].Text = HostStrings.T("mode.custom");
        _modeNotes[0].Text = HostStrings.T("mode.auto.note");
        _modeNotes[1].Text = HostStrings.T("mode.lan.note");
        _customBox.PlaceholderText = HostStrings.T("custom.hint");
        _vpnLabel.Text = HostStrings.T("vpn");
        _vpnBox.PlaceholderText = HostStrings.T("vpn.hint");
        _realmLabel.Text = HostStrings.T("realm");
        _serverLabel.Text = HostStrings.T("dir.server");
        _certsLabel.Text = HostStrings.T("dir.certs");
        _browseServer.Text = _browseCerts.Text = HostStrings.T("browse");
        _portalLabel.Text = HostStrings.T("portal");
        _portalNote.Text = HostStrings.T("portal.note", CertificateGenerator.Domain);
        _renew.Text = HostStrings.T("cert.renew");
        ToolTip.SetTip(_renew, HostStrings.T("cert.renew.tip"));
        _trustButton.Text = HostStrings.T("cert.trust");
        _untrustButton.Text = HostStrings.T("cert.untrust");
        _hostsAdd.Text = HostStrings.T("hosts.add");
        _hostsRemove.Text = HostStrings.T("hosts.remove");
        _back.Text = HostStrings.T("back");
    }

    private void SetMode(AddressMode mode)
    {
        _mode = mode;
        _modeButtons[0].IsSelected = mode == AddressMode.Auto;
        _modeButtons[1].IsSelected = mode == AddressMode.Lan;
        _modeButtons[2].IsSelected = mode == AddressMode.Custom;
    }

    // ---- fields <-> state ------------------------------------------------------------------------------------------------------

    private static string SettingsDir => Path.GetDirectoryName(LauncherSettings.DefaultPath)!;
    // The fields are text boxes, which only the UI thread may read: 0.1.37 read one inside Task.Run and Create failed with
    // "a different thread owns it". Read from any other thread, they are fetched through the UI thread instead of throwing.
    private static T OnUi<T>(Func<T> read) => Dispatcher.UIThread.CheckAccess() ? read() : Dispatcher.UIThread.Invoke(read);

    private static bool PostedToUi(Action act)
    {
        if (Dispatcher.UIThread.CheckAccess())
            return false;
        Dispatcher.UIThread.Post(act);
        return true;
    }

    private CertificateFiles Files => OnUi(() => new CertificateFiles(_certsDirBox.Text?.Trim() is { Length: > 0 } dir ? dir : Path.Combine(SettingsDir, "certs")));
    private string ServerDir => OnUi(() => _serverDirBox.Text?.Trim() ?? "");
    private string Portal => OnUi(() => _portalBox.Text?.Trim().ToLowerInvariant() ?? "");
    private string TypedVpn => OnUi(() => _vpnBox.Text?.Trim() ?? "");

    /// <summary>The server folder has the conf files the direct ways edit (the original's "direct possible": its server\bnetserver.conf).</summary>
    private bool DirectPossible => ServerDir.Length > 0 && File.Exists(HostForOthers.BnetConf(ServerDir));

    /// <summary>The login server listens for other PCs (BindIP 0.0.0.0).</summary>
    private bool IsBoundNow() => DirectPossible && HostForOthers.IsBound(_conf, ServerDir);

    private void FillFields()
    {
        // the folder of this launcher's own server when the hosting page has none of its own yet
        // a saved folder that no longer holds bnetserver.conf (moved, an older install) gives way to the launcher's own server folder:
        // with a stale one every way but the tunnel stayed grey
        static bool HasConf(string dir) => dir.Length > 0 && File.Exists(HostForOthers.BnetConf(dir));
        var own = ServerSession.Settings.ServerDir;
        _serverDirBox.Text = HasConf(_state.ServerDir) || !HasConf(own) && _state.ServerDir.Length > 0 ? _state.ServerDir : own;
        // the package's own certificates (the ones this PC already trusts and bnetserver.conf uses) before a new set in the settings folder
        _certsDirBox.Text = _state.CertsDir.Length > 0 ? _state.CertsDir
            : WowForeverLauncher.Core.Setup.SetupState.ExistingCertsDir(new WowForeverLauncher.Core.Server.ServerSettings { ServerDir = _serverDirBox.Text ?? "" }) ?? Path.Combine(SettingsDir, "certs");
        _portalBox.Text = _state.Portal;
        _nameBox.Text = _host.Name;
        _mode = _state.Mode;
        _customBox.Text = _state.CustomAddress;
        _vpnBox.Text = _state.VpnAddress;
        _realmBox.Text = _state.RealmId.ToString();
    }

    private void SaveState()
    {
        if (PostedToUi(SaveState))
            return;
        _state.ServerDir = ServerDir;
        _state.CertsDir = Files.Directory;
        _state.Portal = Portal;
        _state.ServerName = _host.Name;
        _state.On = _host.On;
        _state.Mode = _mode;
        _state.CustomAddress = _customBox.Text?.Trim() ?? "";
        _state.VpnAddress = _vpnBox.Text?.Trim() ?? "";
        _state.RealmId = int.TryParse(_realmBox.Text, out var realm) ? Math.Clamp(realm, 1, 255) : 70;
        try
        {
            _state.Save(_statePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log(HostStrings.T("log.nosave", e.Message), failure: true);
        }
    }

    private void SaveName()
    {
        var name = Regex.Replace(_nameBox.Text ?? "", @"[\x00-\x1f]", "").Trim();
        if (name.Length == 0)
            name = HostState.DefaultName();
        if (_nameBox.Text != name)
            _nameBox.Text = name;
        if (name == _host.Name)
            return;
        _host.Name = name;
        if (_host.On && MakeCode() is { } code)
            _host.Code = code;
        _host.Save();
        UpdateUi();
    }

    private async Task Browse(TextBox target, string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            target.Text = path;
            RefreshStatus();
        }
    }

    // ---- status ---------------------------------------------------------------------------------------------------------------

    private void SetStep(string step)
    {
        if (PostedToUi(() => SetStep(step)))
            return;
        _step = step;
        UpdateStatusLine();
    }

    private void SetNote(string text, Color? color = null)
    {
        if (PostedToUi(() => SetNote(text, color)))
            return;
        _noteText = text;
        _noteColor = color;
        UpdateUi();
    }

    private void ClearNote() => SetNote("");

    private void Log(string line, bool failure = false)
    {
        if (PostedToUi(() => Log(line, failure)))
            return;
        if (failure)
            _error = true;
        var stamped = $"{DateTime.Now:HH:mm:ss}  {line}";
        _logLines.Add(stamped);
        _miniStatus.Text = stamped;
        _miniStatus.Color = failure ? SkinPalette.Bad : SkinPalette.Txt2;
        SetNote(line, failure ? SkinPalette.Bad : null);
    }

    private void UpdateStatusLine()
    {
        string text;
        var color = Colors.White;
        if (_busy)
            text = _step.Length > 0 ? _step : HostStrings.T("working");
        else if (_error)
        {
            text = L("host.failed");
            color = SkinPalette.Bad;
        }
        else if (_step.Length > 0)
            text = _step;
        else
            text = _host.On ? L("host.state.on", _host.Name) : L("host.state.off");
        _status.Text = text;
        _status.Color = color;
    }

    /// <summary>Everything on page 1 that depends on the state (the original's Fill and OnPaint).</summary>
    private void UpdateUi()
    {
        UpdateStatusLine();
        if (_onWays)
            return;

        var on = _host.On;
        var traces = _host.Traces;
        _turnOn.IsEnabled = !_busy && !on;
        _turnOff.IsEnabled = !_busy && traces;
        _pageSettings.IsEnabled = _kit.IsEnabled = _close.IsEnabled = _nameBox.IsEnabled = !_busy;

        // the Connection choice: only while nothing is set up (Turn off first to change it); without a server folder of this PC only the tunnel
        var picked = HostPicks.Effective(_host.Pick, DirectPossible);
        for (var i = 0; i < _picks.Length; i++)
        {
            var pick = HostPicks.All[i];
            _picks[i].IsVisible = !traces;
            _picks[i].IsEnabled = !_busy && (DirectPossible || pick == HostPick.Tunnel);
            _picks[i].IsSelected = pick == picked;
        }
        _pickTitle.IsVisible = _pickNote.IsVisible = !traces;
        // the other ways are grey without this PC's server folder: say so, a grey button alone looked like a fault (0.1.37)
        _pickNote.Text = DirectPossible ? L("host.pick." + picked.Key() + ".note") : L("host.pick.noserver");

        var showCode = on && _host.Code.Length > 0;
        _codeBox.Text = showCode ? _host.Code : "";
        _codeLabel.IsVisible = _codeBox.IsVisible = _copy.IsVisible = _where.IsVisible = showCode;
        _what.IsVisible = !showCode && traces;
        _sum.IsVisible = !showCode;

        // what hosting does with the way that is set up (with nothing set up the Connection choice's note says it)
        var plain = _host.Auto || !traces;
        _what.Text = L(_host.Auto ? "host.what.all" : _host.Direct ? (_host.Vpn ? "host.what.vpn" : "host.what") : "tunnel.what");
        _sum.Text = _sumText;
        _sum.Color = _sumColor;

        if (showCode)
            _where.Text = WhereLine();

        string message;
        Color color;
        if (_noteText.Length > 0)
        {
            message = _noteText;
            color = _error ? SkinPalette.Bad : _noteColor ?? SkinPalette.Txt2;
        }
        else
        {
            message = L(on ? "host.accounts" : !DirectPossible && !traces ? "tunnel.safety" : plain ? "host.safety" : _host.Direct ? (_host.Vpn ? "host.safety.vpn" : "host.safety") : "tunnel.safety");
            color = SkinPalette.Txt2;
        }
        _note.Text = message;
        _note.Color = color;
    }

    // where the code leads: the addresses, the shared network, the tunnel
    private string WhereLine()
    {
        var where = _host.AddressSetting is null or "auto" ? _host.Public : _host.AddressSetting;
        var tunnel = _host.Direct ? null : _host.Tunnel;
        var line = _host.Direct
            ? _host.Vpn ? L("host.where.vpn", where, _host.Lan) : L("host.where", where, _host.Lan)
            : L("tunnel.where", tunnel != null ? tunnel.Label + "." + TunnelEndpoint.Domain : "");
        if (_host.Auto)
        {
            if (_host.VpnIp.Length > 0)
                line += ", " + _host.VpnLabel + " " + _host.VpnIp;
            if (_host.Tunnel is { Ready: true, Label.Length: > 0 })
                line += ", " + L("host.where.cf");
        }
        return line;
    }

    private void RefreshStatus()
    {
        var files = Files;
        _sumText = "";
        var problem = false;
        if (files.Exists)
        {
            try
            {
                using var leaf = files.ReadServerCertificate();
                var days = (int)(leaf.NotAfter - DateTime.Now).TotalDays;
                var left = days < 0 ? HostStrings.T("days.expired") : HostStrings.T("days.left", days);
                var name = CertificateInspector.LeafName(leaf) ?? "?";
                var until = leaf.NotAfter.ToString("yyyy-MM-dd");
                _sumText = HostStrings.T("sum.cert", name, until, left);
                _certFull.Text = HostStrings.T("full.cert", name, until, left, CertificateInspector.Colons(files.ReadCaSha256()));
                var trusted = _trust.IsTrusted(files.ReadCaPem());
                _trustFull.Text = HostStrings.T(trusted ? "full.trust.yes" : "full.trust.no", _trust.Description);
                _trustFull.Color = trusted ? SkinPalette.Txt2 : SkinPalette.Warn;
                if (!trusted)
                {
                    _sumText = HostStrings.T("sum.trust.no", _trust.Description);
                    problem = true;
                }
            }
            catch (Exception e) when (e is IOException or System.Security.Cryptography.CryptographicException or UnauthorizedAccessException)
            {
                _sumText = HostStrings.T("sum.cert.bad");
                _certFull.Text = HostStrings.T("full.cert.bad", files.Directory, e.Message);
                _trustFull.Text = "";
                problem = true;
            }
        }
        else
        {
            _sumText = HostStrings.T("sum.cert.none");
            _certFull.Text = HostStrings.T("full.cert.none", files.Directory, CertificateGenerator.Domain);
            _trustFull.Text = "";
            problem = true;
        }
        _generate.Text = HostStrings.T(files.Exists ? "cert.regen" : "cert.gen");
        _renew.IsEnabled = _trustButton.IsEnabled = _untrustButton.IsEnabled = files.Exists;

        var portal = Portal;
        var address = _hosts.GetAddress(portal);
        _hostsFull.Text = address is null ? HostStrings.T("full.hosts.no", portal, _hosts.Path) : HostStrings.T("full.hosts.yes", portal, address, _hosts.Path);
        if (address is null && !problem)
        {
            _sumText = HostStrings.T("sum.hosts.no", portal);
            problem = true;
        }
        _sumColor = problem ? SkinPalette.Warn : SkinPalette.Txt2;
        UpdateUi();
    }

    private ServerEntry TemplateEntry() => _settings.Servers.FirstOrDefault(s => s.IsLocal) ?? _settings.Current;

    /// <summary>The join code for the current settings (the login key and region group are the local server's).</summary>
    private string? MakeCode()
    {
        var template = TemplateEntry();
        return _host.MakeCode(Files, template.PublicKey, template.RegionGroup);
    }

    // ---- actions: page 2 ------------------------------------------------------------------------------------------------------

    private async Task Busy(Func<Task> work, bool plainErrors = false)
    {
        _running++;
        Page.IsEnabled = false;
        _busy = true;
        _error = false;
        UpdateUi();
        try
        {
            await work();
        }
        catch (Exception e)
        {
            Failures.Add(e);
            Log(plainErrors ? e.Message : HostStrings.T("log.failed", e.Message), failure: true);
        }
        finally
        {
            _running--;
            _busy = false;
            Page.IsEnabled = true;
            SaveState();
            RefreshStatus();
        }
    }

    private Task<bool> Confirm(string message) => FriendMessage.Ask(this, message, FrameTitle);

    private async void OnGenerate(object? sender, RoutedEventArgs e) => await Busy(async () =>
    {
        var files = Files;
        if (!CertificateGenerator.IsValidPortal(Portal))
        {
            Log(HostStrings.T("log.portal", CertificateGenerator.Domain), failure: true);
            return;
        }
        if (files.Exists && !await Confirm(HostStrings.T("ask.newca")))
            return;
        // the old authority's key is overwritten below: one left trusted would be trusted by this PC for good, with nobody able to take it
        // back from the launcher (DadsMmoLab does the same when a server is removed)
        if (files.Exists && files.ReadCaPem() is var old && _trust.IsTrusted(old))
        {
            var taken = await _trust.UntrustAsync(old);
            if (!taken.IsOk)
            {
                Log(HostStrings.T("log.oldca", taken.Message), failure: true);
                return;
            }
            Log(taken.Message);
        }
        // the portal is read here, on the UI thread: a text box read inside Task.Run threw "a different thread owns it" (0.1.37)
        var portal = Portal;
        var bundle = await Task.Run(() => CertificateGenerator.Create(new CertificateOptions { Portal = portal }, DateTimeOffset.UtcNow));
        files.Write(bundle);
        Log(HostStrings.T("log.certs", files.Directory));
        Log(ServerDir.Length > 0 && CertificateInstaller.PointServerAt(_conf, ServerDir, files)
            ? HostStrings.T("log.conf.ok")
            : HostStrings.T("log.conf.manual", files.ChainPath, files.ServerKeyPath));
    });

    private async void OnRenew(object? sender, RoutedEventArgs e) => await Busy(async () =>
    {
        var files = Files;
        var portal = Portal;   // UI thread, see OnGenerate
        var renewed = await Task.Run(() => CertificateGenerator.IssueServer(files.ReadCaPem(), File.ReadAllText(files.CaKeyPath), portal, DateTimeOffset.UtcNow));
        files.WriteServer(renewed);
        Log(HostStrings.T("log.renewed"));
    });

    private async void OnTrust(object? sender, RoutedEventArgs e) => await Busy(async () =>
    {
        var result = await _trust.TrustAsync(Files.ReadCaPem());
        Log(result.Message);
    });

    private async void OnUntrust(object? sender, RoutedEventArgs e) => await Busy(async () =>
    {
        var result = await _trust.UntrustAsync(Files.ReadCaPem());
        Log(result.Message);
    });

    private async Task ReportHosts(HostsResult result)
    {
        if (result.IsOk)
        {
            Log(HostStrings.T("log.hosts.ok"));
            return;
        }
        Log(HostsAdvice.Explain(result, OperatingSystem.IsWindows()));
        if (result.Line.Length > 0 && GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(result.Line);
            Log(HostStrings.T("log.clipboard"));
        }
    }

    private async void OnHostsAdd(object? sender, RoutedEventArgs e) => await Busy(async () => await ReportHosts(await _hosts.EnsureEntryAsync(Portal, "127.0.0.1")));

    private async void OnHostsRemove(object? sender, RoutedEventArgs e) => await Busy(async () => await ReportHosts(await _hosts.RemoveEntryAsync(Portal)));

    private async Task<(string Address, LanInfo Lan)?> ResolveAddress()
    {
        var lan = HostNetwork.FindLan();
        if (lan is null)
        {
            Log(HostStrings.T("log.nolan"), failure: true);
            return null;
        }
        SaveState();
        var address = await HostForOthers.ResolveAddressAsync(_state, lan, ct => HostNetwork.LookupPublicIpAsync(Http, ct));
        if (address is null)
        {
            Log(_state.Mode == AddressMode.Custom ? HostStrings.T("log.badaddress") : HostStrings.T("log.nolookup"), failure: true);
            return null;
        }
        return (address, lan);
    }

    private async void OnFriendKit(object? sender, RoutedEventArgs e) => await Busy(async () =>
    {
        var files = Files;
        if (!files.Exists)
        {
            Log(HostStrings.T("log.gencert"), failure: true);
            return;
        }
        if (await ResolveAddress() is not var (address, _))
            return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = HostStrings.T("kit.save"),
            SuggestedFileName = FriendKit.FileName,
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType(HostStrings.T("kit.zip")) { Patterns = ["*.zip"] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
            return;
        var template = TemplateEntry();
        var server = new ServerEntry
        {
            Name = _host.Name,
            Address = address,
            Portal = Portal,
            PublicKey = template.PublicKey,
            RegionGroup = template.RegionGroup,
            LoginPort = template.LoginPort,
            RestPort = template.RestPort,
            WorldPort = template.WorldPort,
        };
        FriendKit.WriteToFile(path, new FriendKitInfo(server.Name, server, files.ReadCaPem()));
        Log(HostStrings.T("log.kit", path));
    });

    // ---- actions: page 1 (the original's HostForm) ------------------------------------------------------------------------------

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (_host.Code.Length == 0 || GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;
        try
        {
            await clipboard.SetTextAsync(_host.Code);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            return;
        }
        SetNote(L("host.copied"), SkinPalette.Ok);
    }

    // the folders, certificate and hosts page of the native launcher
    private void OnSettings(object? sender, RoutedEventArgs e)
    {
        if (!_busy)
            ShowWays(true);
    }

    private void OnPick(HostPick pick)
    {
        if (_busy || _host.Traces)
            return;
        _host.Pick = pick;
        _host.Save();
        UpdateUi();
    }

    private async void OnTurnOn(object? sender, RoutedEventArgs e) => await Counted(TurnOnAsync);

    private async void OnTurnOff(object? sender, RoutedEventArgs e) => await Counted(TurnOffAsync);

    // an action whose first await comes before Busy (a question, the DPI check): counted as running from the click on
    private async Task Counted(Func<Task> action)
    {
        _running++;
        try
        {
            await action();
        }
        catch (Exception e)
        {
            Failures.Add(e);
            Log(HostStrings.T("log.failed", e.Message), failure: true);
        }
        finally
        {
            _running--;
        }
    }

    private string Root => SettingsDir;

    private static async Task<bool> ServersRunningAsync()
    {
        try
        {
            return ServerSession.Settings.IsConfigured && await Task.Run(() => ServerSession.Controller.GetSnapshot().AnyRunning);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The realm list is changed in the database, so this install's MySQL must run: with the server stopped it did not, and turning hosting
    /// on or off stopped with "MySQL (realmlist): ERROR 2003 ... Can't connect" (a player, 18 Nov). Started here when it is not running.
    /// </summary>
    private async Task EnsureMySqlAsync()
    {
        try
        {
            if (ServerSession.MySql is not { } mysql)
                return;
            var snapshot = await Task.Run(mysql.GetSnapshot);
            if (snapshot.Running || snapshot.PortTaken)
                return;
            await MySqlStartup.StartAsync(mysql, line => Dispatcher.UIThread.Post(() => Log(line)));
        }
        catch (Exception e) when (e is WowForeverLauncher.Core.Server.ServerException or IOException or InvalidOperationException)
        {
            Log(e.Message, failure: true);
        }
    }

    private HostForOthers NewHostForOthers() => new(_conf, new MysqlCliRealmListEditor(HostForOthers.BnetConf(ServerDir), _conf, MysqlProgram(ServerDir)));

    // the way of the Connection choice; a PC without a server folder of its own can only open the tunnel
    private HostWay PickedWay => HostPicks.Effective(_host.Pick, DirectPossible).ToWay();

    private async Task TurnOnAsync()
    {
        if (_busy)
            return;
        SaveName();
        // zapret, GoodbyeDPI or ByeDPI on this PC break the friends' logins too: said once, hosting goes on
        if (await Task.Run(() => DpiBypass.Detect()) is { Count: > 0 } dpiTools)
            await FriendMessage.Info(this, DpiStrings.HostWarning(string.Join(", ", dpiTools)), FrameTitle);
        if (!_host.Traces)
        {
            _host.SetWay(PickedWay);
            _host.Save();
        }
        switch (_host.Way)
        {
            case HostWay.Tunnel:
                await TurnOnTunnelAsync();
                break;
            case HostWay.Vpn:
                await TurnOnVpnAsync();
                break;
            case HostWay.All:
                await TurnOnAllAsync();
                break;
            default:
                await TurnOnPortsAsync();
                break;
        }
    }

    /// <summary>Not asked again next time: nothing was set up, so the way is picked again.</summary>
    private void ForgetWay()
    {
        if (_host.DirectTraces)
            return;
        _host.SetWay(HostWay.Tunnel);
        _host.Save();
    }

    private sealed record DirectSetup(string Address, LanInfo Lan, string? Firewall);

    // The servers listen on every card and the realm hands out the address; the Windows firewall rule is made there (the original ran HostForOthers.ps1).
    // fixedAddress: the shared network's address, else the address mode of the Address page decides.
    private async Task<DirectSetup> SetUpDirectAsync(string? vpnAddress, string? fixedAddress)
    {
        var lan = HostNetwork.FindLan() ?? throw new IOException(HostStrings.T("log.nolan"));
        SaveState();
        var address = fixedAddress ?? await HostForOthers.ResolveAddressAsync(_state, lan, ct => HostNetwork.LookupPublicIpAsync(Http, ct))
            ?? throw new IOException(_state.Mode == AddressMode.Custom ? HostStrings.T("log.badaddress") : HostStrings.T("log.nolookup"));

        await EnsureMySqlAsync();
        var report = await NewHostForOthers().TurnOnAsync(ServerDir, Portal, address, lan, vpnAddress, _state.RealmId);
        if (!report.IsOk)
            throw new IOException(L("host.err.script", string.Join(" ", report.Problems)));

        string? firewall = null;
        if (OperatingSystem.IsWindows())
        {
            var entry = TemplateEntry();
            var code = await Elevated().RunAsync(["--firewall-allow", string.Join(',', HostForOthers.Ports(entry.LoginPort, entry.RestPort, entry.WorldPort))]);
            if (code != ElevatedCommands.ExitOk)
                firewall = HostStrings.T("log.fw.no");
        }

        _host.Lan = lan.Ip;
        _host.Public = fixedAddress != null ? "" : address;
        _host.AddressSetting = fixedAddress ?? (_state.Mode == AddressMode.Auto ? "auto" : address);
        return new DirectSetup(address, lan, firewall);
    }

    private async Task MapRouterAsync(LanInfo lan)
    {
        // the router is asked only by the automatic way and by port forwarding, never for the tunnel or a shared VPN network
        if (!_host.Way.OpensRouterPorts())
            return;
        var result = await new Upnp().MapAsync(lan.Ip);
        _host.Mapped = [.. result.Mapped];
        _host.External = result.External ?? "";
    }

    // the internet address is a private one (the provider shares one address between many homes), or the router says so
    private bool Cgnat() =>
        (_mode == AddressMode.Auto && NetInfo.IsPrivate(_host.Public)) || (_host.External.Length > 0 && NetInfo.IsPrivate(_host.External));

    private async Task OpenTunnelAsync()
    {
        var installer = new CloudflaredInstaller(Root);
        if (!await Task.Run(installer.IsReady))
        {
            SetStep(L("tunnel.step.download", 0));
            await installer.EnsureAsync(new Progress<int>(percent => SetStep(L("tunnel.step.download", percent))));
        }
        SetStep(L("tunnel.step.open"));
        await TunnelHost.StartAsync(Root);
        await TunnelHost.WaitReadyAsync(Root, TimeSpan.FromSeconds(75), new Progress<string>(SetStep));
    }

    // Cloudflare's web side answers, and its tunnel servers (port 7844, which a network can block while it lets the web through) too
    private async Task CheckTunnelPathAsync(string blockedKey, string edgeKey)
    {
        SetStep(L("tunnel.step.check"));
        if (!await new CloudflaredInstaller(Root).IsReachableAsync())
            throw new IOException(L(blockedKey));
        if (!await CloudflaredEdge.IsReachableAsync())
            throw new IOException(L(edgeKey));
    }

    private void FinishOn(bool restart)
    {
        RestartWanted |= restart;
        SetStep(L("host.done.on"));
        var extra = restart ? L("host.restart") : L("host.start");
        SetNote(_noteText.Length > 0 ? _noteText + "\n" + extra : extra, _noteColor);
    }

    // Every way at once, so the friend's launcher can pick the one that gets through (Join a friend tries them in this order): the home network, the internet
    // address (the router ports through UPnP, or forwarded by hand), a Cloudflare tunnel, and Radmin VPN / ZeroTier when it is on on this PC as the last resort.
    // The tunnel reaches the server at 127.0.0.1, which the realm always answers with 127.0.0.1, so it works next to the other ways. A tunnel that cannot open
    // never stops Turn on.
    private async Task TurnOnAllAsync()
    {
        if (!await Confirm(HostStrings.ForSystem("host.ask.all", "ask.all")))
        {
            ForgetWay();
            return;
        }
        var found = LanAddress.VpnAddresses();
        var (vpnLabel, vpnIp) = found.Count > 0 ? found[0] : TypedVpn.Length > 0 ? ("VPN", TypedVpn) : ("", "");

        await Busy(async () =>
        {
            ClearNote();
            SetStep(HostStrings.ForSystem("host.step.script", "step.conf"));
            var setup = await SetUpDirectAsync(vpnIp.Length > 0 ? vpnIp : null, null);
            _host.VpnIp = vpnIp;
            _host.VpnLabel = vpnLabel;
            SetStep(L("host.step.router"));
            if (_mode != AddressMode.Lan)
                await MapRouterAsync(setup.Lan);
            _host.Save();

            var lines = new List<string>();
            var cgnat = Cgnat();
            var routerOk = !cgnat && _host.Mapped.Count == Upnp.Ports.Count;
            lines.Add(cgnat ? L("host.all.cgnat") : routerOk ? L("host.all.router.ok") : L("host.all.router.manual", _host.Lan));
            lines.Add(vpnIp.Length > 0 ? L("host.all.vpn", vpnLabel) : L("host.all.novpn"));
            try
            {
                if (_host.Tunnel == null)
                {
                    await CheckTunnelPathAsync("host.all.blocked", "host.all.edge");
                    await OpenTunnelAsync();
                }
            }
            // the address line shows the backup when it is on; its failure is worth a line only when it was the only way in from the internet
            catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException or PlatformNotSupportedException or UnauthorizedAccessException)
            {
                if (!routerOk && vpnIp.Length == 0)
                    lines.Add(L("host.all.tunnel.no", ex.Message));
            }
            if (setup.Firewall != null)
                lines.Add(setup.Firewall);
            if (FirewallHint() is { } hint)
                lines.Add(hint);
            _host.Code = MakeCode() ?? "";
            _host.Save();
            if (_host.Code.Length == 0)
                throw new IOException(HostStrings.ForSystem("host.err.nocode", "nocode"));
            SetNote(string.Join(" ", lines), routerOk || vpnIp.Length > 0 ? SkinPalette.Ok : SkinPalette.Warn);
            FinishOn(await ServersRunningAsync());
        }, plainErrors: true);
    }

    // port forwarding only: the router ports through UPnP when the router allows it, else the host forwards them by hand
    private async Task TurnOnPortsAsync()
    {
        if (!await Confirm(HostStrings.ForSystem("host.ask.on", "ask.on")))
            return;
        await Busy(async () =>
        {
            ClearNote();
            SetStep(HostStrings.ForSystem("host.step.script", "step.conf"));
            var setup = await SetUpDirectAsync(null, null);
            SetStep(L("host.step.router"));
            if (_mode != AddressMode.Lan)
                await MapRouterAsync(setup.Lan);
            _host.Code = MakeCode() ?? "";
            _host.Save();
            if (_host.Code.Length == 0)
                throw new IOException(HostStrings.ForSystem("host.err.nocode", "nocode"));

            // what the host still has to do, if anything
            string note;
            var color = SkinPalette.Txt2;
            if (_mode == AddressMode.Lan)
                note = "";
            else if (_host.Mapped.Count == Upnp.Ports.Count)
            {
                var cgnat = _host.External.Length > 0 && NetInfo.IsPrivate(_host.External);
                note = L(cgnat ? "host.cgnat" : "host.router.ok");
                color = cgnat ? SkinPalette.Bad : SkinPalette.Ok;
            }
            else
            {
                note = L("host.router.manual", _host.Lan);
                color = SkinPalette.Warn;
            }
            if (_mode == AddressMode.Auto && NetInfo.IsPrivate(_host.Public))
            {
                note = L("host.cgnat");
                color = SkinPalette.Bad;
            }
            if (setup.Firewall != null)
                note = (note.Length > 0 ? note + " " : "") + setup.Firewall;
            if (FirewallHint() is { } hint)
                note = (note.Length > 0 ? note + " " : "") + hint;
            SetNote(note, color);
            FinishOn(await ServersRunningAsync());
        }, plainErrors: true);
    }

    private static string? FirewallHint() => OperatingSystem.IsWindows() ? null : HostStrings.T("fw.hint");

    // a shared network (Radmin VPN, ZeroTier, Tailscale, Hamachi): the server listens on all cards and the realm hands out this PC's address in that network; the
    // code holds that address. Nothing in the router, no Cloudflare: the friends' game talks straight to this PC through the network program both have on.
    private async Task TurnOnVpnAsync()
    {
        var vpn = LanAddress.VpnAddresses();
        if (vpn.Count == 0 && TypedVpn.Length > 0)
            vpn = [("VPN", TypedVpn)];
        if (vpn.Count == 0)
        {
            await FriendMessage.Info(this, L("host.vpn.none"), FrameTitle);
            ForgetWay();   // asks again next time
            return;
        }
        var (label, ip) = vpn[0];
        if (!await Confirm(HostStrings.ForSystem("host.vpn.ask", "vpn.ask", label, ip)))
        {
            ForgetWay();
            return;
        }
        await Busy(async () =>
        {
            ClearNote();
            if (_host.Tunnel != null)
            {
                SetStep(L("tunnel.step.close"));
                await TunnelHost.StopAsync(Root);
            }
            SetStep(HostStrings.ForSystem("host.step.script", "step.conf"));
            var setup = await SetUpDirectAsync(null, ip);
            // router ports left open by an earlier way are closed: a shared VPN network needs none
            if (_host.Mapped.Count > 0)
            {
                SetStep(L("host.step.router"));
                await new Upnp().UnmapAsync(_host.Lan.Length > 0 ? _host.Lan : null, _host.Mapped);
            }
            _host.Mapped = [];
            _host.External = "";
            _host.Code = MakeCode() ?? "";
            _host.Save();
            if (_host.Code.Length == 0)
                throw new IOException(HostStrings.ForSystem("host.err.nocode", "nocode"));
            SetNote(L("host.vpn.ok", label) + (setup.Firewall != null ? " " + setup.Firewall : ""), SkinPalette.Ok);
            FinishOn(await ServersRunningAsync());
        }, plainErrors: true);
    }

    private async Task TurnOnTunnelAsync()
    {
        if (!await Confirm(L("tunnel.ask.on")))
            return;
        await Busy(async () =>
        {
            ClearNote();
            var restart = false;
            if (_host.DirectTraces)
            {
                // a direct way left on from before: the server must hand out 127.0.0.1 again for the tunnel, and the router ports it opened (UPnP) are closed
                SetStep(HostStrings.ForSystem("host.step.script", "step.conf"));
                await UndoDirectAsync();
                restart = await ServersRunningAsync();
            }
            await CheckTunnelPathAsync("tunnel.err.blocked", "tunnel.err.edge");   // pick another way under Connection
            await OpenTunnelAsync();
            _host.Code = MakeCode() ?? "";
            _host.Save();
            if (_host.Code.Length == 0)
                throw new IOException(HostStrings.ForSystem("host.err.nocode", "nocode"));
            SetNote(L("tunnel.ok"), SkinPalette.Ok);
            FinishOn(restart);
        }, plainErrors: true);
    }

    // the servers hand out 127.0.0.1 again, the firewall rule and the router ports go; throws with what failed
    private async Task UndoDirectAsync()
    {
        var problems = new List<string>();
        if (DirectPossible)
        {
            await EnsureMySqlAsync();
            problems.AddRange((await NewHostForOthers().TurnOffAsync(ServerDir, _state.RealmId)).Problems);
        }
        if (OperatingSystem.IsWindows())
            await Elevated().RunAsync(["--firewall-remove"]);
        if (_host.Mapped.Count > 0)
        {
            SetStep(L("host.step.router"));
            await new Upnp().UnmapAsync(_host.Lan.Length > 0 ? _host.Lan : null, _host.Mapped);
        }
        _host.Mapped = [];
        _host.Public = _host.External = _host.VpnIp = _host.VpnLabel = "";
        _host.AddressSetting = null;
        _host.Save();
        if (problems.Count > 0)
            throw new IOException(L("host.err.script", string.Join(" ", problems)));
    }

    private async Task TurnOffAsync()
    {
        if (_busy)
            return;
        ClearNote();
        if (!_host.DirectTraces)
        {
            await Busy(async () =>
            {
                SetStep(L("tunnel.step.close"));
                await TunnelHost.StopAsync(Root);
                _host.Code = "";
                _host.Save();
                SetStep("");
                SetNote(L("tunnel.done.off"), SkinPalette.Ok);
            }, plainErrors: true);
            return;
        }
        await Busy(async () =>
        {
            if (_host.Tunnel != null)
                await TunnelHost.StopAsync(Root);
            SetStep(HostStrings.ForSystem("host.step.script", "step.conf"));
            _host.Code = "";
            // every step runs even when one fails; what failed is shown, and Turn off stays there to try again
            await UndoDirectAsync();
            SetStep("");
            SetNote(L("host.done.off"), SkinPalette.Ok);
            if (await ServersRunningAsync())
            {
                RestartWanted = true;
                SetNote(_noteText + "\n" + L("host.restart"), _noteColor);
            }
        }, plainErrors: true);
    }

    // ---- hosting already on ---------------------------------------------------------------------------------------------------

    // look the internet address up again (it can change from day to day), and say when the code changed; the tunnel's name may have changed too
    private async Task RefreshOnOpenAsync()
    {
        if (!_host.Direct)
        {
            CheckTunnel();
            return;
        }
        if (_host.AddressSetting != "auto")
            return;
        await Busy(async () =>
        {
            SetStep(L("host.step.address"));
            var pub = await HostNetwork.LookupPublicIpAsync(Http);
            if (pub != null && pub != _host.Public)
            {
                _host.Public = pub;
                if (MakeCode() is { } code && code != _host.Code)
                {
                    _host.Code = code;
                    SetNote(L("host.newaddress"), SkinPalette.Warn);
                }
                _host.Save();
                // the realm list hands out the new address too
                var report = await NewHostForOthers().SyncAsync(_state, ct => HostNetwork.LookupPublicIpAsync(Http, ct), HostNetwork.FindLan());
                foreach (var problem in report.Problems)
                    Log(problem, failure: true);
            }
            SetStep("");
        }, plainErrors: true);
    }

    // the tunnel helper restarted cloudflared (a new name) or ended: the code follows it
    private void CheckTunnel()
    {
        if (_busy || _host.Code.Length == 0)
            return;
        if (_host.Auto)
        {
            // all ways: the tunnel is only one of them, so a new tunnel name (or no tunnel any more) just changes the code
            var all = _host.DirectOn ? MakeCode() : null;
            if (all != null && all != _host.Code)
            {
                _host.Code = all;
                _host.Save();
                SetNote(L("tunnel.newcode"), SkinPalette.Warn);
            }
            return;
        }
        if (_host.Direct)
            return;
        var code = MakeCode();
        if (code == null)
        {
            if (_host.Tunnel == null)
            {
                _host.Code = "";
                _host.Save();
                Log(L("tunnel.err.ended"), failure: true);
            }
            return;
        }
        if (code != _host.Code)
        {
            _host.Code = code;
            _host.Save();
            SetNote(L("tunnel.newcode"), SkinPalette.Warn);
        }
    }
}
