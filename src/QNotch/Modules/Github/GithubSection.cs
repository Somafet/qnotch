using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Github;

/// <summary>Settings section: enter, test and clear the GitHub token (stored in Windows Credential Manager).</summary>
internal static class GithubSection
{
    /// <param name="demo">Snapshot run: the sign-in panel shows a made-up code, even without a client id.</param>
    public static FrameworkElement Create(GithubState s, GithubService svc, bool demo)
    {
        var page = UiKit.Page("GitHub");

        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 280, TextAlignment = TextAlignment.Right };
        page.Children.Add(UiKit.Row(L.T("github.settings.status"), null, status));

        // Sign in with GitHub: only with a client id (or a demo); otherwise the token box is the way in.
        var signedIn = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -8, 0, 16), Visibility = Visibility.Collapsed };
        if (GithubOAuth.ShowSignIn(GithubOAuth.ClientId, demo))
        {
            var signIn = new GithubSignIn(async t =>
            {
                if (!await svc.SaveTokenAsync(t)) return (false, L.T("github.settings.windows-refused-to-store-the-token"));
                return await GithubService.TestAsync(t);
            });
            signIn.Connected += msg => { signedIn.Text = msg; signedIn.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush"); signedIn.Visibility = Visibility.Visible; };
            signIn.Panel.Margin = new Thickness(0, -6, 0, 16);
            page.Children.Add(UiKit.Row(L.T("github.settings.sign-in-with-github"), L.T("github.settings.sign-in-with-github.hint"), signIn.Button));
            page.Children.Add(signIn.Panel);
            page.Children.Add(signedIn);
            if (demo) signIn.ShowDemo();
        }

        var box = new PasswordBox { Width = 200, MaxLength = 255, ToolTip = L.T("github.settings.paste-a-personal-access-token.tip") };
        var save = new Button { Content = L.T("github.settings.save"), Style = (Style)Application.Current.FindResource("AccentButton"), Margin = new Thickness(8, 0, 0, 0) };
        var tokenRow = new StackPanel { Orientation = Orientation.Horizontal };
        tokenRow.Children.Add(box);
        tokenRow.Children.Add(save);
        page.Children.Add(UiKit.Row(GithubOAuth.ShowSignIn(GithubOAuth.ClientId, demo) ? L.T("github.settings.or-use-a-token") : L.T("github.settings.personal-access-token"),
            L.T("github.settings.stored-in-windows-credential-manager-never"), tokenRow));

        var test = new Button { Content = L.T("github.settings.test") };
        var clear = new Button { Content = L.T("github.settings.remove-token"), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(test);
        buttons.Children.Add(clear);
        var result = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -8, 0, 16), Visibility = Visibility.Collapsed };
        page.Children.Add(UiKit.Row(L.T("github.settings.connection"), L.T("github.settings.connection.hint"), buttons));
        page.Children.Add(result);

        var refresh = new Button { Content = L.T("github.settings.refresh-now") };
        page.Children.Add(UiKit.Row(L.T("github.settings.activity"), L.T("github.settings.activity.hint"), refresh));

        void Show(string text, string brushKey)
        {
            result.Text = text;
            result.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            result.Visibility = Visibility.Visible;
        }

        void Sync()
        {
            var (text, brush) = !s.GithubHasToken ? (L.T("github.settings.no-token-saved"), "TextTertiaryBrush")
                : s.GithubStatus switch
                {
                    GithubStatus.Ready when s.GithubStale => (L.T("github.settings.saved-data-for", s.GithubLogin, s.GithubMessage), "WarningBrush"),
                    GithubStatus.Ready => (L.T("github.settings.connected-as-with-status", s.GithubLogin, s.GithubUpdatedText), "SuccessBrush"),
                    GithubStatus.Error => (s.GithubMessage, "DangerBrush"),
                    _ => (L.T("github.settings.token-saved-fetching-activity"), "TextSecondaryBrush"),
                };
            status.Text = text;
            status.SetResourceReference(TextBlock.ForegroundProperty, brush);
            clear.IsEnabled = refresh.IsEnabled = s.GithubHasToken;
        }
        void OnState(object? _, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName?.StartsWith("Github", StringComparison.Ordinal) == true) Sync(); }
        page.Loaded += (_, _) => { s.PropertyChanged += OnState; Sync(); }; // unsubscribed on Unloaded so a closed settings window can be collected
        page.Unloaded += (_, _) => s.PropertyChanged -= OnState;
        Sync();

        save.Click += async (_, _) =>
        { QNotch.Core.Analytics.Track("github", "save", "ui");
            var t = box.Password.Trim();
            if (t.Length == 0) { Show(L.T("github.settings.paste-a-token-first"), "WarningBrush"); return; }
            if (await svc.SaveTokenAsync(t)) { box.Clear(); Show(L.T("github.settings.token-saved-to-credential-manager"), "SuccessBrush"); }
            else Show(L.T("github.settings.windows-refused-to-store-the-token"), "DangerBrush");
        };
        test.Click += async (_, _) =>
        { QNotch.Core.Analytics.Track("github", "test_connection", "ui");
            test.IsEnabled = false;
            Show(L.T("github.settings.testing"), "TextSecondaryBrush");
            var t = box.Password.Trim();
            if (t.Length == 0 && !demo) t = await Task.Run(CredentialStore.Read) ?? "";
            if (demo) Show(L.T("github.settings.connected-as", "octocat"), "SuccessBrush"); // a snapshot run never reads the credential store or goes online
            else if (t.Length == 0) Show(L.T("github.settings.no-token-to-test"), "WarningBrush");
            else { var (ok, msg) = await GithubService.TestAsync(t); Show(msg, ok ? "SuccessBrush" : "DangerBrush"); }
            test.IsEnabled = true;
        };
        clear.Click += async (_, _) =>
        { QNotch.Core.Analytics.Track("github", "disconnect", "ui");
            await svc.ClearTokenAsync();
            box.Clear();
            Show(L.T("github.settings.token-and-cached-activity-removed"), "TextSecondaryBrush");
        };
        refresh.Click += (_, _) => { QNotch.Core.Analytics.Track("github", "refresh", "ui"); _ = svc.RefreshAsync(); };
        return page;
    }
}
