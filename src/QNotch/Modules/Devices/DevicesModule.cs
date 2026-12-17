using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Devices;

public sealed class DevicesSettings
{
    public string Id { get; set; } = DeviceProtocol.Id();
    public bool Enabled { get; set; }
    public int Port { get; set; } = 45874;
    public List<DevicePeer> Peers { get; set; } = [];
}

public sealed class DevicesModule : INotchModule
{
    ModuleContext ctx = null!;
    DevicesSettings settings = null!;
    DeviceNode? node;
    string status = "", latest = "";
    Action? refresh;
    Action<string>? transferStatus;
    readonly List<(string Name, string Path)> received = [];
    CancellationTokenSource? operation;
    string draftText = "";
    int draftVersion;
    DeviceSyncRuntime sync = null!;
    internal static DevicesSettings ReadSettings(SettingsStore store) => store.ReadOnly ? new DevicesSettings() : store.Get<DevicesSettings>("devices");
    public void Initialize(ModuleContext context)
    {
        ctx = context; settings = ctx.Diagnostic ? new() : ReadSettings(ctx.Settings);
        sync = new DeviceSyncRuntime(ctx, settings, () => node); sync.Changed += () => refresh?.Invoke();
        ctx.SettingsSections.Register(new("devices", L.T("devices.module.title"), "", 35, MakePage));
        ctx.Drops.Register(new DropSourceDescriptor("devices", L.T("devices.module.title"), "", 30, paths =>
            node?.Port > 0 && settings.Enabled
                ? DropTargets(node.Peers, operation != null, paths, SendDropped)
                : []));
        ctx.ShareRoutes.Register(new("devices", 10, text =>
        {
            draftText = text; draftVersion++;
            ctx.Shell.OpenSettings("devices"); Update(L.T("devices.draft"));
        }));
        if ((ctx.Diagnostic || ctx.Settings.ReadOnly)) { return; }
        Application.Current.Exit += (_, _) => { operation?.Cancel(); node?.Dispose(); sync.Dispose(); };
        if (settings.Enabled) _ = Start();
    }
    internal static DropTarget[] DropTargets(DevicePeer[] peers, bool busy, IReadOnlyList<string> paths, Action<string, string[]> send)
    {
        var reason = paths.Any(Directory.Exists) ? L.T("taildrop.folders-cant-be-sent")
            : busy ? L.T("taildrop.busy-sending") : null;
        return peers.Select(peer => new DropTarget(peer.Id, peer.Name, "", files => send(peer.Id, files),
            reason, Enabled: reason is null)).ToArray();
    }
    void SendDropped(string peerId, string[] paths)
    {
        if (node?.Port is not > 0 || !settings.Enabled || operation != null || paths.Length == 0 || paths.Any(Directory.Exists)) return;
        ctx.Shell.OpenSettings("devices");
        _ = SendFiles(peerId, paths);
    }
    Task SendFiles(string peerId, string[] paths) => Run(async (active, token) =>
    {
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            var previous = -1;
            await active.Send(peerId, path: path, progress: (sent, total) =>
            {
                var percent = (int)(sent * 100 / Math.Max(1, total));
                if (previous == percent) return;
                previous = percent;
                ctx.Bus.Run(() => { status = L.T("devices.sending", Path.GetFileName(path), percent); transferStatus?.Invoke(status); });
            }, ct: token);
        }
    }, L.T("devices.sent"));
    void Save() => ctx.Settings.Save("devices", settings);
    void Update(string text) { status = text; refresh?.Invoke(); }
    async Task Start()
    {
        if (node is not null) return;
        var fresh = new DeviceNode(settings.Id, Environment.MachineName[..Math.Min(80, Environment.MachineName.Length)], DevicesNative.Inbox());
        try
        {
            node = fresh;
            foreach (var peer in settings.Peers)
            {
                var key = await Task.Run(() => DeviceCredentials.Read(peer.Id));
                if (key is not null) { try { fresh.Restore(peer, Convert.FromBase64String(key)); } catch (FormatException) { } }
                if (node != fresh) { fresh.Dispose(); return; }
            }
            fresh.Approve = peer => ctx.Dispatcher.InvokeAsync(() => MessageBox.Show(
                L.T("devices.approve", peer.Name, peer.Host),
                L.T("devices.add"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes).Task;
            fresh.Persist = async (peer, key) =>
            {
                if (!await ctx.Dispatcher.InvokeAsync(() => node == fresh)) return false;
                if (!await Task.Run(() => DeviceCredentials.Write(peer.Id, Convert.ToBase64String(key)))) return false;
                var saved = await ctx.Dispatcher.InvokeAsync(() => { if (node != fresh) return false; settings.Peers.RemoveAll(p => p.Id == peer.Id); settings.Peers.Add(peer); Save(); return true; });
                if (!saved) await Task.Run(() => DeviceCredentials.Delete(peer.Id));
                return saved;
            };
            fresh.Changed = () => ctx.Bus.Run(() => { if (node == fresh) { latest = ""; sync.Configure(); refresh?.Invoke(); } });
            fresh.Exchange = sync.Exchange;
            fresh.Received = (name, path, _) => ctx.Bus.Run(() =>
            {
                received.Insert(0, (name, path)); if (received.Count > 20) received.RemoveAt(20);
                Update(L.T("devices.received", name));
            });
            fresh.IncomingProgress = (name, count, total) => ctx.Bus.Run(() =>
            { status = L.T("devices.receiving", name, count * 100 / Math.Max(1, total)); transferStatus?.Invoke(status); });
            fresh.IncomingFailed = name => ctx.Bus.Run(() => Update(L.T("devices.interrupted", name)));
            await Task.Run(() => fresh.Start(settings.Port));
            if (node != fresh) { fresh.Dispose(); return; }
            settings.Enabled = true; Save(); Update("");
            sync.Configure();
        }
        catch (Exception ex) when (ex is SocketException or IOException or ArgumentException)
        { if (node != fresh) return; fresh.Dispose(); node = null; settings.Enabled = false; Save(); Update(L.T("devices.start-error")); }
    }
    FrameworkElement MakePage()
    {
        var page = UiKit.Page(L.T("devices.module.title"));
        var refreshing = false;
        var enabled = UiKit.Toggle(settings.Enabled && node is not null, async on =>
        {
            if ((ctx.Diagnostic || ctx.Settings.ReadOnly) || refreshing) return;
            if (on) await Start();
            else { operation?.Cancel(); node?.Dispose(); node = null; latest = ""; settings.Enabled = false; Save(); Update(""); }
        });
        enabled.IsEnabled = !ctx.Diagnostic && !ctx.Settings.ReadOnly;
        page.Children.Add(UiKit.Row(L.T("devices.sharing"), L.T("devices.sharing.hint"), enabled));
        var port = new TextBox { Text = settings.Port.ToString(), Width = 90 };
        port.LostKeyboardFocus += (_, _) => { if (node is null && int.TryParse(port.Text, out var value) && value is > 0 and <= 65535) { settings.Port = value; Save(); } else port.Text = settings.Port.ToString(); };
        page.Children.Add(UiKit.Row(L.T("devices.port"), L.T("devices.port.hint"), port));
        var address = new ComboBox { MinWidth = 180 };
        if (!(ctx.Diagnostic || ctx.Settings.ReadOnly))
            foreach (var ip in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address.ToString()).Where(ip => DeviceProtocol.LocalAddress(ip) && !ip.StartsWith("127.", StringComparison.Ordinal)).Distinct()) address.Items.Add(ip);
        if (address.Items.Count == 0) address.Items.Add("127.0.0.1"); address.SelectedIndex = 0;
        var pairing = new StackPanel(); page.Children.Add(pairing);
        pairing.Children.Add(UiKit.Row(L.T("devices.address"), L.T("devices.address.hint"), address));
        var invitation = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 76, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        AutomationProperties.SetName(invitation, L.T("devices.invitation"));
        var invite = new Button { Content = L.T("devices.create") };
        invite.Click += (_, _) => { try { latest = node?.Invite((string)address.SelectedItem).Code ?? ""; invitation.Text = latest; Update(L.T("devices.expiry")); } catch (IOException) { Update(L.T("devices.invalid-address")); } };
        pairing.Children.Add(UiKit.Row(L.T("devices.another"), L.T("devices.another.hint"), invite));
        invitation.Margin = new Thickness(0, 0, 0, 12); pairing.Children.Add(invitation);
        var code = new TextBox { MaxLength = 4096, TextWrapping = TextWrapping.Wrap, MaxHeight = 76 };
        AutomationProperties.SetName(code, L.T("devices.incoming"));
        pairing.Children.Add(UiKit.Text(L.T("devices.paste"))); pairing.Children.Add(code);
        var add = new Button { Content = L.T("devices.add"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 16) };
        add.Click += async (_, _) => { var value = code.Text.Trim(); code.Clear(); await Run((active, token) => active.Pair(value, token), L.T("devices.paired")); };
        pairing.Children.Add(add);
        var result = UiKit.Text(status); result.Margin = new Thickness(0, 0, 0, 12); page.Children.Add(result);
        var paired = new StackPanel(); page.Children.Add(paired);
        var peers = new ComboBox { MinWidth = 180, DisplayMemberPath = "Name" };
        paired.Children.Add(UiKit.Row(L.T("devices.peers"), null, peers));
        var receive = new CheckBox { Content = L.T("devices.receive"), Margin = new Thickness(0, 0, 0, 8) };
        var noteSync = new CheckBox { Content = L.T("devices.notes"), Margin = new Thickness(0, 0, 0, 8) };
        var clipSync = new CheckBox { Content = L.T("devices.clipboard"), Margin = new Thickness(0, 0, 0, 8) };
        var updatingPolicy = false;
        paired.Children.Add(receive);
        paired.Children.Add(noteSync); paired.Children.Add(clipSync);
        paired.Children.Add(UiKit.Text(L.T("devices.clipboard.hint"), "Muted"));
        var syncStatus = UiKit.Text(sync.Status); paired.Children.Add(syncStatus);
        var conflicts = new StackPanel(); paired.Children.Add(conflicts);
        void Receive(bool on)
        {
            if (updatingPolicy || (ctx.Diagnostic || ctx.Settings.ReadOnly) || peers.SelectedItem is not DevicePeer peer) return;
            node?.SetReceive(peer.Id, on); var current = settings.Peers.FirstOrDefault(p => p.Id == peer.Id) ?? peer;
            settings.Peers.RemoveAll(p => p.Id == peer.Id); settings.Peers.Add(current with { Receive = on }); Save(); sync.Configure(); ReadPolicy();
        }
        receive.Checked += (_, _) => Receive(true); receive.Unchecked += (_, _) => Receive(false);
        void SetSync()
        {
            if (updatingPolicy || (ctx.Diagnostic || ctx.Settings.ReadOnly) || peers.SelectedItem is not DevicePeer p) return;
            var current = settings.Peers.FirstOrDefault(v => v.Id == p.Id) ?? p;
            current = current with { SyncNotes = noteSync.IsChecked == true, SyncClipboard = clipSync.IsChecked == true };
            settings.Peers.RemoveAll(v => v.Id == p.Id); settings.Peers.Add(current);
            node?.SetSync(p.Id, current.SyncNotes, current.SyncClipboard); Save(); sync.Configure();
        }
        noteSync.Checked += (_, _) => SetSync(); noteSync.Unchecked += (_, _) => SetSync();
        clipSync.Checked += (_, _) => SetSync(); clipSync.Unchecked += (_, _) => SetSync();
        void ReadPolicy()
        {
            updatingPolicy = true;
            var p = peers.SelectedItem as DevicePeer; var current = settings.Peers.FirstOrDefault(v => v.Id == p?.Id) ?? p;
            receive.IsChecked = current?.Receive == true;
            noteSync.IsEnabled = receive.IsChecked == true && ctx.SharedText.Find("note") != null;
            clipSync.IsEnabled = receive.IsChecked == true && ctx.SharedText.Find("clipboard") != null; noteSync.IsChecked = current?.SyncNotes == true; clipSync.IsChecked = current?.SyncClipboard == true;
            updatingPolicy = false;
        }
        peers.SelectionChanged += (_, _) => ReadPolicy();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var check = new Button { Content = L.T("devices.check") }; var remove = new Button { Content = L.T("devices.remove"), Margin = new Thickness(8, 0, 0, 0) };
        actions.Children.Add(check); actions.Children.Add(remove); paired.Children.Add(actions);
        check.Click += async (_, _) => { if (peers.SelectedItem is DevicePeer p) await Run((active, t) => active.Send(p.Id, ct: t), L.T("devices.reachable")); };
        remove.Click += async (_, _) => { if (peers.SelectedItem is DevicePeer p) { node?.Remove(p.Id); settings.Peers.RemoveAll(v => v.Id == p.Id); Save(); await Task.Run(() => DeviceCredentials.Delete(p.Id)); Update(L.T("devices.removed")); } };
        var text = new TextBox { AcceptsReturn = true, Height = 70, MaxLength = 16000, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) };
        AutomationProperties.SetName(text, L.T("devices.text")); paired.Children.Add(text);
        var shownDraft = -1;
        var sendActions = new StackPanel { Orientation = Orientation.Horizontal };
        var send = new Button { Content = L.T("devices.send-text") }; var file = new Button { Content = L.T("devices.send-file"), Margin = new Thickness(8, 0, 0, 0) }; var cancel = new Button { Content = L.T("taildrop.cancel"), Margin = new Thickness(8, 0, 0, 0) };
        sendActions.Children.Add(send); sendActions.Children.Add(file); sendActions.Children.Add(cancel); paired.Children.Add(sendActions);
        send.Click += async (_, _) => { if (peers.SelectedItem is DevicePeer p) { var value = text.Text; await Run((active, t) => active.Send(p.Id, text: value, ct: t), L.T("devices.text-sent")); } };
        file.Click += async (_, _) =>
        {
            if (peers.SelectedItem is not DevicePeer p) return;
            var dialog = new OpenFileDialog { Title = L.T("devices.send-file") };
            if (dialog.ShowDialog() == true) await SendFiles(p.Id, dialog.FileNames);
        };
        cancel.Click += (_, _) => operation?.Cancel();
        var inbox = new StackPanel { Margin = new Thickness(0, 16, 0, 0) }; page.Children.Add(inbox);
        var openInbox = new Button { Content = L.T("devices.open"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), IsEnabled = !(ctx.Diagnostic || ctx.Settings.ReadOnly) };
        openInbox.Click += (_, _) => { var path = DevicesNative.Inbox(); Directory.CreateDirectory(path); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); };
        page.Children.Add(openInbox);
        void Refresh()
        {
            refreshing = true; enabled.IsChecked = node?.Port > 0; refreshing = false;
            if (shownDraft != draftVersion) { text.Text = draftText; shownDraft = draftVersion; }
            result.Text = status; invitation.Text = latest;
            invitation.Visibility = latest.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var selected = (peers.SelectedItem as DevicePeer)?.Id;
            peers.ItemsSource = node?.Peers ?? settings.Peers.ToArray();
            peers.SelectedItem = peers.Items.Cast<DevicePeer>().FirstOrDefault(p => p.Id == selected) ?? peers.Items.Cast<DevicePeer>().FirstOrDefault();
            var ready = node?.Port > 0 && settings.Enabled && !ctx.Diagnostic && !ctx.Settings.ReadOnly;
            pairing.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
            paired.Visibility = ready && peers.SelectedItem != null ? Visibility.Visible : Visibility.Collapsed;
            result.Visibility = ready || status.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
            inbox.Visibility = openInbox.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
            invite.IsEnabled = add.IsEnabled = ready && operation is null;
            send.IsEnabled = file.IsEnabled = check.IsEnabled = ready && operation is null && peers.SelectedItem is not null;
            cancel.IsEnabled = operation is not null; port.IsEnabled = node is null && !ctx.Diagnostic && !ctx.Settings.ReadOnly; remove.IsEnabled = peers.SelectedItem is not null && operation is null && !(ctx.Diagnostic || ctx.Settings.ReadOnly);
            receive.IsEnabled = ready && peers.SelectedItem is not null;
            ReadPolicy(); syncStatus.Text = sync.Status;
            conflicts.Children.Clear();
            foreach (var (revision, index) in sync.Conflicts.Select((revision, index) => (revision, index)))
            {
                var preview = new TextBox { Text = revision.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    MinHeight = 48, MaxHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                AutomationProperties.SetName(preview, L.T("devices.conflict-version", index + 1)); conflicts.Children.Add(preview);
                var choose = new Button { Content = L.T("devices.use", index + 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 12) };
                choose.Click += (_, _) => sync.Resolve(revision.Id); conflicts.Children.Add(choose);
            }
            inbox.Children.Clear();
            foreach (var item in received)
            {
                var show = new Button { Content = L.T("devices.show") };
                show.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{item.Path}\"") { UseShellExecute = true });
                inbox.Children.Add(UiKit.Row(item.Name, Path.GetFileName(item.Path), show));
            }
        }
        void Progress(string value) => result.Text = value;
        page.Loaded += (_, _) => { refresh += Refresh; transferStatus += Progress; Refresh(); };
        page.Unloaded += (_, _) => { refresh -= Refresh; transferStatus -= Progress; };
        Refresh(); return page;
    }
    async Task Run(Func<DeviceNode, CancellationToken, Task> work, string success)
    {
        if (node is null || operation is not null || (ctx.Diagnostic || ctx.Settings.ReadOnly)) return;
        var active = node;
        using var current = new CancellationTokenSource(); operation = current; Update(L.T("devices.connecting"));
        try { await Task.Run(() => work(active, current.Token)); Update(success); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SocketException or OperationCanceledException or FormatException or ArgumentException or System.Security.Cryptography.CryptographicException or ObjectDisposedException or System.Text.Json.JsonException)
        { Update(ex is OperationCanceledException ? L.T("devices.cancelled") : L.T("devices.failure")); }
        finally { operation = null; refresh?.Invoke(); }
    }
}
