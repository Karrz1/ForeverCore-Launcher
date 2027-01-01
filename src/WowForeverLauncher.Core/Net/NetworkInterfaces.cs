using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace WowForeverLauncher.Core.Net;

public enum InterfaceKind { Ethernet, Wireless, Other }

/// <summary>The parts of a network adapter the LAN/VPN detection looks at.</summary>
/// <param name="Ipv4Index">The adapter's IPv4 interface index (what the route table refers to), or -2 when it has none.</param>
public sealed record NetworkInterfaceInfo(
    string Name,
    string Description,
    InterfaceKind Kind,
    bool IsUp,
    int Ipv4Index,
    IReadOnlyList<IPAddress> Ipv4Gateways,
    IReadOnlyList<IPAddress> Ipv4Addresses);

public interface INetworkInterfaceSource
{
    IReadOnlyList<NetworkInterfaceInfo> Interfaces();

    /// <summary>IPv4 index of the adapter the system would use to reach the internet, or -1 when unknown.</summary>
    int BestInterfaceIndex();
}

/// <summary>The machine's real adapters. Best adapter: GetBestInterface on Windows, the lowest-metric default route in /proc/net/route on Linux, <c>route -n get default</c> on macOS.</summary>
public sealed class SystemNetworkInterfaces : INetworkInterfaceSource
{
    public IReadOnlyList<NetworkInterfaceInfo> Interfaces()
    {
        var list = new List<NetworkInterfaceInfo>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                var props = ni.GetIPProperties();
                int index = -2;
                try
                {
                    if (props.GetIPv4Properties() is { } v4)
                        index = v4.Index;
                }
                catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException)
                {
                }
                list.Add(new NetworkInterfaceInfo(
                    ni.Name,
                    ni.Description,
                    ni.NetworkInterfaceType switch
                    {
                        NetworkInterfaceType.Ethernet => InterfaceKind.Ethernet,
                        NetworkInterfaceType.Wireless80211 => InterfaceKind.Wireless,
                        _ => InterfaceKind.Other,
                    },
                    ni.OperationalStatus == OperationalStatus.Up,
                    index,
                    props.GatewayAddresses.Select(g => g.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToList(),
                    props.UnicastAddresses.Select(u => u.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToList()));
            }
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException)
        {
        }
        return list;
    }

    public int BestInterfaceIndex()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return GetBestInterface(0x01010101, out var index) == 0 ? (int)index : -1;
            if (OperatingSystem.IsLinux() && File.Exists("/proc/net/route")
                && DefaultRoute.InterfaceName(File.ReadLines("/proc/net/route")) is { } name)
                return Interfaces().FirstOrDefault(i => i.Name == name)?.Ipv4Index ?? -1;
            if (OperatingSystem.IsMacOS()
                && (DefaultRoute.InterfaceNameFromRouteGet(ReadTool("/sbin/route", "-n", "get", "default"))
                    ?? DefaultRoute.InterfaceNameFromNetstat(ReadTool("/usr/sbin/netstat", "-rn", "-f", "inet"))) is { } macName)
                return Interfaces().FirstOrDefault(i => i.Name == macName)?.Ipv4Index ?? -1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
        }
        return -1;
    }

    /// <summary>What a system tool prints to standard output; empty when it does not start or does not finish within 3 seconds.</summary>
    private static string ReadTool(string program, params string[] arguments)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(info);
            if (process is null)
                return "";
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (process.WaitForExit(3000))
                return output.GetAwaiter().GetResult();
            process.Kill();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
        return "";
    }

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint destinationAddress, out uint bestInterfaceIndex);
}

/// <summary>Reads the default route: Linux' /proc/net/route, and the output of the macOS route and netstat tools.</summary>
internal static class DefaultRoute
{
    private const int RouteUp = 1;

    /// <summary>The interface of the usable default route (destination 0.0.0.0) with the lowest metric, or null.</summary>
    public static string? InterfaceName(IEnumerable<string> routeLines)
    {
        string? best = null;
        long bestMetric = long.MaxValue;
        foreach (var line in routeLines.Skip(1))
        {
            var f = line.Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 7 || f[1] != "00000000")
                continue;
            if (!int.TryParse(f[3], System.Globalization.NumberStyles.HexNumber, null, out var flags) || (flags & RouteUp) == 0)
                continue;
            if (long.TryParse(f[6], out var metric) && metric < bestMetric)
            {
                best = f[0];
                bestMetric = metric;
            }
        }
        return best;
    }

    /// <summary>
    /// macOS: the <c>interface:</c> line of <c>route -n get default</c> (<c>   interface: en0</c>), or null when there is none (no default route:
    /// the tool prints an error instead).
    /// </summary>
    public static string? InterfaceNameFromRouteGet(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var text = line.Trim();
            if (text.StartsWith("interface:", StringComparison.Ordinal) && text["interface:".Length..].Trim() is { Length: > 0 } name)
                return name;
        }
        return null;
    }

    /// <summary>
    /// macOS: the first default route of <c>netstat -rn -f inet</c> that is up and not bound to one interface (the <c>I</c> flag marks the
    /// per-interface copies macOS keeps for every other card), for when <c>route</c> says nothing. Columns: Destination, Gateway, Flags, Netif, Expire.
    /// </summary>
    public static string? InterfaceNameFromNetstat(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var f = line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);   // \r: text with Windows line ends
            if (f.Length >= 4 && f[0] == "default" && f[2].Contains('U') && !f[2].Contains('I'))
                return f[3];
        }
        return null;
    }
}
