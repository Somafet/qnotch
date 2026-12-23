using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace QNotch.Theme;

/// <summary>
/// One line of text that changes often while QNotch is idle (the pill's CPU, GPU, RAM and clock), drawn from a cache of rendered lines.
/// The notch window sets Typography.NumeralAlignment=Tabular, which sends every TextBlock through WPF's full text shaping path, twice per
/// change (measure and render): about 1 ms of UI thread for each changed value on every stats sample, most of the app's idle CPU. Here a
/// line is shaped once and its frozen drawing is reused whenever the same line shows again (a CPU percentage, a RAM reading). A new line
/// goes straight to WPF's TextFormatter with the runs and properties a TextBlock would build, shaped once instead of twice and a quarter
/// of the TextBlock's cost; the drawing and size are the TextBlock's own, glyph for glyph. Lines outside what that path reproduces (empty
/// text, other numerals or formatting mode) take a detached TextBlock. It looks exactly like the TextBlock it replaces: an optional semibold <see cref="Label"/> in
/// <see cref="LabelBrush"/> (at <see cref="LabelSize"/> when set) and a space, then <see cref="Text"/> and <see cref="Suffix"/>.
/// Screen readers and the debug outline read <see cref="Content"/>, as they would read the TextBlock.
/// </summary>
public sealed class CachedText : FrameworkElement
{
    const FrameworkPropertyMetadataOptions Affects = FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(CachedText), new FrameworkPropertyMetadata("", Affects));
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(CachedText), new FrameworkPropertyMetadata(null, Affects));
    public static readonly DependencyProperty SuffixProperty = DependencyProperty.Register(nameof(Suffix), typeof(string), typeof(CachedText), new FrameworkPropertyMetadata(null, Affects));
    public static readonly DependencyProperty LabelSizeProperty = DependencyProperty.Register(nameof(LabelSize), typeof(double), typeof(CachedText), new FrameworkPropertyMetadata(double.NaN, Affects));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(CachedText), new FrameworkPropertyMetadata(null, Affects));
    // The inherited text properties, as TextBlock takes them (same metadata: inherits, affects measure and render).
    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(typeof(CachedText));
    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(CachedText));
    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(typeof(CachedText));
    public static readonly DependencyProperty FontStyleProperty = TextElement.FontStyleProperty.AddOwner(typeof(CachedText));
    public static readonly DependencyProperty FontStretchProperty = TextElement.FontStretchProperty.AddOwner(typeof(CachedText));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(CachedText));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? Label { get => (string?)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string? Suffix { get => (string?)GetValue(SuffixProperty); set => SetValue(SuffixProperty, value); }
    /// <summary>The label's font size; NaN (the default) inherits the line's.</summary>
    public double LabelSize { get => (double)GetValue(LabelSizeProperty); set => SetValue(LabelSizeProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public FontStyle FontStyle { get => (FontStyle)GetValue(FontStyleProperty); set => SetValue(FontStyleProperty, value); }
    public FontStretch FontStretch { get => (FontStretch)GetValue(FontStretchProperty); set => SetValue(FontStretchProperty, value); }
    public Brush? Foreground { get => (Brush?)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <summary>The whole line as text, as TextBlock.Text would read.</summary>
    public string Content => Label is { } l ? $"{l} {Text}{Suffix}" : Text + Suffix;

    readonly record struct Key(string Text, string? Label, string? Suffix, double LabelSize, Brush? LabelBrush, FontFamily Family, double Size,
        FontWeight Weight, FontStyle Style, FontStretch Stretch, Brush? Foreground, FontNumeralAlignment Numerals, TextFormattingMode Mode,
        double PixelsPerDip, bool Rounding);

    sealed record Line(Drawing? Drawing, Size Size, double Baseline);

    /// <summary>Lines shown recently, shared by every instance (UI thread only). The oldest goes first once full: a few hundred small
    /// frozen drawings at most, whatever the uptime.</summary>
    const int Capacity = 256;
    static readonly Dictionary<Key, Line> Lines = new();
    static readonly Queue<Key> Order = new();

    /// <summary>The line of the last measure, for the render that follows it. Null once a property changed: not every change that gives
    /// another line asks for a measure (an inherited Foreground, on a theme switch, only asks for a render).</summary>
    Line? _line;

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        _line = null;
        base.OnPropertyChanged(e);
    }

    /// <summary>How far under its top the words stand on, as TextBlock.BaselineOffset.</summary>
    public double BaselineOffset => (_line ??= Find()).Baseline;

    protected override Size MeasureOverride(Size availableSize) => (_line = Find()).Size;

    protected override void OnRender(DrawingContext dc)
    {
        if ((_line ??= Find()).Drawing is { } d) dc.DrawDrawing(d);
    }

    Line Find()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var key = new Key(Text ?? "", Label, Suffix, LabelSize, LabelBrush, FontFamily, FontSize, FontWeight, FontStyle, FontStretch, Foreground,
            Typography.GetNumeralAlignment(this), TextOptions.GetTextFormattingMode(this), dpi.PixelsPerDip, UseLayoutRounding);
        if (Lines.TryGetValue(key, out var hit)) return hit;

        var line = Format(key) ?? Shape(key);
        if (Lines.Count >= Capacity) Lines.Remove(Order.Dequeue());
        Lines[key] = line;
        Order.Enqueue(key);
        return line;
    }

    /// <summary>A detached TextBlock with the same properties: measured and arranged, which renders it.</summary>
    static Line Shape(Key key)
    {
        var tb = new TextBlock
        {
            FontFamily = key.Family, FontSize = key.Size, FontWeight = key.Weight, FontStyle = key.Style, FontStretch = key.Stretch,
            Foreground = key.Foreground, UseLayoutRounding = key.Rounding,
        };
        Typography.SetNumeralAlignment(tb, key.Numerals);
        TextOptions.SetTextFormattingMode(tb, key.Mode);
        if (key.Label is { } label)
        {
            var run = new Run(label) { FontWeight = FontWeights.SemiBold, Foreground = key.LabelBrush };
            if (!double.IsNaN(key.LabelSize)) run.FontSize = key.LabelSize;
            tb.Inlines.Add(run);
            tb.Inlines.Add(new Run(" "));
        }
        tb.Inlines.Add(new Run(key.Text));
        if (key.Suffix is { Length: > 0 } suffix) tb.Inlines.Add(new Run(suffix));
        VisualTreeHelper.SetRootDpi(tb, new DpiScale(key.PixelsPerDip, key.PixelsPerDip));
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        tb.Arrange(new Rect(tb.DesiredSize)); // renders it: Arrange calls OnRender
        var drawing = VisualTreeHelper.GetDrawing(tb);
        drawing?.Freeze();
        return new Line(drawing, tb.DesiredSize, tb.BaselineOffset);
    }

    static TextFormatter? _formatter;

    /// <summary>The TextBlock's line straight from the TextFormatter: the same runs (label, a space, text, suffix), run properties,
    /// en-US culture of a detached TextBlock and paragraph defaults, drawn at the origin, its size rounded as layout rounding would.
    /// Null when the line falls outside the cases checked against the TextBlock: an empty text (a TextBlock draws its paragraph end
    /// then), numerals other than tabular (a TextBlock then skips typography), Display formatting, no layout rounding, a missing brush.</summary>
    static Line? Format(Key key)
    {
        if (key.Text.Length == 0 || key.Numerals != FontNumeralAlignment.Tabular || key.Mode != TextFormattingMode.Ideal || !key.Rounding
            || key.Foreground is null || (key.Label is not null && key.LabelBrush is null)) return null;
        var text = new RunProps(new Typeface(key.Family, key.Style, key.Weight, key.Stretch), key.Size, key.Foreground) { PixelsPerDip = key.PixelsPerDip };
        var runs = new List<(string, TextRunProperties)>(4);
        if (key.Label is { } label)
        {
            runs.Add((label, new RunProps(new Typeface(key.Family, key.Style, FontWeights.SemiBold, key.Stretch),
                double.IsNaN(key.LabelSize) ? key.Size : key.LabelSize, key.LabelBrush) { PixelsPerDip = key.PixelsPerDip }));
            runs.Add((" ", text));
        }
        runs.Add((key.Text, text));
        if (key.Suffix is { Length: > 0 } suffix) runs.Add((suffix, text));

        _formatter ??= TextFormatter.Create(TextFormattingMode.Ideal);
        using var line = _formatter.FormatLine(new Source(runs) { PixelsPerDip = key.PixelsPerDip }, 0, 1_000_000, new ParagraphProps(text), null);
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open()) line.Draw(dc, new Point(0, 0), InvertAxes.None);
        drawing.Freeze();
        double Round(double v) => Math.Round(v * key.PixelsPerDip) / key.PixelsPerDip;
        return new Line(drawing, new Size(Round(line.WidthIncludingTrailingWhitespace), Round(line.Height)), line.Baseline);
    }

    sealed class RunProps(Typeface typeface, double size, Brush? foreground) : TextRunProperties
    {
        static readonly CultureInfo Culture = XmlLanguage.GetLanguage("en-US").GetSpecificCulture();
        public override Typeface Typeface => typeface;
        public override double FontRenderingEmSize => size;
        public override double FontHintingEmSize => size;
        public override TextDecorationCollection? TextDecorations => null;
        public override Brush? ForegroundBrush => foreground;
        public override Brush? BackgroundBrush => null;
        public override CultureInfo CultureInfo => Culture;
        public override TextEffectCollection? TextEffects => null;
        public override BaselineAlignment BaselineAlignment => BaselineAlignment.Baseline;
        public override TextRunTypographyProperties TypographyProperties => TabularNumerals.Instance;
    }

    sealed class ParagraphProps(TextRunProperties defaults) : TextParagraphProperties
    {
        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;
        public override TextAlignment TextAlignment => TextAlignment.Left;
        public override double LineHeight => double.NaN;
        public override bool FirstLineInParagraph => true;
        public override TextRunProperties DefaultTextRunProperties => defaults;
        public override TextWrapping TextWrapping => TextWrapping.NoWrap;
        public override TextMarkerProperties? TextMarkerProperties => null;
        public override double Indent => 0;
    }

    sealed class Source(List<(string Text, TextRunProperties Props)> runs) : TextSource
    {
        public override TextRun GetTextRun(int textSourceCharacterIndex)
        {
            var at = 0;
            foreach (var (text, props) in runs)
            {
                if (textSourceCharacterIndex < at + text.Length)
                    return new TextCharacters(text, textSourceCharacterIndex - at, text.Length - (textSourceCharacterIndex - at), props);
                at += text.Length;
            }
            return new TextEndOfParagraph(1);
        }

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int textSourceCharacterIndexLimit) =>
            new(0, new CultureSpecificCharacterBufferRange(CultureInfo.CurrentUICulture, CharacterBufferRange.Empty));

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int textSourceCharacterIndex) => throw new NotSupportedException();
    }

    /// <summary>WPF's Typography defaults, as a TextBlock reads them, with tabular numerals.</summary>
    sealed class TabularNumerals : TextRunTypographyProperties
    {
        public static readonly TabularNumerals Instance = new();
        public override bool StandardLigatures => true;
        public override bool ContextualLigatures => true;
        public override bool DiscretionaryLigatures => false;
        public override bool HistoricalLigatures => false;
        public override int AnnotationAlternates => 0;
        public override bool ContextualAlternates => true;
        public override bool HistoricalForms => false;
        public override bool Kerning => true;
        public override bool CapitalSpacing => false;
        public override bool CaseSensitiveForms => false;
        public override bool StylisticSet1 => false;
        public override bool StylisticSet2 => false;
        public override bool StylisticSet3 => false;
        public override bool StylisticSet4 => false;
        public override bool StylisticSet5 => false;
        public override bool StylisticSet6 => false;
        public override bool StylisticSet7 => false;
        public override bool StylisticSet8 => false;
        public override bool StylisticSet9 => false;
        public override bool StylisticSet10 => false;
        public override bool StylisticSet11 => false;
        public override bool StylisticSet12 => false;
        public override bool StylisticSet13 => false;
        public override bool StylisticSet14 => false;
        public override bool StylisticSet15 => false;
        public override bool StylisticSet16 => false;
        public override bool StylisticSet17 => false;
        public override bool StylisticSet18 => false;
        public override bool StylisticSet19 => false;
        public override bool StylisticSet20 => false;
        public override FontFraction Fraction => FontFraction.Normal;
        public override bool SlashedZero => false;
        public override bool MathematicalGreek => false;
        public override bool EastAsianExpertForms => false;
        public override FontVariants Variants => FontVariants.Normal;
        public override FontCapitals Capitals => FontCapitals.Normal;
        public override FontNumeralStyle NumeralStyle => FontNumeralStyle.Normal;
        public override FontNumeralAlignment NumeralAlignment => FontNumeralAlignment.Tabular;
        public override FontEastAsianWidths EastAsianWidths => FontEastAsianWidths.Normal;
        public override FontEastAsianLanguage EastAsianLanguage => FontEastAsianLanguage.Normal;
        public override int StandardSwashes => 0;
        public override int ContextualSwashes => 0;
        public override int StylisticAlternates => 0;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(CachedText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetClassNameCore() => nameof(TextBlock);
        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : ((CachedText)Owner).Content;
    }
}
