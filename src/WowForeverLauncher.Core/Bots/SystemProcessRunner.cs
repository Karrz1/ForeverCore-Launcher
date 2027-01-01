using System.Diagnostics;

namespace WowForeverLauncher.Core.Bots;

public sealed class SystemProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancel)
    {
        var info = NewInfo(spec);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var process = new Process { StartInfo = info };
        process.Start();
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            TryKill(process, tree: true);
            throw;
        }
        return new ProcessResult(process.ExitCode, await output, await error);
    }

    public StartedProcess StartDetached(ProcessSpec spec)
    {
        ProcessStartInfo info;
        if (OperatingSystem.IsWindows())
        {
            info = NewInfo(spec);
        }
        else
        {
            // Output goes to /dev/null so the child outlives the launcher without a pipe to break.
            info = NewInfo(new ProcessSpec("/bin/sh", ["-c", "exec \"$0\" \"$@\" </dev/null >/dev/null 2>&1", spec.FileName, .. spec.Arguments])
            {
                WorkingDirectory = spec.WorkingDirectory,
                Environment = spec.Environment,
            });
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {spec.FileName}.");
        return new StartedProcess(process.Id);
    }

    public bool Kill(int pid, bool tree = false)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            TryKill(process, tree);
            process.WaitForExit(3000);
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static ProcessStartInfo NewInfo(ProcessSpec spec)
    {
        var info = new ProcessStartInfo(spec.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in spec.Arguments)
            info.ArgumentList.Add(argument);
        if (spec.WorkingDirectory is not null)
            info.WorkingDirectory = spec.WorkingDirectory;
        if (spec.Environment is not null)
            foreach (var (key, value) in spec.Environment)
                info.Environment[key] = value;
        return info;
    }

    private static void TryKill(Process process, bool tree)
    {
        try
        {
            process.Kill(tree);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }
    }
}
