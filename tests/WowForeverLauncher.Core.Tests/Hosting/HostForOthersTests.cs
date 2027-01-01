using System.Net;
using System.Net.NetworkInformation;
using WowForeverLauncher.Core.Certificates;
using WowForeverLauncher.Core.Hosting;
using WowForeverLauncher.Core.Tests.Certificates;

namespace WowForeverLauncher.Core.Tests.Hosting;

public class ConfEditorTests
{
    private readonly SimpleConfEditor _conf = new();

    [Fact]
    public void ReplacesTheKeyAndKeepsEverythingElse()
    {
        using var dir = new TempDir();
        var path = dir.File("a.conf");
        File.WriteAllText(path, "# BindIP = \"commented\"\r\nBindIP = \"127.0.0.1\"\r\nOther = 1\r\n");
        _conf.Set(path, "BindIP", "\"0.0.0.0\"");
        Assert.Equal("# BindIP = \"commented\"\r\nBindIP = \"0.0.0.0\"\r\nOther = 1\r\n", File.ReadAllText(path));
        Assert.Equal("\"0.0.0.0\"", _conf.Get(path, "BindIP"));
        Assert.Equal("1", _conf.Get(path, "Other"));
        Assert.Null(_conf.Get(path, "Missing"));
    }

    [Fact]
    public void AppendsAMissingKeyAndDoesNotTouchMissingFiles()
    {
        using var dir = new TempDir();
        var path = dir.File("a.conf");
        File.WriteAllText(path, "A = 1");
        _conf.Set(path, "B", "2");
        Assert.Equal("A = 1\nB = 2\n", File.ReadAllText(path));
        _conf.Set(dir.File("none.conf"), "B", "2");
        Assert.False(File.Exists(dir.File("none.conf")));
        Assert.Null(_conf.Get(dir.File("none.conf"), "B"));
    }

    [Fact]
    public void LeavesAnUpToDateFileAlone()
    {
        using var dir = new TempDir();
        var path = dir.File("a.conf");
        File.WriteAllText(path, "A = 1\n");
        var time = File.GetLastWriteTimeUtc(path);
        File.SetLastWriteTimeUtc(path, time.AddHours(-1));
        _conf.Set(path, "A", "1");
        Assert.Equal(time.AddHours(-1), File.GetLastWriteTimeUtc(path));
    }
}

public class HostForOthersTests
{
    private sealed class FakeRealms : IRealmListEditor
    {
        public List<RealmAddresses> Calls { get; } = [];
        public string? Fail { get; set; }

        public Task SetAsync(RealmAddresses addresses, CancellationToken cancel = default)
        {
            if (Fail is not null)
                throw new InvalidOperationException(Fail);
            Calls.Add(addresses);
            return Task.CompletedTask;
        }
    }

    private static string MakeServer(TempDir dir, bool localBind = false)
    {
        File.WriteAllText(dir.File("bnetserver.conf"), "BindIP = \"127.0.0.1\"\nLoginREST.ExternalAddress = 127.0.0.1\nLoginREST.LocalAddress = 127.0.0.1\n");
        File.WriteAllText(dir.File("worldserver.conf"), "BindIP = \"127.0.0.1\"\n");
        Directory.CreateDirectory(dir.File("worldserver.conf.d"));
        File.WriteAllText(dir.File("worldserver.conf.d/zz-9-local.conf"), localBind ? "BindIP = \"127.0.0.1\"\nX = 1\n" : "X = 1\n");
        return dir.Path;
    }

    private static readonly LanInfo Lan = new("192.168.1.20", "255.255.255.0");

    [Fact]
    public async Task TurnOnOpensTheServersAndSetsTheRealm()
    {
        using var dir = new TempDir();
        var server = MakeServer(dir, localBind: true);
        var realms = new FakeRealms();
        var host = new HostForOthers(new SimpleConfEditor(), realms);

        var report = await host.TurnOnAsync(server, "trinity.actual.battle.net", "203.0.113.7", Lan, "26.1.2.3", 70);

        Assert.True(report.IsOk, string.Join("; ", report.Problems));
        Assert.True(HostForOthers.IsBound(new SimpleConfEditor(), server));
        Assert.Contains("BindIP = \"0.0.0.0\"", File.ReadAllText(dir.File("worldserver.conf")));
        Assert.Contains("BindIP = \"0.0.0.0\"", File.ReadAllText(dir.File("worldserver.conf.d/zz-9-local.conf")));
        var bnet = File.ReadAllText(dir.File("bnetserver.conf"));
        Assert.Contains("LoginREST.ExternalAddress = trinity.actual.battle.net", bnet);
        Assert.Contains("LoginREST.LocalAddress = trinity.actual.battle.net", bnet);
        Assert.Equal(new RealmAddresses(70, "203.0.113.7", "192.168.1.20", "255.255.255.0", "26.1.2.3"), Assert.Single(realms.Calls));
    }

