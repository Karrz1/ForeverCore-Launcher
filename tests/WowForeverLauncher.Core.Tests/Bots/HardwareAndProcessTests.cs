using System.ComponentModel;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class HardwareAndProcessTests
{
    private static string MakeCard(TempDir dir, string name, long? vramBytes, string? vendor)
    {
        if (vramBytes is { } v)
            dir.Write($"drm/{name}/device/mem_info_vram_total", v + "\n");
        else
            Directory.CreateDirectory(dir.Combine("drm", name, "device"));
        if (vendor is not null)
            dir.Write($"drm/{name}/device/vendor", vendor + "\n");
        return name;
    }

    [Fact]
    public async Task Linux_reads_ram_from_meminfo_and_vram_from_amdgpu_sysfs()
    {
        using var dir = new TempDir();
        var meminfo = dir.Write("meminfo", "MemTotal:       32768000 kB\nMemFree: 1 kB\n");
        MakeCard(dir, "card0", 8L << 30, "0x1002");
        MakeCard(dir, "card0-DP-1", 99L << 30, "0x1002"); // a connector, not a card
        MakeCard(dir, "card1", null, "0x8086");           // Intel iGPU: no dedicated memory
        var runner = new FakeRunner { OnRun = _ => throw new Win32Exception("nvidia-smi missing") };

        var info = await new LinuxHardwareProbe(runner, meminfo, dir.Combine("drm")).DetectAsync(default);

        Assert.Equal(new HardwareInfo(31, 8, AmdGpu: true), info);
    }

    [Fact]
    public async Task Linux_takes_the_biggest_nvidia_card()
    {
        using var dir = new TempDir();
        var meminfo = dir.Write("meminfo", "MemTotal:       16777216 kB\n");
        var runner = new FakeRunner { OnRun = _ => new ProcessResult(0, "8192\n12288\n", "") };

        var info = await new LinuxHardwareProbe(runner, meminfo, dir.Combine("no-drm")).DetectAsync(default);

        Assert.Equal(new HardwareInfo(16, 12), info);
        Assert.Equal("nvidia-smi", runner.Ran.Single().FileName);
    }

    [Fact]
    public async Task Linux_without_any_card_or_meminfo_reports_zero()
    {
        using var dir = new TempDir();
        var runner = new FakeRunner { OnRun = _ => new ProcessResult(9, "", "NVIDIA-SMI has failed") };
        var info = await new LinuxHardwareProbe(runner, dir.Combine("none"), dir.Combine("none")).DetectAsync(default);
        Assert.Equal(new HardwareInfo(0, 0), info);
    }

    [Fact]
    public async Task Linux_lister_reads_a_fake_proc_tree()
    {
        using var dir = new TempDir();
        dir.Write("proc/101/comm", "python3\n");
        dir.Write("proc/101/cmdline", "/home/u/py/bin/python\0/srv/bot_bridge_ollama.py\0--model\0llama3.2:1b\0");
        dir.Write("proc/102/comm", "bash\n");
        dir.Write("proc/102/cmdline", "bash\0");
        dir.Write("proc/self/comm", "python\n"); // not a pid
        dir.Write("proc/103/comm", "python3\n");  // cmdline missing: process vanished mid-read

        var found = await new LinuxProcessLister(dir.Combine("proc")).ListAsync(["python"], default);

        var entry = Assert.Single(found);
        Assert.Equal(101, entry.Pid);
        Assert.Equal("/home/u/py/bin/python", entry.Executable);
        Assert.Contains("--model llama3.2:1b", entry.CommandLine);
    }

    [Fact]
    public void Mac_lister_parses_ps_rows_with_padded_pids_and_spaces_in_paths()
    {
        var rows = MacProcessLister.ParseList("  101 /Users/u/.local/share/forever-launcher/ai-bots/python/bin/python\n    7 /Applications/My Apps/ollama\nbad line\n  x /bin/sh\n 55\n");

        Assert.Equal([(101, "/Users/u/.local/share/forever-launcher/ai-bots/python/bin/python"), (7, "/Applications/My Apps/ollama")], rows);
        Assert.Empty(MacProcessLister.ParseList(""));
    }

    [Fact]
    public async Task Mac_lister_reads_arguments_only_of_processes_whose_name_matches()
    {
        var runner = new FakeRunner
        {
            OnRun = spec => spec.Arguments.Contains("-p")
                ? new ProcessResult(0, spec.Arguments[^1] == "101" ? "/h/python/bin/python /srv/bot_bridge_ollama.py --model x\n" : "", "")
                : new ProcessResult(0, "  101 /h/python/bin/python\n  102 /bin/zsh\n  103 /h/python/bin/python\n", ""),
        };

        var found = await new MacProcessLister(runner).ListAsync(["python"], default);

        var entry = Assert.Single(found); // 103 ended between the two listings
        Assert.Equal(new ProcessEntry(101, "python", "/h/python/bin/python", "/h/python/bin/python /srv/bot_bridge_ollama.py --model x"), entry);
        Assert.Equal(3, runner.Ran.Count); // one listing, one argument lookup per match
    }

    [Fact]
    public async Task Mac_lister_without_ps_finds_nothing()
    {
        var runner = new FakeRunner { OnRun = _ => throw new Win32Exception(2) };
        Assert.Empty(await new MacProcessLister(runner).ListAsync(["python"], default));
    }

    [Theory]
    [InlineData(8L, 0L, 5L)]        // 8 GB: two thirds
    [InlineData(16L, 0L, 11L)]
    [InlineData(36L, 0L, 24L)]
    [InlineData(64L, 0L, 48L)]      // above 36 GB: three quarters
    [InlineData(128L, 0L, 96L)]
    [InlineData(64L, 57344L, 56L)]  // iogpu.wired_limit_mb = 56 GiB wins
    [InlineData(16L, 999999L, 16L)] // a limit above RAM is capped at RAM
    public void Mac_gpu_memory_follows_the_metal_working_set_rule(long ramGb, long wiredMb, long expectedGb)
        => Assert.Equal(expectedGb, HardwareProbe.ToGb(MacHardwareProbe.GpuBytes(ramGb * 1073741824L, wiredMb)));

    [Theory]
    [InlineData("17179869184\n", 17179869184L)]
    [InlineData("0\n", 0L)]
    [InlineData("", 0L)]
    [InlineData("sysctl: unknown oid 'iogpu.wired_limit_mb'", 0L)]
    [InlineData("-5", 0L)]
    public void Mac_sysctl_numbers_are_parsed(string output, long expected) => Assert.Equal(expected, MacHardwareProbe.ParseNumber(output));

    [Fact]
    public async Task Mac_probe_reports_unified_memory_as_video_memory_on_apple_silicon()
    {
        var runner = new FakeRunner
        {
            OnRun = spec => spec.Arguments[1] switch
            {
                "hw.memsize" => new ProcessResult(0, "34359738368\n", ""), // 32 GB
                "hw.optional.arm64" => new ProcessResult(0, "1\n", ""),
                _ => new ProcessResult(0, "0\n", ""),
            },
        };

        var info = await new MacHardwareProbe(runner).DetectAsync(default);

        Assert.Equal(new HardwareInfo(32, 21), info);
    }

    [Fact]
    public async Task Mac_probe_on_intel_or_without_sysctl_reports_no_card()
    {
        var intel = new FakeRunner
        {
            OnRun = spec => spec.Arguments[1] == "hw.memsize" ? new ProcessResult(0, "17179869184\n", "") : new ProcessResult(1, "", "unknown oid"),
        };
        Assert.Equal(new HardwareInfo(16, 0), await new MacHardwareProbe(intel).DetectAsync(default));

        var none = new FakeRunner { OnRun = _ => throw new Win32Exception(2) };
        Assert.Equal(new HardwareInfo(0, 0), await new MacHardwareProbe(none).DetectAsync(default));
    }

    [Fact]
    public async Task Windows_lister_reads_details_only_of_processes_whose_name_matches()
    {
        var asked = new List<int>();
        var lister = new WindowsProcessLister(
            () => [(1, "explorer"), (5, "python"), (7, "ollama app"), (9, "Python3"), (11, "WowForeverLauncher")],
            pid => { asked.Add(pid); return (@"C:\p\" + pid + ".exe", pid + ".exe x.py"); });

        var found = await lister.ListAsync(["python", "ollama"], default);

        Assert.Equal([5, 7, 9], found.Select(e => e.Pid));
        Assert.Equal([5, 7, 9], asked);
        Assert.Equal(new ProcessEntry(7, "ollama app", @"C:\p\7.exe", "7.exe x.py"), found[1]);
    }

    // a player, 0.1.40 and 0.1.40.1: a PowerShell per look while the bot chat's python or Ollama ran was 20% of the CPU ("Transient processes")
    [Fact]
    public async Task Windows_lister_reads_this_process_without_starting_one()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var self = System.Diagnostics.Process.GetCurrentProcess();

        var found = await new WindowsProcessLister().ListAsync([self.ProcessName], default);

        var entry = Assert.Single(found, e => e.Pid == self.Id);
        Assert.EndsWith(".exe", entry.Executable, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(entry.Executable), entry.Executable);
        Assert.NotEmpty(entry.CommandLine);
    }

    [Fact]
    public void Windows_details_of_a_process_that_is_gone_are_empty()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Assert.Equal(("", ""), WindowsProcessLister.Details(int.MaxValue - 1));
    }
}
