using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Notifications;

/// <summary>Settings page: toast time, error behaviour, retention, the HTTP endpoint with its token, and per-app mute.</summary>
internal static class NotificationsSettingsSection
{
    static readonly int[] ToastSeconds = [0, 4, 6, 10, 15, 30];
    static readonly int[] RetentionDays = [1, 3, 7, 14, 30];

    public static FrameworkElement Create(NotificationsModule m, NotificationsState st)
    {
        var cfg = m.Config;
        var page = UiKit.Page(L.T("notifications.settings.notifications"));
        page.Children.Add(UiKit.SettingsIntro(L.T("notifications.settings.choose-when-notifications-can-interrupt-you")));
        var behavior = new List<FrameworkElement>();
        behavior.Add(UiKit.SettingsRow(L.T("notifications.settings.mute-notifications"), L.T("notifications.settings.mute-notifications.hint"), NotificationMuteViews.Button(m, st)));

        behavior.Add(UiKit.SettingsRow(L.T("notifications.settings.show-a-toast-for"), L.T("notifications.settings.show-a-toast-for.hint"),
            Choice(ToastSeconds, cfg.ToastSeconds, s => s == 0 ? L.T("notifications.settings.off") : L.P("notifications.settings.seconds", s), v => { QNotch.Core.Analytics.Track("settings", "change", target: "notifications_toast_seconds"); cfg.ToastSeconds = v; m.SaveSettings(); })));
        behavior.Add(UiKit.SettingsRow(L.T("notifications.settings.play-a-sound"), L.T("notifications.settings.play-a-sound.hint"),
            UiKit.Toggle(cfg.Sound, on => { QNotch.Core.Analytics.Track("settings", "change", target: "notifications_sound", enabled: on); cfg.Sound = on; m.SaveSettings(); })));
        behavior.Add(UiKit.SettingsRow(L.T("notifications.settings.open-the-panel-on-errors"), L.T("notifications.settings.open-the-panel-on-errors.hint"),
            UiKit.Toggle(cfg.OpenOnError, on => { QNotch.Core.Analytics.Track("settings", "change", target: "notifications_open_on_error", enabled: on); cfg.OpenOnError = on; m.SaveSettings(); })));
        behavior.Add(UiKit.SettingsRow(L.T("notifications.settings.quiet-during-calls"), L.T("notifications.settings.quiet-during-calls.hint"),
            UiKit.Toggle(cfg.QuietDuringCalls, on => { QNotch.Core.Analytics.Track("settings", "change", target: "notifications_quiet_during_calls", enabled: on); cfg.QuietDuringCalls = on; m.SaveSettings(); m.ApplyQuiet(); })));
        var alerts = UiKit.SettingsGroup(behavior, L.T("notifications.settings.alerts"));
        var quietStatus = UiKit.BindVisible(Status(st, nameof(NotificationsState.QuietStatus)), st, nameof(NotificationsState.IsQuiet));
        quietStatus.Margin = new Thickness(4, 8, 4, 0);
        alerts.Children.Add(quietStatus);
        page.Children.Add(alerts);

        var history = new List<FrameworkElement>();
        history.Add(UiKit.SettingsRow(L.T("notifications.settings.keep-history-for"), L.T("notifications.settings.keep-history-for.hint"),
            Choice(RetentionDays, cfg.RetentionDays, d => L.P("notifications.settings.days", d), v => { QNotch.Core.Analytics.Track("settings", "change", target: "notifications_retention_days"); cfg.RetentionDays = v; m.SaveSettings(); })));
        var test = new Button { Content = L.T("notifications.settings.send-test"), Padding = new Thickness(14, 6, 14, 6) };
        test.Click += (_, _) => m.SendTest();
        history.Add(UiKit.SettingsRow(L.T("notifications.settings.try-it"), L.T("notifications.settings.try-it.hint"), test));
        page.Children.Add(UiKit.SettingsGroup(history, L.T("notifications.settings.history-and-testing")));

        // ----- senders -----
        var cli = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
        cli.Children.Add(Note(L.T("notifications.settings.run-qnotch-exe-notify-title-text")));
        var pipeStatus = Status(st, nameof(NotificationsState.PipeStatus));
        pipeStatus.Margin = new Thickness(0, 8, 0, 0);
        cli.Children.Add(pipeStatus);
        page.Children.Add(UiKit.SettingsGroup([cli], L.T("notifications.settings.command-line-and-pipe")));

        var http = new List<FrameworkElement>();
        http.Add(UiKit.SettingsRow(L.T("notifications.settings.accept-http-requests"), L.T("notifications.settings.accept-http-requests.hint"),
            UiKit.Toggle(cfg.HttpEnabled, on => { QNotch.Core.Analytics.Track("settings", "change", target: "notifications_http_enabled", enabled: on); cfg.HttpEnabled = on; m.ApplyHttp(); })));
        var port = new TextBox { Text = cfg.HttpPort.ToString(), Width = 80, MaxLength = 5 };
        void ApplyPort()
        {
            if (!int.TryParse(port.Text, out var p) || p == cfg.HttpPort) { port.Text = cfg.HttpPort.ToString(); return; }
            QNotch.Core.Analytics.Track("settings", "change", target: "notifications_http_port"); cfg.HttpPort = p;
            m.ApplyHttp();
        }
        port.LostFocus += (_, _) => ApplyPort();
        port.KeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyPort(); };
        http.Add(UiKit.SettingsRow(L.T("notifications.settings.port"), L.T("notifications.settings.port.hint"), port));

