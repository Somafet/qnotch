using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Theme;
using QNotch.Theme.Liquid;

namespace QNotch.Modules.Terminal;

/// <summary>One event-driven drawing surface. No cursor blink, cell controls, render loop or hidden rendering.</summary>
internal sealed class TerminalSurface : FrameworkElement, IExclusiveKeyboardInput
{
    const double FontSize = 12, CellWidth = 7.2, CellHeight = 17, PadX = PanelMetrics.TextInset - PanelMetrics.Gap - 1, PadY = 8, CornerRadius = PanelMetrics.CardRadius - 1; // text lines up with the caption; clip inside the card's 1px border
    /// <summary>Follows a brush that is new with every theme, accent and style, so the surface draws itself again.</summary>
    static readonly DependencyProperty ThemeProbeProperty = DependencyProperty.Register("ThemeProbe", typeof(Brush), typeof(TerminalSurface), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    readonly TerminalBuffer _buffer;
    readonly Action<string> _send, _status;
    readonly Action<int, int> _resize;
    readonly Action _takeKeyboard;
    readonly Typeface _font = new(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    readonly Dictionary<Color, Brush> _brushes = new();
    readonly Dictionary<(Color Text, Color Behind), Color> _readable = new();
    volatile bool _visible;
    int _queued, _scroll;

    internal TerminalSurface(TerminalBuffer buffer, Action<string> send, Action<int, int> resize, Action takeKeyboard, Action<string> status)
    {
        _buffer = buffer; _send = send; _resize = resize; _takeKeyboard = takeKeyboard; _status = status;
        Focusable = true;
        SetResourceReference(ThemeProbeProperty, "AccentBrush");
        AutomationProperties.SetName(this, L.T("terminal.terminal-input-and-output"));
        AutomationProperties.SetAutomationId(this, "terminal-input");
        IsVisibleChanged += (_, _) => { _visible = IsVisible; if (_visible) { UpdateSize(); InvalidateVisual(); } };
        SizeChanged += (_, _) => { Clip = RoundedClip(); if (IsVisible) UpdateSize(); };
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
        PreviewMouseLeftButtonDown += (_, e) => { _takeKeyboard(); Focus(); e.Handled = true; };
        PreviewMouseWheel += (_, e) => { _scroll = Math.Clamp(_scroll + Math.Sign(e.Delta) * 3, 0, _buffer.Capture().HistoryCount); InvalidateVisual(); e.Handled = true; };
        PreviewKeyDown += KeyDownInput;
        TextInput += (_, e) => { if (e.Text.Length > 0) { Send(e.Text); e.Handled = true; } };
        InputMethod.SetIsInputMethodEnabled(this, true);
    }

    // ClipToBounds is rectangular; the card corners need a geometry that follows the size.
    Geometry RoundedClip()
    {
        var clip = new RectangleGeometry(new Rect(RenderSize), CornerRadius, CornerRadius);
        clip.Freeze(); return clip;
    }

    void UpdateSize()
    {
        var columns = Math.Clamp((int)((ActualWidth - 2 * PadX) / CellWidth), 20, 240);
        var rows = Math.Clamp((int)((ActualHeight - 2 * PadY) / CellHeight), 2, 100);
        _buffer.Resize(columns, rows);
        _resize(columns, rows);
    }
    void Send(string text) { _scroll = 0; _send(text); }
    public string Text => string.Join(Environment.NewLine, _buffer.Capture(_scroll).Lines.Select(l => string.Concat(l.Select(c => c.Text)).TrimEnd()));
    public void InsertText(string text) => Send(text);

    void KeyDownInput(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (mods.HasFlag(ModifierKeys.Control) && !mods.HasFlag(ModifierKeys.Alt) && mods.HasFlag(ModifierKeys.Shift) && key == Key.C)
        {
            QNotch.Core.Analytics.Track("terminal", "copy", "ui");
            try { System.Windows.Clipboard.SetText(string.Join(Environment.NewLine, _buffer.Capture(_scroll).Lines.Select(l => string.Concat(l.Select(c => c.Text)).TrimEnd()))); }
            catch (Exception ex) { _status(L.T("terminal.copy-unavailable", ex.Message)); }
            e.Handled = true; return;
        }
        if ((mods.HasFlag(ModifierKeys.Control) && !mods.HasFlag(ModifierKeys.Alt) && key == Key.V) || (mods == ModifierKeys.Shift && key == Key.Insert))
        {
            try
            {
                QNotch.Core.Analytics.Track("terminal", "paste", "ui");
                if (System.Windows.Clipboard.ContainsText())
                {
                    var text = System.Windows.Clipboard.GetText();
                    if (text.Length > 16000) _status(L.T("terminal.paste-is-limited-to-16-000"));
                    else
                    {
                        text = text.Replace("\r\n", "\r").Replace('\n', '\r').Replace("\u001b", "");
                        Send(_buffer.BracketedPaste ? "\u001b[200~" + text + "\u001b[201~" : text);
                    }
                }
            }
            catch (Exception ex) { _status(L.T("terminal.paste-unavailable", ex.Message)); }
            e.Handled = true; return;
        }
        if (mods == ModifierKeys.Shift && key is Key.PageUp or Key.PageDown)
        {
            _scroll = Math.Clamp(_scroll + (key == Key.PageUp ? _buffer.Rows : -_buffer.Rows), 0, _buffer.Capture().HistoryCount);
            InvalidateVisual(); e.Handled = true; return;
        }
        if (key == Key.Enter) { QNotch.Core.Analytics.Track("terminal", "submit", "ui"); }
        if (TerminalInput.KeyText(key, mods, _buffer.ApplicationCursor) is { } input) { Send(input); e.Handled = true; }
        // Printable keys reach TextInput, including the current Windows keyboard layout and composed Unicode text.
    }

    internal void OutputChanged()
    {
        if (!_visible || Interlocked.Exchange(ref _queued, 1) != 0) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { Interlocked.Exchange(ref _queued, 0); if (IsVisible) InvalidateVisual(); });
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        // Programs pick their own text colors, so the Terminal keeps an opaque card on liquid glass too (spec/themes.md).
        var background = LiquidPalette.SolidCard(this);
        drawing.DrawRectangle(background, null, new Rect(RenderSize));
        var frame = _buffer.Capture(_scroll);
        Color card = ((SolidColorBrush)background).Color, ink = ((SolidColorBrush)FindResource("TextPrimaryBrush")).Color;
        // Programs pick for a dark screen. On a light card a color that meets one of the app's own is mixed until it can be read;
        // a pair the program chose itself stays (spec/ui-conventions.md, Colors from elsewhere).
        var light = Contrast.Luminance(card) > Contrast.Luminance(ink);
        static Color Rgb(uint rgb, Color own) => rgb == TerminalBuffer.DefaultColor ? own : Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        Brush Paint(Color color)
        {
            if (_brushes.TryGetValue(color, out var found)) return found;
            if (_brushes.Count >= 256) _brushes.Clear();
            var brush = new SolidColorBrush(color);
            brush.Freeze(); _brushes[color] = brush; return brush;
        }
        Color Readable(Color text, Color behind)
        {
            if (_readable.TryGetValue((text, behind), out var found)) return found;
            if (_readable.Count >= 256) _readable.Clear();
            return _readable[(text, behind)] = Contrast.Readable(text, behind);
        }
        for (var y = 0; y < frame.Lines.Length; y++)
        {
            var line = frame.Lines[y];
            for (var x = 0; x < Math.Min(line.Length, _buffer.Columns); x++)
            {
                var cell = line[x];
                var point = new Point(PadX + x * CellWidth, PadY + y * CellHeight);
                var fg = Rgb(cell.Foreground, ink);
                var bg = Rgb(cell.Background, card);
                if (cell.Inverse) (fg, bg) = (bg, fg);
                if (cell.Background != TerminalBuffer.DefaultColor || cell.Inverse)
                    drawing.DrawRectangle(Paint(bg), null, new Rect(point, new Size(CellWidth, CellHeight)));
                if (cell.Text is " " or "" or null) continue;
                var font = cell.Bold ? new Typeface(_font.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal) : _font;
                var ownPair = cell.Foreground != TerminalBuffer.DefaultColor && cell.Background != TerminalBuffer.DefaultColor;
                var text = new FormattedText(cell.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, FontSize, Paint(light && !ownPair ? Readable(fg, bg) : fg), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                drawing.DrawText(text, point);
            }
        }
        if (frame.CursorVisible && IsKeyboardFocused)
            drawing.DrawRectangle((Brush)FindResource("AccentBrush"), null, new Rect(PadX + frame.CursorX * CellWidth, PadY + (frame.CursorY + 1) * CellHeight - 2, CellWidth, 2));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TerminalPeer(this);
    sealed class TerminalPeer(TerminalSurface owner) : FrameworkElementAutomationPeer(owner), IValueProvider
    {
        protected override string GetClassNameCore() => "Terminal";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;
        protected override string GetHelpTextCore() => L.T("terminal.interactive-terminal-ctrl-c-interrupts-ctrl");
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value ? this : base.GetPattern(pattern);
        public string Value => owner.Text;
        public bool IsReadOnly => true;
        public void SetValue(string value) => throw new InvalidOperationException("Use terminal keyboard input.");
    }
}
