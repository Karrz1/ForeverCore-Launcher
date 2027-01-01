using System.Text.Json;

namespace WowForeverLauncher.Core.Hosting;

public enum AddressMode
{
    /// <summary>The internet address is looked up at every apply, so it follows a changing address.</summary>
    Auto,
    /// <summary>Only players in the home network: this PC's LAN address.</summary>
    Lan,
    /// <summary>An address or name typed by the host (dynamic DNS name, VPN address).</summary>
    Custom,
}

/// <summary>What the host chose in the "host for friends" window; kept in a small JSON file next to the launcher settings.</summary>
public sealed class HostingState
{
    public bool On { get; set; }
    public string ServerName { get; set; } = "";
    /// <summary>Folder with bnetserver.conf and worldserver.conf.</summary>
    public string ServerDir { get; set; } = "";
    /// <summary>Folder that holds chain.pem, server.key, ca.pem and ca.key.</summary>
    public string CertsDir { get; set; } = "";
    public string Portal { get; set; } = Certificates.CertificateGenerator.DefaultPortal;
    public AddressMode Mode { get; set; } = AddressMode.Auto;
    public string CustomAddress { get; set; } = "";
    /// <summary>This PC's address in a shared VPN network (Radmin VPN, ZeroTier), handed out besides the main address.</summary>
    public string VpnAddress { get; set; } = "";
    public int RealmId { get; set; } = 70;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static string DefaultPath(string settingsPath) => Path.Combine(Path.GetDirectoryName(settingsPath)!, "hosting.json");

    public static HostingState Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<HostingState>(File.ReadAllText(path), Options) ?? new HostingState();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new HostingState();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}

public sealed record HostingReport(IReadOnlyList<string> Done, IReadOnlyList<string> Problems)
{
    public bool IsOk => Problems.Count == 0;
}

/// <summary>
/// The launcher's part of "host for friends": the servers listen on every network card, hand out this PC's address in the realm list and
/// use the portal name for the login page. Conf files go through <see cref="IConfEditor"/>, the realm list through
/// <see cref="IRealmListEditor"/>. The server must be restarted for the conf changes to take effect; the player's firewall / router
/// must let TCP <see cref="Ports"/> in (the Windows rule is made with <see cref="FirewallRule"/>).
/// </summary>
public sealed class HostForOthers(IConfEditor conf, IRealmListEditor realms)
{
    public static string BnetConf(string serverDir) => Path.Combine(serverDir, "bnetserver.conf");
    public static string WorldConf(string serverDir) => Path.Combine(serverDir, "worldserver.conf");
    public static string LocalConf(string serverDir) => Path.Combine(serverDir, "worldserver.conf.d", "zz-9-local.conf");

    /// <summary>True while the login server listens for other PCs.</summary>
    public static bool IsBound(IConfEditor conf, string serverDir) => conf.Get(BnetConf(serverDir), "BindIP")?.Trim('"') == "0.0.0.0";

    public static IReadOnlyList<int> Ports(int login, int rest, int world) => [login, rest, world];

    public async Task<HostingReport> TurnOnAsync(string serverDir, string portal, string address, LanInfo lan, string? vpnAddress, int realmId, CancellationToken cancel = default)
    {
        var done = new List<string>();
        var problems = new List<string>();
        SetBindIp(serverDir, "0.0.0.0", portal, done, problems);
        await SetRealmAsync(new RealmAddresses(realmId, address, lan.Ip, lan.Mask, string.IsNullOrEmpty(vpnAddress) ? null : vpnAddress), done, problems, cancel);
        return new HostingReport(done, problems);
    }

    public async Task<HostingReport> TurnOffAsync(string serverDir, int realmId, CancellationToken cancel = default)
    {
        var done = new List<string>();
        var problems = new List<string>();
        SetBindIp(serverDir, "127.0.0.1", null, done, problems);
        await SetRealmAsync(new RealmAddresses(realmId, "127.0.0.1", "127.0.0.1", "255.255.255.0", null), done, problems, cancel);
        return new HostingReport(done, problems);
    }

    /// <summary>Applies the state again (the internet address may have changed, an update may have rewritten the conf files). Does nothing when hosting is off.</summary>
    public async Task<HostingReport> SyncAsync(HostingState state, Func<CancellationToken, Task<string?>> publicIp, LanInfo? lan, CancellationToken cancel = default)
    {
        if (!state.On)
            return new HostingReport([], []);
        if (lan is null)
            return new HostingReport([], ["No network card with a router was found."]);
        var address = await ResolveAddressAsync(state, lan, publicIp, cancel);
        if (address is null)
            return new HostingReport([], ["Could not look up your internet address."]);
        return await TurnOnAsync(state.ServerDir, state.Portal, address, lan, state.VpnAddress, state.RealmId, cancel);
    }

    public static async Task<string?> ResolveAddressAsync(HostingState state, LanInfo lan, Func<CancellationToken, Task<string?>> publicIp, CancellationToken cancel = default) => state.Mode switch
    {
        AddressMode.Lan => lan.Ip,
        AddressMode.Custom => HostNetwork.IsHostAddress(state.CustomAddress) ? state.CustomAddress : null,
        _ => await publicIp(cancel),
    };

    private void SetBindIp(string serverDir, string ip, string? portal, List<string> done, List<string> problems)
    {
        var value = $"\"{ip}\"";
        foreach (var file in new[] { BnetConf(serverDir), WorldConf(serverDir) })
        {
            if (!File.Exists(file))
            {
                problems.Add($"{file} was not found.");
                continue;
            }
            conf.Set(file, "BindIP", value);
            done.Add($"BindIP = {value} in {Path.GetFileName(file)}");
        }
        // the player's own settings file is read last; changed only when it already sets BindIP, since that line would win
        var local = LocalConf(serverDir);
        if (conf.Get(local, "BindIP") is not null)
        {
            conf.Set(local, "BindIP", value);
            done.Add($"BindIP = {value} in {Path.GetFileName(local)}");
        }
        // The login page address bnetserver gives each player must be the portal name: the certificate is only valid for that name.
        var bnet = BnetConf(serverDir);
        if (portal is not null && File.Exists(bnet))
        {
            foreach (var key in new[] { "LoginREST.ExternalAddress", "LoginREST.LocalAddress" })
                conf.Set(bnet, key, portal);
            done.Add($"LoginREST addresses = {portal}");
        }
    }

    private async Task SetRealmAsync(RealmAddresses addresses, List<string> done, List<string> problems, CancellationToken cancel)
    {
        try
        {
            await realms.SetAsync(addresses, cancel);
            done.Add($"Realm {addresses.RealmId} hands out {addresses.Address} (home network: {addresses.LocalAddress})");
        }
        catch (InvalidOperationException e)
        {
            problems.Add(e.Message);
        }
    }
}
