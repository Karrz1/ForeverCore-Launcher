namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// Keeps the AI program and Ollama up while the server runs and down after it has been gone a while. Call <see cref="TickAsync"/>
/// every few seconds while the launcher is open.
/// </summary>
public sealed class AiBridgeSupervisor(AiBridge bridge, OllamaService ollama, OllamaClient client, IBotServerState server)
{
    public static readonly TimeSpan RestartEvery = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan StopAfterServerGone = TimeSpan.FromMinutes(2);

    private DateTimeOffset? _worldDownSince;
    private DateTimeOffset _lastStart = DateTimeOffset.MinValue;
    private DateTimeOffset _lastOllamaStart = DateTimeOffset.MinValue;

    /// <param name="choice">The saved choice (reloaded by the caller after each job).</param>
    /// <param name="other">A bridge started by hand is answering: leave it alone.</param>
    public async Task TickAsync(AiChoice choice, AiOther? other, DateTimeOffset now, CancellationToken cancel)
    {
        if (!choice.On)
            return;
        var world = await server.IsWorldRunningAsync(cancel);
        var running = await bridge.IsRunningAsync(cancel);
        if (world)
            _worldDownSince = null;
        else
            _worldDownSince ??= now;

        // Ollama is kept up on its own, not only when the program is started: with the program already running (the realm's start
        // script starts it too) and Ollama gone, nothing started Ollama again, and every bot answered with its fixed line and said
        // nothing in General until the player started Ollama by hand (a player, 21 Nov 2026).
        // Our Ollama is for the choice "this PC" only: another PC's, the player's own service and program do not use it.
        if (world && !server.IsBusy && other is null && choice.Service == AiService.Ollama && now - _lastOllamaStart > RestartEvery
            && !await client.IsAnsweringAsync(cancel) && !await ollama.IsServerProcessRunningAsync(cancel))
        {
            _lastOllamaStart = now;
            ollama.StartServe(choice.Workers);
        }
        if (world && !server.IsBusy && !running && other is null && now - _lastStart > RestartEvery)
        {
            _lastStart = now;
            await bridge.StartAsync(choice, cancel);
        }
        else if (!world && now - _worldDownSince > StopAfterServerGone)
        {
            if (running)
                await bridge.StopAsync(cancel);
            // as the realm's stop script does in the original: an Ollama the launcher installed runs only while the server runs
            if (ollama.OwnsServe() && await client.IsAnsweringAsync(cancel))
                await ollama.StopOursAsync(cancel);
        }
    }
}
