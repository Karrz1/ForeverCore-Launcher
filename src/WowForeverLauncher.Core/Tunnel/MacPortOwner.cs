using System.Globalization;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>macOS has no /proc to find who listens on a port, so <c>lsof</c> (part of the system) is asked.</summary>
public static class MacPortOwner
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    /// <summary>Name of the program listening on the TCP <paramref name="port"/>; null when nobody does, it cannot be told, or lsof is missing.</summary>
    public static string? Find(int port, IProcessRunner runner)
    {
        try
        {
            using var timeout = new CancellationTokenSource(Limit);
            var result = runner.RunAsync(new ProcessSpec("/usr/sbin/lsof", ["-nP", $"-iTCP:{port.ToString(CultureInfo.InvariantCulture)}", "-sTCP:LISTEN", "-Fpc"]), timeout.Token)
                .GetAwaiter().GetResult();
            return Parse(result.Output);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// The command of the first process in <c>lsof -Fpc</c> output: one field per line, <c>p&lt;pid&gt;</c> starting a process and
    /// <c>c&lt;command&gt;</c> naming it.
    /// </summary>
    public static string? Parse(string output)
    {
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (line.Length > 1 && line[0] == 'c')
                return line[1..];
        return null;
    }
}
