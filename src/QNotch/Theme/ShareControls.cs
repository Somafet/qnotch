using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using QNotch.Core;
using QNotch.Modules;

namespace QNotch.Theme;

internal static class ShareControls
{
    public static MenuItem? Menu(ShareTarget[] targets)
    {
        if (targets.Length == 0) return null;
        var group = new MenuItem { Header = L.T("devices.send-to-menu") };
        foreach (var target in targets)
        {
            var title = targets.Length == 1 ? L.T("devices.send-to", target.Name) : target.Name;
            var item = new MenuItem { Header = new TextBlock { Text = title, MaxWidth = 320,
                TextTrimming = TextTrimming.CharacterEllipsis }, IsEnabled = target.Enabled, ToolTip = target.Hint };
            AutomationProperties.SetAutomationId(item, "devices-send-" + group.Items.Count);
            AutomationProperties.SetName(item, title);
            ToolTipService.SetShowOnDisabled(item, true);
            item.Click += (_, _) => target.Send();
            if (targets.Length == 1) return item;
            group.Items.Add(item);
        }
        group.IsEnabled = targets.Any(t => t.Enabled);
        group.ToolTip = targets[0].Hint;
        ToolTipService.SetShowOnDisabled(group, true);
        return group;
    }

    public static FrameworkElement Strip(TransferStatus status)
    {
        var strip = new DockPanel { Margin = new Thickness(11, 0, 11, 12) };
        AutomationProperties.SetAutomationId(strip, "devices-transfer");
        var cancel = new Button { Content = L.T("taildrop.cancel"), Margin = new Thickness(12, 0, 0, 0) };
        AutomationProperties.SetAutomationId(cancel, "devices-transfer-cancel");
        cancel.Click += (_, _) => status.Cancel?.Invoke();
        DockPanel.SetDock(cancel, Dock.Right);
        strip.Children.Add(cancel);
        var label = UiKit.Text("");
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        var bar = new ProgressBar { Height = 4, Margin = new Thickness(0, 5, 0, 0), Maximum = 1 };
        strip.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label, bar } });
        void Update()
        {
            strip.Visibility = status.Message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            label.Text = status.Message;
            AutomationProperties.SetName(bar, status.Message);
            bar.Visibility = status.Progress.HasValue ? Visibility.Visible : Visibility.Collapsed;
            bar.Value = status.Progress ?? 0;
            cancel.Visibility = status.Cancel == null ? Visibility.Collapsed : Visibility.Visible;
        }
        strip.Loaded += (_, _) => { status.Changed += Update; Update(); };
        strip.Unloaded += (_, _) => status.Changed -= Update;
        Update();
        return strip;
    }
}
