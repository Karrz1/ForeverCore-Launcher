using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Update;

/// <summary>
/// macOS: what a replaced launcher program needs before it can start. The kernel kills an arm64 program whose code signature is missing or
/// does not match its bytes, and the release asset is signed by the build machine, not for this file name and place: so the new file is signed again
/// ad hoc (<c>codesign --force --sign -</c>), with the entitlements file that sits next to the program (the <c>com.apple.security.cs.debugger</c>
/// that lets the launcher patch the game), and loses the quarantine mark a browser download would have given it.
/// <para>
/// Signing changes the file, so its SHA-256 is no longer the release's. <see cref="WriteInstalled"/> remembers which release asset the signed file came
/// from, and <see cref="EffectiveHash"/> turns the signed file's hash back into the asset's, so the update check does not offer the same release again.
/// </para>
/// </summary>
internal static class MacProgramSigning
{
    public const string EntitlementsFile = "forever-launcher.entitlements";
    public const string QuarantineAttribute = "com.apple.quarantine";
    public const string Codesign = "/usr/bin/codesign";

    [DllImport("libSystem", EntryPoint = "removexattr", SetLastError = true)]
    private static extern int RemoveXattr(string path, string name, int options);

    /// <summary>The entitlements file beside the program, or in the Resources folder of the app bundle the program is in; null when there is none.</summary>
    public static string? FindEntitlements(string programPath)
    {
        var folder = Path.GetDirectoryName(programPath)!;
        return new[] { Path.Combine(folder, EntitlementsFile), Path.Combine(folder, "..", "Resources", EntitlementsFile) }
            .Where(File.Exists).Select(Path.GetFullPath).FirstOrDefault();
    }

    /// <summary>The arguments of codesign for <paramref name="file"/>, which takes the place of <paramref name="programPath"/> (same signing identifier, same entitlements).</summary>
    public static IReadOnlyList<string> CodesignArguments(string file, string programPath, string? entitlements)
    {
        var arguments = new List<string> { "--force", "--sign", "-" };
        if (entitlements is not null)
            arguments.AddRange(["--entitlements", entitlements]);
        arguments.AddRange(["--identifier", Path.GetFileNameWithoutExtension(programPath), file]);
        return arguments;
    }

    /// <summary>Clears the quarantine mark and signs the file; throws <see cref="IOException"/> with codesign's message when that fails (the old program then stays).</summary>
    public static void Prepare(string file, string programPath)
    {
        RemoveXattr(file, QuarantineAttribute, 0); // fails with "no such attribute" for a file nothing quarantined: nothing to do then
        var info = new ProcessStartInfo(Codesign) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in CodesignArguments(file, programPath, FindEntitlements(programPath)))
            info.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(info) ?? throw new IOException("codesign did not start.");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60_000))
            {
                process.Kill();
                throw new IOException("codesign did not finish.");
            }
            if (process.ExitCode != 0)
                throw new IOException($"codesign failed (exit {process.ExitCode}): {(errors.GetAwaiter().GetResult() + output.GetAwaiter().GetResult()).Trim()}");
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new IOException($"codesign could not be started: {e.Message}", e);
        }
    }

    /// <summary>Where the launcher remembers the release asset the installed, signed program came from.</summary>
    public static string MarkerPath => Path.Combine(Path.GetDirectoryName(LauncherSettings.DefaultPath)!, "self-update-installed.txt");

    /// <summary>Records (best effort) that the program whose SHA-256 is now <paramref name="signedSha256"/> is the release asset <paramref name="assetSha256"/>, signed.</summary>
    public static void WriteInstalled(string markerPath, string assetSha256, string signedSha256)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(markerPath)!);
            File.WriteAllText(markerPath, $"{assetSha256.ToLowerInvariant()} {signedSha256.ToLowerInvariant()}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the program is installed; without the note the same release is only offered once more
        }
    }

    /// <summary>
    /// The hash to compare with a release's: the asset's when the program is the one <paramref name="markerText"/> says was installed and signed
    /// (its hash is the second word), else the program's own. A program replaced by hand matches no marker and so counts as it is.
    /// </summary>
    public static string EffectiveHash(string programSha256, string? markerText)
    {
        var words = (markerText ?? "").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length >= 2 && string.Equals(words[1], programSha256, StringComparison.OrdinalIgnoreCase) ? words[0] : programSha256;
    }
}
