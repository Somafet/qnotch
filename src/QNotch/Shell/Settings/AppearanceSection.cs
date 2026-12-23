using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Shell.Settings;

public static class AppearanceSection
{
    static readonly string[] Accents = ["#5B9DFF", "#7C83FF", "#B07CFF", "#FF7CB0", "#FF7A6B", "#FFB54D", "#4CD98C", "#3CC8D9"];

    public static FrameworkElement Create(GeneralSettings gs, CardLayout layout, SurfaceStyles styles, PetChoice pets)
    {
        var page = UiKit.Page(L.T("settings.appearance.title"));

        page.Children.Add(new StylePicker(styles));

        // Theme: segmented control
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var mode in Enum.GetValues<ThemeChoice>())
        {
            var m = mode;
            var rb = new RadioButton { Style = (Style)Application.Current.FindResource("SegmentButton"), Content = m switch { ThemeChoice.Dark => L.T("settings.appearance.dark"), ThemeChoice.Light => L.T("settings.appearance.light"), _ => L.T("settings.appearance.system") }, GroupName = "theme", IsChecked = gs.Theme == m };
            // Checked fires only when the choice changes, so clicking the selected one records nothing (spec/analytics.md).
            rb.Checked += (_, _) => { if (gs.Theme == m) return; QNotch.Core.Analytics.Track("settings", "change", target: "theme"); gs.Theme = m; };
            seg.Children.Add(rb);
        }
        var segBox = new Border { CornerRadius = new CornerRadius(8), Child = seg };
        segBox.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
        var themeRow = UiKit.Row(L.T("settings.appearance.theme"), L.T("settings.appearance.theme.hint"), segBox);
        page.Children.Add(themeRow);

        // Accent swatches
        var sw = new StackPanel { Orientation = Orientation.Horizontal };
        var rings = new List<(Border ring, string hex)>();
        void Mark() { foreach (var (r, h) in rings) { if (string.Equals(h, gs.AccentColor, StringComparison.OrdinalIgnoreCase)) r.SetResourceReference(Border.BorderBrushProperty, "TextPrimaryBrush"); else r.BorderBrush = Brushes.Transparent; } }
        foreach (var hex in Accents)
        {
            var h = hex;
            var ring = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                Background = Brushes.Transparent, ToolTip = h,
                Child = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(2), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)) },
            };
            ring.MouseEnter += (_, _) => { if (!string.Equals(h, gs.AccentColor, StringComparison.OrdinalIgnoreCase)) ring.SetResourceReference(Border.BorderBrushProperty, "StrokeStrongBrush"); };
            ring.MouseLeave += (_, _) => Mark();
            ring.MouseLeftButtonUp += (_, _) => { if (string.Equals(h, gs.AccentColor, StringComparison.OrdinalIgnoreCase)) return; Analytics.Track("settings", "change", target: "accent"); gs.AccentColor = h; Mark(); };
            rings.Add((ring, h));
            sw.Children.Add(ring);
        }
        Mark();
        var accentRow = UiKit.Row(L.T("settings.appearance.accent-color"), null, sw);
        page.Children.Add(accentRow);
        // Only Default uses them (spec/themes.md): they keep their values while a style hides them.
        UiKit.Watch(page, styles, () => themeRow.Visibility = accentRow.Visibility = styles.Selected == SurfaceStyles.Default ? Visibility.Visible : Visibility.Collapsed, nameof(SurfaceStyles.Selected));

        page.Children.Add(new PetPicker(pets, styles));

        page.Children.Add(UiKit.Row(L.T("settings.appearance.reduce-motion"), L.T("settings.appearance.reduce-motion.hint"), UiKit.Toggle(gs.ReduceMotion, v => { QNotch.Core.Analytics.Track("settings", "change", target: "reduce_motion", enabled: v); gs.ReduceMotion = v; })));

        // Profile
        var name = new TextBox { Width = 200, Text = gs.ProfileName };
        var committedName = gs.ProfileName;
        name.TextChanged += (_, _) => gs.ProfileName = name.Text;
        name.LostKeyboardFocus += (_, _) => { if (committedName == name.Text) return; Analytics.Track("settings", "change", target: "profile_name"); committedName = name.Text; };
        page.Children.Add(UiKit.Row(L.T("settings.appearance.display-name"), L.T("settings.appearance.display-name.hint"), name));

        var pick = new Button { Content = L.T("settings.appearance.choose-image") };
        var clear = new Button { Content = L.T("settings.appearance.remove"), Margin = new Thickness(8, 0, 0, 0) };
        pick.Click += (_, _) =>
        { QNotch.Core.Analytics.Track("settings", "choose_photo", "ui");
            var dlg = new OpenFileDialog { Filter = L.T("settings.appearance.images") + "|*.png;*.jpg;*.jpeg;*.bmp;*.webp|" + L.T("settings.appearance.all-files") + "|*.*" };
            if (dlg.ShowDialog() == true) gs.ProfileImagePath = dlg.FileName;
        };
        clear.Click += (_, _) => { QNotch.Core.Analytics.Track("settings", "remove_photo", "ui"); gs.ProfileImagePath = ""; };
        var pp = new StackPanel { Orientation = Orientation.Horizontal };
        pp.Children.Add(pick);
        pp.Children.Add(clear);
        page.Children.Add(UiKit.Row(L.T("settings.appearance.profile-image"), L.T("settings.appearance.profile-image.hint"), pp));

        // Cards
        var cards = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        cards.Children.Add(new TextBlock { Text = L.T("settings.appearance.home-cards"), Style = (Style)Application.Current.FindResource("Title"), Margin = new Thickness(0, 0, 0, 4) });
        cards.Children.Add(new TextBlock { Text = L.T("settings.appearance.hidden-cards-keep-their-slot-and"), Style = (Style)Application.Current.FindResource("Muted"), Margin = new Thickness(0, 0, 0, 12) });
        foreach (var c in layout.Ordered)
        {
            var id = c.Id;
            cards.Children.Add(UiKit.Row(c.Title, null, UiKit.Toggle(layout.IsVisible(id), v => { QNotch.Core.Analytics.Track("settings", "change", target: "card_visibility", enabled: v); layout.SetVisible(id, v); })));
        }
        page.Children.Add(cards);
        return page;
    }
}
