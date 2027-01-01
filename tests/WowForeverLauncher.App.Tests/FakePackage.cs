using WowForeverLauncher.Core.Certificates;

namespace WowForeverLauncher.App.Tests;

/// <summary>
/// An installed package as players have it: repack\, server\ with the conf files and (empty) server programs, config\my.ini, and the package's
/// own mysql client in mysql\bin. That client is an empty file: the launcher must find it there (nothing comes from PATH), and the tests then
/// run <see cref="FakeMysql"/>, a script that notes each call and answers like the real client.
/// </summary>
internal sealed class FakePackage : IDisposable
{
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    public string Root { get; } = Directory.CreateTempSubdirectory("forever-package-").FullName;
    public string ServerDir => Path.Combine(Root, "server");
    public string CertsDir => Path.Combine(Root, "certs");
    public string PackageMysql => Path.Combine(Root, "mysql", "bin", "mysql" + Exe);
    public string FakeMysql { get; }
    public string MysqlCalls => Path.Combine(Root, "fake", "mysql-calls.txt");

    public FakePackage(bool withCertificates = false)
    {
        Directory.CreateDirectory(Path.Combine(Root, "repack"));
        Directory.CreateDirectory(Path.Combine(Root, "config"));
        Directory.CreateDirectory(Path.Combine(ServerDir, "worldserver.conf.d"));
        Directory.CreateDirectory(Path.GetDirectoryName(PackageMysql)!);
        Directory.CreateDirectory(Path.Combine(Root, "fake"));
        File.WriteAllText(Path.Combine(Root, "config", "my.ini"), "[mysqld]\nport = 3307\n");
        File.WriteAllText(PackageMysql, "");
        File.WriteAllText(Path.Combine(ServerDir, "bnetserver" + Exe), "");
        File.WriteAllText(Path.Combine(ServerDir, "worldserver" + Exe), "");
        File.WriteAllText(Path.Combine(ServerDir, "bnetserver.conf"),
            "LoginDatabaseInfo = \"127.0.0.1;3307;trinity;secret;auth\"\nBindIP = \"127.0.0.1\"\nLoginREST.ExternalAddress = 127.0.0.1\nLoginREST.LocalAddress = 127.0.0.1\n");
        File.WriteAllText(Path.Combine(ServerDir, "worldserver.conf"), "BindIP = \"127.0.0.1\"\nRealmID = 70\n");
        File.WriteAllText(Path.Combine(ServerDir, "worldserver.conf.d", "zz-9-local.conf"), "X = 1\n");

        if (OperatingSystem.IsWindows())
        {
            FakeMysql = Path.Combine(Root, "fake", "mysql-fake.cmd");
            File.WriteAllText(FakeMysql, $"@echo off\r\necho %*>>\"{MysqlCalls}\"\r\necho 1\r\n");
        }
        else
        {
            FakeMysql = Path.Combine(Root, "fake", "mysql-fake");
            File.WriteAllText(FakeMysql, $"#!/bin/sh\necho \"$*\" >> '{MysqlCalls}'\necho 1\n");
            File.SetUnixFileMode(FakeMysql, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        if (withCertificates)
            new CertificateFiles(CertsDir).Write(CertificateGenerator.Create(new CertificateOptions { Portal = "trinity.actual.battle.net" }, DateTimeOffset.UtcNow));
    }

    public int MysqlCallCount => File.Exists(MysqlCalls) ? File.ReadAllLines(MysqlCalls).Length : 0;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
