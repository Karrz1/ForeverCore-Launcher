using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>Values equal the exit codes of the elevated helper process, as in the original launcher.</summary>
public enum HostsOutcome
{
    Ok = 0,
    Failed = 1,
    BadArgs = 2,
    /// <summary>The system refused the write (no administrator/root rights, or a protection program).</summary>
    Denied = 3,
    /// <summary>Another program holds the file open.</summary>
    InUse = 4,
    /// <summary>The line was written but something put the old file back (Windows "HostsFileHijack", an antivirus).</summary>
    Reverted = 5,
    /// <summary>No way to get the rights (no pkexec): the player must add <see cref="HostsResult.Line"/> by hand.</summary>
    ManualRequired = 6,
}

public sealed record HostsResult(HostsOutcome Outcome, string Line, string? Detail = null)
{
    public bool IsOk => Outcome == HostsOutcome.Ok;
}

public interface IHostsFile
{
    string Path { get; }

    /// <summary>The address the file gives the portal, or null.</summary>
    string? GetAddress(string portal);

    /// <summary>The file maps the portal (to <paramref name="address"/>, when given).</summary>
    bool HasEntry(string portal, string? address = null);

    /// <summary>Makes the portal resolve to the address. Does not touch the file when it already does.</summary>
    Task<HostsResult> EnsureEntryAsync(string portal, string address, CancellationToken cancel = default);

    /// <summary>Removes every mapping of the portal.</summary>
    Task<HostsResult> RemoveEntryAsync(string portal, CancellationToken cancel = default);
}

public sealed record HostsFileOptions
{
    public int Attempts { get; init; } = 1;
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>How long to wait before reading the file back: a protection program may undo the change a moment later.</summary>
    public TimeSpan VerifyDelay { get; init; } = TimeSpan.Zero;
    public string DefaultEol { get; init; } = Environment.NewLine;

    /// <summary>Windows: an antivirus or another program may hold or revert the file briefly; the original script tried three times.</summary>
    public static HostsFileOptions Windows { get; } = new() { Attempts = 3, VerifyDelay = TimeSpan.FromMilliseconds(1500), DefaultEol = "\r\n" };
}

public sealed record HostsWrite(HostsOutcome Outcome, string? Detail = null);

public interface IHostsWriter
{
    Task<HostsWrite> WriteAsync(string path, string content, CancellationToken cancel);
}

public sealed partial class HostsFile(string path, IHostsWriter writer, HostsFileOptions? options = null) : IHostsFile
{
    private static readonly Encoding Latin1 = Encoding.Latin1;
    private readonly HostsFileOptions _options = options ?? new HostsFileOptions();

    [GeneratedRegex(@"^[A-Za-z0-9.-]+\.actual\.battle\.net$")]
    private static partial Regex PortalPattern();

    public string Path => path;

    public string? GetAddress(string portal) => HostsText.AddressOf(ReadOrEmpty(), portal);

    public bool HasEntry(string portal, string? address = null) => HostsText.Has(ReadOrEmpty(), portal, address);

    public async Task<HostsResult> EnsureEntryAsync(string portal, string address, CancellationToken cancel = default)
    {
        var normalized = HostsText.NormalizeAddress(address);
        if (normalized is null || !PortalPattern().IsMatch(portal))
            return new HostsResult(HostsOutcome.BadArgs, HostsText.Line(portal, address));
        var line = HostsText.Line(portal, normalized);
        if (!TryRead(line, out var current, out var failure))
            return failure;
        var updated = HostsText.Ensure(current, portal, normalized, _options.DefaultEol);
        if (updated == current)
            return new HostsResult(HostsOutcome.Ok, line);
        return await WriteAsync(updated, line, () => HostsText.Has(ReadOrEmpty(), portal, normalized), cancel);
    }

    public async Task<HostsResult> RemoveEntryAsync(string portal, CancellationToken cancel = default)
    {
        if (!TryRead("", out var current, out var failure))
            return failure;
        var updated = HostsText.Remove(current, portal);
        if (updated == current)
            return new HostsResult(HostsOutcome.Ok, "");
        return await WriteAsync(updated, "", () => !HostsText.Has(ReadOrEmpty(), portal, null), cancel);
    }

    private async Task<HostsResult> WriteAsync(string content, string line, Func<bool> applied, CancellationToken cancel)
    {
        var write = await writer.WriteAsync(path, content, cancel);
        if (write.Outcome != HostsOutcome.Ok)
            return new HostsResult(write.Outcome, line, write.Detail);
        if (_options.VerifyDelay > TimeSpan.Zero)
            await Task.Delay(_options.VerifyDelay, cancel);
        return applied() ? new HostsResult(HostsOutcome.Ok, line) : new HostsResult(HostsOutcome.Reverted, line);
    }

    /// <summary>Reading must not fail silently before a write: an unreadable file taken for an empty one would be overwritten.</summary>
    private bool TryRead(string line, out string content, out HostsResult failure)
    {
        content = "";
        failure = new HostsResult(HostsOutcome.Ok, line);
        try
        {
            content = File.Exists(path) ? Latin1.GetString(File.ReadAllBytes(path)) : "";
            return true;
        }
        catch (UnauthorizedAccessException e)
        {
            failure = new HostsResult(HostsOutcome.Denied, line, e.Message);
        }
        catch (IOException e)
        {
            failure = new HostsResult(HostsOutcome.InUse, line, e.Message);
        }
        return false;
    }

    private string ReadOrEmpty() => TryRead("", out var content, out _) ? content : "";
}

/// <summary>Writes the file itself, as the current user. Keeps a copy of the original once, clears a read-only flag for the write, retries.</summary>
public sealed class DirectHostsWriter(HostsFileOptions? options = null) : IHostsWriter
{
    private readonly HostsFileOptions _options = options ?? new HostsFileOptions();

    public async Task<HostsWrite> WriteAsync(string path, string content, CancellationToken cancel)
    {
        var result = new HostsWrite(HostsOutcome.Failed);
        for (var attempt = 1; attempt <= Math.Max(1, _options.Attempts); attempt++)
        {
            if (attempt > 1)
                await Task.Delay(_options.RetryDelay, cancel);
            result = TryWrite(path, content);
            if (result.Outcome == HostsOutcome.Ok)
                break;
        }
        return result;
    }

    private static HostsWrite TryWrite(string path, string content)
    {
        var attributes = (FileAttributes)0;
        var clearedReadOnly = false;
        try
        {
            var exists = File.Exists(path);
            if (exists)
            {
                var backup = path + ".wowforever.bak";
                if (!File.Exists(backup))
                    File.Copy(path, backup);
                attributes = File.GetAttributes(path);
                if (OperatingSystem.IsWindows() && (attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                    clearedReadOnly = true;
                }
            }
            else
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            }
            File.WriteAllBytes(path, Encoding.Latin1.GetBytes(content));
            return new HostsWrite(HostsOutcome.Ok);
        }
        catch (UnauthorizedAccessException e)
        {
            return new HostsWrite(HostsOutcome.Denied, e.Message);
        }
        catch (IOException e)
        {
            return new HostsWrite(HostsOutcome.InUse, e.Message);
        }
        finally
        {
            if (clearedReadOnly)
            {
                try
                {
                    File.SetAttributes(path, attributes);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
