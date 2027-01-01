using Avalonia.Controls;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.App.Bots;

/// <summary>What the player picked in <see cref="AiServiceWindow"/>. <see cref="AiServicePick.KeyChanged"/> is for the caller to set.</summary>
/// <param name="Key">The key typed for the player's own AI service (empty when it has none).</param>
internal sealed record AiServicePicked(AiServicePick Pick, string Key);

/// <summary>
/// Who answers for the bots: this PC (Ollama), another PC with Ollama (its address; the tab's tiers and Model list as here, the models
/// downloaded onto it), the player's own AI service (any OpenAI-style address, its model, its key if it has one) or the player's own
/// program on the bridge. It only picks: the tab's Turn on button checks the service and saves it.
/// </summary>
internal sealed class AiServiceWindow : SettingsFriendWindow
{
    private readonly BotPaths _paths;
    private readonly double _allGb;
    private readonly List<FButton> _picks = [];
    private readonly List<FitText> _notes = [];
    private readonly FitText _urlLabel, _modelLabel, _keyLabel, _note, _errorText;
    private readonly TextBox _urlBox, _remoteBox, _modelBox, _keyBox;
    private readonly FCheck _all;
    private readonly FButton _okButton, _cancelButton;
    private string _service, _url, _model, _key, _remote;
    private bool _pullAll;
    private string _error = "";
    private bool _picked;

    private AiServiceWindow(BotPaths paths, AiServicePick pick, string key, double allGb)
    {
        _paths = paths;
        _allGb = allGb;
        (_service, _url, _model, _key, _remote, _pullAll) = (pick.Service, pick.ApiUrl, pick.ApiModel, key, pick.RemoteUrl, pick.PullAll);

        for (var i = 0; i < AiService.All.Count; i++)
        {
            var service = AiService.All[i];
            var button = Button("", 44, 196 + i * 38, 200, 32);
            button.Click += (_, _) =>
            {
                _service = service;
                _error = "";
                Look();
            };
            _picks.Add(button);
            _notes.Add(Label(256, 196 + i * 38, 380, 32, 8.5, SkinPalette.Txt, centerVertically: true));
        }

        _urlLabel = Label(44, 352, 100, 24, 9, SkinPalette.Txt, centerVertically: true);
        _modelLabel = Label(44, 380, 100, 24, 9, SkinPalette.Txt, centerVertically: true);
        _keyLabel = Label(44, 408, 100, 24, 9, SkinPalette.Txt, centerVertically: true);
        _urlBox = Box(152, 352, 484, 24, 10);
        _urlBox.MaxLength = 300;
        _urlBox.Text = _url;
        _remoteBox = Box(152, 352, 484, 24, 10);
        _remoteBox.MaxLength = 200;
        _remoteBox.Text = _remote;
        _modelBox = Box(152, 380, 484, 24, 10);
        _modelBox.MaxLength = 120;
        _modelBox.Text = _model;
        _keyBox = Box(152, 408, 484, 24, 10);
        _keyBox.MaxLength = 400;
        _keyBox.Text = _key;
        _keyBox.PasswordChar = '\u2022';
        _all = Place(new FCheck { IsChecked = _pullAll }, 152, 380, 484, 24);
        _note = Label(44, 434, 592, 22, 8.5, SkinPalette.Txt2);
        _errorText = Label(178, 460, 334, 38, 8.5, SkinPalette.Bad);

        _okButton = Button("", 44, 458, 124, 40);
        _cancelButton = Button("", 520, 458, 116, 40);
        _okButton.Click += (_, _) => Done();
        _cancelButton.Click += (_, _) => Close();

        ApplyTexts();
        Look();
    }

    /// <summary>Opens the window. Null when the player cancelled.</summary>
    /// <param name="allGb">The tier models' size together, for "also download all four tier models there".</param>
    public static async Task<AiServicePicked?> Open(Window owner, BotPaths paths, AiServicePick pick, string key, double allGb)
    {
        var window = new AiServiceWindow(paths, pick, key, allGb);
        await window.ShowDialog(owner);
        return window._picked
            ? new AiServicePicked(new AiServicePick(window._service, window._url, window._model, false, window._remote, window._pullAll), window._key)
            : null;
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        ApplyTexts();
        Look();
    }

    private void ApplyTexts()
    {
        SetTitle(BotStrings.T("ai.service.title"));
        for (var i = 0; i < _picks.Count; i++)
        {
            _picks[i].Text = BotStrings.T("ai.service." + AiService.All[i]);
            _notes[i].Text = BotStrings.T("ai.service." + AiService.All[i] + ".note");
        }
        _urlLabel.Text = BotStrings.T("ai.service.url");
        _modelLabel.Text = BotStrings.T("ai.service.model");
        _keyLabel.Text = BotStrings.T("ai.service.key");
        _all.Text = BotStrings.T("ai.service.all", _allGb.ToString("0"));
        _okButton.Text = BotStrings.T("ai.service.ok");
        _cancelButton.Text = BotStrings.T("ai.service.cancel");
    }

    private void Look()
    {
        for (var i = 0; i < _picks.Count; i++)
            _picks[i].IsSelected = AiService.All[i] == _service;
        var api = _service == AiService.Api;
        var remote = _service == AiService.Remote;
        _urlBox.IsVisible = !remote;
        _urlBox.IsEnabled = api;
        _remoteBox.IsVisible = remote;
        _modelBox.IsVisible = !remote;
        _modelBox.IsEnabled = api;
        _keyBox.IsVisible = !remote;
        _keyBox.IsEnabled = api;
        _all.IsVisible = remote;
        _urlLabel.Color = _modelLabel.Color = _keyLabel.Color = api || remote ? SkinPalette.Txt : SkinPalette.Txt2;
        _modelLabel.IsVisible = _keyLabel.IsVisible = !remote;
        _note.Text = api ? BotStrings.T("ai.service.keynote", _paths.ApiFile)
            : remote ? BotStrings.T("ai.service.remotenote")
            : _service == AiService.Program ? BotStrings.T("ai.service.prognote", _paths.BridgeDir, _paths.ToolsDir)
            : "";
        Canvas.SetTop(_note, remote ? 410 : 434);
        _errorText.Text = _error.Length > 0 ? BotStrings.T(_error) : "";
    }

    private void Done()
    {
        string url = (_urlBox.Text ?? "").Trim(), model = (_modelBox.Text ?? "").Trim(), key = (_keyBox.Text ?? "").Trim();
        var remote = AiService.NormalizeRemote(_remoteBox.Text);
        if (_service == AiService.Api)
        {
            _error = !AiService.ValidUrl(url) ? "ai.err.service.url"
                : !AiService.ValidApiModel(model) ? "ai.err.service.model"
                : !AiService.ValidKey(key) ? "ai.err.service.key"
                : "";
            if (_error.Length > 0)
            {
                Look();
                return;
            }
        }
        if (_service == AiService.Remote && remote.Length == 0)
        {
            _error = "ai.err.remote.addr";
            Look();
            return;
        }
        // another pick keeps what was typed for the other services, when it is usable, for a later switch back
        if (AiService.ValidUrl(url))
            _url = url;
        if (AiService.ValidApiModel(model))
            _model = model;
        if (AiService.ValidKey(key))
            _key = key;
        if (remote.Length > 0)
            _remote = remote;
        _pullAll = _service == AiService.Remote && _all.IsChecked;
        _picked = true;
        Close();
    }
}
