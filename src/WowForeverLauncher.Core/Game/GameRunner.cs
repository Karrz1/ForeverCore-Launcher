using System.Diagnostics;
using WowForeverLauncher.Core.Memory;

namespace WowForeverLauncher.Core.Game;

public sealed record GameLaunch(string GameDir, string ExeName, string Arguments = "-config ForeverLauncher.wtf")
{
    public string ExePath => Path.Combine(GameDir, ExeName);
}

/// <summary>A running game: the OS process of Wow.exe, and a way to reach its memory.</summary>
public interface IGameProcess : IDisposable
{
    int ProcessId { get; }
    bool HasExited { get; }

    /// <summary>The exit code once the game ended, when the system tells it (a program the launcher started itself); else null.</summary>
    int? ExitCode => null;
    IProcessMemory OpenMemory();
    Task WaitForExitAsync(CancellationToken cancel = default);
}

public interface IGameRunner
{
    /// <summary>Starts the game. Throws <see cref="InvalidOperationException"/> with a message for the player when it cannot.</summary>
    Task<IGameProcess> StartAsync(GameLaunch launch, CancellationToken cancel = default);
}

internal sealed class OsGameProcess(Process process, Func<IProcessMemory> openMemory) : IGameProcess
{
    public int ProcessId => process.Id;
    public bool HasExited => process.HasExited;
    public int? ExitCode => process.HasExited ? process.ExitCode : null;
    public IProcessMemory OpenMemory() => openMemory();
    public Task WaitForExitAsync(CancellationToken cancel = default) => process.WaitForExitAsync(cancel);
    public void Dispose() => process.Dispose();
}

/// <summary>A process found by scanning /proc; .NET has no Process object for it that the launcher owns.</summary>
internal sealed class LinuxGameProcess(int pid) : IGameProcess
{
    public int ProcessId => pid;
    public bool HasExited => !Directory.Exists($"/proc/{pid}") || LinuxProcessTree.IsZombie(pid);
    public IProcessMemory OpenMemory() => new LinuxProcessMemory(pid);

    public async Task WaitForExitAsync(CancellationToken cancel = default)
    {
        while (!HasExited)
            await Task.Delay(500, cancel);
    }

    public void Dispose() { }
}

/// <summary>
/// A process found through libproc. Wine does not keep it in the launcher's process tree, so there is no Process object and no exit code;
/// it has ended when it is gone or a zombie.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
internal sealed class MacGameProcess(int pid) : IGameProcess
{
    public int ProcessId => pid;
    public bool HasExited => !MacProcessTree.IsAlive(pid);
    public IProcessMemory OpenMemory() => new MacProcessMemory(pid);

    public async Task WaitForExitAsync(CancellationToken cancel = default)
    {
        while (!HasExited)
            await Task.Delay(500, cancel);
    }

    public void Dispose() { }
}
