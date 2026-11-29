using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using QNotch.Core;
using QNotch.Core.Updates;
using QNotch.Theme;

namespace QNotch.Shell.Settings;

internal static class AboutSection
{
    public static FrameworkElement Create(GeneralSettings settings, UpdateService updates, Action showTour, Action quit)
    {
        var page = UiKit.Page(L.T("settings.about.title"));
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 22) };
        identity.Children.Add(new Image { Source = AppIcon.Render(120), Width = 60, Height = 60, Margin = new Thickness(0, 0, 14, 0) });
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = "QNotch", FontSize = 20, FontWeight = FontWeights.Bold });
        title.Children.Add(UiKit.Text(L.T("settings.about.version", updates.State.CurrentVersion), "Muted"));
        identity.Children.Add(title);
        page.Children.Add(identity);
        page.Children.Add(UpdatesSection.CreateGroup(settings, updates));

        var exit = new Button { Content = L.T("settings.about.quit-qnotch") };
        AutomationProperties.SetAutomationId(exit, "quit-qnotch");
        exit.Click += (_, _) => { QNotch.Core.Analytics.Track("shell", "quit"); quit(); };
        page.Children.Add(UiKit.SettingsGroup([
            UiKit.SettingsRow(L.T("settings.about.quit-qnotch"), L.T("settings.about.quit-qnotch.hint"), exit)
        ]));

        var tour = new Button { Content = L.T("settings.about.show-welcome-tour") };
        AutomationProperties.SetAutomationId(tour, "about-welcome-tour");
        tour.Click += (_, _) => { QNotch.Core.Analytics.Track("settings", "tour", "ui"); showTour(); };
        page.Children.Add(UiKit.SettingsGroup([
            UiKit.SettingsRow(L.T("settings.about.welcome-tour"), L.T("settings.about.welcome-tour.hint"), tour),
            UiKit.SettingsRow(L.T("settings.about.hover-the-notch"), L.T("settings.about.hover-the-notch.hint"), new TextBlock()),
            UiKit.SettingsRow(L.T("settings.about.click-the-notch"), L.T("settings.about.click-the-notch.hint"), new TextBlock()),
            UiKit.SettingsRow(L.T("settings.about.escape-or-click-outside"), L.T("settings.about.escape-or-click-outside.hint"), new TextBlock())
        ], title: L.T("settings.about.using-qnotch")));
        return page;
    }
}
