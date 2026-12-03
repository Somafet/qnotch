using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Headphones;

/// <summary>The Home card: up to three headsets, or a state with the Bluetooth settings link at the trailing end.</summary>
internal sealed class HeadphonesCard : Grid
{
    readonly HeadphonesState _st;
    readonly StackPanel _rows = new();
    readonly TextBlock _message = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly FrameworkElement _state;

    public HeadphonesCard(HeadphonesState st, Action openSettings)
    {
        _st = st;
        _message.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var link = new Button { Content = L.T("headphones.bluetooth-settings"), Style = (Style)Application.Current.FindResource("LinkButton"),
            FontSize = 11, Padding = new Thickness(3, 0, 3, 0), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, -3, 0) };
        AutomationProperties.SetAutomationId(link, "headphones-bluetooth-settings");
        link.Click += (_, _) => openSettings();
        var state = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        state.Children.Add(_message);
        state.Children.Add(link);
        _state = state;
        _rows.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_rows);
        Children.Add(_state);
        UiKit.Watch(this, st, Sync, nameof(HeadphonesState.Status), nameof(HeadphonesState.Rows));
    }

    void Sync()
    {
        var s = _st.Status;
        _message.Text = s switch
        {
            HeadphonesStatus.NonePaired => L.T("headphones.none-paired"),
            HeadphonesStatus.BluetoothOff => L.T("headphones.bluetooth-off"),
            _ => "",
        };
        _state.Visibility = s is HeadphonesStatus.NonePaired or HeadphonesStatus.BluetoothOff ? Visibility.Visible : Visibility.Collapsed;
        _rows.Visibility = s == HeadphonesStatus.Rows ? Visibility.Visible : Visibility.Collapsed;
        _rows.Children.Clear();
        if (s != HeadphonesStatus.Rows) return;
        var rows = _st.Rows;
        for (var i = 0; i < rows.Count; i++) _rows.Children.Add(Row(rows[i], i, i > 0));
    }

    static FrameworkElement Row(HeadsetRow r, int index, bool gap)
    {
        FrameworkElement glyph = r.AirPods ? UiKit.LineIcon(Glyphs.Earbud, 14, "TextSecondaryBrush") : UiKit.Glyph(HeadphonesModule.Icon, 14, "TextSecondaryBrush");
        glyph.VerticalAlignment = VerticalAlignment.Center;
        glyph.Margin = new Thickness(0, 0, 8, 0);
        var name = new TextBlock { Text = r.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var top = new DockPanel();
        DockPanel.SetDock(glyph, Dock.Left);
        top.Children.Add(glyph);
        if (r.Trailing is { } t)
        {
            var trailing = new TextBlock { Text = t, FontSize = 12, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            trailing.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            DockPanel.SetDock(trailing, Dock.Right);
            top.Children.Add(trailing);
        }
        top.Children.Add(name);

        var row = new StackPanel { Margin = new Thickness(0, gap ? 6 : 0, 0, 0) };
        AutomationProperties.SetAutomationId(row, $"headphones-device-{index}");
        row.Children.Add(top);
        if (r.Parts is { } parts)
        {
            var line = new WrapPanel { Margin = new Thickness(22, 1, 0, 0) };
            for (var i = 0; i < parts.Count; i++)
            {
                foreach (var piece in Part((i > 0 ? " · " : "") + parts[i].Text)) line.Children.Add(piece);
                if (parts[i].InEar) line.Children.Add(Dot());
            }
            row.Children.Add(line);
        }
        else if (r.Detail is { } detail)
        {
            var line = Muted(detail);
            line.Margin = new Thickness(22, 1, 0, 0);
            row.Children.Add(line);
        }
        return row;
    }

    /// <summary>A part's text; the charging mark is drawn as the theme's bolt glyph, the platform's charging mark, between two texts.</summary>
    static IEnumerable<FrameworkElement> Part(string text)
    {
        var at = text.IndexOf(HeadphonesText.Charging, StringComparison.Ordinal);
        if (at < 0) { yield return Muted(text); yield break; }
        yield return Muted(text[..at]);
        var bolt = UiKit.Glyph(Glyphs.Bolt, 9, "TextSecondaryBrush");
        bolt.VerticalAlignment = VerticalAlignment.Center;
        yield return bolt;
        yield return Muted(text[(at + HeadphonesText.Charging.Length)..]);
    }

    static TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 11 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        return t;
    }

    /// <summary>The small in-ear dot after a pod's level, named for assistive technology.</summary>
    static FrameworkElement Dot()
    {
        var dot = new TextBlock { Text = "●", FontSize = 6, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        AutomationProperties.SetName(dot, L.T("headphones.in-ear"));
        return dot;
    }
}

/// <summary>Settings, Headphones: three switches. The case row shows only while an AirPods is paired; its value is kept when hidden.</summary>
internal static class HeadphonesSection
{
    public static FrameworkElement Create(ModuleContext ctx, HeadphonesState st, HeadphonesSettings set, Action changed)
    {
        var page = UiKit.Page(L.T("headphones.name"));
        void Save() { ctx.Settings.Save("headphones", set); changed(); }

        var connected = UiKit.Toggle(set.ShowConnected, v => { Analytics.Track("settings", "change", target: "headphones_show_connected", enabled: v); set.ShowConnected = v; Save(); });
        AutomationProperties.SetAutomationId(connected, "headphones-show-connected");
        page.Children.Add(UiKit.Row(L.T("headphones.show-connected"), L.T("headphones.show-connected.hint"), connected));

        var showCase = UiKit.Toggle(set.ShowCase, v => { Analytics.Track("settings", "change", target: "headphones_show_case", enabled: v); set.ShowCase = v; Save(); });
        AutomationProperties.SetAutomationId(showCase, "headphones-show-case");
        var caseRow = UiKit.Row(L.T("headphones.show-case"), L.T("headphones.show-case.hint"), showCase);
        page.Children.Add(caseRow);

        var low = UiKit.Toggle(set.LowBattery, v => { Analytics.Track("settings", "change", target: "headphones_low_battery", enabled: v); set.LowBattery = v; Save(); });
        AutomationProperties.SetAutomationId(low, "headphones-low-battery");
        page.Children.Add(UiKit.Row(L.T("headphones.low-battery"), L.T("headphones.low-battery.hint"), low));

        UiKit.Watch(caseRow, st, () => caseRow.Visibility = st.AirPodsPaired ? Visibility.Visible : Visibility.Collapsed, nameof(HeadphonesState.AirPodsPaired));
        return page;
    }
}
