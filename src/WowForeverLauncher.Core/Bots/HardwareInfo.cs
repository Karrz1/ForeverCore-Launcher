using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WowForeverLauncher.Core.Bots;

/// <param name="RamGb">System memory, rounded to whole GB; 0 when unknown.</param>
/// <param name="VramGb">Memory of the biggest graphics card, rounded to whole GB; 0 when none was found.</param>
/// <param name="AmdGpu">An AMD graphics card with its own memory is present (Linux Ollama then needs its ROCm add-on).</param>
public sealed record HardwareInfo(int RamGb, int VramGb, bool AmdGpu = false);

public interface IHardwareProbe
{
    Task<HardwareInfo> DetectAsync(CancellationToken cancel);
}

public static class HardwareProbe
{
    public const double Gib = 1073741824.0;

    public static IHardwareProbe Create(IProcessRunner runner)
        => OperatingSystem.IsWindows() ? new WindowsHardwareProbe()
            : OperatingSystem.IsMacOS() ? new MacHardwareProbe(runner)
            : new LinuxHardwareProbe(runner);

    public static int ToGb(double bytes) => (int)Math.Round(bytes / Gib);

    /// <summary>This PC's memory in whole GB, 0 when unknown. Reads memory only (no graphics card lookup), so it is quick.</summary>
    public static int RamGb()
        => OperatingSystem.IsWindows() ? WindowsHardwareProbe.CurrentRamGb()
            : OperatingSystem.IsMacOS() ? MacHardwareProbe.CurrentRamGb()
            : new LinuxHardwareProbe(new SystemProcessRunner()).ReadRamGb();
}

/// <summary>
/// RAM from /proc/meminfo; video memory from <c>nvidia-smi</c> (NVIDIA) and /sys/class/drm/card*/device/mem_info_vram_total (amdgpu).
/// Intel and other integrated graphics share system memory and count as no card, as on Windows.
/// </summary>
public sealed partial class LinuxHardwareProbe(IProcessRunner runner, string meminfoPath = "/proc/meminfo", string drmRoot = "/sys/class/drm") : IHardwareProbe
{
    private const string AmdVendor = "0x1002";

    public async Task<HardwareInfo> DetectAsync(CancellationToken cancel)
    {
        var (sysfsVram, amd) = ReadSysfs();
        var nvidia = await NvidiaMemoryBytesAsync(cancel);
        return new HardwareInfo(ReadRamGb(), HardwareProbe.ToGb(Math.Max(sysfsVram, nvidia)), amd);
    }

