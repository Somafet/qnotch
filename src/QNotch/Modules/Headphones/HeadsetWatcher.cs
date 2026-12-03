using QNotch.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace QNotch.Modules.Headphones;

/// <summary>A paired Bluetooth headset as the OS reports it. Key is the device address.</summary>
internal sealed record HeadsetInfo(ulong Address, string Name, bool Connected, int? ProductId);

/// <summary>
/// Paired Bluetooth headsets, event-driven: a DeviceWatcher over Bluetooth association endpoints reports pairing, names and
/// <c>System.Devices.Aep.IsConnected</c>. Battery is the Bluetooth battery device property, read on connect, whenever a watcher over the
/// headset's device nodes reports it changed, and at most once a minute while a headset is connected (the property has no documented
/// change event). Nothing runs while no headset is connected besides the two OS watchers. Callbacks come on the thread pool.
/// </summary>
internal sealed class HeadsetWatcher : IDisposable
{
    internal const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    const string IsConnectedKey = "System.Devices.Aep.IsConnected", ContainerKey = "System.Devices.Aep.ContainerId",
        MajorKey = "System.Devices.Aep.Bluetooth.Cod.Major", MinorKey = "System.Devices.Aep.Bluetooth.Cod.Minor", AddressKey = "System.Devices.Aep.DeviceAddress";
    const string Selector = "System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";
    static readonly TimeSpan Reread = TimeSpan.FromMinutes(1);

    /// <summary>A headset appeared or changed (name, connection, product id).</summary>
    public event Action<HeadsetInfo>? Changed;
    public event Action<ulong>? Removed;
    /// <summary>A connected headset's battery, null when it reports none.</summary>
    public event Action<ulong, int?>? Battery;
    /// <summary>The first enumeration finished: every paired headset was reported.</summary>
    public event Action? Ready;
    /// <summary>Bluetooth on (true), off (false) or no adapter (null).</summary>
    public event Action<bool?>? Radio;

    sealed class Entry(DeviceInformation info, ulong address, Guid? container)
    {
        public DeviceInformation Info = info;
        public readonly ulong Address = address;
        public readonly Guid? Container = container;
        public int? ProductId;
        /// <summary>The product id lookup finished and the entry is a headset: only then is it reported.</summary>
        public bool Resolved;
        public bool Connected;
        public DeviceWatcher? Nodes;
    }

    readonly object _gate = new();
    readonly Dictionary<string, Entry> _byId = [];
    DeviceWatcher? _aep;
    Radio? _radio;
    Timer? _reread;
    string _local = "";
    int _lookups;
    bool _disposed, _loggedEvent, _listed, _ready;

    public void Start() => Task.Run(async () =>
    {
        try
        {
            var adapter = await BluetoothAdapter.GetDefaultAsync();
            if (adapter is null) { Radio?.Invoke(null); Ready?.Invoke(); return; }
            _local = Format(adapter.BluetoothAddress);
            try
            {
                _radio = await adapter.GetRadioAsync();
                _radio.StateChanged += (r, _) => Radio?.Invoke(r.State == RadioState.On);
                Radio?.Invoke(_radio.State == RadioState.On);
            }
            catch (Exception ex) { Log.Warn("Headphones: no Bluetooth radio state", ex); Radio?.Invoke(true); }

            lock (_gate)
            {
                if (_disposed) return;
                _aep = DeviceInformation.CreateWatcher(Selector, [IsConnectedKey, ContainerKey, MajorKey, MinorKey, AddressKey],
                    DeviceInformationKind.AssociationEndpoint);
                _aep.Added += (_, d) => Added(d).ContinueWith(static _ => { });
                _aep.Updated += (_, u) => Updated(u);
                _aep.Removed += (_, u) => Gone(u.Id);
                _aep.EnumerationCompleted += (_, _) => { lock (_gate) _listed = true; TryReady(); };
                _aep.Start();
            }
        }
        catch (Exception ex) { Log.Warn("Headphones: the device watcher did not start", ex); Radio?.Invoke(null); Ready?.Invoke(); }
    });

    /// <summary>Ready once the first listing finished and every product id lookup it started is done, so the count is complete.</summary>
    void TryReady()
    {
        int count;
        lock (_gate)
        {
            if (_ready || !_listed || _lookups > 0) return;
            _ready = true;
            count = _byId.Values.Count(e => e.Resolved);
        }
        Ready?.Invoke();
        Log.Info($"Headphones: {count} paired headsets");
    }

    async Task Added(DeviceInformation d)
    {
        Entry e;
        bool audio;
        lock (_gate)
        {
            // Pairings of an adapter that is gone stay listed under its address: only this adapter's count.
            if (_disposed || _local.Length > 0 && !d.Id.Contains(_local, StringComparison.OrdinalIgnoreCase)) return;
            if (Prop(d, AddressKey) is not string addr || !TryAddress(addr, out var address)) return;
            audio = IsHeadsetClass(d);
            // Known at once, so updates and a removal during the lookup apply to it; reported once the lookup is done.
            _byId[d.Id] = e = new Entry(d, address, Prop(d, ContainerKey) as Guid?);
            _lookups++;
        }
        int? pid = null;
        try { pid = await ProductId(e.Container); }
        catch (Exception ex) { Log.Warn("Headphones: reading a paired device failed", ex); }
        bool report;
        lock (_gate)
        {
            _lookups--;
            e.ProductId = pid;
            // An AirPods is a headset whatever its class.
            var headset = audio || pid is int p && ProximityPairing.Models.Contains(p);
            if (!headset && _byId.TryGetValue(d.Id, out var same) && same == e) _byId.Remove(d.Id);
            report = headset && !_disposed && _byId.TryGetValue(d.Id, out var still) && still == e;
            e.Resolved = report;
        }
        if (report) Report(e);
        TryReady();
    }

