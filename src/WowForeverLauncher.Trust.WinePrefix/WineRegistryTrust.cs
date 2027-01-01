using WowForeverLauncher.Core.Certificates;
using System.Security.Cryptography.X509Certificates;

namespace WowForeverLauncher.Trust.WinePrefix;

public interface IWineServerProbe
{
    /// <summary>True while a wineserver of this prefix runs (it keeps the registry in memory and writes it back when it exits).</summary>
    bool IsRunning(string prefixDirectory);
}

/// <summary>Finds wineserver processes in /proc; the prefix of each is in its WINEPREFIX variable.</summary>
public sealed class ProcWineServerProbe : IWineServerProbe
{
    public bool IsRunning(string prefixDirectory)
    {
        if (!Directory.Exists("/proc"))
            return false;
        var wanted = Normalize(prefixDirectory);
        foreach (var process in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(process), out _))
                continue;
            try
            {
                if (File.ReadAllText(Path.Combine(process, "comm")).Trim() != "wineserver")
                    continue;
                foreach (var variable in File.ReadAllText(Path.Combine(process, "environ")).Split('\0'))
                    if (variable.StartsWith("WINEPREFIX=", StringComparison.Ordinal) && Normalize(variable["WINEPREFIX=".Length..]) == wanted)
                        return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return false;
    }

    private static string Normalize(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('/');
        try
        {
            return new DirectoryInfo(full).ResolveLinkTarget(true)?.FullName.TrimEnd('/') ?? full;
        }
        catch (IOException)
        {
            return full;
        }
    }
}

/// <summary>The probe that fits this system: <see cref="MacWineServerProbe"/> on macOS, else <see cref="ProcWineServerProbe"/>.</summary>
public static class WineServerProbe
{
    public static IWineServerProbe ForThisSystem() => OperatingSystem.IsMacOS() ? new MacWineServerProbe() : new ProcWineServerProbe();
}

public static class WinePrefixLocator
{
    /// <summary>
    /// The prefix folder (the one with system.reg) for a Steam compat data folder, which holds it in <c>pfx</c>; a folder that already
    /// is a prefix is returned as is. Null when there is none.
    /// </summary>
    public static string? Find(string compatDataPath)
    {
        if (string.IsNullOrWhiteSpace(compatDataPath))
            return null;
        foreach (var candidate in new[] { Path.Combine(compatDataPath, "pfx"), compatDataPath })
            if (File.Exists(Path.Combine(candidate, "system.reg")))
                return candidate;
        return null;
    }

