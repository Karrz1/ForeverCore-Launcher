using System.Text;

namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// The AI bots choice for the repack package's own scripts. When the server folder sits beside a <c>repack</c> folder, <c>BotChat.ps1</c> reads
/// <c>config/ai-bots.txt</c> when the server is started from the menu or by the auto-restarter, and <c>config/bot-chat.txt</c> when the server stops.
/// Without a copy there the choice made in the launcher is ignored then. The copy carries what that script cannot know:
/// <list type="bullet">
/// <item><c>service=</c> and, for Ollama on another PC, <c>bridgeurl=</c> (the address the AI program is given with <c>--url</c>); the player's own
/// AI service needs nothing more, the program reads <c>server/BotBridge/api.txt</c> itself;</item>
/// <item><c>python=</c>, <c>ollama=</c> and <c>home=</c>: the Python and the Ollama the launcher installed in its own data folder, and the folder
/// whose <c>program.log</c> the launcher shows;</item>
/// <item><c>on=0</c> for the player's own program only: nothing of ours is started then.</item>
/// </list>
/// Failing to write the copy never stops the choice from being saved.
/// </summary>
public static class PackageChoice
{
    public static void Mirror(BotPaths paths, AiChoice choice)
    {
        if (paths.PackageConfigDir is not { } config)
            return;
        try
        {
            Directory.CreateDirectory(config);
            var lines = new List<string>
            {
                "# AI bots, set by the launcher's AI BOTS tab (change it there).",
                $"on={(choice.On && choice.Service != AiService.Program ? 1 : 0)}",
                $"model={choice.Model}",
                $"workers={choice.Workers}",
                $"swearing={(choice.Swearing ? 1 : 0)}",
                $"service={choice.Service}",
            };
            if (choice.Service == AiService.Remote && choice.RemoteUrl.Length > 0)
                lines.Add($"bridgeurl={AiService.ApiBaseUrl(choice.RemoteUrl)}");
            if (PythonExe(paths) is { } python)
                lines.Add($"python={python}");
            if (OllamaExe(paths) is { } ollama)
                lines.Add($"ollama={ollama}");
            lines.Add($"home={paths.HomeDir}");
            File.WriteAllText(Path.Combine(config, "ai-bots.txt"), string.Join('\n', lines) + "\n", new UTF8Encoding(false));

            // the launcher installed Ollama: the package's stop script then shuts it down with the realm
            if (File.Exists(paths.ManagedFile))
                File.Copy(paths.ManagedFile, Path.Combine(config, "bot-chat.txt"), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The Python the launcher set up for the AI program, when it is there.</summary>
    internal static string? PythonExe(BotPaths paths)
    {
        var exe = OperatingSystem.IsWindows() ? Path.Combine(paths.PythonDir, "python.exe") : Path.Combine(paths.PythonDir, "bin", "python");
        return File.Exists(exe) ? exe : null;
    }

    /// <summary>The Ollama program the launcher would use (its own install, a default install, or one on the PATH), when there is one.</summary>
    internal static string? OllamaExe(BotPaths paths)
    {
        foreach (var dir in OllamaService.DefaultSearchDirs(paths))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), OllamaService.ExecutableName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }
}
