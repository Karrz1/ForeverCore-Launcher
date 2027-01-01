using Avalonia.Controls;
using Avalonia.Media;
using WowForeverLauncher.App.Bots;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Setup;

namespace WowForeverLauncher.App.Settings;

/// <summary>
/// "How to start the game": the launch command, its environment and the game process name. These settings are not in the original launcher
/// (it starts a Windows program directly); they sit in a dialog of their own because the Settings tab's body has no room for three text
/// boxes. The preset list only fills the command and environment boxes; the player can edit both.
/// </summary>
public sealed class StartGameWindow : SettingsFriendWindow
{
    private readonly ComboBox _preset = new();
    private readonly IReadOnlyList<RunnerPreset> _presets = RunnerPreset.All();
    private readonly TextBox _command, _environment, _process;
    private readonly FitText _status;
    private readonly FitText _advice;
    private readonly LauncherSettings _settings;
    private bool _saved;

    private StartGameWindow(LauncherSettings settings)
    {
        _settings = settings;
        SetTitle(RaidStrings.T("launch.title"));

        Label(44, 196, 592, 32, 9, SkinPalette.Txt2, RaidStrings.T("launch.intro"));

        Label(44, 232, 592, 16, 9, SkinPalette.Txt2, RaidStrings.T("launch.preset"));
        _preset.ItemsSource = _presets.Select(p => p.Name == RunnerPreset.Custom ? RaidStrings.T("launch.custom")
            : p.Command.Length == 0 ? RaidStrings.T("launch.native") : p.Name).ToList();
        // reopening shows the preset whose command and environment match the saved ones (macOS: no command = the native client), else Custom
        var saved = _presets.FirstOrDefault(p => p.Name != RunnerPreset.Custom && p.Command == settings.LaunchCommand.Trim()
            && settings.LaunchEnvironment.Count == p.Environment.Count
            && p.Environment.All(pair => settings.LaunchEnvironment.TryGetValue(pair.Key, out var value) && value == pair.Value));
        _preset.SelectedIndex = saved is null ? _presets.Count - 1 : _presets.ToList().IndexOf(saved);
        _preset.FontSize = SkinFonts.Px(9);
        _preset.Padding = new Avalonia.Thickness(6, 0, 0, 0);
        Place(_preset, 44, 250, 592, 24);
        _preset.SelectionChanged += (_, _) => OnPreset();

        Label(44, 280, 592, 16, 9, SkinPalette.Txt2, BotStrings.T("start.command"));
        _command = Box(44, 298, 592, 24, 9);
        _command.FontFamily = SkinFonts.Mono;
        _command.Text = settings.LaunchCommand;

        Label(44, 328, 592, 16, 9, SkinPalette.Txt2, BotStrings.T("start.env"));
        _environment = Box(44, 346, 592, 56, 9);
        _environment.FontFamily = SkinFonts.Mono;
        _environment.AcceptsReturn = true;
        _environment.TextWrapping = TextWrapping.NoWrap;
        _environment.VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top;
        _environment.Padding = new Avalonia.Thickness(4, 3);
        _environment.Text = RunnerPreset.FormatEnvironment(settings.LaunchEnvironment);

        Label(44, 408, 292, 16, 9, SkinPalette.Txt2, BotStrings.T("start.process"));
        _process = Box(44, 426, 292, 24, 9);
        _process.Text = settings.GameProcessName;

        _status = Label(348, 408, 288, 20, 9, SkinPalette.Txt);
        _advice = Label(348, 428, 288, 26, 8.5, SkinPalette.Txt2);

        var check = Button(BotStrings.T("start.check"), 44, 458, 150, 40);
        var save = Button(BotStrings.T("start.save"), 448, 458, 88, 40);
        var cancel = Button(BotStrings.T("start.cancel"), 548, 458, 88, 40);
        check.Click += (_, _) => Check();
        save.Click += (_, _) => Save();
        cancel.Click += (_, _) => Close();
    }

    /// <summary>Opens the dialog. True when the player saved: the settings object holds the new values and the caller should write the file.</summary>
    public static async Task<bool> Open(Window owner, LauncherSettings settings)
    {
        var window = new StartGameWindow(settings);
        await window.ShowDialog(owner);
        return window._saved;
    }

    private void OnPreset()
    {
        if (_preset.SelectedIndex < 0 || _presets[_preset.SelectedIndex] is not { } preset || preset.Name == RunnerPreset.Custom)
            return;
        _command.Text = preset.Command;
        _environment.Text = RunnerPreset.FormatEnvironment(preset.Environment);
    }

    /// <summary>A dry run: the quotes close, the placeholders are known and the program exists. It never starts anything.</summary>
    private void Check()
    {
        var engine = new SetupEngine(SetupServices.CreateDefault(_settings));
        var result = engine.CheckCommand(_command.Text?.Trim() ?? "", RunnerPreset.ParseEnvironment(_environment.Text ?? ""));
        _status.Text = result.Message;
        _status.Color = result.Status switch
        {
            SetupStatus.Ok => SkinPalette.Ok,
            SetupStatus.Warning => SkinPalette.Warn,
            _ => SkinPalette.Bad,
        };
        _advice.Text = result.Advice ?? "";
    }

    private void Save()
    {
        _settings.LaunchCommand = _command.Text?.Trim() ?? "";
        _settings.LaunchEnvironment = RunnerPreset.ParseEnvironment(_environment.Text ?? "");
        _settings.GameProcessName = _process.Text?.Trim() ?? "";
        _saved = true;
        Close();
    }
}
