using WowForeverLauncher.App.Main;
using WowForeverLauncher.App.Tabs;
using Avalonia;

namespace WowForeverLauncher.App;

internal static class Program
{
    public static bool AutoPlay { get; private set; }

    /// <summary>Open the setup wizard at start (<c>--setup</c>), as the original's second copy did.</summary>
    public static bool OpenSetup { get; private set; }

    /// <summary>Windows: draw in software instead of on the GPU (<see cref="SafeRender"/>).</summary>
    public static bool SoftwareRender { get; private set; }

    /// <summary>Folder of launcher.log, where <see cref="SafeRender"/> keeps its files.</summary>
    public static string LogFolder => Path.GetDirectoryName(LogFile)!;

    /// <summary>Tab to open at start (<c>--tab news|notes|server|settings|ai</c>); handy for screenshots.</summary>
    public static TabId? StartTab { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // an error that ends the launcher outside the try below (before it, another thread, a finalizer) is written down and shown too
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(e.ExceptionObject as Exception ?? new Exception($"{e.ExceptionObject}"));
        if (OperatingSystem.IsWindows())
            DropDeadStdHandles();
        if (OperatingSystem.IsMacOS())
            ConfigureMacOS();
        if (OperatingSystem.IsLinux())
            WowForeverLauncher.Core.Certificates.CertificateTrustFactory.LinuxLayerProviders =
                () => WowForeverLauncher.Trust.WinePrefix.WinePrefixTrusts.ForLinux(WowForeverLauncher.Core.Settings.LauncherSettings.Load().LaunchEnvironment);
        if (WowForeverLauncher.Core.Hosting.ElevatedCommands.TryRun(args, out var elevatedExit))
            return elevatedExit;
        // the steps that need administrator rights write to launcher.log, and the UAC prompt belongs to the launcher window in front
        WowForeverLauncher.Core.Hosting.ElevationDiagnostics.Log = WriteLog;
        WowForeverLauncher.Core.Hosting.WindowsElevatedRunner.OwnerWindow = ActiveWindowHandle;
        if (args.Contains(WowForeverLauncher.Core.Tunnel.TunnelHost.CommandLineFlag))
            return WowForeverLauncher.Core.Tunnel.TunnelHost.RunHelper();
        // a launcher program that was just updated deletes what the update left of the old one (SelfUpdate)
        if (WowForeverLauncher.Core.Update.SelfUpdate.CurrentProgramPath() is { } program)
            WowForeverLauncher.Core.Update.SelfUpdate.DeleteLeftovers(program);
        WriteLog($"Start: launcher {typeof(Program).Assembly.GetName().Version} ({Environment.ProcessPath}, {(Environment.ProcessPath is { } exe && File.Exists(exe) ? File.GetLastWriteTime(exe).ToString("yyyy-MM-dd HH:mm") : "?")}, sha256 {WowForeverLauncher.Core.Update.SelfUpdate.ShortHash(Environment.ProcessPath)}) on {Environment.OSVersion.VersionString} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})");
        // Windows files a "lite" Windows build may have deleted: named in a box of ours instead of Windows' "Unknown Hard Error" (issue #15)
        if (OperatingSystem.IsWindows())
        {
            var ok = WindowsStartCheck.Run((text, caption) => ShowBox(text, caption), out var missing);
            if (missing.Length > 0)
                WriteLog(missing);
            if (!ok)
                return 1;
        }
        AutoPlay = args.Contains("--play");
        OpenSetup = args.Contains("--setup");
        var tabIndex = Array.IndexOf(args, "--tab");
        if (tabIndex >= 0 && tabIndex + 1 < args.Length && Enum.TryParse<TabId>(args[tabIndex + 1], true, out var tab))
            StartTab = tab;
        if (OperatingSystem.IsWindows())
        {
            var render = SafeRender.Decide(LogFolder, args);
            SoftwareRender = render.Software;
            if (render.Log.Length > 0)
                WriteLog(render.Log);
            SafeRender.Starting(LogFolder);
        }
        try
        {
            var exit = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            if (OperatingSystem.IsWindows())
                SafeRender.Started(LogFolder);   // ended normally (also a start that closed again at once): not a GPU problem
            return exit;
        }
        catch (Exception e)
        {
            // the original showed the message of an unhandled error in a box and exited with 1
            ReportCrash(e);
            return 1;
        }
    }

