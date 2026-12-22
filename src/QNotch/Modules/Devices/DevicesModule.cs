using System.Net.Sockets;
using System.Windows;
using Microsoft.Win32;
using QNotch.Core;

namespace QNotch.Modules.Devices;

public sealed class DevicesSettings
{
    public string Id { get; set; } = DeviceProtocol.Id();
    public bool Enabled { get; set; }
    public int Port { get; set; } = 45874;
    public DevicePeer? Pending { get; set; }
    public List<DevicePeer> Peers { get; set; } = [];
}

public sealed partial class DevicesModule : INotchModule, ICadenceAware
{
    ModuleContext ctx = null!;
    DevicesSettings settings = null!;
    DeviceSyncRuntime sync = null!;
    DeviceNode? node;
    readonly Queue<long> attempts = new();
    readonly Dictionary<string, string> reachability = [];
    string setupStatus = "";
    bool disabled, adding, starting, waiting, panelOpen;
    string? code, partner, connecting;
    Action? refresh;
    Action<bool>? pendingSave;
    CancellationTokenSource? operation;
    bool sendingFiles;
    IDeviceDiscovery discovery = new DeviceDiscovery();
    IDisposable? browsing;
    DevicePeer[] nearby = [];
    static string Name => DeviceDiscovery.Label(Environment.MachineName);
    bool Demo => ctx.Diagnostic || ctx.Settings.ReadOnly;
    bool Active => settings.Enabled && (Demo || node?.Port > 0);
    DevicePeer[] Devices => settings.Peers.OrderBy(p => p.Name).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray();
    DevicePeer[] Targets => !Active ? [] : Demo ? Devices : node?.Peers ?? [];

    internal static DevicesSettings ReadSettings(SettingsStore store) => store.ReadOnly ? new DevicesSettings() : store.Get<DevicesSettings>("devices");

