using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.Core.Tests.Bots;

public class PanelModelTests
{
    private static readonly AiTier Low = AiTiers.Defaults[1];
    private static AiSnapshot Snap(bool realmOn = false, bool oldChat = false, bool running = false, AiOther? other = null, bool haveModel = false)
        => new(realmOn, oldChat, "llama3.2:3b", running, other, haveModel);
    private static AiChoice Saved(bool on = false) => new() { On = on, Tier = "low", Model = Low.Model, Swearing = false };

    private static AiPanelView View(AiChoice saved, AiSnapshot snap, string? job = null, bool world = false, bool python = true, bool busy = false, bool hasServer = true, bool swearing = false, AiTier? selected = null)
        => AiPanelView.Compute(saved, snap, selected ?? Low, swearing, job, world, python, busy, hasServer);

    [Fact]
    public void Off_state_offers_download_and_has_nothing_to_turn_off()
    {
        var view = View(Saved(), Snap());
        Assert.Equal("Bot chat is off", view.State);
        Assert.Equal(Lamp.Gray, view.Lamp);
        Assert.Equal("Download and turn on", view.OnText);
        Assert.True(view.OnEnabled);
        Assert.False(view.OffEnabled);
        Assert.True(view.RemoveEnabled);
        Assert.Equal("Turn on", View(Saved(), Snap(haveModel: true)).OnText);
    }

    [Fact]
    public void On_state_shows_running_or_waiting_for_the_server()
    {
        var running = View(Saved(true), Snap(realmOn: true, running: true));
        Assert.Equal("Bot chat is on: Low (lfm3:1.7b)", running.State);
        Assert.Equal(Lamp.Green, running.Lamp);
        Assert.Equal("Running now.", running.Run);
        Assert.Equal("Check and turn on", running.OnText);
        Assert.True(running.OffEnabled);

        var waiting = View(Saved(true), Snap(realmOn: true));
        Assert.Equal(Lamp.Yellow, waiting.Lamp);
        Assert.Equal("They start with the server.", waiting.Run);
        Assert.StartsWith("Starting", View(Saved(true), Snap(realmOn: true), world: true).Run);
        Assert.Contains("missing", View(Saved(true), Snap(realmOn: true), world: true, python: false).Run);
        Assert.Contains("setting is off", View(Saved(true), Snap(realmOn: false)).Run);
    }

    [Fact]
    public void A_changed_tier_or_swearing_asks_to_apply()
    {
        Assert.Equal("Apply the change", View(Saved(true), Snap(realmOn: true, running: true), swearing: true).OnText);
        Assert.Equal("Apply the change", View(Saved(true), Snap(realmOn: true, running: true), selected: AiTiers.Defaults[2]).OnText);
    }

    [Fact]
    public void A_hand_started_bridge_blocks_turning_on_and_is_described()
    {
        var view = View(Saved(), Snap(realmOn: true, other: new AiOther(5, "my:7b", 3)));
        Assert.Equal("Bot chat is running from another folder", view.State);
        Assert.Equal("A chat program from another folder answers for the bots: my:7b, 3 at a time. Turn off stops it.", view.Run);
        Assert.False(view.OnEnabled);
        Assert.False(view.RemoveEnabled);
        Assert.True(view.OffEnabled);   // Turn off stops it
        Assert.Equal("A chat program from another folder answers for the bots: ?, ? at a time. Turn off stops it.", View(Saved(), Snap(realmOn: true, other: new AiOther(5, "", 0))).Run);
        Assert.Contains("has bot chat off", View(Saved(), Snap(realmOn: false, other: new AiOther(5, "m", 1))).Run);
        // our own bridge running wins over a stale "other"
        Assert.Equal("Bot chat is off", View(Saved(), Snap(running: true, other: new AiOther(5, "m", 1))).State);
    }

    [Fact]
    public void The_old_chat_is_called_out()
    {
        var view = View(Saved(), Snap(oldChat: true));
        Assert.Equal("The old bot chat is on (llama3.2:3b): turn on bot chat to replace it", view.State);
        Assert.True(view.OffEnabled);
    }

    [Fact]
    public void A_running_job_or_busy_server_or_no_server_disables_the_buttons()
    {
        var job = View(Saved(true), Snap(realmOn: true), job: "Downloading Ollama...");
        Assert.Equal("Downloading Ollama...", job.State);
        Assert.False(job.OnEnabled || job.OffEnabled || job.RemoveEnabled);
        Assert.Equal("", job.Run);
        Assert.False(View(Saved(true), Snap(realmOn: true), busy: true).OnEnabled);
        Assert.False(View(Saved(true), Snap(realmOn: true), hasServer: false).OffEnabled);
    }

    [Fact]
    public void Pc_line_and_tier_labels()
    {
        Assert.Equal("This PC: graphics card 8 GB, memory 16 GB. Suggested: Medium.", AiPanelView.PcLine(new HardwareInfo(16, 8), "med"));
        Assert.Equal("This PC: graphics card not found, memory ? GB. Suggested: No graphics card.", AiPanelView.PcLine(new HardwareInfo(0, 0), "cpu"));
        Assert.Equal("any PC", AiPanelView.Need(AiTiers.Defaults[0]));
        Assert.Equal("card 16 GB+", AiPanelView.Need(AiTiers.Defaults[3]));
    }
}
