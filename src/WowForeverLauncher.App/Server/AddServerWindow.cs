using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Settings;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// The original's "Add a server" dialog (MainForm.ShowAddDialog + AddServer + TrustAdded): name, address, portal name, public key and region
/// group of a server somebody else runs. After the dialog the launcher reads the server's certificate authority from its login port and
/// offers to trust it on this PC, then adds the server to the list and picks it.
/// </summary>
public sealed class AddServerWindow : ServerFriendWindow
{
    private const string DefaultKey = "02596F0D0C061A8B30745988FD72C59E29EC367FB0F341F28E0F08D037BAFC69";

    private readonly LauncherSettings _settings;
    private readonly TextBox[] _boxes = new TextBox[5];
    private readonly OutlineText[] _labels = new OutlineText[5], _hints = new OutlineText[5];
    private readonly FButton _add, _cancel;

    private static readonly string[] Keys = ["add.name", "add.address", "add.portal", "add.key", "add.group"];

    /// <summary>
    /// Shows the dialog; when the player adds a server, asks to trust its certificate, appends it to <paramref name="settings"/>, picks it and
    /// saves the settings. Returns the new entry, or null when the dialog was cancelled.
    /// </summary>
    public static async Task<ServerEntry?> Ask(Window owner, LauncherSettings settings)
    {
        var entry = await new AddServerWindow(settings).ShowDialog<ServerEntry?>(owner);
        if (entry is null)
            return null;
        await TrustAddedAsync(owner, entry);
        settings.Servers.Add(entry);
        settings.SelectedServer = entry.Name;
        settings.Save();
        return entry;
    }

    public AddServerWindow() : this(new LauncherSettings())
    {
    }