    [Fact]
    public async Task LocalConfIsTouchedOnlyWhenItAlreadySetsBindIp()
    {
        using var dir = new TempDir();
        var server = MakeServer(dir);
        await new HostForOthers(new SimpleConfEditor(), new FakeRealms()).TurnOnAsync(server, "trinity.actual.battle.net", "203.0.113.7", Lan, null, 70);
        Assert.Equal("X = 1\n", File.ReadAllText(dir.File("worldserver.conf.d/zz-9-local.conf")));
    }

    [Fact]
    public async Task TurnOffMakesTheServerLocalAgain()
    {
        using var dir = new TempDir();
        var server = MakeServer(dir);
        var realms = new FakeRealms();
        var host = new HostForOthers(new SimpleConfEditor(), realms);
        await host.TurnOnAsync(server, "trinity.actual.battle.net", "203.0.113.7", Lan, null, 70);
        var report = await host.TurnOffAsync(server, 70);
        Assert.True(report.IsOk);
        Assert.False(HostForOthers.IsBound(new SimpleConfEditor(), server));
        Assert.Contains("BindIP = \"127.0.0.1\"", File.ReadAllText(dir.File("worldserver.conf")));
        Assert.Equal(new RealmAddresses(70, "127.0.0.1", "127.0.0.1", "255.255.255.0", null), realms.Calls[^1]);
    }

    [Fact]
    public async Task ReportsMissingFilesAndRealmFailures()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("bnetserver.conf"), "BindIP = \"127.0.0.1\"\n");
        var realms = new FakeRealms { Fail = "MySQL (realmlist): down" };
        var report = await new HostForOthers(new SimpleConfEditor(), realms).TurnOnAsync(dir.Path, "trinity.actual.battle.net", "203.0.113.7", Lan, null, 70);
        Assert.False(report.IsOk);
        Assert.Contains(report.Problems, p => p.Contains("worldserver.conf was not found"));
        Assert.Contains("MySQL (realmlist): down", report.Problems);
        Assert.Contains(report.Done, d => d.Contains("bnetserver.conf"));
    }

    [Fact]
    public async Task SyncDoesNothingWhenOffAndLooksUpTheAddressWhenOn()
    {
        using var dir = new TempDir();
        var server = MakeServer(dir);
        var realms = new FakeRealms();
        var host = new HostForOthers(new SimpleConfEditor(), realms);
        var state = new HostingState { ServerDir = server, On = false };
        Task<string?> Public(CancellationToken _) => Task.FromResult<string?>("198.51.100.4");

        Assert.True((await host.SyncAsync(state, Public, Lan)).IsOk);
        Assert.Empty(realms.Calls);

        state.On = true;
        await host.SyncAsync(state, Public, Lan);
        Assert.Equal("198.51.100.4", realms.Calls.Single().Address);

        state.Mode = AddressMode.Lan;
        await host.SyncAsync(state, Public, Lan);
        Assert.Equal("192.168.1.20", realms.Calls[^1].Address);

        state.Mode = AddressMode.Custom;
        state.CustomAddress = "myserver.duckdns.org";
        await host.SyncAsync(state, Public, Lan);
        Assert.Equal("myserver.duckdns.org", realms.Calls[^1].Address);

        state.Mode = AddressMode.Auto;
        Assert.False((await host.SyncAsync(state, _ => Task.FromResult<string?>(null), Lan)).IsOk);
        Assert.False((await host.SyncAsync(state, Public, null)).IsOk);
    }

    [Fact]
    public void InstallerPointsTheServerAtTheGeneratedFiles()
    {
        using var dir = new TempDir();
        var server = MakeServer(dir);
        var files = new CertificateFiles(dir.File("certs"));
        Assert.True(CertificateInstaller.PointServerAt(new SimpleConfEditor(), server, files));
        var conf = new SimpleConfEditor();
        Assert.Equal($"\"{files.ChainPath}\"", conf.Get(dir.File("bnetserver.conf"), "CertificatesFile"));
        Assert.Equal($"\"{files.ServerKeyPath}\"", conf.Get(dir.File("bnetserver.conf"), "PrivateKeyFile"));
        Assert.False(CertificateInstaller.PointServerAt(conf, dir.File("empty"), files));
    }

    [Fact]
    public void StateRoundTrips()
    {
        using var dir = new TempDir();
        var path = HostingState.DefaultPath(Path.Combine(dir.Path, "settings.json"));
        Assert.Equal(Path.Combine(dir.Path, "hosting.json"), path);
        Assert.False(HostingState.Load(path).On);
        new HostingState { On = true, Mode = AddressMode.Custom, CustomAddress = "a.example.com", VpnAddress = "26.0.0.1", RealmId = 5 }.Save(path);
        var loaded = HostingState.Load(path);
        Assert.True(loaded.On);
        Assert.Equal(AddressMode.Custom, loaded.Mode);
        Assert.Equal("a.example.com", loaded.CustomAddress);
        Assert.Equal(5, loaded.RealmId);
        File.WriteAllText(path, "{ broken");
        Assert.False(HostingState.Load(path).On);
    }
}

