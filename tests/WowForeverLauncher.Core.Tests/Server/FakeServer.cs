using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using WowForeverLauncher.Core.Server;

namespace WowForeverLauncher.Core.Tests.Server;

public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
            Skip = "Linux only";
        else if (!FakeServer.HasPython)
            Skip = "python3 is needed for the fake server";
    }
}

/// <summary>A test of macOS path or system behaviour (POSIX paths, '/' separators): it only means something on a Mac.</summary>
public sealed class MacFactAttribute : FactAttribute
{
    public MacFactAttribute()
    {
        if (!OperatingSystem.IsMacOS())
            Skip = "macOS only";
    }
}

public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            Skip = "Linux and macOS only";
        else if (!FakeServer.HasPython)
            Skip = "python3 is needed for the fake server";
    }
}

/// <summary>
/// A folder with fake bnetserver/worldserver executables (a python script that listens on the ports from its conf file) and conf
/// files. Real servers are never involved: every process is found and killed by the path of this temporary folder.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
public sealed class FakeServer : IDisposable
{
    public static bool HasPython { get; } =
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(d => File.Exists(Path.Combine(d, "python3")));

    private const string Script = """
        #!/usr/bin/env python3
        import os, select, signal, socket, sys, time
        args = sys.argv[1:]
        conf = args[args.index('-c') + 1]
        cfg = {}
        for line in open(conf):
            line = line.strip()
            if line and line[0] not in '#[' and '=' in line:
                k, v = line.split('=', 1)
                cfg[k.strip()] = v.strip().strip('"')
        def log(text):
            if 'LogFile' in cfg:
                with open(cfg['LogFile'], 'a') as f:
                    f.write(text + '\n')
        def term(*_):
            log('Halting process...')
            sys.exit(0)
        signal.signal(signal.SIGTERM, signal.SIG_IGN if cfg.get('IgnoreTerm') == '1' else term)
        if 'ExitCode' in cfg:
            print('boom: cannot start')
            sys.exit(int(cfg['ExitCode']))
        time.sleep(float(cfg.get('StartDelay', '0')))
        socks = []
        for key in ('BattlenetPort', 'LoginREST.Port', 'WorldServerPort'):
            if key in cfg:
                s = socket.socket()
                s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                s.bind(('127.0.0.1', int(cfg[key])))
                s.listen()
                socks.append(s)
        base = os.path.basename(sys.argv[0])
        with open(base + '.info', 'w') as f:
            f.write(os.getcwd() + '\n' + ' '.join(args) + '\n')
        time.sleep(0.3)
        eof = select.select([0], [], [], 0)[0] and os.read(0, 1) == b''
        with open(base + '.stdin', 'w') as f:
            f.write('eof' if eof else 'open')
        def handle(cmd):
            with open(base + '.commands', 'a') as f:
                f.write(cmd + '\n')
            if cfg.get('ConsoleSilent') == '1':
                return
            parts = cmd.split()
            if parts[:2] == ['bnetaccount', 'create'] and len(parts) >= 4:
                if 'taken' in parts[2]:
                    print('Account with this name already exist.', flush=True)
                else:
                    print('Account created: ' + parts[2], flush=True)
            else:
                print('There is no such command.', flush=True)
        pending = b''
        while not eof:
            if select.select([0], [], [], 0.1)[0]:
                data = os.read(0, 4096)
                if not data:
                    break
                pending += data
                while b'\n' in pending:
                    line, pending = pending.split(b'\n', 1)
                    handle(line.decode().strip())
        while True:
            time.sleep(0.1)
        """;

    public string Dir { get; } = Directory.CreateTempSubdirectory("fl-server-").FullName;
    public int LoginPort { get; } = FreePort();
    public int RestPort { get; } = FreePort();
    public int WorldPort { get; } = FreePort();
    public string LogsDir => Path.Combine(Dir, "logs");

