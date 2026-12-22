using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Clipboard;
using QNotch.Modules.Devices;
using QNotch.Modules.FileTray;
using QNotch.Shell;
using QNotch.Theme;

internal static class DeviceViewChecks
{
    internal static void Run(IShell shell)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var store = new SettingsStore { ReadOnly = true };
        store.Save("filetray", new FileTraySettings());
        store.Save("clipboard", new ClipboardSettings());
        var ctx = new ModuleContext
        {
            Bus = new EventBus(dispatcher), Dispatcher = dispatcher, Settings = store, Cards = new(), Tabs = new(),
            SettingsSections = new(), Segments = new(), Search = new(), Shell = shell, Hotkeys = null!, Shortcuts = null!, Sounds = null!,
        };
        var transport = new AnalyticsChecks.Transport();
        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true,
            () => ("distinct", "install", "anonymous"), new HttpClient(transport), false);
        var previous = Analytics.Current;
        Analytics.Current = analytics;
        try
        {
            var module = new DevicesModule();
            module.Initialize(ctx);
            Require(ctx.Tabs.Find("devices") == null, "Devices has no tab");
            new ClipboardModule().Initialize(ctx);
            ctx.SharedText.Register(new("note", 10, () => "", _ => { }));
            var published = false;
            ctx.SharedText.Find("clipboard")!.Changed += _ => published = true;
            var inbox = ctx.TextInboxes.Items.Single();
            Require(inbox.Receive("private text", "Office PC") && !inbox.Receive("   ", "Office PC"), "text admission");
            var history = (ClipboardState)ctx.Tabs.Find("clipboard")!.Factory().DataContext;
            Require(history.Entries.Single(e => e.Text == "private text").Subtitle.StartsWith("From Office PC") && !published, "history only, no onward sync");
            var tray = new FileTrayState();
            var service = new FileTrayService(ctx, tray);
            service.Receive(@"C:\demo\test.pdf", "Office PC");
            Require(tray.Items[0].SizeText == "From Office PC", "tray sender");
            while (tray.Items.Count < 60) tray.Items.Add(new TrayItem("test" + tray.Items.Count));
            var original = tray.Items.ToArray();
            service.Receive(@"C:\demo\second.pdf", "Office PC");
            Require(tray.Items.SequenceEqual(original) && analytics.Buffered == 0, "passive receipt, full tray preserved");

            var page = ctx.SettingsSections.Find("devices")!.Factory();
            page.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            FrameworkElement Find(string id) => Children(page).Single(e => AutomationProperties.GetAutomationId(e) == id);
            void Click(string id) => Find(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Toggle(string id) => ((CheckBox)Find(id)).IsChecked ^= true;
            Toggle("devices-notes-0");
            Toggle("devices-clipboard-0");
            Toggle("devices-receive-0");
            Require(!Children(page).Any(e => AutomationProperties.GetAutomationId(e) == "devices-notes-0"), "disabled receive hides sync");
            Toggle("devices-receive-0");
            Require(((CheckBox)Find("devices-notes-0")).IsChecked == true, "sync preference preserved");

            var route = ctx.ShareRoutes.Items.Single();
            var longText = route.Text(new string('a', 16001), _ => { }).Single();
            Require(!longText.Enabled && longText.Hint != null, "text limit");
            var menu = ShareControls.Menu([longText, longText])!;
            Require(menu.Items.Count == 2 && !menu.IsEnabled && menu.ToolTip != null, "disabled submenu");
            route.Text("private text", _ => { }).Single().Send();
            string[] files = ["private1", "private2"];
            ctx.Drops.Find("devices")!.Targets(files).Single().Drop(files);
            module.CancelSend();
            route.File(files[0]).Single().Send();
            Toggle("devices-sharing");
            Require(route.File(files[0]).Length == 0, "sharing off hides destinations");
            Click("devices-add");
            Click("devices-pair-0");
            Require(((TextBlock)Find("devices-code")).Text == "482 913" && !((Button)Find("devices-match")).IsDefault, "code and deliberate confirmation");
            Click("devices-match");
            Require(!Find("devices-match").IsEnabled && Find("devices-code-cancel").IsEnabled, "waiting state");
            Click("devices-code-cancel");
            Click("devices-pair-1");
            Click("devices-code-cancel");
            Click("devices-address-show");
            ((TextBox)Find("devices-address")).Text = "192.168.1.25:45875";
            Click("devices-address-pair");
            Click("devices-code-cancel");
            Click("devices-done");
            var more = (Button)Find("devices-more-0");
            ((MenuItem)more.ContextMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Click("devices-add");
            Click("devices-done");
            Require(!Children(page).Any(e => AutomationProperties.GetAutomationId(e) == "devices-sharing"), "empty state has no sharing switch");
            // A PC with WSL, Hyper-V and Tailscale publishes all of these for one host name.
            System.Net.IPAddress[] addresses = [.. new[] { "172.20.16.1", "169.254.1.20", "100.64.0.2", "192.168.1.25" }.Select(System.Net.IPAddress.Parse)];
            (System.Net.IPAddress, int, bool)[] Own(params (string Ip, int Prefix, bool Gateway)[] own) =>
                [.. own.Select(o => (System.Net.IPAddress.Parse(o.Ip), o.Prefix, o.Gateway))];
            Require(DeviceAddresses.Best(addresses, Own(("172.20.16.9", 20, false), ("192.168.1.30", 24, true))) == "192.168.1.25" &&
                DeviceAddresses.Best(addresses[..3], Own(("172.20.16.1", 20, false), ("100.64.0.9", 32, false))) == "100.64.0.2" &&
                DeviceAddresses.Best([System.Net.IPAddress.Parse("8.8.8.8")], Own()) == null, "address another computer can reach");
            Require(DeviceAddresses.Reachable(Own(("172.17.0.1", 20, false), ("169.254.1.20", 16, false), ("100.64.0.2", 32, false), ("192.168.1.25", 24, true)))
                .SequenceEqual(["192.168.1.25", "100.64.0.2"]) && DeviceAddresses.Reachable(Own(("169.254.1.20", 16, false))).Length == 1, "address hint");
            Require(DevicesModule.ParseAddress("100.64.0.1", out _, out var port) && port == 45874 &&
                !DevicesModule.ParseAddress("192.168.1.2:65536", out _, out _) && !DevicesModule.ParseAddress("example.org", out _, out _), "local address only");

            analytics.FlushAsync().GetAwaiter().GetResult();
            var actual = new List<string>();
            foreach (var body in transport.Bodies)
            {
                using var json = JsonDocument.Parse(body);
                foreach (var item in json.RootElement.GetProperty("batch").EnumerateArray())
                {
                    var props = item.GetProperty("properties");
                    Require(props.GetProperty("module").GetString() == "devices" && props.GetProperty("surface").GetString() == "ui", "devices actions only");
                    var action = props.GetProperty("action").GetString()!;
                    if (props.TryGetProperty("target", out var target)) action += "/" + target.GetString();
                    if (props.TryGetProperty("enabled", out var enabled)) action += "/" + enabled.GetBoolean();
                    Require(props.EnumerateObject().Count() == 10 + action.Count(c => c == '/'), "no other event fields");
                    actual.Add(action);
                }
            }
            Require(actual.SequenceEqual(["change/devices_notes/True", "change/devices_clipboard/True", "change/devices_receive/False",
                "change/devices_receive/True", "send_text", "send_files", "cancel_send", "send_files", "change/devices_sharing/False",
                "add", "pair/devices_nearby", "confirm", "cancel_pair", "pair/devices_again", "cancel_pair", "pair/devices_address",
                "cancel_pair", "remove", "add"]), "unexpected action table " + string.Join(", ", actual));
        }
        finally { Analytics.Current = previous; }
    }

    static IEnumerable<FrameworkElement> Children(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<FrameworkElement>())
        {
            yield return child;
            foreach (var item in Children(child)) yield return item;
        }
    }

    static void Require(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
}