    public void Initialize(ModuleContext context)
    {
        ctx = context;
        settings = ctx.Diagnostic ? new() : ReadSettings(ctx.Settings);
        sync = new DeviceSyncRuntime(ctx, settings, () => node);
        sync.Changed += () => { if (!adding) refresh?.Invoke(); };
        ctx.SettingsSections.Register(new("devices", L.T("devices.module.title"), "", 35, MakePage));
        ctx.Drops.Register(new("devices", L.T("devices.module.title"), "", 30, paths =>
            DropTargets(Targets, operation != null, paths, SendDropped)));
        ctx.ShareRoutes.Register(new("devices", 10, (text, feedback) => Targets.Select(p =>
            new ShareTarget(Display(p), () => SendText(p, text, feedback), operation == null && text.Length <= 16000,
                text.Length > 16000 ? L.T("devices.too-long") : null)).ToArray(),
            file => Targets.Select(p => new ShareTarget(Display(p), () => SendDropped(p.Id, [file]), operation == null)).ToArray()));
        if (Demo) { Demos(); return; }
        if (settings.Pending is { } pending)
        {
            DeviceCredentials.Delete(pending.Credential);
            settings.Pending = null;
            Save();
        }
        var general = ctx.Settings.Get<GeneralSettings>("general");
        general.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(GeneralSettings.LocalEnabledModules) || general.LocalEnabledModules.Contains("devices")) return;
            disabled = true;
            Leave();
            Stop();
        };
        SystemEvents.PowerModeChanged += Power;
        Application.Current.Exit += (_, _) =>
        {
            SystemEvents.PowerModeChanged -= Power;
            Leave();
            operation?.Cancel();
            node?.Dispose();
            sync.Dispose();
        };
        if (settings.Enabled && settings.Peers.Count > 0) _ = Start();
        else settings.Enabled = false;
    }

    void Power(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) ctx.Dispatcher.Invoke(Leave);
        else if (e.Mode == PowerModes.Resume) ctx.Bus.Run(() => { if (Active) sync.Configure(); });
    }

    void Save() { if (!Demo) ctx.Settings.Save("devices", settings); }
    void Setup(string text) { setupStatus = text; refresh?.Invoke(); }
    string Display(DevicePeer peer) => settings.Peers.Count(p => p.Name == peer.Name) > 1
        ? $"{peer.Name} ({Address(peer.Host, peer.Port)})" : peer.Name;

    async Task Start()
    {
        if (disabled || starting || Active || Demo) return;
        starting = true;
        refresh?.Invoke();
        var fresh = node = new DeviceNode(settings.Id, Name, DevicesNative.Inbox(), attempts);
        try
        {
            foreach (var peer in settings.Peers.ToArray())
            {
                var key = await Task.Run(() => DeviceCredentials.Read(peer.Credential));
                if (node != fresh) return;
                if (key != null && settings.Peers.Contains(peer))
                    try { fresh.Restore(peer, Convert.FromBase64String(key)); } catch (FormatException) { }
            }
            fresh.Store = (peer, key) => ctx.Dispatcher.InvokeAsync(() => Store(fresh, peer, key)).Task;
            fresh.ShowCode = (name, number) => ctx.Bus.Run(() =>
            {
                if (node != fresh || !adding) return;
                partner = name;
                code = number;
                Setup("");
            });
            fresh.Finished = (result, name) => ctx.Bus.Run(() =>
            {
                if (node != fresh || !adding) return;
                code = connecting = null;
                waiting = false;
                if (result == PairResult.Paired)
                {
                    Leave();
                    sync.Configure();
                    CheckAll();
                }
                Setup(result switch
                {
                    PairResult.Paired => L.T("devices.paired", name),
                    PairResult.RemoteCancelled => L.T("devices.pair-cancelled-by", name),
                    PairResult.Unreachable => L.T("devices.pair-unreachable", name),
                    PairResult.Stopped => L.T("devices.pair-stopped"),
                    PairResult.SaveFailed => L.T("devices.pair-save-error"),
                    _ => ""
                });
            });
            fresh.Exchange = sync.Exchange;
            WireInbox(fresh);
            fresh.Start(settings.Port);
            settings.Enabled = true;
            Save();
            sync.Configure();
            CheckAll();
        }
        catch (Exception ex) when (ex is SocketException or IOException or ArgumentException)
        {
            fresh.Dispose();
            node = null;
            settings.Enabled = false;
            Save();
            setupStatus = L.T("devices.start-error");
        }
        finally
        {
            if (node == fresh || node == null)
            {
                starting = false;
                if (Active && adding) Discover();
                refresh?.Invoke();
            }
        }
    }

    Action<bool>? Store(DeviceNode source, DevicePeer peer, byte[] key)
    {
        if (source != node || !adding || !waiting) return null;
        // Keep the old credential live until both saved messages arrive. A crash
        // leaves only an untrusted staging record, discarded on the next launch.
        var candidate = peer with { Credential = DeviceProtocol.Id() };
        if (!DeviceCredentials.Write(candidate.Credential, Convert.ToBase64String(key))) return null;
        settings.Pending = candidate;
        void Complete(bool saved)
        {
            if (settings.Pending != candidate)
            {
                if (saved) throw new OperationCanceledException();
                return;
            }
            pendingSave = null;
            settings.Pending = null;
            var old = settings.Peers;
            if (saved)
            {
                settings.Peers = [.. old.Where(p => p.Id != peer.Id), candidate];
                if (ctx.Settings.SaveNow("devices", settings))
                {
                    if (old.FirstOrDefault(p => p.Id == peer.Id) is { } replaced) DeviceCredentials.Delete(replaced.Credential);
                    return;
                }
                settings.Peers = old;
            }
            DeviceCredentials.Delete(candidate.Credential);
            Save();
            if (saved) throw new IOException("Pairing could not be committed.");
        }
        pendingSave = Complete;
        if (!ctx.Settings.SaveNow("devices", settings)) { Complete(false); return null; }
        return saved => ctx.Dispatcher.Invoke(() => Complete(saved));
    }

    void Stop()
    {
        operation?.Cancel();
        node?.Dispose();
        node = null;
        settings.Enabled = starting = false;
        reachability.Clear();
        Save();
        Setup("");
    }

    void Leave()
    {
        if (!adding) return;
        adding = waiting = false;
        code = connecting = null;
        browsing?.Dispose();
        browsing = null;
        nearby = [];
        node?.AddMode(false);
        pendingSave?.Invoke(false);
        if (settings.Peers.Count == 0) Stop();
        Setup("");
    }

    void Discover()
    {
        node?.AddMode(true);
        var session = ++generation;
        if (Demo)
        {
            browsing = discovery.Start("", "", 0, peers => nearby = peers);
            refresh?.Invoke();
            return;
        }
        browsing = discovery.Start(settings.Id, Name, settings.Port, list =>
            ctx.Bus.Run(() =>
            {
                if (!adding || generation != session || nearby.SequenceEqual(list)) return;
                nearby = list;
                if (code == null) refresh?.Invoke();
            }));
    }
    int generation;

    void CheckAll()
    {
        if (!Active || Demo) return;
        foreach (var peer in Devices) Check(peer);
    }

    /// <param name="reread">The user asked: a key that could not be read at the start is read again.</param>
    async void Check(DevicePeer peer, bool reread = false)
    {
        if (!Active || node is not { } active) return;
        reachability[peer.Id] = L.T("devices.status.checking");
        refresh?.Invoke();
        string status;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            if (reread && !active.Knows(peer.Id) && await Task.Run(() => DeviceCredentials.Read(peer.Credential)) is { } key
                && node == active && settings.Peers.FirstOrDefault(p => p.Id == peer.Id) is { } saved && saved.Credential == peer.Credential)
            {
                active.Restore(saved, Convert.FromBase64String(key));
                sync.Configure();
            }
            await Task.Run(() => active.Send(peer.Id, ct: limit.Token));
            status = L.T("devices.status.reachable");
        }
        catch (Exception ex) { status = ex is PairAgainException or FormatException ? L.T("devices.status.pair-again") : L.T("devices.status.unreachable"); }
        if (node != active || !settings.Peers.Any(p => p.Id == peer.Id)) return;
        reachability[peer.Id] = status;
        if (!adding) refresh?.Invoke();
    }

    sealed class SampleDiscovery : IDeviceDiscovery, IDisposable
    {
        public IDisposable Start(string id, string name, int port, Action<DevicePeer[]> changed)
        {
            changed([new("office", "Office PC", "192.168.1.15", 45874), new("studio", "Studio Mac", "192.168.1.20", 45874)]);
            return this;
        }
        public void Dispose() { }
    }

    void Demos()
    {
        discovery = new SampleDiscovery();
        settings.Enabled = true;
        settings.Peers.Add(new("studio", "Studio Mac", "192.168.1.20", 45874));
        reachability["studio"] = L.T("devices.status.reachable");
        foreach (var view in new[] { "devices-add", "devices-code" })
            ctx.Demos.Register(new(view, view, 10, () =>
            {
                adding = true;
                discovery.Start("", "", 0, peers => nearby = peers).Dispose();
                if (view == "devices-code") { code = "482913"; partner = "Office PC"; }
                return Leave;
            }, view, Section: "devices"));
    }

    internal static DropTarget[] DropTargets(DevicePeer[] peers, bool busy, IReadOnlyList<string> paths, Action<string, string[]> send)
    {
        var reason = paths.Any(Directory.Exists) ? L.T("taildrop.folders-cant-be-sent")
            : busy ? L.T("taildrop.busy-sending") : null;
        return peers.Select(peer => new DropTarget(peer.Id, peer.Name, "", files => send(peer.Id, files),
            reason, Enabled: reason is null)).ToArray();
    }

    public void SetCadence(Cadence cadence)
    {
        panelOpen = cadence == Cadence.Fast;
        if (!panelOpen && ctx.Transfer.Progress == null) ctx.Transfer.Show("");
    }

    bool StripVisible => ctx.Shell.IsTabVisible("files") ? panelOpen && ctx.Shell.ActiveTab == "files" : refresh != null;

    void WireInbox(DeviceNode fresh)
    {
        fresh.ReceiveText = (sender, text) => ctx.Dispatcher.InvokeAsync(() =>
            node == fresh && ctx.TextInboxes.Items.FirstOrDefault()?.Receive(text, sender) == true).Task;
        fresh.Received = (sender, path, file) => ctx.Bus.Run(() =>
        {
            if (node != fresh) return;
            if (path.Length > 0)
            {
                if (!sendingFiles) ctx.Transfer.Show("");
                ctx.FileInboxes.Items.FirstOrDefault()?.Receive(path, sender);
            }
            ctx.Shell.Peek("", path.Length > 0 ? L.T("devices.file-from", Path.GetFileName(path), sender) : L.T("devices.text-from", sender), "AccentBrush");
        });
        fresh.IncomingProgress = (sender, file, count, total) => ctx.Bus.Run(() =>
        {
            if (node == fresh && !sendingFiles && (count == 0 || StripVisible))
                ctx.Transfer.Show(L.T("devices.receiving", file, sender), (double)count / Math.Max(1, total));
        });
        fresh.IncomingFailed = (sender, file) => ctx.Bus.Run(() =>
        {
            if (node == fresh && !sendingFiles) Result(L.T("devices.receive-failed", file, sender));
        });
    }

    void Result(string message)
    {
        ctx.Transfer.Show(message);
        if (!ctx.Shell.IsTabVisible("files")) ctx.Shell.Peek("", message, "AccentBrush");
    }

    async void SendText(DevicePeer peer, string text, Action<string> feedback)
    {
        if (operation != null || text.Length > 16000 || !Active) return;
        Analytics.Track("devices", "send_text", "ui");
        if (node is not { } active) return;
        using var current = operation = new CancellationTokenSource();
        feedback(L.T("devices.text-sending"));
        try
        {
            await Task.Run(() => active.Send(peer.Id, text: text, ct: current.Token));
            feedback(L.T("devices.sent-to", peer.Name));
        }
        catch (Exception) { feedback(L.T("devices.text-failed", peer.Name)); }
        finally { operation = null; }
    }

    internal void CancelSend()
    {
        Analytics.Track("devices", "cancel_send", "ui");
        operation?.Cancel();
    }

    async void SendDropped(string peerId, string[] paths)
    {
        if (operation != null || paths.Length == 0 || paths.Any(Directory.Exists) || Targets.FirstOrDefault(p => p.Id == peerId) is not { } peer) return;
        Analytics.Track("devices", "send_files", "ui");
        if (node is not { } active) return;
        using var current = operation = new CancellationTokenSource();
        sendingFiles = true;
        var file = "";
        try
        {
            for (int i = 0; i < paths.Length; i++)
            {
                var path = paths[i];
                file = Path.GetFileName(path);
                var title = paths.Length == 1 ? L.T("devices.sending", file, peer.Name)
                    : L.T("devices.sending-of", file, peer.Name, i + 1, paths.Length);
                ctx.Transfer.Show(title, 0, CancelSend);
                if (i == 0 && ctx.Shell.IsTabVisible("files")) ctx.Shell.SelectTab("files");
                var last = Environment.TickCount64;
                await Task.Run(() => active.Send(peerId, path: path, progress: (sent, total) =>
                {
                    if (Environment.TickCount64 - last < 250) return;
                    last = Environment.TickCount64;
                    ctx.Bus.Run(() =>
                    {
                        if (operation == current && ctx.Transfer.Message == title && StripVisible)
                            ctx.Transfer.Show(title, (double)sent / total, CancelSend);
                    });
                }, ct: current.Token));
            }
            Result(L.T("devices.sent-to", peer.Name));
        }
        catch (Exception) { Result(current.IsCancellationRequested ? L.T("devices.cancelled") : L.T("devices.send-failed", file, peer.Name)); }
        finally { operation = null; sendingFiles = false; }
    }
}