    internal int ReadRamGb()
    {
        try
        {
            foreach (var line in File.ReadLines(meminfoPath))
                if (MemTotal().Match(line) is { Success: true } m)
                    return (int)Math.Round(long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 1048576.0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
        }
        return 0;
    }

    private (long VramBytes, bool Amd) ReadSysfs()
    {
        long best = 0;
        var amd = false;
        try
        {
            foreach (var card in Directory.EnumerateDirectories(drmRoot, "card*"))
            {
                if (!CardName().IsMatch(Path.GetFileName(card)))
                    continue;
                var device = Path.Combine(card, "device");
                try
                {
                    if (!long.TryParse(File.ReadAllText(Path.Combine(device, "mem_info_vram_total")).Trim(), CultureInfo.InvariantCulture, out var bytes) || bytes <= 0)
                        continue;
                    best = Math.Max(best, bytes);
                    if (File.ReadAllText(Path.Combine(device, "vendor")).Trim().Equals(AmdVendor, StringComparison.OrdinalIgnoreCase))
                        amd = true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return (best, amd);
    }

    private async Task<long> NvidiaMemoryBytesAsync(CancellationToken cancel)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var result = await runner.RunAsync(new ProcessSpec("nvidia-smi", ["--query-gpu=memory.total", "--format=csv,noheader,nounits"]), timeout.Token);
            if (result.ExitCode != 0)
                return 0;
            long best = 0;
            foreach (var line in result.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (long.TryParse(line, CultureInfo.InvariantCulture, out var mib))
                    best = Math.Max(best, mib * 1024 * 1024);
            return best;
        }
        catch (Win32Exception)
        {
            return 0; // no NVIDIA driver
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return 0;
        }
    }

    [GeneratedRegex(@"^MemTotal:\s+(\d+)\s+kB")]
    private static partial Regex MemTotal();

    [GeneratedRegex(@"^card\d+$")]
    private static partial Regex CardName();
}

/// <summary>
/// macOS: RAM from <c>sysctl hw.memsize</c>. Apple Silicon has one pool of memory shared with the GPU, so the video memory reported is what Metal
/// lets the GPU use (its recommended working set): the <c>iogpu.wired_limit_mb</c> the player set, else two thirds of RAM up to 36 GB and
/// three quarters above. Intel Macs report no card, as Intel graphics do elsewhere.
/// </summary>
public sealed partial class MacHardwareProbe(IProcessRunner runner) : IHardwareProbe
{
    public async Task<HardwareInfo> DetectAsync(CancellationToken cancel)
    {
        var ram = await SysctlAsync("hw.memsize", cancel);
        var appleSilicon = await SysctlAsync("hw.optional.arm64", cancel) == 1;
        var vram = appleSilicon && ram > 0 ? GpuBytes(ram, await SysctlAsync("iogpu.wired_limit_mb", cancel)) : 0;
        return new HardwareInfo(HardwareProbe.ToGb(ram), HardwareProbe.ToGb(vram));
    }

    /// <summary>Memory the GPU can use: the wired limit (MiB, 0 = unset) when set, else Metal's default share of <paramref name="ramBytes"/>.</summary>
    public static long GpuBytes(long ramBytes, long wiredLimitMb)
    {
        if (wiredLimitMb > 0)
            return Math.Min(wiredLimitMb * 1024 * 1024, ramBytes);
        return ramBytes <= 36L * 1024 * 1024 * 1024 ? ramBytes * 2 / 3 : ramBytes * 3 / 4;
    }

    /// <summary>The number <c>sysctl -n</c> printed; 0 when the key does not exist or the text is not a number.</summary>
    public static long ParseNumber(string output)
        => long.TryParse(output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private async Task<long> SysctlAsync(string key, CancellationToken cancel)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var result = await runner.RunAsync(new ProcessSpec("/usr/sbin/sysctl", ["-n", key]), timeout.Token);
            return result.ExitCode == 0 ? ParseNumber(result.Output) : 0;
        }
        catch (Win32Exception)
        {
            return 0;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return 0;
        }
    }

    [LibraryImport("libSystem", EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int SysctlByName(string name, void* oldValue, nuint* oldLength, void* newValue, nuint newLength);

    /// <summary>Installed memory in whole GB, 0 when unknown; asks the kernel directly so no program is started.</summary>
    internal static unsafe int CurrentRamGb()
    {
        long bytes = 0;
        var length = (nuint)sizeof(long);
        return SysctlByName("hw.memsize", &bytes, &length, null, 0) == 0 ? HardwareProbe.ToGb(bytes) : 0;
    }
}

/// <summary>GlobalMemoryStatusEx for RAM; the display adapter class keys in the registry for video memory, as the original does.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsHardwareProbe : IHardwareProbe
{
    private const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong Total, Avail, PageTotal, PageAvail, VirtualTotal, VirtualAvail, ExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    public Task<HardwareInfo> DetectAsync(CancellationToken cancel)
        => Task.Run(() => new HardwareInfo(RamGb(), HardwareProbe.ToGb(VramBytes())), cancel);

    internal static int CurrentRamGb() => RamGb();

    private static int RamGb()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? HardwareProbe.ToGb(status.Total) : 0;
    }

    private static long VramBytes()
    {
        long best = 0;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(DisplayClass);
            if (cls is null)
                return 0;
            foreach (var name in cls.GetSubKeyNames().Where(n => AdapterIndex().IsMatch(n)))
            {
                try
                {
                    using var adapter = cls.OpenSubKey(name);
                    if (adapter is not null)
                        best = Math.Max(best, AdapterBytes(adapter));
                }
                catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
                {
                }
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }
        return best;
    }

    private static long AdapterBytes(RegistryKey adapter)
    {
        // qwMemorySize is 64-bit (a QWORD, or 8 raw bytes); older drivers only write a 32-bit MemorySize.
        var bytes = adapter.GetValue("HardwareInformation.qwMemorySize") switch
        {
            long l => l,
            byte[] { Length: >= 8 } b => BitConverter.ToInt64(b, 0),
            _ => 0L,
        };
        if (bytes != 0)
            return bytes;
        return adapter.GetValue("HardwareInformation.MemorySize") switch
        {
            int i => (uint)i,
            byte[] { Length: >= 4 } b => BitConverter.ToUInt32(b, 0),
            _ => 0L,
        };
    }

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex AdapterIndex();
}
