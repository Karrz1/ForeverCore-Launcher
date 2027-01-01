using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace WowForeverLauncher.Core.Certificates;

public sealed record CommandResult(int ExitCode, string Output);

/// <summary>Runs programs; exists so the trust code can be tested without touching the machine.</summary>
public interface ICommandRunner
{
    /// <summary>True when the program is found on the search path.</summary>
    bool Exists(string program);

    Task<CommandResult> RunAsync(IReadOnlyList<string> argv, string? stdin, CancellationToken cancel = default);
}

public sealed class ProcessCommandRunner(string? searchPath = null) : ICommandRunner
{
    private readonly string _path = searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? "";

    public bool Exists(string program) =>
        _path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(dir => File.Exists(Path.Combine(dir, program)));

    public async Task<CommandResult> RunAsync(IReadOnlyList<string> argv, string? stdin, CancellationToken cancel = default)
    {
        var info = new ProcessStartInfo(argv[0])
        {
            UseShellExecute = false,
            RedirectStandardInput = stdin is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in argv.Skip(1))
            info.ArgumentList.Add(argument);
        info.Environment["PATH"] = _path;
        try
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException($"{argv[0]} did not start.");
            var output = process.StandardOutput.ReadToEndAsync(cancel);
            var errors = process.StandardError.ReadToEndAsync(cancel);
            if (stdin is not null)
            {
                await process.StandardInput.WriteAsync(stdin.AsMemory(), cancel);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(cancel);
            return new CommandResult(process.ExitCode, (await output + await errors).Trim());
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return new CommandResult(127, e.Message);
        }
    }
}

public sealed record LinuxStorePaths
{
    public string DebianDirectory { get; init; } = "/usr/local/share/ca-certificates";
    public IReadOnlyList<string> RedHatDirectories { get; init; } = ["/etc/pki/ca-trust/source/anchors", "/etc/ca-certificates/trust-source/anchors"];
    /// <summary>Files the system keeps all trusted CAs in (the first that exists is read by <see cref="LinuxSystemStoreTrust.IsTrusted"/>).</summary>
    public IReadOnlyList<string> Bundles { get; init; } =
    [
        "/etc/ssl/certs/ca-certificates.crt",
        "/etc/pki/tls/certs/ca-bundle.crt",
        "/etc/ca-certificates/extracted/tls-ca-bundle.pem",
        "/etc/ssl/cert.pem",
    ];
}

/// <summary>
/// Linux: the system certificate store, which every program that uses the system's CA bundle reads. Root is needed to change it:
/// one command goes through <c>pkexec</c> (polkit), so there is one password prompt. The tool is detected:
/// <c>update-ca-certificates</c> (Debian, Ubuntu), else p11-kit's <c>trust anchor</c> (Fedora, Arch, openSUSE), else a file in the
/// anchors folder followed by <c>update-ca-trust</c>.
/// </summary>
public sealed class LinuxSystemStoreTrust(ICommandRunner runner, IReadOnlyList<string>? elevation = null, LinuxStorePaths? paths = null) : ICertificateTrust
{
    private readonly IReadOnlyList<string> _elevation = elevation ?? ["pkexec"];
    private readonly LinuxStorePaths _paths = paths ?? new LinuxStorePaths();

    internal enum Flavor { Debian, P11Kit, RedHat }

    // Arguments: $1 anchor folder, $2 file name; the certificate (PEM) arrives on standard input.
    private const string DebianAdd = "set -e; mkdir -p \"$1\"; cat > \"$1/$2\"; chmod 644 \"$1/$2\"; update-ca-certificates";
    private const string DebianRemove = "set -e; rm -f \"$1/$2\"; update-ca-certificates --fresh";
    private const string RedHatAdd = "set -e; mkdir -p \"$1\"; cat > \"$1/$2\"; chmod 644 \"$1/$2\"; update-ca-trust";
    private const string RedHatRemove = "set -e; rm -f \"$1/$2\"; update-ca-trust";
    private const string P11KitAdd = "set -e; d=$(mktemp -d); trap 'rm -rf \"$d\"' EXIT; cat > \"$d/ca.pem\"; trust anchor --store \"$d/ca.pem\"; if command -v update-ca-trust >/dev/null 2>&1; then update-ca-trust extract; fi";
    private const string P11KitRemove = "set -e; d=$(mktemp -d); trap 'rm -rf \"$d\"' EXIT; cat > \"$d/ca.pem\"; trust anchor --remove \"$d/ca.pem\"; if command -v update-ca-trust >/dev/null 2>&1; then update-ca-trust extract; fi";

    public string Description => "the system certificate store of this PC";

    public bool IsTrusted(string caPem)
    {
        var der = CertificateInspector.DerFromPem(caPem);
        foreach (var bundle in _paths.Bundles.Where(File.Exists))
        {
            var text = File.ReadAllText(bundle);
            var rest = text.AsSpan();
            while (PemEncoding.TryFind(rest, out var fields))
            {
                if (rest[fields.Label].SequenceEqual("CERTIFICATE"))
                {
                    try
                    {
                        if (Convert.FromBase64String(rest[fields.Base64Data].ToString()).AsSpan().SequenceEqual(der))
                            return true;
                    }
                    catch (FormatException)
                    {
                    }
                }
                rest = rest[fields.Location.End..];
            }
        }
        return false;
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
        catch (CryptographicException)
        {
            return new TrustResult(TrustOutcome.Rejected, "This is not a certificate.");
        }
        if (!add && !IsTrusted(caPem))
            return TrustResult.Ok("The certificate was not trusted.");

        var flavor = Detect();
        if (flavor is null)
            return new TrustResult(TrustOutcome.Unavailable, "No tool to change the system certificate store was found (update-ca-certificates, trust or update-ca-trust).");
        if (_elevation.Count > 0 && !runner.Exists(_elevation[0]))
            return new TrustResult(TrustOutcome.NeedsElevation, $"{_elevation[0]} (polkit) is not installed, so the launcher cannot ask for root rights. Add the certificate to the system store by hand.");

        var name = $"wow-forever-{CertificateInspector.Sha256Hex(der)[..16].ToLowerInvariant()}.crt";
        var (script, folder) = flavor.Value switch
        {
            Flavor.Debian => (add ? DebianAdd : DebianRemove, _paths.DebianDirectory),
            Flavor.RedHat => (add ? RedHatAdd : RedHatRemove, _paths.RedHatDirectories.FirstOrDefault(Directory.Exists) ?? _paths.RedHatDirectories[0]),
            _ => (add ? P11KitAdd : P11KitRemove, ""),
        };
        var argv = _elevation.Concat(["/bin/sh", "-c", script, "sh", folder, name]).ToList();
        var result = await runner.RunAsync(argv, caPem, cancel);
        return result.ExitCode switch
        {
            0 => TrustResult.Ok(add ? "The certificate is trusted by this PC." : "The certificate was removed from the system store."),
            126 or 127 when _elevation.Count > 0 => new TrustResult(TrustOutcome.NeedsElevation, "The authentication was cancelled or refused. The system store was not changed."),
            var code => new TrustResult(TrustOutcome.Failed, $"The system store tool failed (exit {code}): {result.Output}"),
        };
    }

    internal Flavor? Detect()
    {
        if (runner.Exists("update-ca-certificates"))
            return Flavor.Debian;
        if (runner.Exists("trust"))
            return Flavor.P11Kit;
        if (runner.Exists("update-ca-trust"))
            return Flavor.RedHat;
        return null;
    }
}
