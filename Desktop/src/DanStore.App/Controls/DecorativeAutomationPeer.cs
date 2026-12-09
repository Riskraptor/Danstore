using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace DanStore.App.Controls;

/// <summary>
/// How screen readers see a picture that only decorates: an app's icon next
/// to its name, a spinner next to the words that say what is happening. It is
/// left out, with everything inside it, so Narrator reads the name of the
/// card or button around it instead of "DanStore.App.Controls.AppIcon".
/// </summary>
internal sealed class DecorativeAutomationPeer(Control owner) : ControlAutomationPeer(owner)
{
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    protected override bool IsContentElementCore() => false;
    protected override bool IsControlElementCore() => false;
}