    public FakeServer()
    {
        foreach (var binary in new[] { "bnetserver", "worldserver" })
        {
            var path = Path.Combine(Dir, binary);
            File.WriteAllText(path, Script.Replace("\r", ""));
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        WriteConf("bnetserver.conf", $"BattlenetPort = {LoginPort}", $"LoginREST.Port = {RestPort}", $"LogsDir = \"{LogsDir}\"", $"LogFile = {Path.Combine(LogsDir, "Bnet.log")}");
        WriteConf("worldserver.conf", $"WorldServerPort = {WorldPort}", $"LogsDir = \"{LogsDir}\"", $"LogFile = {Path.Combine(LogsDir, "Server.log")}");
        Directory.CreateDirectory(LogsDir);
    }

    public ServerSettings Settings(Action<ServerSettings>? tweak = null)
    {
        var s = new ServerSettings
        {
            ServerDir = Dir,
            WorldStartTimeoutSeconds = 30,
            LoginStartTimeoutSeconds = 30,
            WorldStopTimeoutSeconds = 10,
            LoginStopTimeoutSeconds = 10,
            AutoRestartDelaySeconds = 0,
        };
        tweak?.Invoke(s);
        return s;
    }

    public UnixServerController Controller(Action<ServerSettings>? tweak = null)
    {
        var c = new UnixServerController(Settings(tweak));
        c.PollInterval = TimeSpan.FromMilliseconds(30);
        c.WatchInterval = TimeSpan.FromMilliseconds(100);
        return c;
    }

    public void WriteConf(string name, params string[] lines) =>
        File.WriteAllText(Path.Combine(Dir, name), "[" + Path.GetFileNameWithoutExtension(name) + "]\n" + string.Join('\n', lines) + "\n");

    public void AppendConf(string name, string line) => File.AppendAllText(Path.Combine(Dir, name), line + "\n");

    /// <summary>The console commands the fake received on its stdin, one per line.</summary>
    public async Task<string[]> Commands(string binary, int count = 1)
    {
        var path = Path.Combine(Dir, binary + ".commands");
        await Eventually(() => File.Exists(path) && File.ReadAllLines(path).Length >= count, 5000);
        return File.ReadAllLines(path);
    }

    public string[] Info(string binary) => File.ReadAllLines(Path.Combine(Dir, binary + ".info"));

    public async Task<string> StdinState(string binary)
    {
        var path = Path.Combine(Dir, binary + ".stdin");
        await Eventually(() => File.Exists(path) && new FileInfo(path).Length > 0, 5000);
        return File.ReadAllText(path);
    }

    /// <summary>Starts a binary the way a user would in a terminal: not through the controller.</summary>
    public Process StartByHand(string binary, bool relative)
    {
        var conf = binary == "worldserver" ? "worldserver.conf" : "bnetserver.conf";
        var start = new ProcessStartInfo("/bin/sh") { WorkingDirectory = Dir, UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(relative ? $"exec ./{binary} -c {conf}" : $"exec {Path.Combine(Dir, binary)} -c {Path.Combine(Dir, conf)}");
        return Process.Start(start)!;
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static async Task Eventually(Func<bool> condition, int timeoutMs = 15000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException("Condition was not met in time.");
            await Task.Delay(50);
        }
    }

    public void Dispose()
    {
        foreach (var pid in WowForeverLauncher.Core.Game.UnixProcesses.AllPids())
        {
            if (pid == Environment.ProcessId || !WowForeverLauncher.Core.Game.UnixProcesses.CommandLine(pid).Contains(Dir, StringComparison.Ordinal))
                continue;
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill();
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
            }
        }
        // macOS keeps the console FIFO of each server under its name
        foreach (var binary in new[] { "bnetserver", "worldserver" })
            File.Delete(UnixServerController.StdinFifo(Path.Combine(Dir, binary)));
        try
        {
            Directory.Delete(Dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
