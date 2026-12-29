using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using QNotch.Core;

namespace QNotch.Modules.Ai;

/// <summary>
/// The still dot after a provider's name while its agent works (spec/ai-usage.md, In use). The space before it and around it belongs to it, so
/// that its tooltip does not need a pointer on 6 units. A plain Ellipse would not be in the accessibility tree.
/// </summary>
public sealed class InUseDot : Border
{
    public InUseDot()
    {
        var dot = new Ellipse { Width = 6, Height = 6 };
        dot.SetResourceReference(Shape.FillProperty, "AccentBrush");
        Child = dot;
        Padding = new Thickness(6, 3, 0, 3);
        Background = Brushes.Transparent;
        VerticalAlignment = VerticalAlignment.Center;
        ToolTip = L.T("ai.in-use.tip");
        AutomationProperties.SetName(this, L.T("ai.in-use.tip"));
        AutomationProperties.SetAutomationId(this, "ai-in-use");
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(InUseDot owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetClassNameCore() => nameof(InUseDot);
    }
}