        var shown = new TextBlock { Style = (Style)Application.Current.FindResource("Muted"), FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        void ShowToken() => shown.Text = m.Token.Length > 6 ? m.Token[..6] + "..." : L.T("notifications.settings.not-ready");
        ShowToken();
        var copy = new Button { Content = L.T("notifications.settings.copy"), Padding = new Thickness(14, 6, 14, 6) };
        copy.Click += (_, _) => { QNotch.Core.Analytics.Track("notifications", "copy_token"); if (m.Token.Length > 0) System.Windows.Clipboard.SetText(m.Token); };
        var renew = new Button { Content = L.T("notifications.settings.new-token"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0), ToolTip = L.T("notifications.settings.replaces-the-token-senders-using-the.tip") };
        renew.Click += (_, _) => { m.RenewToken(); ShowToken(); };
        var tokenRow = new StackPanel { Orientation = Orientation.Horizontal };
        tokenRow.Children.Add(shown);
        tokenRow.Children.Add(copy);
        tokenRow.Children.Add(renew);
        http.Add(UiKit.SettingsRow(L.T("notifications.settings.token"), L.T("notifications.settings.token.hint"), tokenRow));
        var local = UiKit.SettingsGroup(http, L.T("notifications.settings.local-http"));
        var httpStatus = Status(st, nameof(NotificationsState.HttpStatus));
        httpStatus.Margin = new Thickness(4, 8, 4, 0);
        local.Children.Add(httpStatus);
        page.Children.Add(local);

        // ----- per-app mute -----
        var appRows = new List<FrameworkElement>();
        var apps = st.Items.Select(n => n.App).Concat(cfg.MutedApps).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();
        if (apps.Count == 0) appRows.Add(new Border { Padding = new Thickness(16, 12, 16, 12), Child = Note(L.T("notifications.settings.apps-appear-here-after-their-first")) });
        foreach (var app in apps)
            appRows.Add(UiKit.SettingsRow(app, null, UiKit.Toggle(!cfg.MutedApps.Contains(app, StringComparer.OrdinalIgnoreCase), on =>
            { QNotch.Core.Analytics.Track("notifications", "mute_app", enabled: !on);
                cfg.MutedApps.RemoveAll(a => string.Equals(a, app, StringComparison.OrdinalIgnoreCase));
                if (!on) cfg.MutedApps.Add(app);
                m.SaveSettings();
            })));
        page.Children.Add(UiKit.SettingsGroup(appRows, L.T("notifications.settings.apps"), L.T("notifications.settings.turn-an-app-off-to-silence")));
        return page;
    }

    static ComboBox Choice(int[] values, int current, Func<int, string> label, Action<int> set)
    {
        var c = new ComboBox { Width = 140 };
        foreach (var v in values) c.Items.Add(label(v));
        // A hand-edited value that is not in the list shows as the nearest choice until the user picks one.
        c.SelectedIndex = Array.IndexOf(values, values.MinBy(v => Math.Abs(v - current)));
        c.SelectionChanged += (_, _) => {   if (c.SelectedIndex >= 0) set(values[c.SelectedIndex]); };
        return c;
    }

    static TextBlock Note(string text)
    {
        var t = UiKit.Text(text);
        t.FontSize = 12;
        return t;
    }

    static TextBlock Status(NotificationsState st, string path)
    {
        var t = UiKit.Text("", "Caption");
        t.FontSize = 12;
        return UiKit.Bind(t, TextBlock.TextProperty, st, path);
    }
}
