using System.Runtime.InteropServices;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// A pinned cloudflared release download: where to get it and how to verify it. <see cref="Sha256"/> and
/// <see cref="Size"/> describe the downloaded file. macOS releases ship a .tgz holding the binary, so for those the
/// installed binary has its own <see cref="BinarySha256"/>/<see cref="BinarySize"/>, used to tell whether an earlier install is intact.
/// </summary>
public sealed record CloudflaredAsset(string Version, string FileName, string Sha256, long Size, string? BinarySha256 = null, long? BinarySize = null)
{
    public const string PinnedVersion = "2026.10.3";

    public string Url => $"https://github.com/cloudflare/cloudflared/releases/download/{Version}/{FileName}";

    /// <summary>The download is a gzip tar whose single <c>cloudflared</c> entry is the binary.</summary>
    public bool IsArchive => FileName.EndsWith(".tgz", StringComparison.Ordinal);

    public string InstalledSha256 => BinarySha256 ?? Sha256;
    public long InstalledSize => BinarySize ?? Size;

    /// <summary>Name of the verified copy in the launcher's tunnel folder; versioned so an upgrade replaces it.</summary>
    public string LocalFileName => $"cloudflared-{Version}{(FileName.EndsWith(".exe", StringComparison.Ordinal) ? ".exe" : "")}";

    private static readonly CloudflaredAsset WindowsAmd64 = new(PinnedVersion, "cloudflared-windows-amd64.exe",
        "76B2805253D0D6FFACB092A7ACFBEE99E7AF6917835C0C5410E23F3EF5052DA2", 55329336);
    private static readonly CloudflaredAsset LinuxAmd64 = new(PinnedVersion, "cloudflared-linux-amd64",
        "053B80B0A23031A038FDBF3C073F59F82B8F1F152AA67971D7383FFAFC0DBAB0", 40227721);
    private static readonly CloudflaredAsset LinuxArm64 = new(PinnedVersion, "cloudflared-linux-arm64",
        "89297EBFB9E8C99C0DC013A1140601453CF3798D8306C5591651F4A3F5210BE8", 37652905);

    private static readonly CloudflaredAsset MacArm64 = new(PinnedVersion, "cloudflared-darwin-arm64.tgz",
        "1165D14B6F6360A3B8C283D7D1100024D6EC7CD9BC9E32519E96150645F3EC55", 19841881,
        "F249139E0541FA589C987397D867CC16C83AB1236D31EB6782F2E4552EE9CF80", 39533376);
    private static readonly CloudflaredAsset MacAmd64 = new(PinnedVersion, "cloudflared-darwin-amd64.tgz",
        "81B7B85F2376815C4F59B1AA323887B62E16CE8B67555C2E1577DC23F2A82000", 21823395,
        "947E2942D6A59922D80190D23B12F3ADE8DA16E23E3BD937182A48993B7C00DB", 42468448);

    /// <exception cref="PlatformNotSupportedException">No pinned binary for this OS and CPU.</exception>
    public static CloudflaredAsset For(OSPlatform os, Architecture architecture)
    {
        if (os == OSPlatform.Windows && architecture == Architecture.X64)
            return WindowsAmd64;
        if (os == OSPlatform.Linux && architecture == Architecture.X64)
            return LinuxAmd64;
        if (os == OSPlatform.Linux && architecture == Architecture.Arm64)
            return LinuxArm64;
        if (os == OSPlatform.OSX && architecture == Architecture.Arm64)
            return MacArm64;
        if (os == OSPlatform.OSX && architecture == Architecture.X64)
            return MacAmd64;
        throw new PlatformNotSupportedException($"No cloudflared binary is pinned for {os} on {architecture}.");
    }

    public static CloudflaredAsset Current => For(
        OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsLinux() ? OSPlatform.Linux : OperatingSystem.IsMacOS() ? OSPlatform.OSX : OSPlatform.Create(RuntimeInformation.OSDescription),
        RuntimeInformation.ProcessArchitecture);
}
