using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using QNotch.Core;
using QNotch.Theme;
using QNotch.Theme.Liquid;

namespace QNotch.Shell.Settings;

/// <summary>Settings, Appearance, Style (spec/themes.md): one tile per style, drawn from the style's own values, and import and export.
/// The installed collection's tiles and the imported style's tile follow their files: named after the theme, and hidden while there is none.
/// Liquid Glass is chosen like any other; its tooltip says what it captures. Selected, it has a line only when it cannot show.</summary>
internal sealed class StylePicker : StackPanel
{
    /// <summary>Every tile in order; an empty name is the theme's own (a collection place or the imported style).</summary>
    static readonly (string Id, string Name)[] Names =
    [
        (SurfaceStyles.Default, L.Id("settings.appearance.style.default")), ("midnight", L.Id("settings.appearance.style.midnight")), ("lagoon", L.Id("settings.appearance.style.lagoon")),
        ("ember", L.Id("settings.appearance.style.ember")), ("orchid", L.Id("settings.appearance.style.orchid")), ("graphite", L.Id("settings.appearance.style.graphite")),
        ("frost", L.Id("settings.appearance.style.frost")), (SurfaceStyles.LiquidId, L.Id("settings.appearance.style.liquid-glass")), .. SurfaceStyles.PackIds.Select(id => (id, "")), (SurfaceStyles.CustomId, ""),
    ];

    readonly SurfaceStyles _styles;
    readonly TileGroup _tiles = new() { Margin = new Thickness(0, 12, 0, 0) };
    readonly Button _export = new() { Content = L.T("settings.appearance.style.export"), Margin = new Thickness(0, 0, 8, 0) };
    readonly DockPanel _error = new() { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBlock _errorText = UiKit.Text("");
    readonly TextBlock _liquidReason = UiKit.Text("");
    bool _updating;

    /// <param name="open">Asks for the file to import (null: cancel). Tests replace the dialog.</param>
    /// <param name="save">Asks where to export to, with the suggested file name.</param>
    public StylePicker(SurfaceStyles styles, Func<string?>? open = null, Func<string, string?>? save = null)
    {
        _styles = styles;
        Margin = new Thickness(0, 0, 0, 16);
        var label = L.T("settings.appearance.style");

        var import = new Button { Content = L.T("settings.appearance.style.import") };
        AutomationProperties.SetAutomationId(_export, "style-export");
        AutomationProperties.SetAutomationId(import, "style-import");
        _export.Click += (_, _) =>
        {
            ShowError(null);
            if (_styles.Current is { } theme && (save ?? AskSave)($"QNotch {theme.Name}{ThemeFile.Extension}") is { } path) ShowError(_styles.Export(path));
        };
        import.Click += (_, _) =>
        {
            ShowError(null);
            if ((open ?? AskOpen)() is { } path) ShowError(_styles.Import(path));
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { _export, import } };
        DockPanel.SetDock(actions, Dock.Right);
        Children.Add(new DockPanel { LastChildFill = false, Children = { new TextBlock { Text = label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center }, actions } });

        AutomationProperties.SetName(_tiles, label);
        foreach (var (id, name) in Names) _tiles.Children.Add(Tile(id, name));
        Children.Add(_tiles);
        BuildLiquid();

        var glyph = UiKit.Glyph(Glyphs.Warning, 13, "DangerBrush");
        glyph.Margin = new Thickness(0, 1, 6, 0);
        _errorText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        _errorText.FontSize = 12;
        AutomationProperties.SetAutomationId(_errorText, "style-error");
        AutomationProperties.SetLiveSetting(_errorText, AutomationLiveSetting.Assertive);
        _error.Children.Add(glyph);
        _error.Children.Add(_errorText);
        Children.Add(_error);
        IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) ShowError(null); }; // the page was left

