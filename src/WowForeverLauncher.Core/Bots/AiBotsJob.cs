using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

/// <param name="Ok">Finished without error and not stopped.</param>
/// <param name="LaterOff">Names of later conf files whose copy of the AI bots lines was turned off.</param>
public sealed record AiJobResult(bool Ok, bool Cancelled, string Error, IReadOnlyList<string> LaterOff);

/// <summary>
/// One run of turn on (find or install Ollama, start it, pull the model, set up Python, save the server setting, start the bridge),
/// turn off, or remove models. Progress is on <see cref="Status"/>. With another PC's Ollama the model is pulled onto that PC and nothing
/// is installed here for Ollama; with the player's own AI service it is asked once and only Python is set up; with the player's own
/// program only the choice and the realm lines are written.
/// </summary>
public sealed partial class AiBotsJob(
    BotPaths paths,
    OllamaService ollama,
    OllamaClient client,
    IOllamaInstaller ollamaInstaller,
    IPythonProvisioner python,
    AiBridge bridge,
    AiBotsConf conf,
    IBotServerState server,
    Func<TimeSpan, CancellationToken, Task>? delay = null,
    Func<string, OllamaClient>? remoteClients = null,
    AiApiFile? apiFile = null,
    AiServiceCheck? serviceCheck = null)
{
    private const int PullAttempts = 5;
    private static readonly TimeSpan RemoteAnswerLimit = TimeSpan.FromSeconds(5);
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly Func<string, OllamaClient> _remoteClients = remoteClients ?? (url => OllamaClient.Create(address: url));
    private readonly AiApiFile _apiFile = apiFile ?? new AiApiFile(paths);
    private readonly AiServiceCheck _serviceCheck = serviceCheck ?? AiServiceCheck.Create();

    public AiJobStatus Status { get; } = new();

    public Task<AiJobResult> TurnOnAsync(AiChoice choice, CancellationToken cancel)
        => RunAsync(() => TurnOnCoreAsync(choice, cancel));

    public Task<AiJobResult> TurnOffAsync(AiChoice choice, CancellationToken cancel)
        => RunAsync(() => TurnOffCoreAsync(choice, cancel));

    public Task<AiJobResult> RemoveAllAsync(AiChoice choice, IReadOnlyList<AiTier> tiers, CancellationToken cancel)
        => RunAsync(() => RemoveAllCoreAsync(choice, tiers, cancel));

    private async Task<AiJobResult> RunAsync(Func<Task<IReadOnlyList<string>>> body)
    {
        try
        {
            var later = await body();
            return new AiJobResult(Status.Error.Length == 0, false, Status.Error, later);
        }
        catch (OperationCanceledException)
        {
            return new AiJobResult(false, true, "Stopped. Press the button again to continue; finished downloads are kept.", []);
        }
        catch (Exception e)
        {
            Status.Fail(e.Message);
            return new AiJobResult(false, false, e.Message, []);
        }
    }

    private async Task<IReadOnlyList<string>> TurnOnCoreAsync(AiChoice choice, CancellationToken cancel)
    {
        if (choice.Service == AiService.Program)
            return await TurnOnProgramAsync(choice, cancel);
        var local = choice.Service == AiService.Ollama;
        var remote = choice.Service == AiService.Remote;
        Status.Set(remote ? $"Connecting to the Ollama at {choice.RemoteUrl}..." : local ? "Looking for Ollama..." : "Asking your chat service...");
        // another program already answers for the bots: a second one would set up a model it does not use
        if (await bridge.FindOtherAsync(cancel) is not null)
            throw new AiBotsException(OtherProgramMessage);

        if (remote)
            await TurnOnRemoteAsync(choice, cancel);
        else if (!local)
            await CheckServiceAsync(choice, cancel);
        else
        {
            if (!await ollama.IsAnsweringAsync(cancel))
            {
                if (ollama.FindExecutable() is null)
                    await InstallOllamaAsync(cancel);
                await StartOllamaAsync(choice.Workers, cancel);
            }

            if (!OllamaClient.Has(await client.ModelsAsync(cancel), choice.Model))
            {
                await PullWithRetriesAsync(choice.Model, client, cancel);
                if (!OllamaClient.Has(choice.Pulled, choice.Model))
                    choice.Pulled.Add(choice.Model);
            }
        }

        if (!python.IsReady)
            await python.EnsureAsync(Status, cancel);

        Status.Set("Saving the server setting...");
        choice.On = true;
        if (choice.Service == AiService.Api)
            _apiFile.Write(choice.ApiUrl, choice.ApiModel, choice.ApiKey);
        else
            _apiFile.Clear();
        AiChoiceStore.Save(paths, choice);
        var later = conf.Write(choice);
        // our Ollama is not needed with another PC's Ollama or the player's own service
        if (!local)
            await ollama.StopOursAsync(cancel);
        await bridge.StopAsync(cancel);
        if (await server.IsWorldRunningAsync(cancel))
        {
            if (local && ollama.IsManaged())
            {
                Status.Set("Starting Ollama...");
                await ollama.StopAsync(cancel);
                await _delay(TimeSpan.FromMilliseconds(1500), cancel);
                ollama.StartServe(choice.Workers);
                await ollama.WaitAnsweringAsync(TimeSpan.FromSeconds(45), cancel, _delay);
            }
            await bridge.StartAsync(choice, cancel);
        }
        else
        {
            await RestAsync(cancel);
        }
        return later;
    }

    /// <summary>
    /// Another PC's Ollama must answer (5 s); then the picked model, and any others asked for, are downloaded onto it when it does not have
    /// them (its own <c>/api/pull</c>, the same bar as here). Nothing is installed or started on this PC for Ollama, and a model downloaded
    /// there is not one of this PC's to remove.
    /// </summary>
    private async Task TurnOnRemoteAsync(AiChoice choice, CancellationToken cancel)
    {
        Status.SetDetail(choice.RemoteUrl, null);
        var remote = _remoteClients(choice.RemoteUrl);
        if (!await remote.IsAnsweringAsync(RemoteAnswerLimit, cancel))
            throw new AiBotsException(RemoteNoAnswerMessage(choice.RemoteUrl));
        var want = new List<string> { choice.Model };
        foreach (var model in choice.PullAlso)
            if (!OllamaClient.Has(want, model))
                want.Add(model);
        var there = await remote.ModelsAsync(cancel);
        foreach (var model in want)
        {
            cancel.ThrowIfCancellationRequested();
            if (!OllamaClient.Has(there, model))
                await PullWithRetriesAsync(model, remote, cancel);
        }
    }

    /// <summary>
    /// The player's own AI service is asked for its model list once (10 s): no answer at all, or the key refused (401, 403), stops here.
    /// Any other answer means it is there (some services have no model list).
    /// </summary>
    private async Task CheckServiceAsync(AiChoice choice, CancellationToken cancel)
    {
        Status.SetDetail(choice.ApiUrl, null);
        var result = await _serviceCheck.CheckAsync(choice.ApiUrl, choice.ApiKey, cancel);
        switch (result.Status)
        {
            case ServiceCheckStatus.KeyRefused:
                throw new AiBotsException(ApiKeyRefusedMessage(choice.ApiUrl, result.Code));
            case ServiceCheckStatus.NoAnswer:
                throw new AiBotsException(ApiNoAnswerMessage(choice.ApiUrl, result.Why));
        }
    }

    /// <summary>
    /// The player's own program answers: the realm's bridge and actions on, ours stopped and not started, our Ollama ended. A program of
    /// theirs that is a copy of ours is left alone too (it is theirs).
    /// </summary>
    private async Task<IReadOnlyList<string>> TurnOnProgramAsync(AiChoice choice, CancellationToken cancel)
    {
        Status.Set("Saving the server setting...");
        choice.On = true;
        _apiFile.Clear();
        AiChoiceStore.Save(paths, choice);
        var later = conf.Write(choice);
        await bridge.StopAsync(cancel);
        Directory.CreateDirectory(paths.BridgeDir);   // their program may want it before the realm's first start
        await ollama.StopOursAsync(cancel);
        return later;
    }

    private async Task<IReadOnlyList<string>> TurnOffCoreAsync(AiChoice choice, CancellationToken cancel)
    {
        Status.Set("Saving the server setting...");
        choice.On = false;
        AiChoiceStore.Save(paths, choice);
        var later = conf.Write(choice);
        await bridge.StopAsync(cancel, alsoOthers: true);
        // off means off: nothing on this PC uses our Ollama any more, so its model leaves the graphics memory now, server running or not
        await ollama.StopOursAsync(cancel);
        return later;
    }

    private async Task<IReadOnlyList<string>> RemoveAllCoreAsync(AiChoice choice, IReadOnlyList<AiTier> tiers, CancellationToken cancel)
    {
        var later = await TurnOffCoreAsync(choice, cancel);
        Status.Set("Looking for Ollama...");
        if (!await ollama.IsAnsweringAsync(cancel))
        {
            if (ollama.FindExecutable() is not null)
            {
                ollama.StartServe(0);
                if (!await ollama.WaitAnsweringAsync(TimeSpan.FromSeconds(45), cancel, _delay))
                    throw new AiBotsException(NoServeMessage);
            }
        }
        if (await ollama.IsAnsweringAsync(cancel))
        {
            var installed = (await client.ModelsAsync(cancel)).ToList();
            var ours = tiers.Select(t => t.Model).Concat(AiTiers.LegacyModels).Concat(AiTiers.Before0136).Concat(choice.Pulled).Distinct().ToList();
            foreach (var model in ours)
            {
                if (!OllamaClient.Has(installed, model))
                    continue;
                Status.Set($"Removing {model}...");
                await client.DeleteAsync(model, cancel);
                installed.RemoveAll(m => string.Equals(m, model, StringComparison.OrdinalIgnoreCase));
                choice.Pulled.RemoveAll(m => string.Equals(m, model, StringComparison.OrdinalIgnoreCase));
            }
        }
        AiChoiceStore.Save(paths, choice);
        python.Remove();
        await ollama.StopOursAsync(cancel);
        return later;
    }

    private async Task RestAsync(CancellationToken cancel)
    {
        if (ollama.OwnsServe() && !await server.IsWorldRunningAsync(cancel))
            await ollama.StopOursAsync(cancel);
    }

    private async Task InstallOllamaAsync(CancellationToken cancel)
    {
        await ollamaInstaller.InstallAsync(Status, cancel);
        if (ollama.FindExecutable() is null)
            throw new AiBotsException("Ollama's installer did not finish (code -). You can install it from ollama.com yourself, then press the button again.");
        ollama.TakeOver();
    }

    private async Task StartOllamaAsync(int workers, CancellationToken cancel)
    {
        Status.Set("Starting Ollama...");
        if (await ollama.WaitAnsweringAsync(TimeSpan.FromSeconds(15), cancel, _delay))
            return;
        ollama.StartServe(workers);
        if (!await ollama.WaitAnsweringAsync(TimeSpan.FromSeconds(45), cancel, _delay))
            throw new AiBotsException(NoServeMessage);
    }

    private async Task PullWithRetriesAsync(string model, OllamaClient target, CancellationToken cancel)
    {
        for (var attempt = 1; ; attempt++)
        {
            string reason;
            try
            {
                await PullOnceAsync(model, target, cancel);
                return;
            }
            catch (OllamaPullException e)
            {
                if (attempt >= PullAttempts || NoRetry().IsMatch(e.Reason))
                    throw PullFailure(model, e.Reason);
                reason = e.Reason;
            }
            catch (Exception e) when (e is HttpRequestException or IOException && !cancel.IsCancellationRequested)
            {
                if (attempt >= PullAttempts)
                    throw PullFailure(model, e.Message);
                reason = e.Message;
            }

            if (reason.Length > 90)
                reason = reason[..90] + "...";
            for (var seconds = Math.Min(30, 5 << (attempt - 1)); seconds > 0; seconds--)
            {
                Status.SetDetail($"Download stopped ({reason}): trying again ({attempt + 1} of {PullAttempts}) in {seconds} s...", null);
                await _delay(TimeSpan.FromSeconds(1), cancel);
            }
        }
    }

    private async Task PullOnceAsync(string model, OllamaClient target, CancellationToken cancel)
    {
        Status.Set($"Downloading the model {model}...", 0);
        await target.PullAsync(model, p =>
        {
            if (p.Verifying)
                Status.SetDetail("Checking the download...", null);
            else
                Status.SetDetail(AiJobStatus.Megabytes(p.Completed, p.Total), p.Fraction);
        }, cancel);
    }

    // A download that kept breaking off is the network between Ollama and its download site, not Ollama: "a newer Ollama may be needed"
    // sent a player to reinstall Ollama for nothing (a player, 0.1.37; that site is blocked or slowed by some providers).
    internal static AiBotsException PullFailure(string model, string reason)
        => NetworkTrouble().IsMatch(reason)
            ? new($"The model {model} could not be downloaded: {reason}. Ollama cannot reach its download site (registry.ollama.ai): it is blocked or very slow on some networks. Try again later, or with a VPN.")
            : new($"The model {model} could not be downloaded: {reason}. A newer Ollama may be needed (ollama.com).");

    [GeneratedRegex(@"time(d)?\s?out|timeout|connection|reset|refused|EOF|dial tcp|tls|handshake|no such host|i/o|unreachable|network|registry|certificate|\b(403|429|5\d\d)\b|stopped at|forcibly|prematurely|sending the request", RegexOptions.IgnoreCase)]
    private static partial Regex NetworkTrouble();

    public const string OtherProgramMessage = "A chat program from another folder already answers for the bots. Press Turn off first (it stops that program), then press this button again.";
    public const string NoServeMessage = "Ollama is installed but does not answer. Start Ollama (for example: ollama serve) and try again.";

    public static string RemoteNoAnswerMessage(string remoteUrl)
        => $"The Ollama at {remoteUrl} does not answer. On that PC, start Ollama with OLLAMA_HOST=0.0.0.0 and allow port 11434 in its firewall, then press the button again.";

    public static string ApiNoAnswerMessage(string url, string why)
        => $"Your chat service at {url} does not answer ({why}). Check the address and that it runs, then press the button again.";

    public static string ApiKeyRefusedMessage(string url, int code)
        => $"Your chat service at {url} refused the key (HTTP {code}). Check the key, then press the button again.";

    [GeneratedRegex("not found|does not exist|newer version|requires", RegexOptions.IgnoreCase)]
    private static partial Regex NoRetry();
}
