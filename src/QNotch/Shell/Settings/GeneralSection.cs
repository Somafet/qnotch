using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Shell.Settings;

public static class GeneralSection
{
    /// <summary>Language (spec/localization.md): System default, then each catalog language by its own name. Applies on restart.</summary>
    static FrameworkElement LanguageRow(GeneralSettings gs, Action restart)
    {
        var language = new ComboBox { Width = 200 };
        language.Items.Add(L.T("settings.general.language.system-default"));
        foreach (var l in L.Languages) language.Items.Add(l.Name);
        language.SelectedIndex = L.Languages.ToList().FindIndex(l => l.Code == gs.Language) + 1; // an unknown code shows as System default
        var saved = language.SelectedIndex == 0 ? "" : gs.Language;
        System.Windows.Automation.AutomationProperties.SetAutomationId(language, "language");
        var apply = new Button { Content = L.T("settings.general.language.restart"), Style = (Style)Application.Current.FindResource("LinkButton"), Visibility = saved == L.StartChoice ? Visibility.Collapsed : Visibility.Visible,
            Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetAutomationId(apply, "language-restart");
        apply.Click += (_, _) => restart();
        language.SelectionChanged += (_, _) =>
        {
            if (language.SelectedIndex < 0) return;
            gs.Language = language.SelectedIndex == 0 ? "" : L.Languages[language.SelectedIndex - 1].Code;
            // The link shows while the saved choice differs from the one this run started with (the Calculator follows it too).
            apply.Visibility = gs.Language == L.StartChoice ? Visibility.Collapsed : Visibility.Visible;
        };
        return UiKit.Row(L.T("settings.general.language"), L.T("settings.general.language.hint"),
            new StackPanel { Orientation = Orientation.Horizontal, Children = { language, apply } });
    }

    public static FrameworkElement Create(GeneralSettings gs, SettingsStore store, IReadOnlyList<SetupCode.Section> share, Action restart, Action resetSpots,
        Action<NotchPositionMode> setNotchPosition)
    {
        var page = UiKit.Page(L.T("settings.general.title"));
        page.Children.Add(LanguageRow(gs, restart));

        var combo = new ComboBox { Width = 260 };
        var mons = Monitors.List();
        for (var i = 0; i < mons.Count; i++) combo.Items.Add(mons[i].Label(i));
        // spec/all-displays.md: one display, or the pill on every display.
        if (mons.Count > 1 || gs.AllDisplays) combo.Items.Add(L.T("settings.general.all-displays"));
        combo.SelectedIndex = gs.AllDisplays ? combo.Items.Count - 1 : Math.Clamp(gs.MonitorIndex, 0, Math.Max(0, mons.Count - 1));
        System.Windows.Automation.AutomationProperties.SetAutomationId(combo, "display");
        var monitorRow = UiKit.Row(L.T("settings.general.monitor"), "", combo);
        page.Children.Add(monitorRow);

        // spec/notch-position.md: one spot for every app, or a spot per app; Reset centers it (and forgets the app spots).
        var position = new ComboBox { Width = 200, Items = { L.T("settings.general.same-for-every-app"), L.T("settings.general.each-app-has-its-own") },
            SelectedIndex = gs.NotchPosition == NotchPositionMode.PerApp ? 1 : 0 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(position, "notch-position");
        var reset = new Button { Content = L.T("settings.general.reset"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
        reset.Click += (_, _) => { QNotch.Core.Analytics.Track("settings", "reset_positions", "ui"); resetSpots(); };
        var positionControls = new StackPanel { Orientation = Orientation.Horizontal, Children = { position, reset } };
        var positionRow = UiKit.Row(L.T("settings.general.notch-position"), "", positionControls);
        page.Children.Add(positionRow);
        // spec/notch-position.md, The thin line: the pill always rests tucked.
        var thin = BoundToggle(gs, nameof(GeneralSettings.ThinLine));
        System.Windows.Automation.AutomationProperties.SetAutomationId(thin, "thin-line");
        page.Children.Add(UiKit.Row(L.T("settings.general.thin-line"), L.T("settings.general.thin-line.hint"), thin));
        // spec/notch-position.md, Making room for tabs: the pill slides off or tucks away from the tabs of the window in front. The thin line
        // leaves it nothing to do.
        var room = BoundToggle(gs, nameof(GeneralSettings.MakeRoomForTabs));
        System.Windows.Automation.AutomationProperties.SetAutomationId(room, "make-room-for-tabs");
        var roomRow = UiKit.Row(L.T("settings.general.make-room-for-tabs"), L.T("settings.general.make-room-for-tabs.hint"), room);
        page.Children.Add(roomRow);
        void ShowRoom() => roomRow.Visibility = thin.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        ShowRoom();
        thin.Checked += (_, _) => ShowRoom();
        thin.Unchecked += (_, _) => ShowRoom();
        void ShowPosition()
        {
            UiKit.SetRowHint(monitorRow, gs.AllDisplays ? L.T("settings.general.all-displays.hint") : L.T("settings.general.monitor.hint"));
            UiKit.SetRowHint(positionRow, (gs.AllDisplays, position.SelectedIndex == 1) switch
            {
                (false, true) => L.T("settings.general.drag-the-pill-sideways-to-move"),
                (false, false) => L.T("settings.general.drag-the-pill-sideways-to-move-it"),
                (true, true) => L.T("settings.general.all-displays.each-app-has-its-own"),
                (true, false) => L.T("settings.general.all-displays.same-for-every-app"),
            });
        }
        ShowPosition();
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.IsKeyboardFocusWithin) Analytics.Track("settings", "change", target: "display");
            if (combo.SelectedIndex < 0) return;
            var one = combo.SelectedIndex < mons.Count;
            if (one) gs.MonitorIndex = combo.SelectedIndex;
            gs.AllDisplays = !one;
            ShowPosition();
        };
        position.SelectionChanged += (_, _) =>
        {
            Analytics.Track("settings", "change", target: "notch_position");
            var perApp = position.SelectedIndex == 1;
            setNotchPosition(perApp ? NotchPositionMode.PerApp : NotchPositionMode.Everywhere);
            ShowPosition();
        };

        var openOn = new ComboBox { Width = 160, Items = { L.T("settings.general.hover"), L.T("settings.general.click") }, SelectedIndex = gs.OpenOn == PanelOpenTrigger.Click ? 1 : 0 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(openOn, "open-on");
        page.Children.Add(UiKit.Row(L.T("settings.general.open-on"), L.T("settings.general.open-on.hint"), openOn));
        var hoverDelay = UiKit.Row(L.T("settings.general.hover-delay"), "",
            SliderBox(0, 600, 10, gs.HoverDwellMs, v => { Analytics.TrackGesture("settings", "change", target: "hover_delay"); gs.HoverDwellMs = v; }, "ms"));
        page.Children.Add(hoverDelay);
        // Click mode shows only what it uses: a dragged file still waits for the hover delay, and a click outside closes the panel.
        var closeDelay = UiKit.Row(L.T("settings.general.close-delay"), L.T("settings.general.close-delay.hint"),
            SliderBox(100, 1500, 50, gs.LeaveDelayMs, v => { Analytics.TrackGesture("settings", "change", target: "close_delay"); gs.LeaveDelayMs = v; }, "ms"));
        page.Children.Add(closeDelay);
        void ShowTrigger(bool click)
        {
            UiKit.SetRowHint(hoverDelay, click
                ? L.T("settings.general.how-long-files-dragged-onto-the")
                : L.T("settings.general.how-long-the-pointer-must-rest"));
            closeDelay.Visibility = click ? Visibility.Collapsed : Visibility.Visible;
        }
        ShowTrigger(gs.OpenOn == PanelOpenTrigger.Click);
        openOn.SelectionChanged += (_, _) =>
        {
            var chosen = openOn.SelectedIndex == 1 ? PanelOpenTrigger.Click : PanelOpenTrigger.Hover;
            ShowTrigger(chosen == PanelOpenTrigger.Click);
            if (chosen == gs.OpenOn) return; // it followed a change made elsewhere
            Analytics.Track("settings", "change", target: "open_on");
            gs.OpenOn = chosen;
        };
        // The quit question can change it while this page is open. A weak handler: the page comes and goes, the settings stay.
        System.ComponentModel.PropertyChangedEventManager.AddHandler(gs, (_, _) => openOn.SelectedIndex = gs.OpenOn == PanelOpenTrigger.Click ? 1 : 0, nameof(GeneralSettings.OpenOn));

        page.Children.Add(UiKit.Row(L.T("settings.general.keep-panel-open"), L.T("settings.general.keep-panel-open.hint"), BoundToggle(gs, nameof(GeneralSettings.Pinned))));
        page.Children.Add(UiKit.Row(L.T("settings.general.start-with-windows"), L.T("settings.general.start-with-windows.hint"), BoundToggle(gs, nameof(GeneralSettings.StartWithWindows))));
        // spec/screen-capture.md: the pill, the panel and what opens from them stay out of screen sharing, recordings and screenshots.
        var capture = BoundToggle(gs, nameof(GeneralSettings.HideFromCapture));
        System.Windows.Automation.AutomationProperties.SetAutomationId(capture, "hide-from-capture");
        var captureRow = UiKit.Row(L.T("settings.general.hide-from-screen-sharing"), L.T("settings.general.hide-from-screen-sharing.hint"), capture);
        page.Children.Add(captureRow);
        // Liquid glass leaves the notch out of captures whatever this says (spec/themes.md), so the switch keeps its value and says so.
        UiKit.Watch(page, QNotch.Theme.Liquid.LiquidStatus.Current, () =>
        {
            var forced = QNotch.Theme.Liquid.LiquidStatus.Current.State is "on" or "starting";
            capture.IsEnabled = !forced;
            UiKit.SetRowHint(captureRow, forced ? L.T("settings.general.hide-from-screen-sharing.liquid-glass") : L.T("settings.general.hide-from-screen-sharing.hint"));
        }, nameof(QNotch.Theme.Liquid.LiquidStatus.State));
        Share(page, store, share, restart);
        var usage = BoundToggle(gs, nameof(GeneralSettings.ShareUsageData));
        usage.IsEnabled = Analytics.EnvironmentAllows;
        if (!Analytics.EnvironmentAllows) { usage.ClearValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty); usage.IsChecked = false; }
        page.Children.Add(UiKit.Row(L.T("settings.general.share-usage-data"), L.T("settings.general.share-usage-data.hint") + (Analytics.EnvironmentAllows ? "" : " " + L.T("settings.general.disabled-by-qnotch-telemetry-enabled")), usage));
        return page;
    }

    /// <summary>Copy and apply a setup code (see <see cref="SetupCode"/>). Applying is two steps: Check shows what changes, then Apply and restart.</summary>
    static void Share(StackPanel page, SettingsStore store, IReadOnlyList<SetupCode.Section> share, Action restart)
    {
        page.Children.Add(new TextBlock { Text = L.T("settings.general.share-your-setup"), Style = (Style)Application.Current.FindResource("Title"), Margin = new Thickness(0, 8, 0, 14) });

        var copied = UiKit.Text("", "Muted");
        copied.Margin = new Thickness(0, -6, 0, 16);
        copied.Visibility = Visibility.Collapsed;
        var copy = new Button { Content = L.T("settings.general.copy-code"), Padding = new Thickness(14, 6, 14, 6) };
        copy.Click += (_, _) =>
        { QNotch.Core.Analytics.Track("settings", "setup_export", "ui");
            try { System.Windows.Clipboard.SetText(SetupCode.Export(store, share)); copied.Text = L.T("settings.general.copied-paste-it-on-another-pc"); }
            catch (Exception ex) { Log.Warn("Copying the setup code failed", ex); copied.Text = L.T("settings.general.could-not-reach-the-clipboard-try"); }
            copied.Visibility = Visibility.Visible;
        };
        page.Children.Add(UiKit.Row(L.T("settings.general.copy-setup-code"), L.T("settings.general.copy-setup-code.hint"), copy));
        page.Children.Add(copied);

        var box = new TextBox { Width = 260 };
        var check = new Button { Content = L.T("settings.general.check"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
        var input = new StackPanel { Orientation = Orientation.Horizontal };
        input.Children.Add(box);
        input.Children.Add(check);
        page.Children.Add(UiKit.Row(L.T("settings.general.apply-a-setup-code"), L.T("settings.general.apply-a-setup-code.hint"), input));

        var status = UiKit.Text("", "Caption");
        status.VerticalAlignment = VerticalAlignment.Center;
        var apply = new Button { Content = L.T("settings.general.apply-and-restart"), Style = (Style)Application.Current.FindResource("AccentButton"), Margin = new Thickness(16, 0, 0, 0), Visibility = Visibility.Collapsed };
        var result = new Grid { Margin = new Thickness(0, -6, 0, 16), Visibility = Visibility.Collapsed };
        result.ColumnDefinitions.Add(new ColumnDefinition());
        result.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(apply, 1);
        result.Children.Add(status);
        result.Children.Add(apply);
        page.Children.Add(result);

        SetupCode.Plan? plan = null;
        void Check()
        {
            QNotch.Core.Analytics.Track("settings", "setup_check");
            plan = SetupCode.Read(box.Text, store, share, out var error);
            status.Text = plan is null ? error : L.T("settings.general.replaces-your-settings-for", string.Join(", ", plan.Titles))
                + (plan.TurnsOn.Count > 0 ? " " + L.T("settings.general.turns-on", string.Join(", ", plan.TurnsOn)) : "") + " " + L.T("settings.general.qnotch-restarts-to-apply-them");
            status.SetResourceReference(TextBlock.ForegroundProperty, plan is null ? "DangerBrush" : "TextPrimaryBrush");
            apply.Visibility = plan is null ? Visibility.Collapsed : Visibility.Visible;
            result.Visibility = Visibility.Visible;
        }
        check.Click += (_, _) => {  Check(); };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Check(); };
        box.TextChanged += (_, _) => { plan = null; result.Visibility = Visibility.Collapsed; };
        apply.Click += (_, _) =>
        { QNotch.Core.Analytics.Track("settings", "setup_apply", "ui");
            // Read again: a setting changed since Check (the pin, a hotkey) must not be written back with its old value.
            if (plan is null || SetupCode.Read(box.Text, store, share, out _) is not { } fresh) { Check(); return; }
            apply.Visibility = Visibility.Collapsed;
            var saved = store.Replace(fresh.Files);
            Log.Info($"Applied a setup code: {string.Join(", ", fresh.Files.Keys)}{(saved ? "" : " (some files failed)")}");
            if (!saved) { status.Text = L.T("settings.general.some-settings-could-not-be-saved"); return; }
            try { restart(); }
            catch (Exception ex) { Log.Warn("Restart after a setup code failed", ex); status.Text = L.T("settings.general.applied-restart-qnotch-to-finish"); }
        };
    }

    /// <summary>Two-way bound, so a change made elsewhere (the pin button in the panel header) shows up on an open page.</summary>
    static CheckBox BoundToggle(GeneralSettings gs, string prop)
    {
        var t = UiKit.Toggle();
        t.Click += (_, _) => { Analytics.Track("settings", "change", target: prop switch { nameof(GeneralSettings.Pinned) => "pinned", nameof(GeneralSettings.StartWithWindows) => "login", nameof(GeneralSettings.HideFromCapture) => "hide_from_capture", nameof(GeneralSettings.MakeRoomForTabs) => "make_room_for_tabs", nameof(GeneralSettings.ThinLine) => "thin_line", _ => "telemetry" }, enabled: t.IsChecked); };
        t.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(prop) { Source = gs, Mode = BindingMode.TwoWay });
        return t;
    }

    /// <param name="set">Runs on every step of a drag, so record the change with <see cref="Analytics.TrackGesture"/>.</param>
    public static FrameworkElement SliderBox(int min, int max, int step, int value, Action<int> set, string unit)
    {
        var label = new TextBlock { Width = 64, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = $"{value} {unit}" };
        var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = 180, SmallChange = step, LargeChange = step * 5, TickFrequency = step, IsSnapToTickEnabled = true };
        s.ValueChanged += (_, e) => { var v = (int)e.NewValue; label.Text = $"{v} {unit}"; set(v); };
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        p.Children.Add(s);
        p.Children.Add(label);
        return p;
    }
}
