using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Setup;

/// <summary>What the certificate step did.</summary>
/// <param name="Generated">New CA and server certificate were made.</param>
/// <param name="Renewed">The server certificate was made again under the CA that was already there.</param>
/// <param name="Reused">The files that were there were fine and are used as they are.</param>
/// <param name="ConfChanged">bnetserver.conf was changed: a running login server must restart.</param>
/// <param name="Trusted">The store of this PC trusts the CA now.</param>
public sealed record CertificateOutcome(string Dir, bool Generated, bool Renewed, bool Reused, bool ConfChanged, bool Trusted, string? CaSha256);

public sealed partial class SetupEngine
{
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    private enum CertificateFilesState { Missing, Fine, NeedsRenewal, Unusable }

    /// <summary>
    /// Makes sure the server has a certificate the game accepts: reuses valid files, makes the server certificate again when it is
    /// stale (the CA stays, so players who trust it need nothing new), makes a CA and certificate when there are none, points
    /// bnetserver.conf at the files and has the certificate store of this PC trust the CA. Running it again changes nothing.
    /// </summary>
    /// <param name="replaceUnusable">Files that cannot be used (damaged, not limited to actual.battle.net, expired CA) are replaced only when this is true; else the step asks first.</param>
    public async Task<SetupResult<CertificateOutcome>> EnsureCertificatesAsync(SetupState state, bool replaceUnusable = false, CancellationToken cancel = default)
    {
        if (!state.ServerWanted)
        {
            return state.Record(SetupStep.Certificates, Result<CertificateOutcome>(SetupStatus.Skipped,
                "No server on this PC, so no certificate is made.", null,
                "When you join a friend's server, its friend kit sets the certificate up."));
        }
        var portal = state.Portal.Trim().ToLowerInvariant();
        if (!CertificateGenerator.IsValidPortal(portal))
        {
            return state.Record(SetupStep.Certificates, Result<CertificateOutcome>(SetupStatus.Failed,
                $"\"{state.Portal}\" is not a valid portal name.", null, $"It must end in .{CertificateGenerator.Domain}, for example {CertificateGenerator.DefaultPortal}."));
        }

        var files = new CertificateFiles(state.EffectiveCertsDir);
        var now = services.Now();
        var (existing, why) = Inspect(files, portal, now);
        if (existing == CertificateFilesState.Unusable && !replaceUnusable)
        {
            return state.Record(SetupStep.Certificates, Result(SetupStatus.NeedsConfirmation,
                $"The certificate files in {files.Directory} cannot be used: {why}",
                new CertificateOutcome(files.Directory, false, false, false, false, false, null),
                "Make a new certificate authority and certificate? The old files are replaced. A friend who trusted the old authority needs a new friend kit, " +
                "and this PC keeps trusting the old one until you remove it."));
        }

        bool generated = false, renewed = false;
        var steps = new List<string>();
        try
        {
            switch (existing)
            {
                case CertificateFilesState.Missing or CertificateFilesState.Unusable:
                    var bundle = await Task.Run(() => CertificateGenerator.Create(new CertificateOptions { Portal = portal }, now), cancel);
                    files.Write(bundle);
                    generated = true;
                    steps.Add($"made a certificate authority and a certificate for {portal} in {files.Directory}");
                    break;
                case CertificateFilesState.NeedsRenewal:
                    var server = await Task.Run(() => CertificateGenerator.IssueServer(files.ReadCaPem(), File.ReadAllText(files.CaKeyPath), portal, now), cancel);
                    files.WriteServer(server);
                    renewed = true;
                    steps.Add($"made the certificate for {portal} again under the same authority ({why})");
                    break;
                default:
                    steps.Add($"kept the certificate in {files.Directory}");
                    break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return state.Record(SetupStep.Certificates, Result<CertificateOutcome>(SetupStatus.Failed,
                $"The certificate files could not be written to {files.Directory}: {e.Message}", null,
                "Choose a folder you may write in."));
        }

        var outcome = new CertificateOutcome(files.Directory, generated, renewed, !generated && !renewed, false, false, files.ReadCaSha256());

        var pointed = PointServerAt(state.Server, files, out var confChanged, out var confProblem);
        outcome = outcome with { ConfChanged = confChanged };
        if (pointed) steps.Add(confChanged ? "pointed bnetserver.conf at the files" : "bnetserver.conf already points at the files");

        var caPem = files.ReadCaPem();
        TrustResult trust;
        try
        {
            trust = services.Trust.IsTrusted(caPem)
                ? TrustResult.Ok($"already trusted in {services.Trust.Description}")
                : await services.Trust.TrustAsync(caPem, cancel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            trust = new TrustResult(TrustOutcome.Failed, e.Message);
        }
        if (trust.IsOk)
        {
            outcome = outcome with { Trusted = true };
            steps.Add($"the authority is trusted in {services.Trust.Description}");
        }

        var summary = Capitalize(string.Join("; ", steps)) + ".";
        if (!pointed)
        {
            return state.Record(SetupStep.Certificates, Result(SetupStatus.Failed, summary + " " + confProblem, outcome,
                $"Set CertificatesFile = \"{Path.GetFullPath(files.ChainPath)}\" and PrivateKeyFile = \"{Path.GetFullPath(files.ServerKeyPath)}\" in {state.Server.LoginConfPath} yourself."));
        }
        if (!trust.IsOk)
        {
            return state.Record(SetupStep.Certificates, Result(SetupStatus.Failed,
                summary + $" This PC does not trust the authority yet, so the game will refuse the server's certificate.", outcome, trust.Message));
        }
        if (confProblem.Length > 0)
            return state.Record(SetupStep.Certificates, Result(SetupStatus.Warning, summary, outcome, confProblem));
        return state.Record(SetupStep.Certificates, Result(SetupStatus.Ok, summary, outcome,
            confChanged ? "Restart the login server (if it runs) so it uses the certificate." : null));
    }

    /// <summary>
    /// Sets the certificate lines of bnetserver.conf. False (and <paramref name="problem"/>) when that is not possible; true with a
    /// <paramref name="problem"/> when a later conf file overrides the lines.
    /// </summary>
    private bool PointServerAt(ServerSettings server, CertificateFiles files, out bool changed, out string problem)
    {
        changed = false;
        problem = "";
        var conf = server.LoginConfPath;
        if (!File.Exists(conf))
        {
            problem = $"{conf} was not found.";
            return false;
        }
        try
        {
            var before = (services.Conf.Get(conf, "CertificatesFile"), services.Conf.Get(conf, "PrivateKeyFile"));
            if (Path.GetFullPath(conf) == Path.GetFullPath(HostForOthers.BnetConf(server.ServerDir)))
                CertificateInstaller.PointServerAt(services.Conf, server.ServerDir, files);
            else
            {
                services.Conf.Set(conf, "CertificatesFile", $"\"{Path.GetFullPath(files.ChainPath)}\"");
                services.Conf.Set(conf, "PrivateKeyFile", $"\"{Path.GetFullPath(files.ServerKeyPath)}\"");
            }
            changed = before != (services.Conf.Get(conf, "CertificatesFile"), services.Conf.Get(conf, "PrivateKeyFile"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = $"{conf} could not be changed: {e.Message}";
            return false;
        }

        var effective = ServerConfFile.Load(conf);
        if (effective.Get("CertificatesFile") != Path.GetFullPath(files.ChainPath) || effective.Get("PrivateKeyFile") != Path.GetFullPath(files.ServerKeyPath))
            problem = $"A file in {conf}.d sets CertificatesFile or PrivateKeyFile too, and it wins over {Path.GetFileName(conf)}. Change it there.";
        return true;
    }

    private (CertificateFilesState State, string Why) Inspect(CertificateFiles files, string portal, DateTimeOffset now)
    {
        if (!files.Exists)
        {
            var partial = new[] { files.ChainPath, files.ServerKeyPath, files.CaCertPath, files.CaKeyPath }.Any(File.Exists);
            return partial ? (CertificateFilesState.Unusable, "some of the four files are missing") : (CertificateFilesState.Missing, "");
        }
        try
        {
            using var ca = X509Certificate2.CreateFromPem(files.ReadCaPem());
            using var leaf = files.ReadServerCertificate();
            if (CertificateInspector.CheckCa(ca) is { } refused)
                return (CertificateFilesState.Unusable, refused);
            if (new DateTimeOffset(ca.NotAfter) <= now)
                return (CertificateFilesState.Unusable, "the certificate authority has expired");
            if (!CertificateInspector.SignedBy(leaf, ca))
                return (CertificateFilesState.Unusable, "the server certificate was not signed by this authority");
            if (!ServerKeyMatches(files, leaf))
                return (CertificateFilesState.Unusable, "server.key does not belong to the server certificate");

            if (CertificateInspector.LeafName(leaf) != portal)
                return (CertificateFilesState.NeedsRenewal, $"it was for {CertificateInspector.LeafName(leaf) ?? "another name"}");
            if (CertificateInspector.VerifyAgainst(leaf, ca, now) != ChainVerdict.Trusted || new DateTimeOffset(leaf.NotAfter) - now < RenewBefore)
                return (CertificateFilesState.NeedsRenewal, "it had expired or was about to");
            if (leaf.NotAfter - leaf.NotBefore > TimeSpan.FromDays(CertificateGenerator.MaxServerDays))
                return (CertificateFilesState.NeedsRenewal, "it lasted longer than clients accept");
            return (CertificateFilesState.Fine, "");
        }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException)
        {
            return (CertificateFilesState.Unusable, e.Message);
        }
    }

    private static bool ServerKeyMatches(CertificateFiles files, X509Certificate2 leaf)
    {
        using var key = RSA.Create();
        key.ImportFromPem(File.ReadAllText(files.ServerKeyPath));
        using var certKey = leaf.GetRSAPublicKey();
        return certKey is not null && certKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(key.ExportSubjectPublicKeyInfo());
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
