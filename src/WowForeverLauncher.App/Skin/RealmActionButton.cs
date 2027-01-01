using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace WowForeverLauncher.App.Skin;

/// <summary>The Start or Stop button on the realm card; screen readers and UI tests can press it.</summary>
internal sealed class RealmActionButton : FButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new ActionPeer(this);

    private sealed class ActionPeer : ControlAutomationPeer, IInvokeProvider
    {
        public ActionPeer(RealmActionButton owner) : base(owner) { }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        public void Invoke()
        {
            EnsureEnabled();
            ((RealmActionButton)Owner).PerformClick();
        }
    }
}
