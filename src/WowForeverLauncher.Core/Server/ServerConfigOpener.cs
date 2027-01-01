using System.Diagnostics;

namespace WowForeverLauncher.Core.Server;

/// <summary>Opens a conf file in the user's editor: xdg-open on Linux, <c>open -t</c> (the default text editor) on macOS, Notepad on Windows.</summary>
public static class ServerConfigOpener
{
    public static void Open(string path)
    {
        if (!File.Exists(path))
            throw new ServerException($"{path} does not exist.");
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("notepad.exe") { UseShellExecute = false }
            : OperatingSystem.IsMacOS()
                ? new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false, ArgumentList = { "-t" } }
                : new ProcessStartInfo("xdg-open") { UseShellExecute = false };
        start.ArgumentList.Add(path);
        try
        {
            Process.Start(start)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new ServerException($"Could not open {path}: {e.Message}");
        }
    }
}
