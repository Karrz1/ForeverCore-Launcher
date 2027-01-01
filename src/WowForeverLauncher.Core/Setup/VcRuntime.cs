using System.Diagnostics;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Setup;

public enum VcRuntimeState { Ok, Missing, Old }

/// <param name="Detail">Missing: the first file that is not there. Old: the version this PC has ("14.36.32532").</param>
public sealed record VcRuntimeReport(VcRuntimeState State, string Detail);

/// <summary>
/// The Microsoft Visual C++ runtime (x64) that MySQL, the map tools and the servers need, looked at by the launcher itself: a PC without it
/// cannot start MySQL at all, and with one from before 2024 (older than 14.40) the map tools and the server can crash with 0xC0000005 (player reports of
/// 18 and 21 Dec 2026: the game data step stopped at "Extracting GameObject models..."). The same rule as Get-VcRuntimeState in
/// repack\mysql-helpers.ps1, which also has the fix (<c>Update-VcRuntime</c>: Microsoft's own installer, signature checked).
/// </summary>
public static class VcRuntime
{
    public const string DownloadUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe";
    public static readonly Version Minimum = new(14, 40);
    private static readonly string[] Files = ["vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "msvcp140_atomic_wait.dll"];

    /// <summary>
    /// What this PC has for the package at <paramref name="root"/>; null when it cannot be told or this is not Windows. The programs take the files
    /// from their own folder first (a copy the player put into server\), then from Windows. A version that cannot be read is not held against the PC.
    /// </summary>
    public static VcRuntimeReport? Check(string root) => OperatingSystem.IsWindows()
        ? Check(root, Environment.GetFolderPath(Environment.SpecialFolder.System), ReadVersion)
        : null;

    internal static VcRuntimeReport? Check(string root, string systemDir, Func<string, Version?> version)
    {
        if (systemDir.Length == 0 || !Directory.Exists(systemDir))
            return null;
        Version? have = null;
        foreach (var file in Files)
        {
            var found = new[] { Path.Combine(root, "server"), systemDir }.Select(d => Path.Combine(d, file)).FirstOrDefault(File.Exists);
            if (found is null)
                return new VcRuntimeReport(VcRuntimeState.Missing, file);
            if (file == "msvcp140.dll")
                have = version(found);
        }
        return have is not null && have < Minimum ? new VcRuntimeReport(VcRuntimeState.Old, have.ToString()) : new VcRuntimeReport(VcRuntimeState.Ok, have?.ToString() ?? "");
    }

    private static Version? ReadVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.FileMajorPart > 0 ? new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>True when the package's scripts can install the runtime; without it the player gets Microsoft's download address.</summary>
    public static bool CanInstall(string root)
    {
        try
        {
            var helpers = Helpers(root);
            return File.Exists(helpers) && File.ReadAllText(helpers).Contains("function Update-VcRuntime", StringComparison.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Runs the package's own <c>Update-VcRuntime</c>: it stops this package's idle MySQL, downloads Microsoft's installer, checks its signature and runs it (Windows
    /// asks for permission once). True when this PC has a good runtime afterwards. Throws <see cref="System.ComponentModel.Win32Exception"/> when PowerShell cannot be started.
    /// </summary>
    public static async Task<bool> InstallAsync(string root, Action<string> log, CancellationToken cancel)
    {
        await PackagePrepare.RunHiddenAsync(InstallStart(root), log, null, cancel);
        return Check(root) is not { State: not VcRuntimeState.Ok };
    }

    internal static ProcessStartInfo InstallStart(string root)
    {
        static string Quoted(string path) => "'" + path.Replace("'", "''") + "'";
        var start = new ProcessStartInfo("powershell.exe") { WorkingDirectory = root };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", $". {Quoted(Helpers(root))}; Update-VcRuntime {Quoted(root)}" })
            start.ArgumentList.Add(argument);
        return start;
    }

    private static string Helpers(string root) => Path.Combine(root, "repack", "mysql-helpers.ps1");
}
