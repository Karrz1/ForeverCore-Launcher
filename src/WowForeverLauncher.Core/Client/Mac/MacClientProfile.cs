// By Ashendris, built on Revod's work on the native Mac client.
using System.Text.Json;

namespace WowForeverLauncher.Core.Client.Mac;

/// <summary>
/// The reviewed profile of a client build: exact hashes of the installed executable, the arm64 slice, the keys and
/// the trust bridge (the prepared-binary hash is the reviewer's reference only: codesign output varies by macOS version, so it is not
/// checked). A build with a reviewed profile is checked against it; an unknown build is discovered locally and a fresh profile
/// is generated from the discovery evidence.
/// </summary>
internal sealed record MacClientProfile(
    string Version,
    string SourceSha256,
    string AnalysisArm64Sha256,
    string PreparedBinarySha256,
    string BuildKey,
    string CdnKey,
    string ConstructionSha256,
    string TrustBridgeSha256,
    DateTimeOffset TrustLeafNotAfter,
    string? ProfileSha256 = null,
    string? DiscoverySha256 = null,
    string? TrialBaseVersion = null,
    bool AutomaticallyDiscovered = false)
{
    public static readonly IReadOnlyDictionary<string, MacClientProfile> Known = BuildKnown();

    private static IReadOnlyDictionary<string, MacClientProfile> BuildKnown()
    {
        var list = new Dictionary<string, MacClientProfile>(StringComparer.Ordinal)
        {
            ["1.60.1.70938"] = new MacClientProfile(
                "1.60.1.70938",
                "4bd27e0e22a9fe6c98b233c78d2e01c9dd44606bee19122df0452183ad0ac208",
                "807c9911936c018f09b55aafbab9e47c6024b8e71c286cefcdff3e0bc8e59a5c",
                "ad7389153bc8ffe155e2ca95cd028a36e639c999d9bc09606860b0d7115d47d9",
                "3627b099867bfde3e37a17cf44f69cdc",
                "3363ac656da5f261cdc675ab28b2744c",
                "29ae97b46b2a5c67fbe3148d3ef2531afdf1ec13f60f2c16639ee40a12da1a94",
                "57048e8fc42a9c612d214d3614cb3f6eb5d9768d486e33a2e1bdab58a337ca72",
                DateTimeOffset.Parse("2027-10-17T04:23:37+00:00")),
            ["1.60.1.70959"] = new MacClientProfile(
                "1.60.1.70959",
                "f6b107cb617ef0b68cb3fdd88019342b788f4223f03a2c2190f8a4530810bb3d",
                "729349cbcf1ed8ddc7a74541b3b3a54012030f4ec2d1adefc5ffe09400225314",
                "4faf9df471160a16e6805e114da09b2ceda6b2dc3fb82397afe2cdced3c5d205",
                "ad887adcf63b8746155dd40e1930b80f",
                "4831465d4b6a7db3302338ab0f1ac231",
                "d25502842a5821b68ddd87c4bfa4c02f1da3bed4821a374e26319ec3ae2b7b5d",
                "57048e8fc42a9c612d214d3614cb3f6eb5d9768d486e33a2e1bdab58a337ca72",
                DateTimeOffset.Parse("2027-10-17T04:23:37+00:00")),
            ["1.60.1.71427"] = new MacClientProfile(
                "1.60.1.71427",
                "44f86984e9dc1fd1372cd5dc1380973b7f8d55a134a30d1ff28d51860ad27206",
                "b50a1fe841d0d96aae43d5bab0533cacd945b1c7af5f45ac168ac47d4dedc6d3",
                "5fc5553514c376601be30325ac3636e8e473efab0da6a0c6c24ff9ee30eb9c55",
                "8ef148828ac83e009f604e5db1c4eddb",
                "a5bee1bb8d8c1d424b443a4a22437d02",
                "4aa9e2734aa32725f2435261301d8013446a2aa991e3c920e98b7703d0375b9f",
                "57048e8fc42a9c612d214d3614cb3f6eb5d9768d486e33a2e1bdab58a337ca72",
                DateTimeOffset.Parse("2027-10-17T04:23:37+00:00")),
        };
        return list;
    }

    /// <summary>The reviewed profile of <paramref name="version"/>, or null when the version has none.</summary>
    public static MacClientProfile? KnownFor(string version) =>
        Known.TryGetValue(version, out var profile) ? profile : null;

    public string ToJson()
    {
        var record = new Dictionary<string, object?>
        {
            ["version"] = Version,
            ["source_sha256"] = SourceSha256,
            ["analysis_arm64_sha256"] = AnalysisArm64Sha256,
            ["prepared_binary_sha256"] = PreparedBinarySha256,
            ["build_key"] = BuildKey,
            ["cdn_key"] = CdnKey,
            ["construction_sha256"] = ConstructionSha256,
            ["trust_bridge_sha256"] = TrustBridgeSha256,
            ["trust_leaf_not_after"] = TrustLeafNotAfter.ToString("O"),
        };
        if (ProfileSha256 is not null) record["profile_sha256"] = ProfileSha256;
        if (DiscoverySha256 is not null) record["discovery_sha256"] = DiscoverySha256;
        if (TrialBaseVersion is not null) record["trial_base_version"] = TrialBaseVersion;
        if (AutomaticallyDiscovered) record["automatically_discovered"] = true;
        return JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true });
    }

    public static MacClientProfile FromJson(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        return new MacClientProfile(
            Version: root.GetProperty("version").GetString()!,
            SourceSha256: root.GetProperty("source_sha256").GetString()!,
            AnalysisArm64Sha256: root.GetProperty("analysis_arm64_sha256").GetString()!,
            PreparedBinarySha256: root.GetProperty("prepared_binary_sha256").GetString()!,
            BuildKey: root.GetProperty("build_key").GetString()!,
            CdnKey: root.GetProperty("cdn_key").GetString()!,
            ConstructionSha256: root.GetProperty("construction_sha256").GetString()!,
            TrustBridgeSha256: root.GetProperty("trust_bridge_sha256").GetString()!,
            TrustLeafNotAfter: DateTimeOffset.Parse(root.GetProperty("trust_leaf_not_after").GetString()!),
            ProfileSha256: root.TryGetProperty("profile_sha256", out var p) ? p.GetString() : null,
            DiscoverySha256: root.TryGetProperty("discovery_sha256", out var d) ? d.GetString() : null,
            TrialBaseVersion: root.TryGetProperty("trial_base_version", out var t) ? t.GetString() : null,
            AutomaticallyDiscovered: root.TryGetProperty("automatically_discovered", out var a) && a.GetBoolean());
    }
}