    /// <summary>
    /// An app opened from Finder has only /usr/bin:/bin:/usr/sbin:/sbin, so Homebrew's Wine would not be found by name: the tool folders are
    /// added to this process's PATH. The certificate is also trusted in the Wine prefix the launch environment names (Core cannot reference
    /// that project), next to the keychain.
    /// </summary>
    private static void ConfigureMacOS()
    {
        WowForeverLauncher.Core.Setup.MacToolPath.ApplyToProcess();
        WowForeverLauncher.Core.Certificates.CertificateTrustFactory.MacLayerProviders =
            () => WowForeverLauncher.Trust.WinePrefix.WinePrefixTrusts.ForMac(WowForeverLauncher.Core.Settings.LauncherSettings.Load().LaunchEnvironment);
    }

    /// <summary>
    /// The native handle of the launcher window that is active (else the first open one), 0 when there is none. Read through the UI thread,
    /// which owns the windows.
    /// </summary>
    private static nint ActiveWindowHandle()
    {
        static nint Read()
        {
            if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                return 0;
            var window = desktop.Windows.FirstOrDefault(w => w.IsActive) ?? desktop.Windows.FirstOrDefault(w => w.IsVisible);
            return window?.TryGetPlatformHandle()?.Handle ?? 0;
        }
        try
        {
            return Avalonia.Threading.Dispatcher.UIThread.CheckAccess() ? Read() : Avalonia.Threading.Dispatcher.UIThread.Invoke(Read);
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    private static int _crashShown;

    /// <summary>
    /// An error that stops the launcher at start: written to launcher.log and, on Windows, shown in a box. The program has no console there,
    /// so until now such a launcher closed without a word (issue #15: "does not respond at all").
    /// </summary>
    private static void ReportCrash(Exception e)
    {
        Console.Error.WriteLine($"WoW Forever Bots: {e.Message}");
        WriteLog($"Crash: {e}");
        if (!OperatingSystem.IsWindows() || Interlocked.Exchange(ref _crashShown, 1) == 1)
            return;
        ShowBox($"The WoW Forever launcher could not start.\n\n{e.GetType().Name}: {e.Message}\n\nThe details are in {LogFile}. "
            + "Please post that file (or run Bug-Report.cmd in the main folder and post the zip) on our GitHub or Discord.", "WoW Forever Launcher");
    }

    private static void ShowBox(string text, string caption)
    {
        try
        {
            MessageBoxW(0, text, caption, 0x10 /* MB_ICONERROR */);
        }
        catch (Exception box) when (box is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    /// <summary>
    /// A launcher opened by another program (the update script's hidden PowerShell, some tools and shortcuts) can be handed standard
    /// input/output handles that are no longer valid. .NET passes them on to every program the launcher starts, and Windows then refuses
    /// each start with "The handle is invalid": the game, the package update, MySQL and the AI bridge, which also closed the launcher
    /// (16-18 Nov). A handle that is not valid is dropped here, once, so the programs start without one, as from a double-click.
    /// </summary>
    private static void DropDeadStdHandles()
    {
        try
        {
            foreach (var which in new[] { -10, -11, -12 })   // STD_INPUT_HANDLE, STD_OUTPUT_HANDLE, STD_ERROR_HANDLE
            {
                var handle = GetStdHandle(which);
                if (handle == 0 || handle == -1)
                    continue;
                if (!GetHandleInformation(handle, out _))
                {
                    SetStdHandle(which, 0);
                    WriteLog($"Standard handle {which} was not valid and is not passed on.");
                }
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int which);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool SetStdHandle(int which, nint handle);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetHandleInformation(nint handle, out uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);

    private static readonly string LogFile = Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } c ? c : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"),
        "forever-launcher", "launcher.log");

    private static void WriteLog(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
            File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\n");
        }
        catch (Exception log) when (log is IOException or UnauthorizedAccessException)
        {
        }
    }

    // The X11 window class is the binary's name; pinned so the menu entries' StartupWMClass keeps matching if the file is renamed.
    // Software drawing on Windows (SafeRender): Skia draws into a plain window surface, without Direct3D, DirectComposition or WinUI.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().With(new X11PlatformOptions { WmClass = "WowForeverLauncher" });
        if (SoftwareRender)
            builder = builder.With(new Win32PlatformOptions
            {
                RenderingMode = [Win32RenderingMode.Software],
                CompositionMode = [Win32CompositionMode.RedirectionSurface],
            });
        return builder.LogToTrace();
    }
}
