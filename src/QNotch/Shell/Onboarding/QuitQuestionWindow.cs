using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Theme;

namespace QNotch.Shell.Onboarding;

/// <summary>
/// The first-week quit question (spec/analytics.md, Quit question): a small standalone, centered, dark window without a title bar, in the
/// welcome tour's look. One click on a reason picks it; Skip, Esc and closing the window pick <see cref="QuitQuestion.Skipped"/>. The
/// missing-feature answer first switches the window to a second step with one text box (What's missing); Send keeps the text, and every
/// other way out of that step keeps the answer without it. The in-the-way answer switches to a step with the settings that get the pill
/// out of the way as cards to turn on (Fixes), while one is left to offer. Every way out closes the window and the caller quits, except
/// Keep using QNotch, whose <see cref="Fix"/> the caller applies instead. No timer or hook; only the cards' pictures animate
/// (<see cref="QuitFixArt"/>), until the window closes. UI thread only.
/// App calls it from a method of its own, so a normal start never loads this type.
/// </summary>
internal sealed class QuitQuestionWindow : Window
{
    const double W = 420, SideMargin = 24;

    bool _done;
    /// <summary>The answer whose second step is showing: every way out of that step keeps it.</summary>
    string? _answer;
    readonly GeneralSettings _gs;
    UIElement? _first;
    readonly StackPanel _stack;
    readonly Grid _root;
    readonly List<QuitFixArt> _art = [];
    /// <summary>Snapshot: the cards show their still pictures.</summary>
    bool _still;
    readonly Style _ring;
    readonly bool _styled;

    /// <summary>The chosen target (a <see cref="QuitQuestion.Answers"/> target or <see cref="QuitQuestion.Skipped"/>). Null only when the app was already shutting down.</summary>
    public string? Target { get; private set; }

    /// <summary>What the user typed and sent in the second step, uncleaned (Analytics cleans it). Null unless Send was used.</summary>
    public string? Missing { get; private set; }

    /// <summary>How the fixes step ended: a <see cref="QuitQuestion.FixValue"/> to apply, or <see cref="QuitQuestion.NoFix"/>. Null when it was not shown.</summary>
    public string? Fix { get; private set; }