    /// <summary>Audio/Video with minor class wearable headset, hands-free or headphones. Speakers, mice, keyboards, controllers and phones are not.</summary>
    static bool IsHeadsetClass(DeviceInformation d) => Int(Prop(d, MajorKey)) == 4 && Int(Prop(d, MinorKey)) is 1 or 2 or 6;

    static int? Int(object? v) => v is IConvertible c ? c.ToInt32(null) : null;

    void Updated(DeviceInformationUpdate u)
    {
        Entry? e;
        lock (_gate)
        {
            if (!_byId.TryGetValue(u.Id, out e)) return;
            e.Info.Update(u);
            if (!e.Resolved) return; // the lookup reports the updated state when it finishes
        }
        Report(e);
    }

    void Gone(string id)
    {
        Entry? e;
        lock (_gate)
        {
            if (!_byId.Remove(id, out e)) return;
            StopNodes(e);
            if (!e.Resolved) return; // never reported, nothing to remove
        }
        Removed?.Invoke(e.Address);
        ArmReread();
    }

    void Report(Entry e)
    {
        var connected = Prop(e.Info, IsConnectedKey) is true;
        bool connectedNow;
        lock (_gate)
        {
            connectedNow = connected && !e.Connected;
            if (!connected && e.Connected) StopNodes(e);
            e.Connected = connected;
        }
        Changed?.Invoke(new HeadsetInfo(e.Address, e.Info.Name, connected, e.ProductId));
        if (connectedNow)
        {
            WatchNodes(e);
            _ = ReadBattery(e);
        }
        ArmReread();
    }

    /// <summary>A watcher over the headset's device nodes, only while it is connected: its Updated event carries battery changes when Windows raises them.</summary>
    void WatchNodes(Entry e)
    {
        if (e.Container is not Guid g) return;
        lock (_gate)
        {
            if (_disposed || e.Nodes is not null) return;
            var w = DeviceInformation.CreateWatcher($"System.Devices.ContainerId:=\"{{{g}}}\"", [BatteryKey], DeviceInformationKind.Device);
            // Windows raises Updated only for a watcher that also handles Added and Removed.
            w.Added += static (_, _) => { };
            w.Removed += static (_, _) => { };
            w.Updated += (_, update) =>
            {
                if (!update.Properties.ContainsKey(BatteryKey)) return;
                if (!_loggedEvent) { _loggedEvent = true; Log.Info("Headphones: the device watcher reported a battery change"); }
                ReadBattery(e).ContinueWith(static _ => { });
            };
            e.Nodes = w;
            try { w.Start(); } catch (Exception ex) { Log.Warn("Headphones: the battery watcher did not start", ex); }
        }
    }

    static void StopNodes(Entry e)
    {
        if (e.Nodes is not { } w) return;
        e.Nodes = null;
        try { if (w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop(); } catch { }
    }

    async Task ReadBattery(Entry e)
    {
        int? level = null;
        try
        {
            // Read fresh from the device nodes: the endpoint's copy can be the last value from before this connection.
            if (e.Container is Guid g)
            {
                var nodes = await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{{{g}}}\"", [BatteryKey], DeviceInformationKind.Device);
                level = nodes.Select(n => Int(Prop(n, BatteryKey))).FirstOrDefault(v => v is not null);
            }
        }
        catch (Exception ex) { Log.Warn("Headphones: reading a battery failed", ex); }
        bool connected;
        lock (_gate) connected = e.Connected;
        // Windows keeps the last level after a disconnect: a level counts only while connected.
        Battery?.Invoke(e.Address, connected && level is >= 0 and <= 100 ? level : null);
    }

    /// <summary>The once-a-minute re-read, armed only while a headset is connected.</summary>
    void ArmReread()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var any = _byId.Values.Any(e => e.Connected);
            if (!any) { _reread?.Dispose(); _reread = null; return; }
            _reread ??= new Timer(_ =>
            {
                Entry[] connected;
                lock (_gate) connected = _byId.Values.Where(e => e.Connected).ToArray();
                foreach (var e in connected) _ = ReadBattery(e);
            }, null, Reread, Reread);
        }
    }

    static async Task<int?> ProductId(Guid? container)
    {
        if (container is not Guid g) return null;
        var nodes = await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{{{g}}}\"", ["System.Devices.HardwareIds"], DeviceInformationKind.Device);
        foreach (var n in nodes)
            if (Prop(n, "System.Devices.HardwareIds") is string[] ids)
                foreach (var id in ids)
                    if (ProximityPairing.AppleProductId(id) is int pid) return pid;
        return null;
    }

    static object? Prop(DeviceInformation d, string key) => d.Properties.TryGetValue(key, out var v) ? v : null;

    static string Format(ulong a) => string.Join(":", Enumerable.Range(0, 6).Select(i => ((a >> (8 * (5 - i))) & 0xFF).ToString("x2")));

    static bool TryAddress(string s, out ulong a) => ulong.TryParse(s.Replace(":", ""), System.Globalization.NumberStyles.HexNumber, null, out a);

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _reread?.Dispose();
            _reread = null;
            foreach (var e in _byId.Values) StopNodes(e);
            try { if (_aep?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _aep.Stop(); } catch { }
        }
    }
}