public class RealmListEditorTests
{
    [Fact]
    public void BuildsOnlyValidatedStatements()
    {
        Assert.True(MysqlCliRealmListEditor.BuildSql(new RealmAddresses(70, "203.0.113.7", "192.168.1.2", "255.255.255.0", null), out var sql, out _));
        Assert.Equal("UPDATE realmlist SET address='203.0.113.7', localAddress='192.168.1.2', localSubnetMask='255.255.255.0', address3=NULL WHERE id=70; SELECT COUNT(*) FROM realmlist WHERE id=70", sql);
        Assert.True(MysqlCliRealmListEditor.BuildSql(new RealmAddresses(70, "a.duckdns.org", "192.168.1.2", "255.255.255.0", "26.1.1.1"), out sql, out _));
        Assert.Contains("address3='26.1.1.1'", sql);
        Assert.False(MysqlCliRealmListEditor.BuildSql(new RealmAddresses(70, "x'; DROP TABLE realmlist; --", "192.168.1.2", "255.255.255.0", null), out _, out _));
        Assert.False(MysqlCliRealmListEditor.BuildSql(new RealmAddresses(70, "1.2.3.4", "192.168.1.2", "255.255.255.0", "evil"), out _, out _));
        Assert.False(MysqlCliRealmListEditor.BuildSql(new RealmAddresses(0, "1.2.3.4", "192.168.1.2", "255.255.255.0", null), out _, out _));
    }

    private static string FakeMysql(TempDir dir, string output, int exit = 0)
    {
        var path = dir.File("mysql");
        File.WriteAllText(path, $"#!/bin/sh\n{{ echo \"ARGS:$*\"; echo \"OPTFILE:${{1#--defaults-file=}}\"; cat \"${{1#--defaults-file=}}\"; }} > '{dir.File("seen")}'\necho '{output}'\nexit {exit}\n");
        Unix.Mode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static string Conf(TempDir dir, string info)
    {
        var path = dir.File("bnetserver.conf");
        File.WriteAllText(path, $"LoginDatabaseInfo = \"{info}\"\n");
        return path;
    }

    [Fact]
    public async Task RunsMysqlWithTheConfConnectionAndThePasswordInAPrivateOptionFile()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var dir = new TempDir();
        var editor = new MysqlCliRealmListEditor(Conf(dir, "127.0.0.1;3306;acore;s3cret;forever_auth"), new SimpleConfEditor(), FakeMysql(dir, "1"));
        await editor.SetAsync(new RealmAddresses(70, "203.0.113.7", "192.168.1.2", "255.255.255.0", null));
        var seen = File.ReadAllText(dir.File("seen"));
        Assert.Matches("ARGS:--defaults-file=\\S+ -h 127.0.0.1 -P 3306 -u acore -N -B forever_auth -e UPDATE realmlist SET address='203.0.113.7'", seen);
        Assert.Contains("[client]\npassword=\"s3cret\"", seen);
        Assert.DoesNotMatch("ARGS:.*s3cret", seen);
        var optionFile = seen.Split('\n').First(l => l.StartsWith("OPTFILE:"))["OPTFILE:".Length..];
        Assert.False(File.Exists(optionFile));   // removed again
    }