    /// <summary>
    /// The Wine prefixes (folders with system.reg) the usual macOS front ends keep under <paramref name="home"/>: Homebrew and Game Porting
    /// Toolkit Wine's default <c>~/.wine</c>, every CrossOver bottle and every Whisky bottle.
    /// </summary>
    public static IReadOnlyList<string> MacPrefixes(string home)
    {
        var candidates = new List<string> { Path.Combine(home, ".wine") };
        foreach (var bottles in new[]
                 {
                     Path.Combine(home, "Library", "Application Support", "CrossOver", "Bottles"),
                     Path.Combine(home, "Library", "Containers", "com.isaacmarovitz.Whisky", "Bottles"),
                 })
        {
            try
            {
                if (Directory.Exists(bottles))
                    candidates.AddRange(Directory.EnumerateDirectories(bottles).Order(StringComparer.Ordinal));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return candidates.Where(c => File.Exists(Path.Combine(c, "system.reg"))).ToList();
    }
}

/// <summary>
/// The certificate stores of Wine prefixes, as macOS adds them next to the Keychain (<c>CertificateTrustFactory.MacLayerProviders</c>): the
/// prefix the player's launch command names in WINEPREFIX; without one, every prefix the usual front ends keep (the certificate is limited to
/// actual.battle.net, so putting it in a prefix that is never used does no harm).
/// </summary>
public static class WinePrefixTrusts
{
    /// <param name="launchEnvironment">The launch environment of the settings; its WINEPREFIX (a prefix or a Steam compat data folder) is the only prefix used when it holds a prefix.</param>
    public static IReadOnlyList<ICertificateTrust> ForMac(IReadOnlyDictionary<string, string>? launchEnvironment = null, string? home = null, IWineServerProbe? probe = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        probe ??= WineServerProbe.ForThisSystem();
        IReadOnlyList<string> prefixes =
            launchEnvironment is not null && launchEnvironment.TryGetValue("WINEPREFIX", out var named) && WinePrefixLocator.Find(Expand(named, home)) is { } own
                ? [own]
                : WinePrefixLocator.MacPrefixes(home);
        return prefixes.Select(p => (ICertificateTrust)new WineRegistryTrust(p, probe)).ToList();
    }

    /// <summary>
    /// Linux: the prefix the launch environment names (Proton's STEAM_COMPAT_DATA_PATH, else WINEPREFIX), once Wine has made it; none
    /// otherwise. Unlike macOS no other prefix is touched: the system store serves Wine outside a container.
    /// </summary>
    public static IReadOnlyList<ICertificateTrust> ForLinux(IReadOnlyDictionary<string, string>? launchEnvironment, string? home = null, IWineServerProbe? probe = null)
    {
        if (launchEnvironment is null)
            return [];
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var key in new[] { "STEAM_COMPAT_DATA_PATH", "WINEPREFIX" })
        {
            if (launchEnvironment.TryGetValue(key, out var named) && named.Length > 0 && !named.Contains('{'))
                return WinePrefixLocator.Find(Expand(named, home)) is { } prefix ? [new WineRegistryTrust(prefix, probe ?? WineServerProbe.ForThisSystem())] : [];
        }
        return [];
    }

    private static string Expand(string path, string home) => path == "~" ? home : path.StartsWith("~/", StringComparison.Ordinal) ? Path.Combine(home, path[2..]) : path;
}

/// <summary>
/// Puts a CA into the Trusted Root store of a Wine prefix by editing its system.reg. Wine reads the registry once and writes it back
/// on exit, so this only works while no wineserver of the prefix runs; otherwise it refuses.
/// </summary>
public sealed class WineRegistryTrust(string prefixDirectory, IWineServerProbe probe, TimeSpan? wineServerWait = null, Func<DateTimeOffset>? clock = null) : ICertificateTrust
{
    private readonly TimeSpan _wineServerWait = wineServerWait ?? TimeSpan.FromSeconds(8);
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public string RegistryPath => Path.Combine(prefixDirectory, "system.reg");
    public string Description => $"the Wine prefix {prefixDirectory}";

    public bool IsTrusted(string caPem)
    {
        var der = CertificateInspector.DerFromPem(caPem);
        if (!File.Exists(RegistryPath))
            return false;
        var blob = WineRegistryFile.Load(RegistryPath).FindBlob(CertificateInspector.Sha1Hex(der));
        return blob is not null && WineCertificateBlob.ReadCertificate(blob)?.AsSpan().SequenceEqual(der) == true;
    }

    public Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default) => EditAsync(caPem, add: true, cancel);

    public Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default) => EditAsync(caPem, add: false, cancel);

    private async Task<TrustResult> EditAsync(string caPem, bool add, CancellationToken cancel)
    {
        byte[] der;
        try
        {
            using var certificate = X509Certificate2.CreateFromPem(caPem);
            der = certificate.RawData;
            if (CertificateInspector.CheckCa(certificate) is { } problem)
                return new TrustResult(TrustOutcome.Rejected, problem);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return new TrustResult(TrustOutcome.Rejected, "This is not a certificate.");
        }
        if (!File.Exists(RegistryPath))
            return new TrustResult(TrustOutcome.Unavailable, $"The Wine prefix has no system.reg: {RegistryPath}. Start the game once so Wine creates it.");
        if (!await WaitForWineServerToExitAsync(cancel))
            return new TrustResult(TrustOutcome.Busy, "Wine is running for this prefix (the game, or its leftovers). Close the game, wait a few seconds and try again.");

        try
        {
            var registry = WineRegistryFile.Load(RegistryPath);
            var thumbprint = CertificateInspector.Sha1Hex(der);
            var changed = add ? registry.Add(thumbprint, WineCertificateBlob.Build(der), _clock()) : registry.Remove(thumbprint);
            if (changed)
            {
                var backup = RegistryPath + ".forever.bak";
                if (!File.Exists(backup))
                    File.Copy(RegistryPath, backup);
                registry.Save(RegistryPath);
            }
            return TrustResult.Ok(add ? $"The certificate is trusted in {Description}." : $"The certificate was removed from {Description}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new TrustResult(TrustOutcome.Failed, $"Could not write {RegistryPath}: {e.Message}");
        }
    }

    private async Task<bool> WaitForWineServerToExitAsync(CancellationToken cancel)
    {
        var deadline = DateTime.UtcNow + _wineServerWait;
        while (probe.IsRunning(prefixDirectory))
        {
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(250, cancel);
        }
        return true;
    }
}
