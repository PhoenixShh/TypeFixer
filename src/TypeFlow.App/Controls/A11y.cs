using System.Windows;
using System.Windows.Automation.Peers;

namespace TypeFlow.App.Controls;

/// <summary>UI Automation helpers shared by the custom controls.</summary>
public static class A11y
{
    /// <summary>
    /// Raises LiveRegionChanged for an element whose AutomationProperties.LiveSetting is set, so
    /// screen readers announce the text that was just placed in it.
    /// </summary>
    public static void Announce(UIElement element)
    {
        AutomationPeer? peer = UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
