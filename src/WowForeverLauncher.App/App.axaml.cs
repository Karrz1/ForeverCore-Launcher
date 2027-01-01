using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.App.Main;

namespace WowForeverLauncher.App;

public sealed class App : Application
{
    private static readonly Color OldWindowColor = Color.Parse("#141622");

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (OperatingSystem.IsMacOS())
            AdaptToMacOS();
        Control.LoadedEvent.AddClassHandler<Window>((window, _) => AdoptSkin(window));
    }

    /// <summary>
    /// macOS puts an application menu on the screen: left alone it shows "About Avalonia" (a dialog about the toolkit), so it gets an empty
    /// menu of our own (Avalonia still adds Hide and Quit) and the app's name. The Fluent controls take the Mac font stack of <see cref="SkinFonts"/>.
    /// </summary>
    private void AdaptToMacOS()
    {
        Name = "WoW Forever Launcher";
        NativeMenu.SetMenu(this, new NativeMenu());
        Resources["ContentControlThemeFontFamily"] = SkinFonts.Ui;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The launcher ends when its main window closes. With the default (the last window) a window left open without an owner, or an
            // owned one that was hidden (Hide takes it off its owner), kept the process running with nothing on screen. Hiding the main
            // window to the tray while the game runs is not a close, so it keeps running then.
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The secondary windows written before the skin hard-code the old dark-blue background. Until each is rebuilt on <see cref="ForeverWindow"/>
    /// they get the original's dark brown, so their (already restyled) controls do not sit on a foreign colour.
    /// </summary>
    private static void AdoptSkin(Window window)
    {
        if (window is not ForeverWindow && window.Background is ISolidColorBrush brush && brush.Color == OldWindowColor)
            window.Background = SkinPalette.Brush(SkinPalette.Fallback);
    }
}
