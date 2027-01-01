using WowForeverLauncher.Core.Tests.Server;
using System.ComponentModel;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class InstallerTests
{
    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static string ReleaseJson(byte[] archive, bool rocm = false, bool digest = true)
    {
        var sha = digest ? $"\"digest\":\"sha256:{Sha(archive)}\"," : "";
        var assets = new List<string>
        {
            $"{{\"name\":\"ollama-linux-amd64.tar.zst\",{sha}\"browser_download_url\":\"https://example.test/ollama-linux-amd64.tar.zst\"}}",
            $"{{\"name\":\"ollama-linux-arm64.tar.zst\",{sha}\"browser_download_url\":\"https://example.test/ollama-linux-arm64.tar.zst\"}}",
            $"{{\"name\":\"ollama-linux-amd64-rocm.tar.zst\",{sha}\"browser_download_url\":\"https://example.test/ollama-linux-amd64-rocm.tar.zst\"}}",
            "{\"name\":\"sha256sum.txt\",\"browser_download_url\":\"https://example.test/sha256sum.txt\"}",
        };
        _ = rocm;
        return "{\"tag_name\":\"v9\",\"assets\":[" + string.Join(',', assets) + "]}";
    }

    private static (LinuxOllamaInstaller Installer, FakeHandler Handler, FakeRunner Runner) Linux(TempDir dir, byte[] archive, Func<string, string?>? release = null, HardwareInfo? hw = null, Architecture arch = Architecture.X64)
    {
        var handler = new FakeHandler(r =>
        {
            var url = r.RequestUri!.ToString();
            if (url.Contains("api.github.com"))
                return FakeHandler.Json(release?.Invoke(url) ?? ReleaseJson(archive));
            if (url.EndsWith("sha256sum.txt"))
                return FakeHandler.Json($"{Sha(archive)}  ollama-linux-amd64.tar.zst\n{Sha(archive)}  ollama-linux-amd64-rocm.tar.zst\n");
            return FakeHandler.Bytes(archive);
        });
        var http = new HttpClient(handler);
        var runner = new FakeRunner();
        runner.OnRun = spec =>
        {
            // "tar --zstd -xf archive -C staging": make what a real archive holds
            var target = spec.Arguments[^1];
            Directory.CreateDirectory(Path.Combine(target, "bin"));
            File.WriteAllText(Path.Combine(target, "bin", "ollama"), "#!/bin/sh");
            return new ProcessResult(0, "", "");
        };
        var installer = new LinuxOllamaInstaller(dir.BotPaths(), http, new ResumableDownloader(http, (_, _) => Task.CompletedTask), runner,
            new FakeHardware(hw ?? new HardwareInfo(16, 8)), arch);
        return (installer, handler, runner);
    }

    [Theory]
    [InlineData(Architecture.X64, false, "ollama-linux-amd64.tar.zst")]
    [InlineData(Architecture.Arm64, false, "ollama-linux-arm64.tar.zst")]
    [InlineData(Architecture.Arm64, true, "ollama-linux-arm64.tar.zst")]
    public void Asset_names_follow_the_cpu(Architecture arch, bool amd, string first)
    {
        var names = LinuxOllamaInstaller.AssetNames(arch, amd)!;
        Assert.Equal(first, names[0]);
        Assert.Single(names);
    }

    [Fact]
    public void Amd64_with_an_amd_card_also_gets_the_rocm_addon()
        => Assert.Equal(["ollama-linux-amd64.tar.zst", "ollama-linux-amd64-rocm.tar.zst"], LinuxOllamaInstaller.AssetNames(Architecture.X64, true));

    [Fact]
    public void Unsupported_cpu_has_no_assets() => Assert.Null(LinuxOllamaInstaller.AssetNames(Architecture.Arm, false));

    [Fact]
    public async Task Linux_install_downloads_verifies_unpacks_and_swaps_into_place()
    {
        using var dir = new TempDir();
        var (installer, handler, runner) = Linux(dir, Encoding.ASCII.GetBytes("pretend archive"));
        var status = new AiJobStatus();

        await installer.InstallAsync(status, default);

        var paths = dir.BotPaths();
        Assert.True(File.Exists(Path.Combine(paths.OllamaDir, "bin", "ollama")));
        Assert.False(Directory.Exists(paths.OllamaDir + ".new"));
        Assert.Empty(Directory.GetFiles(paths.DownloadsDir)); // archive removed
        var tar = runner.Ran.Single();
        Assert.Equal("tar", tar.FileName);
        Assert.Equal("--zstd", tar.Arguments[0]);
        Assert.All(handler.Requests, r => Assert.Equal("https", r.RequestUri!.Scheme));
    }

    [Fact]
    public async Task Linux_install_with_amd_card_fetches_rocm_too()
    {
        using var dir = new TempDir();
        var (installer, handler, runner) = Linux(dir, [1, 2, 3], hw: new HardwareInfo(16, 8, AmdGpu: true));
        await installer.InstallAsync(new AiJobStatus(), default);
        Assert.Equal(2, runner.Ran.Count);
        Assert.Contains(handler.Requests, r => r.RequestUri!.ToString().EndsWith("ollama-linux-amd64-rocm.tar.zst"));
    }

    [Fact]
    public async Task Linux_install_rejects_a_wrong_checksum_and_deletes_the_archive()
    {
        using var dir = new TempDir();
        var good = new byte[] { 1, 2, 3 };
        var handler = new FakeHandler(r => r.RequestUri!.Host == "api.github.com" ? FakeHandler.Json(ReleaseJson(good)) : FakeHandler.Bytes([9, 9, 9]));
        var http = new HttpClient(handler);
        var runner = new FakeRunner();
        var installer = new LinuxOllamaInstaller(dir.BotPaths(), http, new ResumableDownloader(http, (_, _) => Task.CompletedTask), runner,
            new FakeHardware(new HardwareInfo(8, 0)), Architecture.X64);

        var e = await Assert.ThrowsAsync<AiBotsException>(() => installer.InstallAsync(new AiJobStatus(), default));

        Assert.Contains("SHA-256", e.Message);
        Assert.Empty(runner.Ran);
        Assert.Empty(Directory.GetFiles(dir.BotPaths().DownloadsDir));
        Assert.False(Directory.Exists(dir.BotPaths().OllamaDir));
    }

    private static (MacOllamaInstaller Installer, FakeHandler Handler, FakeRunner Runner) Mac(TempDir dir, byte[] archive, byte[]? served = null)
    {
        var handler = new FakeHandler(r => r.RequestUri!.Host == "api.github.com"
            ? FakeHandler.Json($"{{\"assets\":[{{\"name\":\"ollama-darwin.tgz\",\"digest\":\"sha256:{Sha(archive)}\",\"browser_download_url\":\"https://example.test/ollama-darwin.tgz\"}}]}}")
            : FakeHandler.Bytes(served ?? archive));
        var http = new HttpClient(handler);
        var runner = new FakeRunner();
        runner.OnRun = spec =>
        {
            // "tar -xzf archive -C staging/bin": make what the real archive holds, flat
            File.WriteAllText(Path.Combine(spec.Arguments[^1], "ollama"), "#!/bin/sh");
            File.WriteAllText(Path.Combine(spec.Arguments[^1], "libggml.dylib"), "");
            return new ProcessResult(0, "", "");
        };
        return (new MacOllamaInstaller(dir.BotPaths(), http, new ResumableDownloader(http, (_, _) => Task.CompletedTask), runner), handler, runner);
    }

    [Fact]
    public async Task Mac_install_downloads_verifies_unpacks_flat_into_bin_and_swaps_into_place()
    {
        using var dir = new TempDir();
        var (installer, handler, runner) = Mac(dir, Encoding.ASCII.GetBytes("pretend tgz"));

        await installer.InstallAsync(new AiJobStatus(), default);

        var paths = dir.BotPaths();
        Assert.True(File.Exists(Path.Combine(paths.OllamaDir, "bin", "ollama")));
        Assert.True(File.Exists(Path.Combine(paths.OllamaDir, "bin", "libggml.dylib")));
        Assert.False(Directory.Exists(paths.OllamaDir + ".new"));
        Assert.Empty(Directory.GetFiles(paths.DownloadsDir));
        var tar = runner.Ran.Single();
        Assert.Equal("tar", tar.FileName);
        Assert.Equal("-xzf", tar.Arguments[0]);
        Assert.All(handler.Requests, r => Assert.Equal("https", r.RequestUri!.Scheme));
    }

    [Fact]
    public async Task Mac_install_rejects_a_wrong_checksum_and_deletes_the_archive()
    {
        using var dir = new TempDir();
        var (installer, _, runner) = Mac(dir, [1, 2, 3], served: [9, 9, 9]);

        var e = await Assert.ThrowsAsync<AiBotsException>(() => installer.InstallAsync(new AiJobStatus(), default));

        Assert.Contains("SHA-256", e.Message);
        Assert.Empty(runner.Ran);
        Assert.Empty(Directory.GetFiles(dir.BotPaths().DownloadsDir));
        Assert.False(Directory.Exists(dir.BotPaths().OllamaDir));
    }

    [Fact]
    public async Task Mac_install_fails_cleanly_when_the_archive_holds_no_ollama()
    {
        using var dir = new TempDir();
        var (installer, _, runner) = Mac(dir, [1, 2, 3]);
        runner.OnRun = _ => new ProcessResult(0, "", "");

        var e = await Assert.ThrowsAsync<AiBotsException>(() => installer.InstallAsync(new AiJobStatus(), default));

        Assert.Contains("did not contain", e.Message);
        Assert.False(Directory.Exists(dir.BotPaths().OllamaDir + ".new"));
    }

    [MacFact]   // POSIX paths: only meaningful on a Mac
    public void Mac_python_candidates_prefer_homebrew_and_skip_the_usr_bin_stub()
    {
        var present = new HashSet<string> { "/usr/local/bin/python3", "/opt/homebrew/bin/python3", "/usr/bin/python3", "/x/bin/python3" };

        Assert.Equal(["/opt/homebrew/bin/python3", "/usr/local/bin/python3", "/x/bin/python3"],
            VenvPythonProvisioner.MacCandidates("/usr/bin:/x/bin", present.Contains));
        Assert.Empty(VenvPythonProvisioner.MacCandidates("/usr/bin", p => p == "/usr/bin/python3"));
    }

    [Fact]
    public async Task Checksums_come_from_sha256sum_txt_when_the_release_has_no_digest()
    {
        using var dir = new TempDir();
        var archive = new byte[] { 5, 6, 7 };
        var (installer, _, _) = Linux(dir, archive, release: _ => ReleaseJson(archive, digest: false));
        var assets = await installer.ResolveAssetsAsync(false, default);
        Assert.Equal(Sha(archive), assets.Single().Sha256);
    }

    [Fact]
    public async Task A_release_without_the_asset_or_a_checksum_is_an_error()
    {
        using var dir = new TempDir();
        var (noAsset, _, _) = Linux(dir, [1], release: _ => "{\"assets\":[]}");
        await Assert.ThrowsAsync<AiBotsException>(() => noAsset.ResolveAssetsAsync(false, default));

        var (noSum, _, _) = Linux(dir, [1], release: _ => "{\"assets\":[{\"name\":\"ollama-linux-amd64.tar.zst\",\"browser_download_url\":\"https://x.test/a\"}]}");
        var e = await Assert.ThrowsAsync<AiBotsException>(() => noSum.ResolveAssetsAsync(false, default));
        Assert.Contains("checksum", e.Message);
    }

    [Fact]
    public async Task A_failing_tar_explains_zstd()
    {
        using var dir = new TempDir();
        var (installer, _, runner) = Linux(dir, [1, 2]);
        runner.OnRun = _ => new ProcessResult(2, "", "tar: zstd: Cannot exec: No such file or directory");
        var e = await Assert.ThrowsAsync<AiBotsException>(() => installer.InstallAsync(new AiJobStatus(), default));
        Assert.Contains("zstd", e.Message);

        runner.OnRun = _ => throw new Win32Exception();
        Assert.Contains("tar", (await Assert.ThrowsAsync<AiBotsException>(() => installer.InstallAsync(new AiJobStatus(), default))).Message);
    }

    private sealed class FakeSignatures(params string?[] signers) : ISignatureReader
    {
        private int _next;
        public string? Signer(string path) => signers[Math.Min(_next++, signers.Length - 1)];
    }

    private static (WindowsOllamaInstaller Installer, FakeRunner Runner, FakeHandler Handler) Windows(TempDir dir, ISignatureReader signatures, bool exeAppearsAfterInstall = true)
    {
        var handler = new FakeHandler(_ => FakeHandler.Bytes([1, 2, 3]));
        var http = new HttpClient(handler);
        var runner = new FakeRunner();
        var paths = dir.BotPaths();
        var exe = dir.Combine("Programs", OllamaService.ExecutableName);
        var installed = false;
        runner.OnRun = _ => { installed = exeAppearsAfterInstall; return new ProcessResult(0, "", ""); };
        var ollama = new OllamaService(paths, runner, new FakeLister(), OllamaClient.Create(new FakeHandler(_ => FakeHandler.Json("{}"))),
            [dir.Combine("Programs")], path => installed && path == exe);
        return (new WindowsOllamaInstaller(paths, new ResumableDownloader(http, (_, _) => Task.CompletedTask), runner, signatures, ollama), runner, handler);
    }

    [Fact]
    public async Task Windows_install_runs_the_signed_installer_silently()
    {
        using var dir = new TempDir();
        var (installer, runner, handler) = Windows(dir, new FakeSignatures("Ollama Inc."));
        await installer.InstallAsync(new AiJobStatus(), default);
        var spec = runner.Ran.Single();
        Assert.EndsWith("OllamaSetup.exe", spec.FileName);
        Assert.Contains("/VERYSILENT", spec.Arguments);
        Assert.Equal(WindowsOllamaInstaller.SetupUrl, handler.Requests[0].RequestUri!.ToString());
        Assert.False(File.Exists(spec.FileName));
    }

    [Fact]
    public async Task Windows_install_refuses_an_installer_signed_by_someone_else_after_a_second_try()
    {
        using var dir = new TempDir();
        var (installer, runner, handler) = Windows(dir, new FakeSignatures("Evil Corp", null));
        var e = await Assert.ThrowsAsync<AiBotsException>(() => installer.InstallAsync(new AiJobStatus(), default));
        Assert.Contains("not signed by Ollama", e.Message);
        Assert.Contains("no valid signature", e.Message);
        Assert.Empty(runner.Ran);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Windows_install_reports_a_failed_installer_and_a_missing_result()
    {
        using var dir = new TempDir();
        var (failing, runner, _) = Windows(dir, new FakeSignatures("Ollama Inc."));
        runner.OnRun = _ => new ProcessResult(5, "", "");
        Assert.Contains("code 5", (await Assert.ThrowsAsync<AiBotsException>(() => failing.InstallAsync(new AiJobStatus(), default))).Message);

        var (silent, _, _) = Windows(dir, new FakeSignatures("Ollama Inc."), exeAppearsAfterInstall: false);
        Assert.Contains("did not finish", (await Assert.ThrowsAsync<AiBotsException>(() => silent.InstallAsync(new AiJobStatus(), default))).Message);
    }

    [Fact]
    public async Task Venv_python_is_made_from_the_system_python_and_swapped_in()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        var runner = new FakeRunner();
        runner.OnRun = spec =>
        {
            if (spec.Arguments[0] == "-c")
                return new ProcessResult(0, "3.12\n", "");
            var target = spec.Arguments[^1];
            Directory.CreateDirectory(Path.Combine(target, "bin"));
            File.WriteAllText(Path.Combine(target, "bin", "python"), "");
            return new ProcessResult(0, "", "");
        };
        var python = new VenvPythonProvisioner(paths, runner, name => "/usr/bin/" + name);
        Assert.False(python.IsReady);

        await python.EnsureAsync(new AiJobStatus(), default);

        Assert.True(python.IsReady);
        Assert.Equal(Path.Combine(paths.PythonDir, "bin", "python"), python.PythonExe);
        Assert.Equal(["-m", "venv", paths.PythonDir + ".new"], runner.Ran[1].Arguments);
        Assert.False(Directory.Exists(paths.PythonDir + ".new"));

        python.Remove();
        Assert.False(python.IsReady);
    }

    [Fact]
    public async Task Venv_python_explains_a_missing_or_old_python_or_missing_venv_module()
    {
        using var dir = new TempDir();
        var paths = dir.BotPaths();
        var runner = new FakeRunner { OnRun = _ => new ProcessResult(0, "3.7\n", "") };

        var missing = new VenvPythonProvisioner(paths, runner, _ => null);
        Assert.Contains("not installed", (await Assert.ThrowsAsync<AiBotsException>(() => missing.EnsureAsync(new AiJobStatus(), default))).Message);

        var old = new VenvPythonProvisioner(paths, runner, _ => "/usr/bin/python3");
        Assert.Contains("3.8", (await Assert.ThrowsAsync<AiBotsException>(() => old.EnsureAsync(new AiJobStatus(), default))).Message);

        runner.OnRun = spec => spec.Arguments[0] == "-c" ? new ProcessResult(0, "3.11", "") : new ProcessResult(1, "", "The virtual environment was not created successfully because ensurepip is not available.");
        var noVenv = new VenvPythonProvisioner(paths, runner, _ => "/usr/bin/python3");
        var e = await Assert.ThrowsAsync<AiBotsException>(() => noVenv.EnsureAsync(new AiJobStatus(), default));
        Assert.Contains("python3-venv", e.Message);
        Assert.Contains("ensurepip", e.Message);
    }

    [Fact]
    public void Find_on_path_returns_the_first_hit()
    {
        // PATH uses the platform's list separator (":" here, ";" on Windows) and the folders are joined with its path separator
        var path = string.Join(Path.PathSeparator, "/a", "/b", "/c");
        string b = Path.Combine("/b", "python3"), c = Path.Combine("/c", "python3");
        Assert.Equal(b, VenvPythonProvisioner.FindOnPath("python3", path, p => p == b || p == c));
    }

    private static byte[] EmbedZip()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            zip.CreateEntry("python.exe").Open().Dispose();
        return ms.ToArray();
    }

    [Fact]
    public async Task Embedded_python_is_checked_against_the_index_hash_and_unpacked()
    {
        using var dir = new TempDir();
        var zip = EmbedZip();
        string Index(string hash) => $$$"""{"versions":[{"id":"other","url":"https://www.python.org/x","hash":{"sha256":"00"}},{"id":"pythonembed-3.12-64","url":"https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip","hash":{"sha256":"{{{hash}}}"}}]}""";
        FakeHandler Handler(string hash) => new(r => r.RequestUri!.AbsolutePath.EndsWith(".json") ? FakeHandler.Json(Index(hash)) : FakeHandler.Bytes(zip));

        var good = Handler(Sha(zip));
        var http = new HttpClient(good);
        var python = new EmbeddedPythonProvisioner(dir.BotPaths(), http, new ResumableDownloader(http, (_, _) => Task.CompletedTask));
        await python.EnsureAsync(new AiJobStatus(), default);
        Assert.True(python.IsReady);
        Assert.Equal("python.exe", Path.GetFileName(python.PythonExe));
        Assert.All(good.Requests, r => Assert.Equal("www.python.org", r.RequestUri!.Host));

        python.Remove();
        var bad = new HttpClient(Handler("deadbeef"));
        var checking = new EmbeddedPythonProvisioner(dir.BotPaths(), bad, new ResumableDownloader(bad, (_, _) => Task.CompletedTask));
        Assert.Contains("SHA-256", (await Assert.ThrowsAsync<AiBotsException>(() => checking.EnsureAsync(new AiJobStatus(), default))).Message);
        Assert.False(checking.IsReady);
    }
}
