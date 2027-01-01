using WowForeverLauncher.Core.Game;

namespace WowForeverLauncher.Core.Tests.Game;

public class RunningGameTests
{
    private static string Proc(params (int Pid, string Comm, char State)[] processes)
    {
        var root = Directory.CreateTempSubdirectory("proc").FullName;
        foreach (var (pid, comm, state) in processes)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, pid.ToString())).FullName;
            File.WriteAllText(Path.Combine(dir, "comm"), comm + "\n");
            File.WriteAllText(Path.Combine(dir, "stat"), $"{pid} ({comm}) {state} 1 1 1 0");
        }
        Directory.CreateDirectory(Path.Combine(root, "self"));
        return root;
    }

    [Fact]
    public void FindsAProcessNamedLikeTheGameAnywhereInTheTree()
    {
        if (OperatingSystem.IsWindows())
            return;
        var root = Proc((10, "bash", 'S'), (11, "Wow.exe", 'S'));
        try
        {
            Assert.True(RunningGame.IsRunningInProc(null, root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FindsTheBetaProgramAndCutsLongNamesLikeTheKernel()
    {
        if (OperatingSystem.IsWindows())
            return;
        var root = Proc((11, "WowB.exe", 'S'), (12, "LongProgramName", 'S'));
        try
        {
            Assert.True(RunningGame.IsRunningInProc(["WowB.exe"], root));
            Assert.True(RunningGame.IsRunningInProc(["LongProgramName12345.exe"], root));
            Assert.False(RunningGame.IsRunningInProc(["Other.exe"], root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void ZombiesAndOtherProgramsDoNotCount()
    {
        if (OperatingSystem.IsWindows())
            return;
        var root = Proc((10, "bash", 'S'), (11, "Wow.exe", 'Z'));
        try
        {
            Assert.False(RunningGame.IsRunningInProc(null, root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AMissingProcFolderMeansNothingRuns()
    {
        if (OperatingSystem.IsWindows())
            return;
        Assert.False(RunningGame.IsRunningInProc(null, "/nonexistent-proc-root"));
    }
}
