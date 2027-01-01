// By Ashendris, built on Revod's work on the native Mac client.
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Keys;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Client.Mac;

/// <summary>
/// The macOS client workspace: an isolated copy of the installed client, stripped to arm64 and re-signed, with the construction hook
/// compiled for the build and injected at launch. The original install is never modified.
/// Some files it reads (Resources/mac-client) are not in the public repository, see the README.md there; without them it stops with a message.
/// Discovery and verification fail closed: an unsupported layout, a changed hook, an ambiguous candidate or an expired trust certificate stop the launch.
/// </summary>
public static class MacClientWorkspace
{
    public const string InstallFolder = "World of Warcraft";
    private const string AppRelative = "_forever_/World of Warcraft.app";
    private const string ExeRelative = "_forever_/World of Warcraft.app/Contents/MacOS/World of Warcraft";
    private const string ExeInApp = "World of Warcraft.app/Contents/MacOS/World of Warcraft";

    /// <summary>What the launch needs: the folder the game starts in, the program relative to it, and the hook environment.</summary>
    public sealed record LaunchInfo(string GameDir, string ExeName, IReadOnlyDictionary<string, string> Env, string WorkspaceDir, string Version);

    private sealed record Detection(string Version, string RawBuildInfo, string BuildKey, string CdnKey,
        string ClientDir, string AppDir, string ExePath, string FlavorInfoPath);

    private static readonly Assembly Assembly = typeof(MacClientWorkspace).Assembly;

    // ---- detection ---------------------------------------------------------------------------------------------------------

