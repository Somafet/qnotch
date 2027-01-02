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
/// The first-week quit question (spec/analytics.md). A second step can collect an optional note or offer fixes. Only a Send
/// action keeps the note. All exits quit except keeping QNotch with a fix. The cards animate only while the window is open.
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

    /// <summary>The explicitly submitted note. Closing the window never reads a draft.</summary>
    public string? Feedback { get; private set; }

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
                if (chosen == QuitQuestion.InTheWay && QuitQuestion.Fixes(_gs).Count > 0) ShowFixesStep();
                else if (chosen is QuitQuestion.MissingFeature or QuitQuestion.NotWorking or QuitQuestion.InTheWay) ShowFeedbackStep(chosen);
                else Pick(chosen);
            };
            _first ??= b;
            stack.Children.Add(b);
        }

        Footer(L.T("shell.quit.sends-answer-and-optional-note"), L.T("shell.quit.skip"), "quit-reason-skip");
        root.Children.Add(stack);

        var close = new Button { Style = (Style)FindResource("IconButton"), Content = Glyphs.Close, ToolTip = L.T("shell.quit.close.tip"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 10, 0), FocusVisualStyle = ring };
        AutomationProperties.SetName(close, L.T("shell.quit.close"));
        AutomationProperties.SetAutomationId(close, "quit-reason-close");
        close.Click += (_, _) => Leave();
        root.Children.Add(close);
        Content = root;

        root.MouseLeftButtonDown += (_, e) =>
        {
            if (_done || !IsLoaded || e.OriginalSource is DependencyObject d && IsInteractive(d)) return;
            try { DragMove(); } catch (InvalidOperationException) { }
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !_done) { e.Handled = true; Leave(); } };
        Closing += OnClosing;
        Closed += (_, _) => { foreach (var art in _art) art.Stop(); };
        Loaded += (_, _) => { if (ShowActivated) { Activate(); _first?.Focus(); } };
    }

    static bool IsInteractive(DependencyObject d)
    {
        for (; d is not null; d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase or TextBoxBase) return true;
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

    Button Footer(string finePrint, string leave, string id, Button? primary = null, Action? onLink = null)
    {
        var footer = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fine = new TextBlock { Text = finePrint, FontSize = 11, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        fine.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var link = Button(leave, id, "LinkButton", new Thickness(2, 4, 2, 4));
        link.Click += (_, _) => (onLink ?? Leave)();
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
        return link;
    }

    /// <summary>The second step of the in-the-way answer (spec/analytics.md, Fixes): a card to turn on per setting that would help, Quit
    /// anyway and Keep using QNotch. The window widens for the cards, around its center.</summary>
    void ShowFixesStep()
    {
        if (_done || _answer is not null) return;
        _answer = QuitQuestion.InTheWay;
        Fix = QuitQuestion.NoFix;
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
        _stack.Children.Add(row);

        var tip = new TextBlock { Text = L.T("shell.quit.fix.tip"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
        tip.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _stack.Children.Add(tip);
        var question = L.T("shell.quit.fix.feedback");
        _stack.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 6) });
        var box = FeedbackBox(question, "quit-reason-in-the-way-text");
        var quit = Footer(L.T("shell.quit.fix.sends-answer-changes-note"), L.T("shell.quit.fix.quit-anyway"), "quit-fix-quit", keep,
            () => Pick(QuitQuestion.InTheWay, box.Text));
        keep.Click += (_, _) => Pick(QuitQuestion.InTheWay, box.Text, QuitQuestion.FixValue(cards.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList()));
        box.TextChanged += (_, _) =>
        {
            var send = QuitQuestion.CleanFeedback(box.Text) is not null;
            SetLabel(quit, send ? L.T("shell.quit.fix.send-quit") : L.T("shell.quit.fix.quit-anyway"));
            SetLabel(keep, send ? L.T("shell.quit.fix.send-stay") : L.T("shell.quit.fix.keep"));
        };
        Widen(fixes.Count * width + (fixes.Count - 1) * gap + 2 * SideMargin);
        _first = cards.Values.First();
        if (IsLoaded && ShowActivated) _first.Focus();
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

    static void SetLabel(Button button, string label)
    {
        button.Content = label;
        AutomationProperties.SetName(button, label);
    }

    TextBox FeedbackBox(string prompt, string id)
    {
        var box = new TextBox { MaxLength = QuitQuestion.FeedbackMaxLength, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top };
        // Three lines tall from the font's line height, so the box never grows as the user types.
        box.Height = Math.Ceiling(FontSize * FontFamily.LineSpacing * 3) + 6 + 6 + 2;
        AutomationProperties.SetName(box, prompt);
        AutomationProperties.SetAutomationId(box, id);
        _stack.Children.Add(box);
        return box;
    }

    void ShowFeedbackStep(string target)
    {
        if (_done || _answer is not null) return;
        _answer = target;
        _stack.Children.Clear();
        var (title, prompt, prefix) = target switch
        {
            QuitQuestion.MissingFeature => (L.T("shell.quit.whats-missing"), L.T("shell.quit.what-did-you-need-qnotch-to"), "quit-reason-missing"),
            QuitQuestion.NotWorking => (L.T("shell.quit.what-went-wrong"), L.T("shell.quit.what-happened-instead"), "quit-reason-not-working"),
            QuitQuestion.InTheWay => (L.T("shell.quit.when-in-the-way"), L.T("shell.quit.what-were-you-trying"), "quit-reason-in-the-way"),
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
        Heading(title, prompt);
        var box = FeedbackBox(prompt, prefix + "-text");
        var send = Button(L.T("shell.quit.send"), prefix + "-send", "AccentButton", new Thickness(16, 7, 16, 7));
        send.IsDefault = true;
        send.IsEnabled = false;
        box.TextChanged += (_, _) => send.IsEnabled = QuitQuestion.CleanFeedback(box.Text) is not null;
        send.Click += (_, _) => Pick(target, box.Text);
        Footer(L.T("shell.quit.sends-what-you-type-with-your"), L.T("shell.quit.skip"), prefix + "-skip", send);
        _first = box;
        if (IsLoaded && ShowActivated) box.Focus();
    }

    /// <summary>On a second step Skip, Esc and close keep the answer without the note or any selected changes.</summary>
    void Leave() => Pick(_answer ?? QuitQuestion.Skipped);

    void Pick(string target, string? feedback = null, string? fix = null)
    {
        if (_done) return;
        _done = true;
        Target = target;
        Feedback = QuitQuestion.CleanFeedback(feedback);
        if (fix is not null) Fix = fix;
        Close();
    }

    /// <summary>Any other close (Alt+F4, the taskbar) counts as Esc; when the app is already shutting down it records nothing.</summary>
    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_done) return;
        _done = true;
        Target = Dispatcher.HasShutdownStarted ? null : _answer ?? QuitQuestion.Skipped;
    }

    /// <summary>Smoke test: how many card pictures are looping.</summary>
    internal int Looping => _art.Count(a => a.Running);

    /// <summary>Shows the question modally and returns the chosen target (null when it could not be shown or the app was shutting down), the
    /// optional note and how the fixes step ended. Never throws: a failure is logged and the caller quits as usual.</summary>
    internal static (string? Target, string? Feedback, string? Fix) Ask(GeneralSettings gs)
    {
        QuitQuestionWindow? w = null;
        try
        {
            w = new QuitQuestionWindow(gs);
            w.ShowDialog();
            return (w.Target, w.Feedback, w.Fix);
        }
        catch (Exception ex)
        {
            Log.Error("Quit question failed", ex);
            try { w?.Close(); } catch { }
            return (null, null, null);
        }
    }

    /// <summary>Render the question and its follow-ups with still pictures and without recording anything.</summary>
    internal static void Snapshot(Action<FrameworkElement, string> save)
    {
        Shoot("quit-question", null, save);
        Shoot("quit-question-missing", w => w.ShowFeedbackStep(QuitQuestion.MissingFeature), save);
        Shoot("quit-question-not-working", w => w.ShowFeedbackStep(QuitQuestion.NotWorking), save);
        Shoot("quit-question-in-the-way", w => w.ShowFeedbackStep(QuitQuestion.InTheWay), save);
        Shoot("quit-question-fixes", w => { w.ShowFixesStep(); if (w._first is ToggleButton card) card.IsChecked = true; }, save);
        Shoot("quit-question-fixes-note", w =>
        {
            w._gs.ThinLine = true; // only Open on click remains, so the footer is at its narrowest
            w.ShowFixesStep();
            if (w._first is ToggleButton card) card.IsChecked = true;
            w._stack.Children.OfType<TextBox>().Single().Text = L.T("shell.quit.fix.example");
        }, save);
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
