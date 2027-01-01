using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>Turns a decoded, reachable join code into a server in the launcher's list.</summary>
public static class ServerJoiner
{
    /// <summary>
    /// Adds the server (or updates the one already joined with the same CA hash), records its tunnel details in
    /// <paramref name="store"/> and selects it. Caller saves settings and store.
    /// </summary>
    public static ServerEntry Apply(LauncherSettings settings, JoinedServerStore store, JoinCode code, JoinResolution resolution)
    {
        var caHash = Convert.ToHexString(code.CaHash.AsSpan(0, 16));
        var existingName = store.FindByCaHash(caHash);
        var entry = existingName == null ? null : settings.Servers.FirstOrDefault(s => s.Name == existingName && !s.IsLocal);
        if (entry == null)
        {
            var baseName = code.Name.Length > 0 ? code.Name : code.Tunnel ?? code.Address!;
            entry = new ServerEntry { Name = UniqueName(settings, baseName) };
            settings.Servers.Add(entry);
        }

        entry.Address = resolution.Address;
        if (resolution.Ca is { } ca)
            entry.Portal = ca.Portal;   // the name the host's certificate carries: the game must reach the server under it
        entry.PublicKey = code.PublicKey.ToUpperInvariant();
        entry.RegionGroup = code.RegionGroup;
        entry.LoginPort = 1119;
        entry.RestPort = 8081;
        entry.WorldPort = 8085;
        store.Set(entry.Name, new JoinedServerInfo
        {
            Tunnel = resolution.Tunnel ?? "",
            Token = resolution.Token ?? "",
            CaHash = caHash,
        });
        settings.SelectedServer = entry.Name;
        return entry;
    }

    private static string UniqueName(LauncherSettings settings, string name)
    {
        var candidate = name;
        for (var n = 2; settings.Servers.Any(s => s.Name == candidate); n++)
            candidate = $"{name} ({n})";
        return candidate;
    }
}