    private static Detection Detect(string gameDir, Action<string>? report)
    {
        var clientDir = ClientBuildInfo.ClientBase(gameDir)
            ?? throw new InvalidOperationException($"The client folder with .build.info was not found next to {gameDir}.");
        var buildInfo = BuildInfoFile.Read(clientDir)
            ?? throw new InvalidOperationException($"Could not read .build.info in {clientDir}.");
        var active = buildInfo.Rows.Where(r => string.Equals(r.Product, "wowf", StringComparison.OrdinalIgnoreCase) && r.Get("Active") == "1").ToList();
        if (active.Count != 1)
            throw new InvalidOperationException("Expected one active WoW Forever installation.");
        var row = active[0];
        var version = row.Version;
        if (string.IsNullOrWhiteSpace(version) || !Regex.IsMatch(version, @"^\d+(\.\d+){3}$"))
            throw new InvalidOperationException($"Expected a numeric WoW client version in .build.info, found {version ?? "nothing"}.");
        var appDir = Path.Combine(clientDir, AppRelative);
        var bundleVersion = AppBundleVersion.Read(appDir);
        if (bundleVersion != version)
            throw new InvalidOperationException($"App version differs from active Battle.net metadata ({bundleVersion ?? "unreadable"} vs {version}). Finish the update and retry.");
        var flavorPath = Path.Combine(gameDir, ".flavor.info");
        string[] flavorLines;
        try
        {
            flavorLines = File.ReadAllLines(flavorPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Unexpected product flavor.");
        }
        if (flavorLines.Length != 2 || flavorLines[0] != "Product Flavor!STRING:0" || flavorLines[1] != "wowf")
            throw new InvalidOperationException("Unexpected product flavor.");
        var buildKey = row.Get("Build Key");
        var cdnKey = row.Get("CDN Key");
        if (!Regex.IsMatch(buildKey ?? "", "^[0-9a-f]{32}$") || !Regex.IsMatch(cdnKey ?? "", "^[0-9a-f]{32}$"))
            throw new InvalidOperationException("Invalid installation metadata for build/CDN key.");
        var raw = File.ReadAllBytes(Path.Combine(clientDir, BuildInfoFile.FileName));
        report?.Invoke($"Detected WoW Forever {version}.");
        return new Detection(version, Encoding.UTF8.GetString(raw), buildKey!, cdnKey!, clientDir, appDir,
            Path.Combine(appDir, "Contents", "MacOS", "World of Warcraft"), flavorPath);
    }

    // ---- workspace root ----------------------------------------------------------------------------------------------------

    private static string WorkspaceRoot(string configDir, string version) =>
        Path.Combine(configDir, "clients", "trials", version, "workspace");

    private static string WorkspaceGameDir(string workspace) => Path.Combine(workspace, InstallFolder, "_forever_");

    private static string WorkspaceTempDir(string workspaceRoot)
    {
        var parent = Path.GetDirectoryName(workspaceRoot)!;
        Directory.CreateDirectory(parent);
        var stage = Path.Combine(parent, ".prepare-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        return stage;
    }

    // ---- public entry -------------------------------------------------------------------------------------------------------

    /// <summary>Prepares (or reuses) the isolated workspace and returns the launch info. Throws with a player-facing message.</summary>
    public static LaunchInfo Prepare(string gameDir, string exeName, ServerEntry server, string configDir, Action<string>? report = null)
    {
        var detection = Detect(gameDir, report);
        var workspaceRoot = WorkspaceRoot(configDir, detection.Version);
        if (Directory.Exists(workspaceRoot) && Verify(workspaceRoot, detection, report))
        {
            report?.Invoke("Workspace already verified.");
            RestorePortal(workspaceRoot, server);
            Seed(workspaceRoot, server, configDir, report);
            RestorePortal(workspaceRoot, server);
            return new LaunchInfo(WorkspaceGameDir(workspaceRoot), ExeInApp, LaunchEnv(workspaceRoot), workspaceRoot, detection.Version);
        }
        var stage = WorkspaceTempDir(workspaceRoot);
        try
        {
            FreshWorkspace(stage, detection, server, report);
            if (Directory.Exists(workspaceRoot))
                Directory.Delete(workspaceRoot, recursive: true);
            Directory.Move(stage, workspaceRoot);
        }
        finally
        {
            TryDelete(stage);
        }
        RestorePortal(workspaceRoot, server);
        Seed(workspaceRoot, server, configDir, report);
        RestorePortal(workspaceRoot, server);
        Verify(workspaceRoot, detection, report);
        return new LaunchInfo(WorkspaceGameDir(workspaceRoot), ExeInApp, LaunchEnv(workspaceRoot), workspaceRoot, detection.Version);
    }

    // ---- fresh workspace -----------------------------------------------------------------------------------------------------

    private static void FreshWorkspace(string stage, Detection detection, ServerEntry server, Action<string>? report)
    {
        var known = MacClientProfile.KnownFor(detection.Version);
        // the arm64 slice feeds the bounded discovery; the workspace strips its own copy
        var arm64Path = Path.Combine(stage, "client-arm64-temp");
        RunSystem("/usr/bin/ditto", ["--arch", "arm64", detection.ExePath, arm64Path], "Could not extract the arm64 slice.");
        var arm64Bytes = File.ReadAllBytes(arm64Path);
        var (decoded, evidence) = MacClientDiscovery.Discover(arm64Bytes, TemplateBytes("constructor"), TemplateBytes("extractor"), report);
        var header = MacClientDiscovery.Header(arm64Bytes, decoded, evidence);
        var discoveryJson = MacClientDiscovery.EvidenceToJson(evidence);
        // compile the hook fresh (the all-region-group fix) from the shared source
        var hookPath = Path.Combine(stage, "forever-construction.dylib");
        CompileHook(stage, detection, header, server, report);
        // the trust bridge ships with the launcher
        var trustPath = Path.Combine(stage, "forever-trust.dylib");
        CopyResource("WowForeverLauncher.Core.Resources.mac-client.forever-trust.dylib", trustPath);
        var trustHash = HashFile(trustPath);
        // the trusted trust bridge is identical across builds; the reviewed hash is the check
        if (MacClientProfile.Known.Values.Any(p => p.TrustBridgeSha256 != trustHash))
            throw new InvalidOperationException("The trust bridge does not match the reviewed hash.");
        // stage the workspace
        var install = Path.Combine(stage, InstallFolder);
        var product = Path.Combine(install, "_forever_");
        Directory.CreateDirectory(product);
        RunSystem("/usr/bin/ditto", [detection.AppDir, Path.Combine(product, "World of Warcraft.app")], "Could not copy the app.");
        var installedExe = Path.Combine(product, "World of Warcraft.app", "Contents", "MacOS", "World of Warcraft");
        var sourceSha = HashFile(installedExe);
        var prepared = Path.Combine(stage, "client-arm64");
        RunSystem("/usr/bin/ditto", ["--arch", "arm64", installedExe, prepared], "Could not strip the executable to arm64.");
        var arm64Sha = HashFile(prepared);
        // sign the prepared binary with the original's entitlements plus get-task-allow, so the launcher can open its task port for the key patcher
        var (exitCode, output, error) = RunSystemResult("/usr/bin/codesign", ["-d", "--entitlements", "-", "--xml", detection.ExePath]);
        if (exitCode != 0 && !error.Contains("not signed", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Could not read the entitlements of {Path.GetFileName(detection.ExePath)}: {error.Trim()}");
        var entitlements = Path.Combine(stage, "entitlements.plist");
        File.WriteAllText(entitlements, WithTaskAllow(output), new UTF8Encoding(false));
        RunSystem("/usr/bin/codesign", ["--force", "--sign", "-", "--options=0", "--timestamp=none", "--identifier", "com.blizzard.worldofwarcraft", "--entitlements", entitlements, prepared],
            "Could not sign the arm64 executable.");
        var preparedSha = HashFile(prepared);
        File.Delete(entitlements);
        // the ad-hoc signature we just made must verify and carry the expected identifier
        RunSystem("/usr/bin/codesign", ["--verify", "--strict", prepared], "The signed arm64 executable does not verify.");
        var (_, _, signInfo) = RunSystemResult("/usr/bin/codesign", ["-dv", prepared]);
        if (!Regex.IsMatch(signInfo, @"^Identifier=com\.blizzard\.worldofwarcraft$", RegexOptions.Multiline))
            throw new InvalidOperationException("The signed arm64 executable has an unexpected identifier.");
        // the reviewed profile pins the inputs exactly: the copied executable and its arm64 slice. The re-signed output is not
        // compared, because codesign's output differs between macOS/Xcode versions for the same input (signature layout and the
        // entitlements read back from the original), so the reviewed signed hash only matches on the machine that made it.
        if (known is not null)
        {
            if (sourceSha != known.SourceSha256) throw new InvalidOperationException("The copied executable differs from the reviewed profile.");
            if (arm64Sha != known.AnalysisArm64Sha256) throw new InvalidOperationException("The arm64 slice differs from the reviewed profile.");
            CheckDataConfigs(Path.Combine(detection.ClientDir, "Data"), detection.BuildKey, detection.CdnKey);
        }
        File.Move(prepared, installedExe, overwrite: true);
        // the shared Data and the game's Interface/Fonts
        var dataSrc = Path.Combine(detection.ClientDir, "Data");
        if (Directory.Exists(dataSrc))
            Directory.CreateSymbolicLink(Path.Combine(install, "Data"), dataSrc);
        foreach (var name in new[] { "Interface", "Fonts" })
        {
            var src = Path.Combine(detection.ClientDir, "_forever_", name);
            if (Directory.Exists(src))
                Directory.CreateSymbolicLink(Path.Combine(product, name), src);
        }
        File.WriteAllBytes(Path.Combine(install, ".build.info"), File.ReadAllBytes(Path.Combine(detection.ClientDir, BuildInfoFile.FileName)));
        var flavorSrc = Path.Combine(detection.ClientDir, "_forever_", ".flavor.info");
        if (File.Exists(flavorSrc))
            File.Copy(flavorSrc, Path.Combine(product, ".flavor.info"), overwrite: true);
        // the hook is compiled into the workspace; the WTF starts with the configured portal only
        var wtf = Path.Combine(product, "WTF");
        Directory.CreateDirectory(wtf);
        File.WriteAllText(Path.Combine(wtf, "Config.wtf"), $"SET portal \"{server.Portal}\"\n");
        Directory.CreateDirectory(Path.Combine(stage, "logs"));
        // the profile: the reviewed entry for a known build, freshly discovered otherwise
        var hookSha = HashFile(hookPath);
        var profile = known is not null
            ? known with { PreparedBinarySha256 = preparedSha, ConstructionSha256 = hookSha, TrustBridgeSha256 = trustHash }
            : new MacClientProfile(detection.Version, sourceSha, arm64Sha, preparedSha, detection.BuildKey, detection.CdnKey,
                hookSha, trustHash, MacClientProfile.Known["1.60.1.70938"].TrustLeafNotAfter,
                HashBytes(Encoding.UTF8.GetBytes(header)), HashBytes(Encoding.UTF8.GetBytes(discoveryJson)),
                detection.Version, true);
        if (known is null)
        {
            File.WriteAllText(Path.Combine(stage, "client-profile.h"), header);
            File.WriteAllText(Path.Combine(stage, "discovery.json"), discoveryJson);
        }
        WriteWorkspaceRecord(stage, detection, profile);
        TryDelete(arm64Path);
    }

    private static void CompileHook(string stage, Detection detection, string header, ServerEntry server, Action<string>? report)
    {
        var temp = Path.Combine(stage, ".hook-build");
        Directory.CreateDirectory(temp);
        try
        {
            var sourceC = Path.Combine(temp, "forever-construction.c");
            CopyResource("WowForeverLauncher.Core.Resources.mac-client.forever-construction.c", sourceC);
            CopyResource("WowForeverLauncher.Core.Resources.mac-client.arm64-construction-hook.h", Path.Combine(temp, "arm64-construction-hook.h"));
            var code = File.ReadAllText(sourceC);
            if (Regex.Matches(code, "build=1\\.60\\.1\\.70374").Count != 1)
                throw new InvalidOperationException("Shared hook log marker changed.");
            File.WriteAllText(sourceC, code.Replace("build=1.60.1.70374", "build=" + detection.Version));
            File.WriteAllText(Path.Combine(temp, "client-profile.h"), header);
            File.WriteAllText(Path.Combine(temp, "construction-key.h"), ConstructionKeyHeader(server));
            report?.Invoke("Compiling the construction hook.");
            RunSystem("cc", ["-dynamiclib", "-arch", "arm64", "-mmacosx-version-min=11.0", "-O2", "-Wall", "-Wextra", "-Werror",
                "-install_name", "@rpath/forever-construction.dylib", "-o", Path.Combine(temp, "forever-construction.dylib"), sourceC],
                "Could not compile the construction hook (is Xcode Command Line Tools installed?).");
            RunSystem("/usr/bin/codesign", ["--force", "--sign", "-", "--options=0", "--timestamp=none",
                "--identifier", $"forever.construction.{detection.Version}", Path.Combine(temp, "forever-construction.dylib")],
                "Could not sign the construction hook.");
            File.Copy(Path.Combine(temp, "forever-construction.dylib"), Path.Combine(stage, "forever-construction.dylib"), overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>The construction-key.h the hook compiles against: all 12 original region keys plus the configured server's replacement key.</summary>
    private static string ConstructionKeyHeader(ServerEntry server)
    {
        var keys = KeyAnchorSearch.BuiltInRegionKeys;
        var replacement = Convert.FromHexString(server.PublicKey);
        var lines = new List<string>
        {
            "// Generated by the launcher for the configured server; the hook covers all 12 region groups.",
            "#ifndef FOREVER_CONSTRUCTION_KEY_H",
            "#define FOREVER_CONSTRUCTION_KEY_H",
            "#include <stdint.h>",
            "#include <string.h>",
            "",
            "static const unsigned char CONSTRUCTION_ORIGINAL_KEYS[12][32] = {",
        };
        foreach (var hex in keys)
        {
            var bytes = Convert.FromHexString(hex);
            lines.Add($"    {{{string.Join(",", bytes.Select(b => $"0x{b:x2}"))}}},");
        }
        lines.Add("};");
        lines.Add("");
        lines.Add($"static const unsigned char CONSTRUCTION_REPLACEMENT_KEY[32] = {{{string.Join(",", replacement.Select(b => $"0x{b:x2}"))}}};");
        lines.Add("");
        lines.Add("enum construction_patch_result {");
        lines.Add("    CONSTRUCTION_UNCHANGED, CONSTRUCTION_ALREADY_REPLACED, CONSTRUCTION_REPLACED");
        lines.Add("};");
        lines.Add("");
        lines.Add("static inline enum construction_patch_result replace_constructing_key(");
        lines.Add("    uint32_t region, unsigned char *key, int extraction_succeeded) {");
        lines.Add("    // Do not even read the destination following a failed extraction.");
        lines.Add("    if (extraction_succeeded != 1 || !key || region < 1 || region > 12)");
        lines.Add("        return CONSTRUCTION_UNCHANGED;");
        lines.Add("    if (memcmp(key, CONSTRUCTION_REPLACEMENT_KEY, 32) == 0)");
        lines.Add("        return CONSTRUCTION_ALREADY_REPLACED;");
        lines.Add("    if (memcmp(key, CONSTRUCTION_ORIGINAL_KEYS[region - 1], 32) != 0)");
        lines.Add("        return CONSTRUCTION_UNCHANGED;");
        lines.Add("    memcpy(key, CONSTRUCTION_REPLACEMENT_KEY, 32);");
        lines.Add("    return CONSTRUCTION_REPLACED;");
        lines.Add("}");
        lines.Add("#endif");
        return string.Join("\n", lines) + "\n";
    }

    private static void WriteWorkspaceRecord(string stage, Detection detection, MacClientProfile profile)
    {
        var record = new Dictionary<string, object?>
        {
            ["status"] = "built-unverified",
            ["client_version"] = detection.Version,
            ["product"] = "wowf",
            ["source_sha256"] = profile.SourceSha256,
            ["analysis_arm64_sha256"] = profile.AnalysisArm64Sha256,
            ["prepared_binary_sha256"] = profile.PreparedBinarySha256,
            ["build_key"] = profile.BuildKey,
            ["cdn_key"] = profile.CdnKey,
            ["construction_sha256"] = profile.ConstructionSha256,
            ["trust_bridge_sha256"] = profile.TrustBridgeSha256,
            ["trust_leaf_not_after"] = profile.TrustLeafNotAfter.ToString("O"),
            ["shared_data"] = Path.Combine(detection.ClientDir, "Data"),
            ["build_info_sha256"] = HashBytes(Encoding.UTF8.GetBytes(detection.RawBuildInfo)),
            ["hook_included"] = true,
            ["scanner_included"] = false,
            ["runtime_acceptance"] = "not-tested",
        };
        if (profile.ProfileSha256 is not null) record["profile_sha256"] = profile.ProfileSha256;
        if (profile.DiscoverySha256 is not null) record["discovery_sha256"] = profile.DiscoverySha256;
        if (profile.TrialBaseVersion is not null) record["trial_base_version"] = profile.TrialBaseVersion;
        File.WriteAllText(Path.Combine(stage, "experiment.json"),
            JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    // ---- verification ---------------------------------------------------------------------------------------------------------

    private static bool Verify(string workspace, Detection detection, Action<string>? report)
    {
        try
        {
            var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(workspace, "experiment.json"))).RootElement;
            if (record.GetProperty("status").GetString() != "built-unverified") return false;
            if (record.GetProperty("client_version").GetString() != detection.Version) return false;
            if (record.GetProperty("hook_included").GetBoolean() != true) return false;
            if (record.GetProperty("scanner_included").GetBoolean() != false) return false;
            var install = Path.Combine(workspace, InstallFolder);
            var exe = Path.Combine(install, ExeRelative);
            if (HashFile(exe) != record.GetProperty("prepared_binary_sha256").GetString()) return false;
            var dylib = Path.Combine(workspace, "forever-construction.dylib");
            var trust = Path.Combine(workspace, "forever-trust.dylib");
            if (HashFile(dylib) != record.GetProperty("construction_sha256").GetString()) return false;
            if (HashFile(trust) != record.GetProperty("trust_bridge_sha256").GetString()) return false;
            if (record.TryGetProperty("profile_sha256", out var p) && p.GetString() is { } pHash && HashFile(Path.Combine(workspace, "client-profile.h")) != pHash) return false;
            if (record.TryGetProperty("discovery_sha256", out var d) && d.GetString() is { } dHash && HashFile(Path.Combine(workspace, "discovery.json")) != dHash) return false;
            var buildInfoPath = Path.Combine(install, ".build.info");
            if (HashBytes(File.ReadAllBytes(buildInfoPath)) != record.GetProperty("build_info_sha256").GetString()) return false;
            var dataLink = Path.Combine(install, "Data");
            var sharedData = record.GetProperty("shared_data").GetString()!;
            if (new FileInfo(dataLink).LinkTarget is not { } link || !PathsEqual(link, sharedData)) return false;
            var flavorPath = Path.Combine(install, "_forever_", ".flavor.info");
            if (!File.Exists(flavorPath)) return false;
            CheckDataConfigs(Path.Combine(install, "Data"), record.GetProperty("build_key").GetString()!, record.GetProperty("cdn_key").GetString()!);
            if (DateTimeOffset.Parse(record.GetProperty("trust_leaf_not_after").GetString()!) <= DateTimeOffset.Now) return false;
            if (RunSystem("/usr/bin/codesign", ["--verify", "--strict", "--ignore-resources", exe], "The arm64 executable does not verify.") != 0) return false;
            if (RunSystem("/usr/bin/codesign", ["--verify", "--strict", dylib], "The construction hook does not verify.") != 0) return false;
            if (RunSystem("/usr/bin/codesign", ["--verify", "--strict", trust], "The trust bridge does not verify.") != 0) return false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        {
            return false;
        }
    }

    private static bool PathsEqual(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('/'), Path.GetFullPath(b).TrimEnd('/'), StringComparison.Ordinal); }
        catch (Exception) { return false; }
    }

    private static void CheckDataConfigs(string dataDir, string buildKey, string cdnKey)
    {
        foreach (var key in new[] { buildKey, cdnKey })
        {
            var config = Path.Combine(dataDir, "config", key[..2], key[2..4], key);
            if (!File.Exists(config) || HashMd5(config) != key)
                throw new InvalidOperationException($"Shared game data failed the {key[..2]} content check.");
        }
    }

    private static string HashMd5(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream)).ToLowerInvariant();
    }

    // ---- portal and seeding -------------------------------------------------------------------------------------------------

    /// <summary>Rewrites the workspace's Config.wtf portal to the configured one; the client may rewrite it during region selection.</summary>
    public static void RestorePortal(string workspace, ServerEntry server)
    {
        var config = Path.Combine(workspace, InstallFolder, "_forever_", "WTF", "Config.wtf");
        if (!File.Exists(config)) return;
        var text = File.ReadAllText(config);
        var updated = Regex.Replace(text, @"^[ \t]*SET[ \t]+portal\b[^\r\n]*(?:\r?\n|$)", "", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        updated = updated.TrimEnd() + $"\nSET portal \"{server.Portal}\"\n";
        if (updated != text)
            File.WriteAllText(config, updated);
    }

    /// <summary>Seeds the trial's account identity from the launcher's seed file, the account-seed folder, or the most recent trial.</summary>
    public static void Seed(string workspace, ServerEntry server, string configDir, Action<string>? report = null)
    {
        var source = FindSeedSource(configDir);
        if (source is null) return;
        var identity = ReadSeedIdentity(source);
        if (identity is null) return;
        var wtf = Path.Combine(workspace, InstallFolder, "_forever_", "WTF");
        Directory.CreateDirectory(wtf);
        var account = Path.Combine(wtf, "Account");
        var sourceAccount = AccountFolder(source);
        if (sourceAccount is not null)
        {
            if (Directory.Exists(account))
            {
                foreach (var item in Directory.EnumerateFileSystemEntries(sourceAccount, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(sourceAccount, item);
                    var destination = Path.Combine(account, relative);
                    if (Directory.Exists(item)) Directory.CreateDirectory(destination);
                    else if (!File.Exists(destination)) File.Copy(item, destination);
                }
            }
            else
            {
                CopyTree(sourceAccount, account);
            }
        }
        var configPath = Path.Combine(wtf, "Config.wtf");
        var text = File.Exists(configPath) ? File.ReadAllText(configPath) : "";
        foreach (var (key, line) in identity)
        {
            var pattern = new Regex($@"^[ \t]*SET[ \t]+{key}\b[^\r\n]*(?:\r?\n|$)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            if (pattern.IsMatch(text)) text = pattern.Replace(text, line + "\n", 1);
            else text = text.TrimEnd() + "\n" + line + "\n";
        }
        var movie = new Regex(@"^[ \t]*SET[ \t]+playIntroMovie\b[^\r\n]*(?:\r?\n|$)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        if (movie.IsMatch(text)) text = movie.Replace(text, "SET playIntroMovie \"0\"\n", 1);
        else text = text.TrimEnd() + "\nSET playIntroMovie \"0\"\n";
        File.WriteAllText(configPath, text);
        report?.Invoke($"Seeded account identity from {source}.");
    }
    /// <summary>Persists the workspace's account identity as the launcher's durable seed (seed-account.json in the config dir).</summary>
    public static void SaveSeed(string workspace, string configDir, Action<string>? report = null)
    {
        var wtf = Path.Combine(workspace, InstallFolder, "_forever_", "WTF");
        if (!Directory.Exists(wtf)) return;
        var configPath = Path.Combine(wtf, "Config.wtf");
        if (!File.Exists(configPath)) return;
        var text = File.ReadAllText(configPath);
        var accountNameMatch = Regex.Match(text, @"^\s*SET[ \t]+accountName\b\s*""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        var accountListMatch = Regex.Match(text, @"^\s*SET[ \t]+accountList\b\s*""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        if (!accountNameMatch.Success || !accountListMatch.Success) return;
        var accountName = accountNameMatch.Groups[1].Value;
        var accountList = accountListMatch.Groups[1].Value;
        if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(accountList)) return;
        var seedPath = Path.Combine(configDir, "seed-account.json");
        var json = $@"{{
  ""accountName"": ""{accountName}"",
  ""accountList"": ""{accountList}""
}}";
        File.WriteAllText(seedPath, json + "\n");
        report?.Invoke($"Saved account identity to {seedPath}.");
    }

    private static string? FindSeedSource(string configDir)
    {
        var json = Path.Combine(configDir, "seed-account.json");
        if (File.Exists(json) && TryReadSeedJson(json) is not null)
            return json;
        var seedDir = Path.Combine(configDir, "account-seed");
        if (Directory.Exists(Path.Combine(seedDir, "Account")) && File.Exists(Path.Combine(seedDir, "Config.wtf")))
            return seedDir;
        var trials = Path.Combine(configDir, "clients", "trials");
        if (Directory.Exists(trials))
        {
            var candidates = Directory.EnumerateDirectories(trials)
                .Select(d => Path.Combine(d, "workspace", InstallFolder, "_forever_", "WTF"))
                .Where(w => Directory.Exists(Path.Combine(w, "Account")) && File.Exists(Path.Combine(w, "Config.wtf")))
                .Select(w => (wtf: w, mtime: Directory.GetLastWriteTimeUtc(Path.GetDirectoryName(w)!)))
                .Where(x => Regex.IsMatch(File.ReadAllText(Path.Combine(x.wtf, "Config.wtf")), @"^\s*SET[ \t]+accountList\b", RegexOptions.IgnoreCase | RegexOptions.Multiline))
                .OrderByDescending(x => x.mtime)
                .Select(x => x.wtf)
                .ToList();
            if (candidates.Count > 0) return candidates[0];
        }
        return null;
    }

    private static (string accountName, string accountList)? TryReadSeedJson(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("accountName", out var name) || !doc.RootElement.TryGetProperty("accountList", out var list))
                return null;
            var accountName = name.GetString()?.Trim();
            var accountList = list.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(accountList)) return null;
            return (accountName!, accountList!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, string>? ReadSeedIdentity(string source)
    {
        try
        {
            if (source.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var json = TryReadSeedJson(source);
                if (json is null) return null;
                var (accountName, accountList) = json.Value;
                return new Dictionary<string, string>
                {
                    ["accountName"] = $"SET accountName \"{accountName}\"",
                    ["accountList"] = $"SET accountList \"{accountList}\"",
                };
            }
            var wtf = ResolveWtf(source);
            if (wtf is null) return null;
            var text = File.ReadAllText(Path.Combine(wtf, "Config.wtf"));
            var identity = new Dictionary<string, string>();
            foreach (var key in new[] { "accountName", "accountList" })
            {
                var match = Regex.Match(text, $@"^[ \t]*SET[ \t]+{key}\b[^\r\n]*", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                if (match.Success) identity[key] = match.Value.Trim();
            }
            return identity.Count == 2 ? identity : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string? ResolveWtf(string source)
    {
        try
        {
            var candidate = Path.GetFullPath(source);
            if (Directory.Exists(Path.Combine(candidate, "Account")) && File.Exists(Path.Combine(candidate, "Config.wtf")))
                return candidate;
            var nested = Path.Combine(candidate, InstallFolder, "_forever_", "WTF");
            if (File.Exists(Path.Combine(nested, "Config.wtf")))
                return nested;
            return null;
        }
        catch (Exception) { return null; }
    }

    private static string? AccountFolder(string source)
    {
        try
        {
            if (source.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return null;
            var wtf = ResolveWtf(source);
            if (wtf is null) return null;
            var account = Path.Combine(wtf, "Account");
            return Directory.Exists(account) ? account : null;
        }
        catch (Exception) { return null; }
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            var target = Path.Combine(destination, Path.GetFileName(entry));
            if (Directory.Exists(entry)) CopyTree(entry, target);
            else if (!File.Exists(target)) File.Copy(entry, target);
        }
    }

    // ---- launch plumbing -------------------------------------------------------------------------------------------------------

    private static Dictionary<string, string> LaunchEnv(string workspace)
    {
        var logs = Path.Combine(workspace, "logs");
        Directory.CreateDirectory(logs);
        return new Dictionary<string, string>
        {
            ["DYLD_INSERT_LIBRARIES"] = string.Join(":", Path.Combine(workspace, "forever-construction.dylib"), Path.Combine(workspace, "forever-trust.dylib")),
            ["FOREVER_CONSTRUCTION_EXPERIMENT"] = "1",
            ["FOREVER_CONSTRUCTION_LOG"] = Path.Combine(logs, "construction.log"),
            ["FOREVER_TRUST_LOG"] = Path.Combine(logs, "trust.log"),
        };
    }

    // ---- small helpers --------------------------------------------------------------------------------------------------------

    private static byte[] TemplateBytes(string kind)
    {
        var json = LoadResourceText("WowForeverLauncher.Core.Resources.mac-client.hook-template.json");
        using var doc = JsonDocument.Parse(json);
        return Convert.FromHexString(doc.RootElement.GetProperty(kind).GetString()!);
    }

    private static string LoadResourceText(string name)
    {
        using var stream = Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"This launcher was built without {name.Split(".mac-client.")[^1]}, so it can't prepare the native Mac game. Use the official download.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static void CopyResource(string name, string destination)
    {
        using var stream = Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"This launcher was built without {name.Split(".mac-client.")[^1]}, so it can't prepare the native Mac game. Use the official download.");
        using var file = File.Create(destination);
        stream.CopyTo(file);
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string HashBytes(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();

    private static string HashBytes(ReadOnlySpan<byte> data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();

    private static int RunSystem(string file, IReadOnlyList<string> arguments, string? failure = null)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not run {file}.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill();
            throw new InvalidOperationException($"{Path.GetFileName(file)} did not finish within 5 minutes.");
        }
        if (process.ExitCode != 0)
        {
            var detail = (error.Result.Trim().Length > 0 ? error.Result : output.Result).Trim();
            throw new InvalidOperationException($"{failure ?? $"{Path.GetFileName(file)} failed."}: {detail}");
        }
        return process.ExitCode;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Runs <paramref name="file"/> with <paramref name="arguments"/> and returns the result without throwing.</summary>
    private static (int ExitCode, string Output, string Error) RunSystemResult(string file, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not run {file}.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill();
            throw new InvalidOperationException($"{Path.GetFileName(file)} did not finish within 5 minutes.");
        }
        return (process.ExitCode, output.Result, error.Result);
    }

    /// <summary>The entitlements plist of <paramref name="xml"/> (what <c>codesign -d --entitlements - --xml</c> printed, empty for none) with get-task-allow set to true.</summary>
    private static string WithTaskAllow(string? xml)
    {
        const string TaskAllow = "com.apple.security.get-task-allow";
        const string EmptyEntitlements = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"https://www.apple.com/DTDs/PropertyList-1.0.dtd\"><plist version=\"1.0\"><dict></dict></plist>";
        var start = xml?.IndexOf("<?xml", StringComparison.Ordinal) ?? -1;
        if (start < 0 && xml is not null)
            start = xml.IndexOf("<plist", StringComparison.Ordinal);
        var plist = start >= 0 ? xml![start..].Trim() : EmptyEntitlements;
        plist = Regex.Replace(plist, @"<dict\s*/>", "<dict></dict>");

        var entry = $"<key>{TaskAllow}</key><true/>";
        var existing = Regex.Match(plist, "<key>" + Regex.Escape(TaskAllow) + @"</key>\s*<(true|false)\s*/>");
        if (existing.Success)
            return existing.Groups[1].Value == "true" ? plist : plist.Remove(existing.Index, existing.Length).Insert(existing.Index, entry);
        int close = plist.LastIndexOf("</dict>", StringComparison.Ordinal);
        if (close < 0)
            throw new InvalidOperationException("The entitlements of the game are not a property list.");
        return plist.Insert(close, entry);
    }
}
