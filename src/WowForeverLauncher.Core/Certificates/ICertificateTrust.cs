namespace WowForeverLauncher.Core.Certificates;

public enum TrustOutcome
{
    Ok,
    /// <summary>The certificate is not a CA limited to actual.battle.net (or not a certificate at all).</summary>
    Rejected,
    /// <summary>Another program holds the store and would undo or block the change; the message says what to close.</summary>
    Busy,
    /// <summary>The store cannot be reached: no tool for it, or its location is not set up.</summary>
    Unavailable,
    /// <summary>Administrator/root rights were refused or cannot be asked for.</summary>
    NeedsElevation,
    Failed,
}

public sealed record TrustResult(TrustOutcome Outcome, string Message)
{
    public bool IsOk => Outcome == TrustOutcome.Ok;
    public static TrustResult Ok(string message) => new(TrustOutcome.Ok, message);
}

/// <summary>
/// A certificate store that the game client's TLS stack reads. Providers: the Linux system store, the macOS System keychain and the Windows machine store (all in
/// this library); others (for example a store inside a compatibility layer) live in their own libraries and implement this interface.
/// Only CAs limited to actual.battle.net are ever added or removed.
/// </summary>
public interface ICertificateTrust
{
    /// <summary>Where the certificate goes, for showing to the player.</summary>
    string Description { get; }

    bool IsTrusted(string caPem);

    Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default);

    Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default);
}

/// <summary>
/// Several stores that must all trust the CA, for a PC where the game reads more than one (macOS: the Keychain and the Wine prefix the game runs
/// in). Trusted when every store is; the first store that does not accept the CA decides the result, the stores after it are not touched.
/// </summary>
public sealed class CompositeCertificateTrust(IReadOnlyList<ICertificateTrust> providers) : ICertificateTrust
{
    public string Description => string.Join(" and ", providers.Select(p => p.Description));

    public bool IsTrusted(string caPem) => providers.All(p => p.IsTrusted(caPem));

    public Task<TrustResult> TrustAsync(string caPem, CancellationToken cancel = default) => EachAsync(p => p.IsTrusted(caPem) ? null : p.TrustAsync(caPem, cancel), "is trusted");

    public Task<TrustResult> UntrustAsync(string caPem, CancellationToken cancel = default) => EachAsync(p => p.UntrustAsync(caPem, cancel), "was removed");

    private async Task<TrustResult> EachAsync(Func<ICertificateTrust, Task<TrustResult>?> action, string done)
    {
        foreach (var provider in providers)
        {
            if (action(provider) is { } task && await task is { IsOk: false } failed)
                return failed with { Message = $"{provider.Description}: {failed.Message}" };
        }
        return TrustResult.Ok($"The certificate {done} in {Description}.");
    }
}

public static class CertificateTrustFactory
{
    /// <summary>
    /// Stores of compatibility layers that macOS adds next to the Keychain, because a Wine build does not necessarily read it (a Wine prefix has
    /// its own root store). The native macOS client needs none of them. The core cannot name them: the program that links such a library sets this once at start-up.
    /// </summary>
    public static Func<IReadOnlyList<ICertificateTrust>>? MacLayerProviders { get; set; }

    /// <summary>
    /// The same for Linux: the Wine prefix the launch command runs the game in (Proton's compat data folder), next to the system store.
    /// Proton inside the Steam Linux Runtime runs in a container whose own certificate files need not be this PC's, while the prefix's
    /// own root store is read wherever Wine runs (DadsMmoLab's Steam Deck notes).
    /// </summary>
    public static Func<IReadOnlyList<ICertificateTrust>>? LinuxLayerProviders { get; set; }

    /// <summary>
    /// The built-in provider of this OS: the Windows machine store, the macOS System keychain (and the layers of <see cref="MacLayerProviders"/>),
    /// or the Linux system store (and the layers of <see cref="LinuxLayerProviders"/>).
    /// </summary>
    public static ICertificateTrust CreateDefault()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsCertificateTrust(new Hosting.WindowsElevatedRunner());
        if (OperatingSystem.IsMacOS())
        {
            ICertificateTrust keychain = new MacKeychainTrust(new ProcessCommandRunner());
            return MacLayerProviders?.Invoke() is { Count: > 0 } layers ? new CompositeCertificateTrust([keychain, .. layers]) : keychain;
        }
        ICertificateTrust system = new LinuxSystemStoreTrust(new ProcessCommandRunner());
        return OperatingSystem.IsLinux() && LinuxLayerProviders?.Invoke() is { Count: > 0 } prefixes ? new CompositeCertificateTrust([system, .. prefixes]) : system;
    }
}