        UiKit.Watch(this, styles, Update, nameof(SurfaceStyles.Selected), nameof(SurfaceStyles.Custom), nameof(SurfaceStyles.Collection));
        UiKit.Watch(this, LiquidStatus.Current, UpdateLiquid, nameof(LiquidStatus.State));
    }

    // ---------- Liquid Glass (spec/themes.md, Choosing it) ----------

    void BuildLiquid()
    {
        AutomationProperties.SetAutomationId(_liquidReason, "liquid-glass-reason");
        AutomationProperties.SetLiveSetting(_liquidReason, AutomationLiveSetting.Polite);
        _liquidReason.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _liquidReason.FontSize = 12;
        _liquidReason.Margin = new Thickness(0, 8, 0, 0);
        _liquidReason.Visibility = Visibility.Collapsed;
        Children.Add(_liquidReason);
    }

    void UpdateLiquid()
    {
        var reason = _styles.Selected == SurfaceStyles.LiquidId ? Reason(LiquidStatus.Current.State) : null;
        var news = reason is not null && reason != _liquidReason.Text;
        _liquidReason.Text = reason ?? "";
        _liquidReason.Visibility = reason is null ? Visibility.Collapsed : Visibility.Visible;
        if (news) UIElementAutomationPeer.CreatePeerForElement(_liquidReason)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Why Frost shows although Liquid Glass is selected; null while nothing is in its way.</summary>
    internal static string? Reason(string state) => state switch
    {
        "transparency" => L.T("settings.appearance.style.liquid-glass.transparency"),
        "contrast" => L.T("settings.appearance.style.liquid-glass.contrast"),
        "border" => L.T("settings.appearance.style.liquid-glass.border"),
        "failed" or "exclusion" or "os" => L.T("settings.appearance.style.liquid-glass.failed"),
        _ => null,
    };

    /// <summary>Follows the selection, the collection and the imported style in place, so the focus stays where it is.</summary>
    void Update()
    {
        _updating = true;
        foreach (var tile in _tiles.Tiles)
        {
            var id = (string)tile.DataContext;
            if (id == SurfaceStyles.CustomId || SurfaceStyles.PackIds.Contains(id))
            {
                // An imported name can be a built-in style's: the accessibility name says it is not that one.
                var theme = _styles.Of(id);
                tile.Visibility = theme is null ? Visibility.Collapsed : Visibility.Visible;
                if (theme is not null && (tile.Tag as string != theme.Name || tile.Content is not Preview { Theme: { } drawn } || drawn != theme))
                {
                    tile.Content = new Preview(theme, tile);
                    tile.Tag = theme.Name;
                    AutomationProperties.SetName(tile, L.T("settings.appearance.style.custom", theme.Name));
                }
            }
            var selected = id == _styles.Selected;
            if (id == SurfaceStyles.LiquidId) tile.Visibility = selected || ScreenCapture.OsSupported ? Visibility.Visible : Visibility.Collapsed;
            tile.IsChecked = selected;
            if (id != SurfaceStyles.LiquidId) tile.ToolTip = tile.Tag is string shown && Trimmed(shown, selected, tile.Padding) ? shown : null;
        }
        _tiles.Rove();
        _export.Visibility = _styles.CanExport ? Visibility.Visible : Visibility.Collapsed;
        _updating = false;
        UpdateLiquid();
    }

    RadioButton Tile(string id, string name)
    {
        var tile = new RadioButton { Style = (Style)Application.Current.FindResource("StyleTile"), GroupName = "style", DataContext = id, Margin = new Thickness(0, 4, 8, 4), VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetAutomationId(tile, "style-" + id);
        if (name.Length > 0)
        {
            tile.Content = new Preview(_styles.Of(id), tile);
            tile.Tag = L.T(name);
            AutomationProperties.SetName(tile, (string)tile.Tag);
        }
        if (id == SurfaceStyles.LiquidId)
        {
            tile.Padding = new Thickness(-6, 8, -6, 2); // the whole name, in every language: it may use the space between the tiles
            var captures = L.T("settings.appearance.style.liquid-glass.note");
            tile.ToolTip = new TextBlock { Text = captures, TextWrapping = TextWrapping.Wrap, MaxWidth = 280 };
            AutomationProperties.SetHelpText(tile, captures);
        }
        // Click and Space or Return, then assistive technology, which selects without a click.
        tile.Click += (_, _) => ShowError(null);
        tile.Checked += (_, _) =>
        {
            if (_updating) return;
            ShowError(null);
            _styles.Select(id);
        };
        return tile;
    }

    /// <summary>The name does not fit under the preview (the StyleTile template: 72 wide, 12 high, the padding free on each side) and ends in an ellipsis.</summary>
    static bool Trimmed(string name, bool selected, Thickness padding)
    {
        var whole = new TextBlock { Text = name, FontFamily = (FontFamily)Application.Current.FindResource("UiFont"), FontSize = 12, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal };
        whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return whole.DesiredSize.Width > 72 - padding.Left - padding.Right;
    }

    void ShowError(ThemeError? error)
    {
        _error.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        _errorText.Text = error switch
        {
            null => "",
            { Code: ThemeErrorCode.Read } => L.T("settings.appearance.style.error.read"),
            { Code: ThemeErrorCode.TooLarge } => L.T("settings.appearance.style.error.too-large"),
            { Code: ThemeErrorCode.NotATheme } => L.T("settings.appearance.style.error.not-a-theme"),
            { Code: ThemeErrorCode.NewerVersion } => L.T("settings.appearance.style.error.newer-version"),
            { Code: ThemeErrorCode.Fields } => L.T("settings.appearance.style.error.fields"),
            { Code: ThemeErrorCode.Name } => L.T("settings.appearance.style.error.name"),
            { Code: ThemeErrorCode.Opacity } => L.T("settings.appearance.style.error.opacity"),
            { Code: ThemeErrorCode.Color } => L.T("settings.appearance.style.error.color", error.Field),
            { Code: ThemeErrorCode.Material } => L.T("settings.appearance.style.error.material"),
            { Code: ThemeErrorCode.Sheen } => L.T("settings.appearance.style.error.sheen"),
            { Code: ThemeErrorCode.Collection } => L.T("settings.appearance.style.error.collection"),
            { Code: ThemeErrorCode.Save } => L.T("settings.appearance.style.error.save"),
            _ => L.T("settings.appearance.style.error.export"),
        };
        if (error is not null) UIElementAutomationPeer.CreatePeerForElement(_errorText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    const string Filter = "QNotch (*" + ThemeFile.Extension + ")|*" + ThemeFile.Extension;
    const string OpenFilter = "QNotch (*" + ThemeFile.Extension + ";*" + ThemeCollection.Extension + ")|*" + ThemeFile.Extension + ";*" + ThemeCollection.Extension;

    string? AskOpen()
    {
        var dialog = new OpenFileDialog { Title = L.T("settings.appearance.style.choose"), Filter = OpenFilter };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    string? AskSave(string name)
    {
        var dialog = new SaveFileDialog { Filter = Filter, FileName = name, DefaultExt = ThemeFile.Extension };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    /// <summary>A style in small, 72 x 44, from its own values. Default is drawn with the app's live brushes: it shows the current Theme and Accent color.
    /// Glass draws its outline as the rim with its catchlights, its reflection and lower bevel, and its card as set into it, with no glow or pointer light.
    /// Liquid Glass is drawn bent over a made-up background (<see cref="LiquidPreview"/>), with its clear card and its accent.
    /// A picture theme has its own text color, and its first part stands on the card.</summary>
    sealed class Preview : Grid
    {
        /// <summary>The style drawn; null for Default.</summary>
        public ThemeFile? Theme { get; }

        public Preview(ThemeFile? theme, RadioButton tile)
        {
            Theme = theme;
            var liquid = ReferenceEquals(theme, SurfaceStyles.Liquid) ? LiquidPalette.OnLight : null;
            Width = 72;
            Height = 44;
            IsHitTestVisible = false; // the tile takes the pointer
            void Fill(FrameworkElement e, DependencyProperty property, Brush? own, string live)
            {
                if (theme is null) e.SetResourceReference(property, live);
                else e.SetValue(property, own);
            }
            static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
            Brush? Own(Func<ThemeFile, Color> part) => theme is null ? null : Solid(part(theme));

            var surface = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
            Fill(surface, Border.BackgroundProperty, liquid is not null ? LiquidPreview.Brush : theme is null ? null : ThemeManager.Background(theme), "SurfaceBrush");
            Fill(surface, Border.BorderBrushProperty, theme is { IsGlass: true } ? ThemeManager.Rim(theme) : Own(t => t.Border), "StrokeBrush");
            // Glass: the panel's reflection, catchlights and lower bevel, at the preview's size.
            if (liquid is null && theme?.Glass is { } glass) surface.Child = new GlassSheen { Finish = glass, Closed = true, TopRadius = 8, BottomRadius = 8, Collapsed = 0 };
            var inset = liquid is null ? 0 : 3; // its pane is a little smaller than the tile, so the bend shows
            var title = Bar(26, new Thickness(8 + inset, 8, 0, 0));
            title.Opacity = liquid is null ? 0.7 : 0.9;
            Fill(title, Border.BackgroundProperty, liquid is null ? Own(TextOf) : (Brush)liquid["TextPrimaryBrush"], "TextPrimaryBrush");
            var card = new Border { CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Margin = new Thickness(8 + inset, 18, 8 + inset, 8 + inset) };
            Fill(card, Border.BackgroundProperty, liquid is null ? Own(t => t.Card) : (Brush)liquid["CardBrush"], "CardBrush");
            Fill(card, Border.BorderBrushProperty, liquid is not null ? (Brush)liquid["StrokeBrush"] : theme is { IsGlass: true } ? ThemeManager.Inset(theme) : Own(t => t.Border), "StrokeBrush");
            var accent = Bar(22, new Thickness(14 + inset, 25 - inset / 2, 0, 0));
            Fill(accent, Border.BackgroundProperty, liquid is not null ? (Brush)liquid["AccentBrush"] : Own(t => t.IsGlass ? ThemeManager.GlassAccent(t.Accent) : t.Accent), "AccentBrush");

            // Light on a dark preview, dark on a light one.
            var disc = new Border { CornerRadius = new CornerRadius(7) };
            Fill(disc, Border.BackgroundProperty, Own(TextOf), "TextPrimaryBrush");
            var check = UiKit.Glyph(Glyphs.Accept, 8);
            check.HorizontalAlignment = HorizontalAlignment.Center;
            check.VerticalAlignment = VerticalAlignment.Center;
            Fill(check, TextBlock.ForegroundProperty, Own(t => t.Pictures?.OnAccent ?? Ink), "SurfaceBrush");
            var badge = new Grid { Width = 14, Height = 14, Margin = new Thickness(0, 0, 4, 4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Children = { disc, check } };
            badge.SetBinding(VisibilityProperty, new Binding(nameof(RadioButton.IsChecked)) { Source = tile, Converter = (IValueConverter)Application.Current.FindResource("BoolToVis") });

            Children.Add(surface);
            Children.Add(title);
            Children.Add(card);
            Children.Add(accent);
            if (Part(theme) is { } part) Children.Add(part);
            Children.Add(badge);
        }

        /// <summary>The first part of a picture theme as it is at rest, on the card's top edge. Null: the theme has none.</summary>
        static Image? Part(ThemeFile? theme)
        {
            if (theme?.Pictures is not { Parts: [var part, ..] } own) return null;
            const double MaxWidth = 30, MaxHeight = 16, CardTop = 18, Below = 2;
            var scale = Math.Min(MaxWidth / part.Width, MaxHeight / part.Height);
            var (width, height) = (part.Width * scale, part.Height * scale);
            var name = part.Pictures.TryGetValue(PictureTheme.States[^1], out var rest) ? rest : part.Pictures[PictureTheme.States.First(part.Pictures.ContainsKey)];
            return new Image
            {
                Source = own.Pictures[name].Small((int)Math.Ceiling(width * 2)), Width = width, Height = height, Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, CardTop + Below - height, 12, 0),
            };
        }

        static Color TextOf(ThemeFile theme) => theme.Pictures?.Text ?? Text;

        /// <summary>The dark palette's primary text, and the text on an accent: a style changes neither.</summary>
        static readonly Color Text = Color.FromRgb(0xF4, 0xF4, 0xF7), Ink = Color.FromRgb(0x0B, 0x0B, 0x0D);

        static Border Bar(double width, Thickness margin) => new()
        {
            Width = width, Height = 4, CornerRadius = new CornerRadius(2), Margin = margin, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
    }

    /// <summary>The tiles as one radio group with one tab stop. The arrow keys move the focus; Space or Return selects.</summary>
    sealed class TileGroup : WrapPanel
    {
        public TileGroup() => KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);

        public IEnumerable<RadioButton> Tiles => Children.OfType<RadioButton>();

        /// <summary>The one tab stop: the tile with the focus, so Tab leaves the group from any tile, and otherwise the selected one, where Tab comes in.</summary>
        public void Rove()
        {
            var stop = Tiles.FirstOrDefault(t => t.IsKeyboardFocused) ?? Tiles.FirstOrDefault(t => t.IsChecked == true);
            foreach (var t in Tiles) t.IsTabStop = t == stop;
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            Rove();
        }

        protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusWithinChanged(e);
            Rove();
        }

        /// <summary>Left and Right go through every tile in order, also past the end of a line; Up and Down go to the next line.</summary>
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key is not (Key.Left or Key.Right) || e.OriginalSource is not RadioButton at) return;
            e.Handled = true;
            var tiles = Tiles.Where(t => t.Visibility == Visibility.Visible).ToList();
            var next = tiles.IndexOf(at) + (e.Key == Key.Left ? -1 : 1);
            if (next >= 0 && next < tiles.Count) tiles[next].Focus();
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        sealed class Peer(TileGroup owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
            protected override string GetClassNameCore() => nameof(StylePicker);
        }
    }
}
