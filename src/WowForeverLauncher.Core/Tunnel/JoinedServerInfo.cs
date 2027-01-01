using System.Text.Json;
using System.Text.Json.Serialization;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// What a join code adds to a <see cref="ServerEntry"/> that the entry itself cannot hold. Kept in
/// <c>join-servers.json</c> beside settings.json, keyed by server name.
/// </summary>
public sealed record JoinedServerInfo
{
    /// <summary>trycloudflare.com label when this server is reached through a tunnel, else empty.</summary>
    public string Tunnel { get; init; } = "";
    public string Token { get; init; } = "";
    /// <summary>First 16 bytes of the SHA-256 of the server's CA certificate, as in the join code (32 hex characters).</summary>
    public string CaHash { get; init; } = "";

    [JsonIgnore]
    public bool IsTunnel => Tunnel.Length > 0;

    [JsonIgnore]
    public TunnelEndpoint Endpoint => TunnelEndpoint.ForLabel(Tunnel);
}

/// <summary>The side file of <see cref="JoinedServerInfo"/> by server name.</summary>
public sealed class JoinedServerStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly Dictionary<string, JoinedServerInfo> servers;

    private JoinedServerStore(Dictionary<string, JoinedServerInfo> servers) => this.servers = servers;

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(LauncherSettings.DefaultPath)!, "join-servers.json");

    public static JoinedServerStore Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, JoinedServerInfo>>(File.ReadAllText(path), Options) is { } loaded)
            {
                // A tunnel entry with a bad label or token would throw when used; drop it like the Windows launcher does.
                var valid = loaded.Where(e => !e.Value.IsTunnel || (TunnelEndpoint.IsValidLabel(e.Value.Tunnel) && JoinCode.IsValidToken(e.Value.Token)));
                return new JoinedServerStore(new Dictionary<string, JoinedServerInfo>(valid));
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new JoinedServerStore([]);
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(servers, Options));
    }

    public JoinedServerInfo? Get(string serverName) => servers.GetValueOrDefault(serverName);

    public void Set(string serverName, JoinedServerInfo info) => servers[serverName] = info;

    public bool Remove(string serverName) => servers.Remove(serverName);

    /// <summary>Name of the joined server whose CA hash matches, so joining again updates it instead of adding a copy.</summary>
    public string? FindByCaHash(string caHash) =>
        servers.FirstOrDefault(e => e.Value.CaHash.Equals(caHash, StringComparison.OrdinalIgnoreCase)).Key;
}

public static class ServerEntryExtensions
{
    public static JoinedServerInfo? GetJoinInfo(this ServerEntry server, JoinedServerStore store) => store.Get(server.Name);

    public static bool IsTunnel(this ServerEntry server, JoinedServerStore store) => store.Get(server.Name)?.IsTunnel == true;
}
