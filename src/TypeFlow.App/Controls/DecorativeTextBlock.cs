using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace TypeFlow.App.Controls;

/// <summary>
/// A TextBlock that exposes no UI Automation peer. Used for decorative icon glyphs so screen
/// readers do not announce private-use icon-font characters as text.
/// </summary>
public class DecorativeTextBlock : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
