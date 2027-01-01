namespace WowForeverLauncher.Core.Server;

public static class ServerControllers
{
    /// <summary>The controller for this operating system. <paramref name="ports"/> is for tests; null uses the real port table.</summary>
    public static IServerController Create(ServerSettings settings, IPortInspector? ports = null)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            return new UnixServerController(settings, ports);
        if (OperatingSystem.IsWindows())
            return new WindowsServerController(settings, ports);
        throw new PlatformNotSupportedException("Managing the game server is supported on Linux, macOS and Windows only.");
    }
}
