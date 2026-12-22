using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Devices;

public sealed partial class DevicesModule
{
    static Button Button(string text, string id, Action click, string? style = null)
    {
        var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Right };
        if (style != null) b.SetResourceReference(FrameworkElement.StyleProperty, style);
        AutomationProperties.SetAutomationId(b, id);
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    static FrameworkElement Switch(string label, string? hint, string id, bool value, Action<bool> set)
    {
        var toggle = UiKit.Toggle(value, set);
        AutomationProperties.SetAutomationId(toggle, id);
        return UiKit.SettingsRow(label, hint, toggle);
    }

    static Grid Computer(string title, string status, Button action)
    {
        var row = UiKit.SettingsRow(title, status, action);
        var name = (TextBlock)((StackPanel)row.Children[0]).Children[0];
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.FontWeight = FontWeights.SemiBold;
        name.ToolTip = title;
        return row;
    }

    FrameworkElement PortRow()
    {
        var port = new TextBox { Text = settings.Port.ToString(), Width = 90, IsEnabled = !Active && !starting };
        AutomationProperties.SetAutomationId(port, "devices-port");
        port.LostKeyboardFocus += (_, _) =>
        {
            if (!Active && int.TryParse(port.Text, out var value) && value is > 0 and <= 65535)
            { settings.Port = value; Save(); }
            port.Text = settings.Port.ToString();
        };
        return UiKit.SettingsRow(L.T("devices.port"), Active ? L.T("devices.port.locked") : L.T("devices.port.hint"), port);
    }

    FrameworkElement MakePage()
    {
        var root = new StackPanel();
        var advanced = false;
        void Render()
        {
            root.Children.Clear();
            if (!ctx.Shell.IsTabVisible("files"))
            {
                var strip = ShareControls.Strip(ctx.Transfer);
                strip.Margin = new Thickness(28, 16, 28, 0);
                root.Children.Add(strip);
            }
            var page = UiKit.Page(code != null ? L.T("devices.pair-with", partner!) : adding ? L.T("devices.add") : L.T("devices.module.title"));
            root.Children.Add(page);
            var heading = (TextBlock)page.Children[0];
            heading.TextTrimming = TextTrimming.CharacterEllipsis;
            if (setupStatus.Length > 0) page.Children.Add(UiKit.SettingsIntro(setupStatus));
            if (code != null) { Number(page, code); return; }
            if (adding) { AddView(page); return; }
            Normal(page);
            var expander = new Expander { Header = L.T("devices.advanced"), Content = PortRow(), IsExpanded = advanced,
                Margin = new Thickness(0, 20, 0, 0) };
            AutomationProperties.SetAutomationId(expander, "devices-advanced");
            expander.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            expander.Expanded += (_, _) => advanced = true;
            expander.Collapsed += (_, _) => advanced = false;
            page.Children.Add(expander);
        }
        void Changed(object? sender, EventArgs args) => ctx.Bus.Run(() => { if (adding && code == null) Render(); });
        root.Loaded += (_, _) =>
        {
            refresh = Render;
            if (!Demo) NetworkChange.NetworkAddressChanged += Changed;
            Render();
            CheckAll();
        };
        root.Unloaded += (_, _) =>
        {
            if (!Demo) NetworkChange.NetworkAddressChanged -= Changed;
            if (refresh != Render) return;
            refresh = null;
            if (!ctx.Settings.ReadOnly) Leave();
        };
        Render();
        return root;
    }

