namespace WowForeverLauncher.Core.Bots;

public enum Lamp { Green, Yellow, Red, Gray }

/// <summary>Everything the panel shows that depends on the state, as plain text: no UI types, so it can be tested.</summary>
/// <param name="OnKey">The shared-table key of the Turn on button's text (the English text of it is <paramref name="OnText"/>).</param>
public sealed record AiPanelView(string State, Lamp Lamp, string Run, string OnText, bool OnEnabled, bool OffEnabled, bool RemoveEnabled, string OnKey = "ai.on")
{
    public const string OtherNote = "Nothing to download: just play. To set bot chat up here instead, close the other chat program first.";
    public const string NoServerNote = "This launcher has no server of its own to set up here, so bot chat cannot be turned on. Point FOREVER_SERVER_DIR at the server folder.";
    public const string KeptNote = "The setting is kept: bot chat starts with the server until you turn it off.";
    public const string LocalNote = "Everything runs on this PC: nothing you say to bots is sent anywhere. Ollama runs only while the server runs.";

    public static string TierName(string key) => key switch
    {
        AiTiers.Cpu => "No graphics card",
        AiTiers.Low => "Low",
        AiTiers.Medium => "Medium",
        AiTiers.High => "High",
        _ => key,
    };

    public static string Need(AiTier tier) => tier.Key == AiTiers.Cpu ? "any PC" : $"card {tier.MinVram} GB+";

    public static string PcLine(HardwareInfo hardware, string suggestedKey)
    {
        var ram = hardware.RamGb > 0 ? hardware.RamGb.ToString() : "?";
        return hardware.VramGb > 0
            ? $"This PC: graphics card {hardware.VramGb} GB, memory {ram} GB. Suggested: {TierName(suggestedKey)}."
            : $"This PC: graphics card not found, memory {ram} GB. Suggested: {TierName(suggestedKey)}.";
    }

    /// <summary>What turning on will download, for this OS.</summary>
    public static string DownloadNote(AiTier tier)
        => OperatingSystem.IsWindows()
            ? $"Turning it on downloads what is missing: Ollama (about 1 GB, ollama.com), the model ({tier.Gb:0.0} GB) and a small Python (about 11 MB, python.org). All free."
            : OperatingSystem.IsMacOS()
                ? $"Turning it on downloads what is missing: Ollama (about 0.2 GB, github.com/ollama), the model ({tier.Gb:0.0} GB). Python 3 comes from your Mac (brew install python). All free."
                : $"Turning it on downloads what is missing: Ollama (about 1.5 GB, github.com/ollama), the model ({tier.Gb:0.0} GB). Python 3 comes from your system (python3 with venv). All free.";

    /// <param name="pick">The AI service as picked in the tab and not saved yet; null: the saved choice's.</param>
    public static AiPanelView Compute(
        AiChoice saved, AiSnapshot snapshot, AiTier selected, bool swearing, string? jobStep,
        bool worldRunning, bool pythonReady, bool serverBusy, bool hasServer, AiServicePick? pick = null)
    {
        pick ??= AiServicePick.Of(saved);
        var job = jobStep is not null;
        var other = snapshot.BridgeRunning ? null : snapshot.Other;
        var theirs = saved.Service == AiService.Program;
        var remoteDown = saved.Service == AiService.Remote && snapshot.Remote is { } seen && seen.Url == saved.RemoteUrl && seen.Down;

        string state;
        Lamp lamp;
        if (job)
            (state, lamp) = (jobStep!, Lamp.Yellow);
        else if (other is not null)
            (state, lamp) = ("Bot chat is running from another folder", snapshot.RealmOn ? Lamp.Green : Lamp.Yellow);
        else if (saved.On && snapshot.RealmOn && theirs)
            (state, lamp) = ("Bot chat is on: your own program", worldRunning ? Lamp.Green : Lamp.Yellow);
        else if (saved.On && snapshot.RealmOn && saved.Service == AiService.Api)
            (state, lamp) = ($"Bot chat is on: your own chat service ({saved.ApiModel})", snapshot.BridgeRunning ? Lamp.Green : Lamp.Yellow);
        else if (saved.On && snapshot.RealmOn && saved.Service == AiService.Remote)
            (state, lamp) = ($"Bot chat is on: {TierName(saved.Tier)} ({saved.Model}) on {AiService.RemoteHost(saved.RemoteUrl)}",
                remoteDown ? Lamp.Red : snapshot.BridgeRunning ? Lamp.Green : Lamp.Yellow);
        else if (saved.On && snapshot.RealmOn)
            (state, lamp) = ($"Bot chat is on: {TierName(saved.Tier)} ({saved.Model})", snapshot.BridgeRunning ? Lamp.Green : Lamp.Yellow);
        else if (snapshot.OldChatOn)
            (state, lamp) = ($"The old bot chat is on ({snapshot.OldChatModel}): turn on bot chat to replace it", Lamp.Yellow);
        else
            (state, lamp) = ("Bot chat is off", Lamp.Gray);

        var run = "";
        if (!job && other is not null)
            run = snapshot.RealmOn
                ? $"A chat program from another folder answers for the bots: {(other.Model.Length > 0 ? other.Model : "?")}, {(other.Workers > 0 ? other.Workers.ToString() : "?")} at a time. Turn off stops it."
                : "A chat program from another folder is running, but this server has bot chat off, so bots don't use it. Turn off stops it.";
        else if (!job && saved.On && snapshot.RealmOn && theirs)
            run = worldRunning ? "Your program answers in the server's BotBridge folder." : "They start with the server.";
        else if (!job && saved.On && snapshot.RealmOn)
            run = snapshot.BridgeRunning ? "Running now."
                : worldRunning ? (pythonReady ? "Starting with the server..." : "The server runs, but the chat program is missing: press Check and turn on.")
                : "They start with the server.";
        else if (!job && saved.On)
            run = "The server setting is off: press Check and turn on.";

        var same = saved.On && pick.SameService(saved) && saved.Swearing == swearing
            && (!pick.IsOllamaKind || (saved.Tier == selected.Key && string.Equals(saved.Model, selected.Model, StringComparison.OrdinalIgnoreCase)));
        // the picked model is there already (Ollama answers and lists it) and so is our Python: nothing to download
        var haveModel = snapshot.OnPc is { } onPc ? OllamaClient.Has(onPc, selected.Model) && pythonReady : snapshot.HaveModel;
        var (onText, onKey) = same ? ("Check and turn on", "ai.on.again")
            : saved.On ? ("Apply the change", "ai.on.change")
            : !pick.IsOllamaKind || (haveModel && !pick.PullAll) ? ("Turn on", "ai.on")
            : ("Download and turn on", "ai.on.download");
        var free = !job && !serverBusy && hasServer;
        // a bridge program from another folder answers already, unless the player's own program is the one meant to
        return new AiPanelView(state, lamp, run, onText,
            OnEnabled: free && (other is null || pick.Service == AiService.Program) && pick.IsReady(selected.Model),
            OffEnabled: free && (saved.On || snapshot.RealmOn || snapshot.OldChatOn || other is not null),
            RemoveEnabled: free && other is null,
            OnKey: onKey);
    }
}
