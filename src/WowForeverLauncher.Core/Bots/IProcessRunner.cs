namespace WowForeverLauncher.Core.Bots;

public sealed record ProcessSpec(string FileName, IReadOnlyList<string> Arguments)
{
    public string? WorkingDirectory { get; init; }
    public IReadOnlyDictionary<string, string>? Environment { get; init; }
}

public sealed record ProcessResult(int ExitCode, string Output, string Error);

/// <summary>A program that was started and left running on its own.</summary>
public sealed record StartedProcess(int Pid);

/// <summary>Runs programs. Everything in the AI bots code that starts or kills a process goes through this so tests can fake it.</summary>
public interface IProcessRunner
{
    /// <summary>Runs to completion and captures output; the process is killed when <paramref name="cancel"/> fires.</summary>
    /// <exception cref="System.ComponentModel.Win32Exception">The program does not exist.</exception>
    Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancel);

    /// <summary>Starts a program with no window and no output, and does not wait for it.</summary>
    StartedProcess StartDetached(ProcessSpec spec);

    /// <summary>Kills the process (and its children when <paramref name="tree"/>) and waits a few seconds for it to go. False when it was already gone.</summary>
    bool Kill(int pid, bool tree = false);
}

/// <summary>A running process as seen from outside.</summary>
/// <param name="Name">Process name without extension (Linux: the kernel's comm, at most 15 characters).</param>
/// <param name="Executable">Path the program was started by (argv[0] on Linux, ExecutablePath on Windows); empty when unknown.</param>
public sealed record ProcessEntry(int Pid, string Name, string Executable, string CommandLine);

public interface IProcessLister
{
    /// <summary>Processes whose name starts with one of the prefixes (case-insensitive).</summary>
    Task<IReadOnlyList<ProcessEntry>> ListAsync(IReadOnlyCollection<string> namePrefixes, CancellationToken cancel);
}
