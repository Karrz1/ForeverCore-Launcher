using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.App.Bots;

/// <summary>What the AI BOTS box on the main window shows.</summary>
public sealed record AiBoxView(string Text, string Model, LampKind Lamp, bool Active);

/// <summary>
/// The AI BOTS box of the main window (the original's PaintAi header box): the lamp and two lines for the saved choice. Another program
/// started by hand shows its own model. The box turns red when another PC's Ollama, which the choice relies on, stops answering.
/// </summary>
public static class AiBox
{
    /// <param name="remoteDown">The AI BOTS tab watches another PC's Ollama (the saved choice's) and it does not answer.</param>
    public static AiBoxView Compute(AiChoice choice, bool bridgeRunning, AiOther? other, bool worldRunning, bool remoteDown)
    {
        if (!bridgeRunning && other is not null)
            return new AiBoxView(BotStrings.T("ai.box.other"), other.Model, LampKind.Green, true);
        var theirs = choice.Service == AiService.Program;
        var down = choice.On && choice.Service == AiService.Remote && remoteDown;
        var lamp = !choice.On ? LampKind.Off
            : down ? LampKind.Red
            : bridgeRunning || (theirs && worldRunning) ? LampKind.Green
            : worldRunning ? LampKind.Amber
            : LampKind.Off;
        var text = !choice.On ? BotStrings.T("ai.box.off")
            : choice.Service == AiService.Api ? BotStrings.T("ai.box.api")
            : theirs ? BotStrings.T("ai.box.program")
            : BotStrings.T("ai.box.on", BotStrings.T("ai.tier." + choice.Tier));
        var model = !choice.On ? "" : choice.Service == AiService.Api ? choice.ApiModel : theirs ? "" : choice.Model;
        return new AiBoxView(text, model, lamp, choice.On);
    }
}
