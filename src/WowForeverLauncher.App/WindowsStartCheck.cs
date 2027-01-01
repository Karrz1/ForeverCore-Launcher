using System.Globalization;
using System.Runtime.InteropServices;

namespace WowForeverLauncher.App;

/// <summary>
/// Windows only, before anything is drawn. The launcher's drawing library (Skia) needs Windows' fontsub.dll, and the GPU drawing (ANGLE) needs
/// dxgi.dll. Some "lite" Windows builds delete such files. Windows then stopped the launcher with a box that only said "Unknown Hard Error"
/// (issue #15, Windows 10 21H1 without Defender), and nothing was written down. Now:
/// <list type="bullet">
/// <item>Windows shows no box of its own for a missing file (SetErrorMode); a missing GPU part then just means software drawing.</item>
/// <item>the files are looked for first; the ones that are missing are written to launcher.log, and a missing file the launcher cannot do
/// without is named in a box that says how to get it back.</item>
/// </list>
/// </summary>
internal static class WindowsStartCheck
{
    private const uint SemFailCriticalErrors = 0x0001, SemNoOpenFileErrorBox = 0x8000;
    private const uint LoadLibrarySearchSystem32 = 0x0800, LoadLibraryAsDatafile = 0x0002;

    /// <summary>System files the launcher cannot start without (Skia imports fontsub.dll directly).</summary>
    internal static readonly string[] Needed = ["fontsub.dll"];

    /// <summary>System files for GPU drawing; without them the launcher draws in software.</summary>
    internal static readonly string[] Optional = ["dxgi.dll", "d3d11.dll", "d3dcompiler_47.dll", "dcomp.dll"];

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string name, nint file, uint flags);

    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(nint module);

    /// <summary>
    /// Returns false when a needed file is missing: the box has been shown and the launcher should end. <paramref name="report"/> is the
    /// line for launcher.log ("" when every file is there).
    /// </summary>
    public static bool Run(Func<string, string?> find, Action<string, string> showBox, out string report)
    {
        var missingNeeded = Needed.Where(n => find(n) is null).ToList();
        var missingOptional = Optional.Where(n => find(n) is null).ToList();
        report = missingNeeded.Count + missingOptional.Count == 0
            ? ""
            : $"Windows files missing: {string.Join(", ", missingNeeded.Concat(missingOptional))}"
              + (missingOptional.Count > 0 ? " (GPU drawing off, software drawing is used)" : "");
        if (missingNeeded.Count == 0)
            return true;
        showBox(Message(missingNeeded, CultureInfo.CurrentUICulture), "WoW Forever Launcher");
        return false;
    }

    /// <summary>The real check: Windows' own system folder, without running the file (loaded as data only).</summary>
    public static bool Run(Action<string, string> showBox, out string report)
    {
        try
        {
            SetErrorMode(SemFailCriticalErrors | SemNoOpenFileErrorBox);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
        }
        return Run(FindInSystem, showBox, out report);
    }

    private static string? FindInSystem(string name)
    {
        try
        {
            var module = LoadLibraryExW(name, 0, LoadLibrarySearchSystem32 | LoadLibraryAsDatafile);
            if (module == 0)
                return null;
            FreeLibrary(module);
            return name;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return name;   // cannot check: carry on as before
        }
    }

    internal static string Message(IReadOnlyList<string> missing, CultureInfo culture)
    {
        var files = string.Join(", ", missing);
        return culture.TwoLetterISOLanguageName == "ru"
            ? $"Лаунчер WoW Forever не может запуститься: в этой Windows нет системного файла {files} (C:\\Windows\\System32). "
              + "Его удаляют некоторые \"облегчённые\" сборки Windows.\n\n"
              + "Как вернуть: запусти командную строку от имени администратора и выполни  DISM /Online /Cleanup-Image /RestoreHealth  , "
              + "потом  sfc /scannow  , и перезагрузи компьютер.\n\n"
              + "Сервером можно управлять и без лаунчера: WoW-Forever-Bots.cmd в главной папке."
            : $"The WoW Forever launcher cannot start: this Windows is missing the system file {files} (C:\\Windows\\System32). "
              + "Some \"lite\" Windows builds delete it.\n\n"
              + "To get it back: open a command prompt as administrator, run  DISM /Online /Cleanup-Image /RestoreHealth  , "
              + "then  sfc /scannow  , and restart the PC.\n\n"
              + "The server can be run without the launcher: WoW-Forever-Bots.cmd in the main folder.";
    }
}