    internal QuitQuestionWindow(GeneralSettings gs)
    {
        _gs = gs;
        Title = L.T("shell.quit.before-you-go");
        // Always dark, like the welcome tour: the dark palette overrides the app's for everything in this window.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Theme/Theme.Dark.xaml") });
        var styled = _styled = Motion.Enabled;
        if (styled) Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Shell/Onboarding/TourStyles.xaml") });
        Width = W;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = (System.Windows.Media.FontFamily)FindResource("UiFont");
        FontSize = 12;
        System.Windows.Media.TextOptions.SetTextFormattingMode(this, System.Windows.Media.TextFormattingMode.Ideal);
        SetResourceReference(BackgroundProperty, "WindowBrush");
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        try { Icon = AppIcon.Render(32); } catch { }
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false,
        });
        SourceInitialized += (_, _) => TourWindow.Frame(this);

        var ring = _ring = TourWindow.FocusRing();
        var root = _root = new Grid { Width = W };
        root.SetResourceReference(Panel.BackgroundProperty, "WindowBrush");

        var stack = _stack = new StackPanel { Margin = new Thickness(SideMargin, 22, SideMargin, 18) };
        Heading(L.T("shell.quit.before-you-go"), L.T("shell.quit.what-is-the-main-reason-you"));

        foreach (var (target, label) in QuitQuestion.Answers)
        {
            var b = new Button { Content = label, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6), FocusVisualStyle = ring };
            if (styled) b.Style = (Style)FindResource("TourButton");
            AutomationProperties.SetName(b, label);
            AutomationProperties.SetAutomationId(b, "quit-reason-" + target.Replace("quit_", "").Replace('_', '-'));
            var chosen = target;
            b.Click += (_, _) =>
            {
                if (chosen == QuitQuestion.MissingFeature) ShowMissingStep();
                else if (chosen == QuitQuestion.InTheWay && QuitQuestion.Fixes(_gs).Count > 0) ShowFixesStep();
                else Pick(chosen);
            };
            _first ??= b;
            stack.Children.Add(b);
        }

        Footer(L.T("shell.quit.sends-only-the-answer-you-pick"), L.T("shell.quit.skip"), "quit-reason-skip");
        root.Children.Add(stack);

        var close = new Button { Style = (Style)FindResource("IconButton"), Content = Glyphs.Close, ToolTip = L.T("shell.quit.close.tip"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 10, 0), FocusVisualStyle = ring };
        AutomationProperties.SetName(close, L.T("shell.quit.close"));
        AutomationProperties.SetAutomationId(close, "quit-reason-close");
        close.Click += (_, _) => Leave();
        root.Children.Add(close);
        Content = root;

        root.MouseLeftButtonDown += (_, e) =>
        {
            if (_done || !IsLoaded || e.OriginalSource is DependencyObject d && IsButton(d)) return;
            try { DragMove(); } catch (InvalidOperationException) { }
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !_done) { e.Handled = true; Leave(); } };
        Closing += OnClosing;
        Closed += (_, _) => { foreach (var art in _art) art.Stop(); };
        Loaded += (_, _) => { Activate(); _first?.Focus(); };
    }

    static bool IsButton(DependencyObject d)
    {
        for (; d is not null; d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase) return true;
        return false;
    }

    void Heading(string title, string prompt)
    {
        var heading = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 28, 0) };
        AutomationProperties.SetName(heading, title);
        _stack.Children.Add(heading);
        var ask = new TextBlock { Text = prompt, Margin = new Thickness(0, 4, 0, 14), TextWrapping = TextWrapping.Wrap };
        ask.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _stack.Children.Add(ask);
    }

    /// <summary>The fine print with one link button, which does what Esc does, and <paramref name="primary"/> after it.</summary>
    void Footer(string finePrint, string leave, string id, Button? primary = null)
    {
        var footer = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fine = new TextBlock { Text = finePrint, FontSize = 11, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        fine.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var link = Button(leave, id, "LinkButton", new Thickness(2, 4, 2, 4));
        link.Click += (_, _) => Leave();
        Grid.SetColumn(link, 1);
        footer.Children.Add(fine);
        footer.Children.Add(link);
        if (primary is not null)
        {
            link.Margin = new Thickness(0, 0, 14, 0);
            Grid.SetColumn(primary, 2);
            footer.Children.Add(primary);
        }
        _stack.Children.Add(footer);
    }

    /// <summary>The second step of the in-the-way answer (spec/analytics.md, Fixes): a card to turn on per setting that would help, Quit
    /// anyway and Keep using QNotch. The window widens for the cards, around its center.</summary>
    void ShowFixesStep()
    {
        if (_done || _answer is not null) return;
        _answer = QuitQuestion.InTheWay;
        _stack.Children.Clear();
        Heading(L.T("shell.quit.fix.heading"), L.T("shell.quit.fix.prompt"));
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Shell/Onboarding/QuitFixCard.xaml") });

        var fixes = QuitQuestion.Fixes(_gs);
        const double gap = 12;
        var width = fixes.Count switch { 1 => W - 2 * SideMargin, 2 => 236.0, _ => 216.0 };
        var keep = Button(L.T("shell.quit.fix.keep"), "quit-fix-keep", "AccentButton", new Thickness(16, 7, 16, 7));
        keep.IsDefault = true;
        keep.IsEnabled = false;
        var row = new Grid();
        var cards = new Dictionary<string, ToggleButton>();
        var ring = TourWindow.FocusRing(15);
        foreach (var (id, label, hint) in fixes)
        {
            var art = new QuitFixArt(id, width - 2, 11);
            _art.Add(art);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 26, 0) });
            var about = new TextBlock { Text = hint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            about.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            text.Children.Add(about);
            var card = new ToggleButton { Style = (Style)FindResource("QuitFixCard"), Tag = art.View, Content = text, FocusVisualStyle = ring, Margin = new Thickness(cards.Count > 0 ? gap : 0, 0, 0, 0) };
            AutomationProperties.SetName(card, label);
            AutomationProperties.SetHelpText(card, hint);
            AutomationProperties.SetAutomationId(card, id switch { "make_room_for_tabs" => "quit-fix-make-room", _ => "quit-fix-" + id.Replace('_', '-') });
            card.Checked += (_, _) =>
            {
                foreach (var (other, b) in cards) if (QuitQuestion.Excludes(id, other)) b.IsChecked = false;
                keep.IsEnabled = true;
            };
            card.Unchecked += (_, _) => keep.IsEnabled = cards.Values.Any(b => b.IsChecked == true);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width + card.Margin.Left) });
            Grid.SetColumn(card, cards.Count);
            row.Children.Add(card);
            cards[id] = card;
        }
        keep.Click += (_, _) => Pick(QuitQuestion.InTheWay, fix: QuitQuestion.FixValue(cards.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList()));
        _stack.Children.Add(row);

        var tip = new TextBlock { Text = L.T("shell.quit.fix.tip"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
        tip.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _stack.Children.Add(tip);
        Footer(L.T("shell.quit.fix.sends-your-answer-and-the-changes"), L.T("shell.quit.fix.quit-anyway"), "quit-fix-quit", keep);
        Widen(fixes.Count * width + (fixes.Count - 1) * gap + 2 * SideMargin);
        _first = cards.Values.First();
        if (IsLoaded) _first.Focus();
        if (Motion.Enabled && !_still) foreach (var art in _art) art.Start();
    }

    /// <summary>A wider window keeps its center, and its sides on the desktop.</summary>
    void Widen(double width)
    {
        var by = width - _root.Width;
        _root.Width = Width = width;
        if (!IsLoaded || by == 0 || double.IsNaN(Left) || Left < SystemParameters.VirtualScreenLeft) return;
        var max = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - width;
        Left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(Left - by / 2, max));
    }

    /// <summary>A footer button in the tour's look when motion is on.</summary>
    Button Button(string label, string id, string style, Thickness padding)
    {
        var b = new Button { Content = label, Padding = padding, FocusVisualStyle = _ring, VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource(_styled ? "Tour" + style : style) };
        AutomationProperties.SetName(b, label);
        AutomationProperties.SetAutomationId(b, id);
        return b;
    }

    /// <summary>The second step (spec/analytics.md, What's missing): replaces the reasons with one text box, Skip and Send.</summary>
    void ShowMissingStep()
    {
        if (_done || _answer is not null) return;
        _answer = QuitQuestion.MissingFeature;
        _stack.Children.Clear();
        Heading(L.T("shell.quit.whats-missing"), L.T("shell.quit.what-did-you-need-qnotch-to"));

        var box = new TextBox { MaxLength = QuitQuestion.MissingMaxLength, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, AcceptsTab = false, VerticalContentAlignment = VerticalAlignment.Top };
        // Three lines tall from the font's line height, so the box never grows as the user types.
        box.Height = Math.Ceiling(FontSize * FontFamily.LineSpacing * 3) + 6 + 6 + 2;
        AutomationProperties.SetName(box, L.T("shell.quit.what-did-you-need-qnotch-to"));
        AutomationProperties.SetAutomationId(box, "quit-reason-missing-text");
        _stack.Children.Add(box);

        var footer = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fine = new TextBlock { Text = L.T("shell.quit.sends-what-you-type-with-your"), FontSize = 11, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        fine.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var skip = new Button { Content = L.T("shell.quit.skip"), Padding = new Thickness(2, 4, 2, 4), FocusVisualStyle = _ring, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        skip.Style = (Style)FindResource(_styled ? "TourLinkButton" : "LinkButton");
        AutomationProperties.SetName(skip, L.T("shell.quit.skip"));
        AutomationProperties.SetAutomationId(skip, "quit-reason-missing-skip");
        skip.Click += (_, _) => Pick(QuitQuestion.MissingFeature);
        var send = new Button { Content = L.T("shell.quit.send"), Padding = new Thickness(16, 7, 16, 7), FocusVisualStyle = _ring, VerticalAlignment = VerticalAlignment.Center, IsDefault = true, IsEnabled = false };
        send.Style = (Style)FindResource(_styled ? "TourAccentButton" : "AccentButton");
        AutomationProperties.SetName(send, L.T("shell.quit.send"));
        AutomationProperties.SetAutomationId(send, "quit-reason-missing-send");
        send.Click += (_, _) => { if (QuitQuestion.CleanMissing(box.Text) is not null) Pick(QuitQuestion.MissingFeature, box.Text); };
        box.TextChanged += (_, _) => send.IsEnabled = QuitQuestion.CleanMissing(box.Text) is not null;
        Grid.SetColumn(skip, 1);
        Grid.SetColumn(send, 2);
        footer.Children.Add(fine);
        footer.Children.Add(skip);
        footer.Children.Add(send);
        _stack.Children.Add(footer);
        _first = box;
        if (IsLoaded) box.Focus();
    }

    /// <summary>Esc, the close button, Skip and Quit anyway: Skip on the first step; on a second step the answer stands, without text or fix.</summary>
    void Leave() => Pick(_answer ?? QuitQuestion.Skipped);

    void Pick(string target, string? missing = null, string? fix = null)
    {
        if (_done) return;
        _done = true;
        Target = target;
        Missing = missing;
        Fix = fix ?? Unfixed;
        Close();
    }

    string? Unfixed => _answer == QuitQuestion.InTheWay ? QuitQuestion.NoFix : null;

    /// <summary>Any other close (Alt+F4, the taskbar) counts as Esc; when the app is already shutting down it records nothing.</summary>
    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_done) return;
        _done = true;
        Target = Dispatcher.HasShutdownStarted ? null : _answer ?? QuitQuestion.Skipped;
        Fix = Unfixed;
    }

    /// <summary>Smoke test: how many card pictures are looping.</summary>
    internal int Looping => _art.Count(a => a.Running);

    /// <summary>Shows the question modally and returns the chosen target (null when it could not be shown or the app was shutting down), the
    /// sent what's-missing text and how the fixes step ended. Never throws: a failure is logged and the caller quits as usual.</summary>
    internal static (string? Target, string? Missing, string? Fix) Ask(GeneralSettings gs)
    {
        QuitQuestionWindow? w = null;
        try
        {
            w = new QuitQuestionWindow(gs);
            w.ShowDialog();
            return (w.Target, w.Missing, w.Fix);
        }
        catch (Exception ex)
        {
            Log.Error("Quit question failed", ex);
            try { w?.Close(); } catch { }
            return (null, null, null);
        }
    }

    /// <summary>Snapshot: renders the window (nothing activates, nothing is recorded) through <paramref name="save"/> as quit-question, then
    /// its second steps as quit-question-missing and quit-question-fixes (with every fix on offer and the first one on).</summary>
    internal static void Snapshot(Action<FrameworkElement, string> save)
    {
        Shoot("quit-question", null, save);
        Shoot("quit-question-missing", w => w.ShowMissingStep(), save);
        Shoot("quit-question-fixes", w => { w.ShowFixesStep(); if (w._first is ToggleButton card) card.IsChecked = true; }, save);
    }

    static void Shoot(string name, Action<QuitQuestionWindow>? step, Action<FrameworkElement, string> save)
    {
        var w = new QuitQuestionWindow(new GeneralSettings { MakeRoomForTabs = false }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false, Topmost = false, _still = true };
        w.Show();
        try
        {
            step?.Invoke(w);
            w.UpdateLayout();
            save((FrameworkElement)w.Content, name);
        }
        finally { w._done = true; w.Close(); }
    }
}