    void Normal(StackPanel page)
    {
        var peers = Devices;
        if (peers.Length == 0) page.Children.Add(UiKit.SettingsIntro(L.T("devices.intro")));
        else
        {
            var sharing = Switch(L.T("devices.sharing"), L.T("devices.sharing.hint"), "devices-sharing", Active, async on =>
            {
                Analytics.Track("devices", "change", "ui", "devices_sharing", on);
                setupStatus = "";
                if (Demo) { settings.Enabled = on; refresh?.Invoke(); }
                else if (on) await Start();
                else Stop();
            });
            sharing.IsEnabled = !starting && !disabled;
            page.Children.Add(UiKit.SettingsGroup([sharing]));
            for (int i = 0; i < peers.Length; i++) page.Children.Add(PeerGroup(peers[i], i));
            if (peers.Any(p => p.Receive && (p.SyncNotes && ctx.SharedText.Find("note") != null ||
                p.SyncClipboard && ctx.SharedText.Find("clipboard") != null)))
            {
                page.Children.Add(UiKit.SettingsIntro(sync.Status));
                foreach (var (revision, index) in sync.Conflicts.Select((r, i) => (r, i + 1)))
                {
                    var preview = new TextBox { Text = revision.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                        MinHeight = 48, MaxHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    AutomationProperties.SetName(preview, L.T("devices.conflict-version", index));
                    page.Children.Add(preview);
                    page.Children.Add(Button(L.T("devices.use", index), $"devices-use-{index}", () => sync.Resolve(revision.Id)));
                }
            }
            page.Children.Add(UiKit.SettingsGroup([UiKit.SettingsRow(L.T("devices.inbox"), L.T("devices.inbox.hint"),
                Button(L.T("devices.open"), "devices-folder", OpenFolder))]));
        }
        var add = Button(L.T("devices.add"), "devices-add", AddComputer, peers.Length == 0 ? "AccentButton" : null);
        add.IsEnabled = !disabled && !starting;
        page.Children.Add(add);
    }

    void OpenFolder()
    {
        if (Demo) return;
        try
        {
            var folder = DevicesNative.Inbox();
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { Setup(L.T("devices.folder-error")); }
    }

    FrameworkElement PeerGroup(DevicePeer peer, int index)
    {
        var menu = new ContextMenu();
        var check = new MenuItem { Header = L.T("devices.check"), IsEnabled = Active };
        AutomationProperties.SetAutomationId(check, "devices-check");
        check.Click += (_, _) => Check(peer, reread: true);
        var remove = new MenuItem { Header = L.T("devices.remove") };
        AutomationProperties.SetAutomationId(remove, "devices-remove");
        remove.Click += (_, _) =>
        {
            Analytics.Track("devices", "remove", "ui");
            node?.Remove(peer.Id);
            settings.Peers.RemoveAll(p => p.Id == peer.Id);
            if (!Demo) DeviceCredentials.Delete(peer.Credential);
            if (settings.Peers.Count == 0) Stop();
            Save();
            sync.Configure();
            Setup(L.T("devices.removed", peer.Name));
        };
        menu.Items.Add(check);
        menu.Items.Add(remove);
        var more = Button(L.T("devices.more", peer.Name), $"devices-more-{index}", () => menu.IsOpen = true, "IconButton");
        more.ToolTip = more.Content;
        more.Content = "";
        more.ContextMenu = menu;
        menu.PlacementTarget = more;
        var status = !Active ? L.T("devices.status.off") : reachability.GetValueOrDefault(peer.Id, L.T("devices.status.checking"));
        void Update(DevicePeer p)
        {
            var slot = settings.Peers.IndexOf(peer);
            if (slot < 0) return;
            settings.Peers[slot] = p;
            if (peer.Receive != p.Receive) node?.SetReceive(p.Id, p.Receive);
            node?.SetSync(p.Id, p.SyncNotes, p.SyncClipboard);
            Save();
            sync.Configure();
            refresh?.Invoke();
        }
        List<FrameworkElement> rows = [Computer(Display(peer), status, more),
            Switch(L.T("devices.receive"), null, $"devices-receive-{index}", peer.Receive, on =>
            {
                Analytics.Track("devices", "change", "ui", "devices_receive", on);
                Update(peer with { Receive = on });
            })];
        if (peer.Receive && ctx.SharedText.Find("note") != null)
            rows.Add(Switch(L.T("devices.notes"), L.T("devices.notes.hint"), $"devices-notes-{index}", peer.SyncNotes, on =>
            {
                Analytics.Track("devices", "change", "ui", "devices_notes", on);
                Update(peer with { SyncNotes = on });
            }));
        if (peer.Receive && ctx.SharedText.Find("clipboard") != null)
            rows.Add(Switch(L.T("devices.clipboard"), L.T("devices.clipboard.hint"), $"devices-clipboard-{index}", peer.SyncClipboard, on =>
            {
                Analytics.Track("devices", "change", "ui", "devices_clipboard", on);
                Update(peer with { SyncClipboard = on });
            }));
        return UiKit.SettingsGroup(rows);
    }

    string? address;
    static string Address(string host, int port) => port == 45874 ? host : $"{host}:{port}";

    async void AddComputer()
    {
        if (!adding) Analytics.Track("devices", "add", "ui");
        adding = true;
        address = null;
        Setup("");
        if (Active) Discover();
        else if (Demo) { settings.Enabled = true; Discover(); refresh?.Invoke(); }
        else await Start();
    }

    void Pair(string host, int port, DevicePeer? peer)
    {
        if (connecting != null) return;
        var again = peer != null && settings.Peers.Any(p => p.Id == peer.Id);
        Analytics.Track("devices", "pair", "ui", peer == null ? "devices_address" : again ? "devices_again" : "devices_nearby");
        connecting = peer?.Id ?? host;
        if (Demo) { code = "482913"; partner = peer?.Name ?? host; }
        else if (node != null)
        {
            try { _ = node.Pair(host, port, peer?.Id, peer?.Name); }
            catch (IOException) { connecting = null; }
        }
        Setup("");
    }

    void AddView(StackPanel page)
    {
        page.Children.Add(UiKit.SettingsIntro(L.T("devices.add.hint")));
        if (starting) page.Children.Add(UiKit.SettingsIntro(L.T("devices.connecting")));
        else if (!Active)
        {
            page.Children.Add(PortRow());
            page.Children.Add(Button(L.T("devices.add"), "devices-add", AddComputer, "AccentButton"));
        }
        else
        {
            string[] hosts = Demo ? ["192.168.1.10"] : DeviceAddresses.Reachable(DeviceAddresses.Networks())
                .Select(ip => Address(ip, settings.Port)).ToArray();
            if (hosts.Length == 0) page.Children.Add(UiKit.SettingsIntro(L.T("devices.no-network")));
            else
            {
                var full = settings.Peers.Count >= 20;
                if (full) page.Children.Add(UiKit.SettingsIntro(L.T("devices.full")));
                List<FrameworkElement> rows = [];
                foreach (var peer in nearby)
                {
                    var paired = settings.Peers.Any(p => p.Id == peer.Id);
                    if (full && !paired) continue;
                    var pair = Button(paired ? L.T("devices.pair-again") : L.T("devices.pair"), "devices-pair-" + rows.Count,
                        () => Pair(peer.Host, peer.Port, peer));
                    pair.IsEnabled = connecting == null;
                    rows.Add(Computer(peer.Name, connecting == peer.Id ? L.T("devices.connecting") :
                        paired ? L.T("devices.found.paired") : L.T("devices.found.new"), pair));
                }
                if (rows.Count > 0) page.Children.Add(UiKit.SettingsGroup(rows));
                else if (!full) page.Children.Add(UiKit.SettingsIntro(L.T("devices.looking")));
                if (!full && address == null)
                    page.Children.Add(Button(L.T("devices.enter-address"), "devices-address-show", () =>
                    { address = ""; refresh?.Invoke(); }, "LinkButton"));
                else if (!full) AddressField(page, hosts);
            }
        }
        var done = Button(L.T("devices.done"), "devices-done", Leave);
        done.Margin = new Thickness(0, 16, 0, 0);
        page.Children.Add(done);
    }

    internal static bool ParseAddress(string input, out string host, out int port)
    {
        var parts = input.Trim().Split(':');
        host = parts[0];
        port = 45874;
        return DeviceProtocol.LocalAddress(host) && (parts.Length == 1 || parts.Length == 2 &&
            parts[1].All(char.IsAsciiDigit) && int.TryParse(parts[1], out port) && port is > 0 and <= 65535);
    }

    void AddressField(StackPanel page, string[] hosts)
    {
        var box = new TextBox { Text = address ?? "", MinWidth = 160 };
        AutomationProperties.SetName(box, L.T("devices.peer-address"));
        AutomationProperties.SetAutomationId(box, "devices-address");
        box.TextChanged += (_, _) => address = box.Text;
        void Submit()
        {
            if (connecting != null || !Active) return;
            if (ParseAddress(box.Text, out var host, out var port)) Pair(host, port, null);
            else Setup(L.T("devices.address-format"));
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Return) { e.Handled = true; Submit(); } };
        var button = Button(L.T("devices.pair"), "devices-address-pair", Submit);
        button.IsEnabled = connecting == null && Active;
        button.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        page.Children.Add(UiKit.Text(L.T("devices.peer-address")));
        page.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 6), Children = { button, box } });
        page.Children.Add(UiKit.Text(connecting != null ? L.T("devices.connecting") :
            L.T("devices.peer-address.hint", string.Join(", ", hosts)), "Muted"));
    }

    void Number(StackPanel page, string digits)
    {
        var number = UiKit.Text(digits.Insert(3, " "), "Title");
        number.FontSize = 46;
        number.Margin = new Thickness(0, 12, 0, 18);
        number.HorizontalAlignment = HorizontalAlignment.Center;
        AutomationProperties.SetName(number, L.T("devices.code") + " " + string.Join(" ", digits.ToCharArray()));
        AutomationProperties.SetAutomationId(number, "devices-code");
        page.Children.Add(number);
        var question = UiKit.SettingsIntro(waiting ? L.T("devices.code.waiting", partner!) : L.T("devices.code.question", partner!));
        question.HorizontalAlignment = HorizontalAlignment.Center;
        page.Children.Add(question);
        var cancel = Button(L.T("taildrop.cancel"), "devices-code-cancel", () =>
        {
            Analytics.Track("devices", "cancel_pair", "ui");
            node?.CancelPair();
            if (Demo) { connecting = code = null; waiting = false; Setup(""); }
        });
        var match = Button(L.T("devices.match"), "devices-match", () =>
        {
            Analytics.Track("devices", "confirm", "ui");
            waiting = true;
            node?.Confirm();
            refresh?.Invoke();
        }, "AccentButton");
        match.IsEnabled = !waiting;
        match.Margin = new Thickness(8, 0, 0, 0);
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, match } });
    }
}