    private AddServerWindow(LauncherSettings settings)
    {
        _settings = settings;
        string[] defaults = ["", "", "trinity.actual.battle.net", DefaultKey, "8"];
        for (var i = 0; i < 5; i++)
        {
            var y = 192 + i * 51;
            _labels[i] = AddText("", 44, y, 120, 28, 10, SkinPalette.Txt2);
            _labels[i].CenterVertically = true;
            _boxes[i] = AddBox(172, y, 464, 28, points: 10.5);
            _boxes[i].Text = defaults[i];
            _hints[i] = AddText("", 172, y + 30, 464, 19, 8.5, SkinPalette.Txt2);
        }
        _add = AddButton("", 44, 458, 170, 40, (_, _) => OnAdd());
        _cancel = AddButton("", 548, 458, 88, 40, (_, _) => Close(null));
        Opened += (_, _) => _boxes[0].Focus();
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
                OnAdd();
            else if (e.Key == Avalonia.Input.Key.Escape)
                Close(null);
        };
        OnLanguageChanged();
    }

    protected override void OnLanguageChanged()
    {
        FrameTitle = ServerStrings.T("add.title");
        for (var i = 0; i < 5; i++)
        {
            _labels[i].Text = ServerStrings.T(Keys[i]);
            _hints[i].Text = ServerStrings.T(Keys[i] + ".hint");
        }
        _add.Text = ServerStrings.T("add.ok");
        _cancel.Text = ServerStrings.T("add.cancel");
    }

    private async void OnAdd()
    {
        var name = (_boxes[0].Text ?? "").Trim();
        var address = (_boxes[1].Text ?? "").Trim();
        var portal = (_boxes[2].Text ?? "").Trim().ToLowerInvariant();
        var key = (_boxes[3].Text ?? "").Trim().ToUpperInvariant();
        string? error = null;
        if (name.Length == 0)
            error = "add.err.name";
        else if (_settings.Servers.Any(s => s.Name == name))
            error = "add.err.dup";
        else if (address.Length == 0 || Regex.IsMatch(address, @"[\s/]"))
            error = "add.err.address";
        else if (!Regex.IsMatch(portal, @"^[a-z0-9.-]+\.actual\.battle\.net$"))
            error = "add.err.portal";
        else if (!Regex.IsMatch(key, "^[0-9A-F]{64}$"))
            error = "add.err.key";
        else if (!int.TryParse((_boxes[4].Text ?? "").Trim(), out var group) || group is < 2 or > 12 or 9)
            error = "add.err.group";
        if (error is not null)
        {
            await FriendMessage.Info(this, ServerStrings.T(error), ServerStrings.T("add.title"));
            return;
        }
        Close(new ServerEntry { Name = name, Address = address, Portal = portal, PublicKey = key, RegionGroup = int.Parse(_boxes[4].Text!.Trim()), LoginPort = 1119, WorldPort = 8085 });
    }

    // ---- the server's certificate (the original's TrustAdded) -----------------------------------------------------------------

    private static string FriendsDir => Path.Combine(Path.GetDirectoryName(LauncherSettings.DefaultPath)!, "friends");

    /// <summary>The file the CA of a server added by hand is kept in, so removing the server can take the trust back.</summary>
    internal static string CaFile(string caHashPrefix) => Path.Combine(FriendsDir, caHashPrefix[..16].ToLowerInvariant() + ".pem");

    private static async Task TrustAddedAsync(Window owner, ServerEntry server)
    {
        var l = Localizer.Current;
        IReadOnlyList<System.Security.Cryptography.X509Certificates.X509Certificate2> chain;
        try
        {
            chain = await ServerCertificateProbe.FetchChainAsync(server.Address, server.LoginPort, server.Portal, TimeSpan.FromSeconds(6));
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException)
        {
            await FriendMessage.Info(owner, l.T("add.ca.noanswer", server.Address, server.LoginPort, e.Message));
            return;
        }
        ServerCa ca;
        try
        {
            ca = ServerCertificateProbe.FindCa(chain);
        }
        catch (InvalidOperationException e)
        {
            await FriendMessage.Info(owner, l.T("add.ca.bad", server.Name, e.Message));
            return;
        }
        var portalNote = string.Equals(ca.Portal, server.Portal, StringComparison.OrdinalIgnoreCase) ? "" : "\n\n" + l.T("add.ca.portal", ca.Portal, server.Portal);
        var trust = CertificateTrustFactory.CreateDefault();
        if (trust.IsTrusted(ca.Pem))
        {
            if (portalNote.Length > 0)
                await FriendMessage.Info(owner, portalNote.Trim());
            return;
        }
        if (!await FriendMessage.Ask(owner, l.T("add.ca.ask", server.Name, JoinCode.WithColons(ca.Sha256[..32])) + portalNote))
            return;
        try
        {
            var result = await trust.TrustAsync(ca.Pem);
            if (!result.IsOk && !trust.IsTrusted(ca.Pem))
                throw new IOException(l.T("add.ca.trustfail") + " " + result.Message);
            Remember(server, ca);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await FriendMessage.Info(owner, e.Message);
        }
    }

    private static void Remember(ServerEntry server, ServerCa ca)
    {
        try
        {
            Directory.CreateDirectory(FriendsDir);
            File.WriteAllText(CaFile(ca.Sha256), ca.Pem);
            var store = JoinedServerStore.Load();
            store.Set(server.Name, (store.Get(server.Name) ?? new JoinedServerInfo()) with { CaHash = ca.Sha256[..32] });
            store.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Takes back the trust <see cref="Ask"/> gave to the CA with this hash (first 32 hex characters), when it was given here. The launcher's
    /// copy of the CA is deleted only once no store trusts it any more: a take-back that was refused (the password prompt closed) leaves
    /// the copy, so it can be tried again. Null when there was nothing to take back, else the store's answer.
    /// </summary>
    internal static async Task<TrustResult?> Untrust(string caHashPrefix)
    {
        var file = CaFile(caHashPrefix);
        if (!File.Exists(file))
            return null;
        try
        {
            var pem = File.ReadAllText(file);
            var trust = CertificateTrustFactory.CreateDefault();
            var result = trust.IsTrusted(pem) ? await trust.UntrustAsync(pem) : null;
            if (result is null or { IsOk: true })
                File.Delete(file);
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new TrustResult(TrustOutcome.Failed, e.Message);
        }
    }
}