    [Fact]
    public async Task UsesTheSocketForHostDot()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var dir = new TempDir();
        var editor = new MysqlCliRealmListEditor(Conf(dir, ".;/run/mysqld/mysqld.sock;acore;pw;auth"), new SimpleConfEditor(), FakeMysql(dir, "1"));
        await editor.SetAsync(new RealmAddresses(70, "203.0.113.7", "192.168.1.2", "255.255.255.0", null));
        Assert.Matches("ARGS:--defaults-file=\\S+ --socket=/run/mysqld/mysqld.sock -u acore", File.ReadAllText(dir.File("seen")));
    }

    [Fact]
    public async Task FailsClearly()
    {
        if (OperatingSystem.IsWindows())
            return;
        using var dir = new TempDir();
        var addresses = new RealmAddresses(70, "203.0.113.7", "192.168.1.2", "255.255.255.0", null);
        var conf = Conf(dir, "127.0.0.1;3306;acore;pw;auth");
        var noRow = await Assert.ThrowsAsync<InvalidOperationException>(() => new MysqlCliRealmListEditor(conf, new SimpleConfEditor(), FakeMysql(dir, "0")).SetAsync(addresses));
        Assert.Contains("no realm 70", noRow.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new MysqlCliRealmListEditor(conf, new SimpleConfEditor(), FakeMysql(dir, "", 1)).SetAsync(addresses));
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => new MysqlCliRealmListEditor(conf, new SimpleConfEditor(), dir.File("nope")).SetAsync(addresses));
        Assert.Contains("was not found", missing.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new MysqlCliRealmListEditor(Conf(dir, "short"), new SimpleConfEditor(), FakeMysql(dir, "1")).SetAsync(addresses));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new MysqlCliRealmListEditor(dir.File("none.conf"), new SimpleConfEditor(), FakeMysql(dir, "1")).SetAsync(addresses));
    }
}

public class HostNetworkTests
{
    private static LanCandidate Card(string name, NetworkInterfaceType type, string ip, bool gateway = true) => new(name, type, gateway, ip, "255.255.255.0");

    [Fact]
    public void RealCardsBeatVirtualOnesWithARouter()
    {
        var lan = HostNetwork.Choose([
            Card("tailscale0", NetworkInterfaceType.Tunnel, "100.64.0.2"),
            Card("docker0", NetworkInterfaceType.Ethernet, "172.17.0.1"),
            Card("enp3s0", NetworkInterfaceType.Ethernet, "192.168.1.20"),
        ]);
        Assert.Equal(new LanInfo("192.168.1.20", "255.255.255.0"), lan);
    }

    [Fact]
    public void VirtualCardIsUsedWhenItIsTheOnlyOne()
    {
        Assert.Equal("10.8.0.2", HostNetwork.Choose([Card("tun0", NetworkInterfaceType.Tunnel, "10.8.0.2")])!.Ip);
    }

    [Fact]
    public void SkipsCardsWithoutRouterAndLinkLocalAddresses()
    {
        Assert.Null(HostNetwork.Choose([Card("enp3s0", NetworkInterfaceType.Ethernet, "192.168.1.20", gateway: false), Card("wlan0", NetworkInterfaceType.Wireless80211, "169.254.3.4")]));
        Assert.Null(HostNetwork.Choose([]));
    }

    private sealed class Handler(Func<string, (HttpStatusCode, string)> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = reply(request.RequestUri!.Host);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task PublicIpComesFromTheFirstServiceThatAnswersWithAnAddress()
    {
        using var http = new HttpClient(new Handler(host => host == "api.ipify.org" ? (HttpStatusCode.OK, "<html>blocked</html>") : (HttpStatusCode.OK, "198.51.100.9\n")));
        Assert.Equal("198.51.100.9", await HostNetwork.LookupPublicIpAsync(http));
        using var none = new HttpClient(new Handler(_ => (HttpStatusCode.InternalServerError, "")));
        Assert.Null(await HostNetwork.LookupPublicIpAsync(none));
    }

    [Theory]
    [InlineData("203.0.113.7", true)]
    [InlineData("999.1.1.1", false)]
    [InlineData("a.b", false)]
    public void Ipv4Check(string text, bool expected) => Assert.Equal(expected, HostNetwork.IsIpv4(text));

    [Theory]
    [InlineData("myserver.duckdns.org", true)]
    [InlineData("203.0.113.7", true)]
    [InlineData("-bad", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    public void HostAddressCheck(string text, bool expected) => Assert.Equal(expected, HostNetwork.IsHostAddress(text));
}
