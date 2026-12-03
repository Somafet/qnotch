using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using QNotch.Core;

namespace QNotch.Modules.Headphones;

/// <summary>
/// Headphones (spec/headphones.md): connection and battery of paired Bluetooth headsets, with left, right and case for AirPods from their
/// proximity-pairing broadcast. Peeks on connect, case open and low battery; a Home card; a settings section. Event-driven: the OS device
/// watcher for headsets, and a Bluetooth LE scan only while an AirPods is paired and the user asked for the case-open peek (continuous),
/// or an AirPods is connected (a short scan once a minute, continuous while the panel is open). Names, addresses, signal strengths and
/// levels never reach analytics or logs.
/// </summary>
public sealed partial class HeadphonesModule : INotchModule, ICadenceAware, ISmokeChecks, IDisposable
{
    public const string Icon = "";
    const int CasePeekMs = 6000, DefaultPeekMs = 4000, Pending = 64;
    static readonly TimeSpan PeekWindow = TimeSpan.FromSeconds(10), BurstLength = TimeSpan.FromSeconds(10), BurstEvery = TimeSpan.FromMinutes(1);

    enum PeekKind { Connected, Case, Low }
    sealed class Shown(DateTime at, DateTime ends, IDisposable handle, PeekKind kind, string text, string brush)
    {
        public readonly DateTime At = at;
        public DateTime Ends = ends;
        public IDisposable Handle = handle;
        public PeekKind Kind = kind;
        public string Text = text, Brush = brush;
    }

    readonly HeadphonesState _st = new();
    readonly Dictionary<ulong, Headset> _devices = [];
    readonly Dictionary<ulong, Shown> _peeks = [];
    readonly BroadcastGate _gate = new();
    readonly List<(ulong Address, short Rssi, byte[] Payload)> _pending = [];
    ModuleContext _ctx = null!;
    HeadphonesSettings _set = new();
    HeadsetWatcher? _watcher;
    AirPodsScanner? _scanner;
    Timer? _burst, _expiry;
    DateTime _burstUntil, _expiryDue = DateTime.MaxValue;
    bool _ready, _fast, _locked, _asleep, _drainScheduled, _sessionHook;
    bool? _radio = true;

    /// <summary>The text of the last peek this module showed, for the smoke check and the debug channel.</summary>
    internal string? LastPeek { get; private set; }

    static DateTime Now => DateTime.UtcNow;

    public void Initialize(ModuleContext ctx)
    {
        _ctx = ctx;
        _set = ctx.Settings.Get<HeadphonesSettings>("headphones");
        ctx.Cards.Register(new CardDescriptor("headphones", L.T("headphones.name"), 28, () => new HeadphonesCard(_st, OpenBluetoothSettings)));
        ctx.SettingsSections.Register(new SettingsSectionDescriptor("headphones", L.T("headphones.name"), Icon, 57,
            () => HeadphonesSection.Create(ctx, _st, _set, () => { Publish(); UpdateScan(); })));
        if (ctx.Diagnostic) ctx.DebugCommands.Register(new DebugCommand("headphones-event", DebugEvent));

        if (ctx.Settings.ReadOnly) { Demo(); return; } // snapshot, smoke and measure runs: demo data, no watcher, no scan

        ctx.Shell.GameModeChanged += _ => UpdateScan();
        ctx.Shell.AddHwndHook(Hook);
        _sessionHook = WTSRegisterSessionNotification(ctx.Shell.Hwnd, 0);

        _scanner = new AirPodsScanner();
        _scanner.Received += Received;
        _watcher = new HeadsetWatcher();
        _watcher.Changed += i => ctx.Bus.Run(() => OnInfo(i, simulated: false));
        _watcher.Removed += a => ctx.Bus.Run(() => { _devices.Remove(a); _peeks.Remove(a); Publish(); UpdateScan(); });
        _watcher.Battery += (a, level) => ctx.Bus.Run(() => OnBattery(a, level));
        _watcher.Radio += on => ctx.Bus.Run(() => { _radio = on; Publish(); UpdateScan(); });
        _watcher.Ready += () => ctx.Bus.Run(() => { _ready = true; Publish(); UpdateScan(); });
        _watcher.Start();
    }

    public void SetCadence(Cadence cadence)
    {
        _fast = cadence == Cadence.Fast;
        UpdateScan();
    }

    // ---------- headsets ----------

    void OnInfo(HeadsetInfo i, bool simulated)
    {
        var now = Now;
        var isNew = !_devices.TryGetValue(i.Address, out var h);
        if (h is null) _devices[i.Address] = h = new Headset(i.Address);
        h.Name = i.Name;
        h.ProductId = i.ProductId;
        if (i.Connected && !h.Connected)
        {
            h.Connected = true;
            h.ConnectedAt = now;
            h.LowShown = 100;
            // A headset that was already connected when QNotch started is not a connect.
            if ((!isNew || simulated) && _set.ShowConnected) ShowPeek(h, PeekKind.Connected);
        }
        else if (!i.Connected && h.Connected)
        {
            h.Connected = false;
            h.OsBattery = null; // disconnecting shows nothing, and the level Windows keeps is stale
        }
        Publish();
        UpdateScan();
    }

    void OnBattery(ulong address, int? level)
    {
        if (!_devices.TryGetValue(address, out var h) || h.OsBattery == level) return;
        h.OsBattery = h.Connected ? level : null;
        Publish();
    }

    /// <summary>Recomputes the card and the case row, and what the shown peeks and the low-battery warning say. Publishes only changes.</summary>
    void Publish()
    {
        var now = Now;
        _st.AirPodsPaired = _devices.Values.Any(h => h.IsAirPods);
        // Windows can take half a minute to finish listing pairings: rows show as headsets arrive.
        _st.Status = !_ready && _devices.Count == 0 ? HeadphonesStatus.Loading
            : _radio == false ? HeadphonesStatus.BluetoothOff
            : _devices.Count == 0 ? HeadphonesStatus.NonePaired
            : HeadphonesStatus.Rows;
        _st.SetRows(_devices.Values
            .OrderByDescending(h => h.Connected).ThenByDescending(h => h.ConnectedAt).ThenBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(3).Select(h => HeadphonesText.Row(h, now)).ToList());
        foreach (var h in _devices.Values)
        {
            LowBattery(h, now);
            RefreshPeek(h, now);
        }
        ArmExpiry(now);
    }

    /// <summary>Below 20%, and again below 10%, once per threshold per connection, never while that part charges.</summary>
    void LowBattery(Headset h, DateTime now)
    {
        if (!_set.LowBattery || !h.Connected || h.Battery(now) is not int level || h.Charging(now)) return;
        var threshold = level < 10 ? 10 : level < 20 ? 20 : 100;
        if (threshold >= h.LowShown) return;
        h.LowShown = threshold;
        ShowPeek(h, PeekKind.Low);
    }

    /// <summary>A broadcast level shows for 2 minutes; after that the row goes back to "Not connected" or the OS level.</summary>
    void ArmExpiry(DateTime now)
    {
        if (_ctx.Settings.ReadOnly) return;
        var due = _devices.Values.Where(h => h.Live(now) is not null).Select(h => h.BroadcastAt + Headset.Fresh).DefaultIfEmpty(DateTime.MaxValue).Min();
        if (due == _expiryDue) return;
        _expiryDue = due;
        if (due == DateTime.MaxValue) { _expiry?.Dispose(); _expiry = null; return; }
        _expiry ??= new Timer(_ => _ctx.Bus.Run(() => { _expiryDue = DateTime.MaxValue; Publish(); }));
        _expiry.Change(Max(due - now + TimeSpan.FromMilliseconds(250), TimeSpan.Zero), Timeout.InfiniteTimeSpan);
    }

    static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    // ---------- peeks ----------

    string PeekText(Headset h, PeekKind kind, DateTime now) => kind == PeekKind.Low
        ? HeadphonesText.Line(h.Name, L.T("headphones.peek.low-battery", HeadphonesText.Level(h.Battery(now))))
        : HeadphonesText.Line(h.Name, HeadphonesText.ConnectedTrailing(h, now));

    /// <summary>One peek per headset within 10 seconds: a later one updates the shown peek's text instead of starting again.</summary>
    void ShowPeek(Headset h, PeekKind kind)
    {
        var now = Now;
        var text = PeekText(h, kind, now);
        var brush = kind == PeekKind.Low ? "WarningBrush" : "AccentBrush";
        if (_peeks.TryGetValue(h.Address, out var shown) && now - shown.At < PeekWindow)
        {
            if (kind == PeekKind.Low || shown.Kind == PeekKind.Connected && kind == PeekKind.Case) shown.Kind = kind;
            if (now < shown.Ends) Replace(shown, text, brush, now);
            return;
        }
        var ms = kind == PeekKind.Case ? CasePeekMs : DefaultPeekMs;
        if (_ctx.Shell.Peek(Icon, text, brush, ms) is not { } handle) return; // game mode: stay quiet
        _peeks[h.Address] = new Shown(now, now.AddMilliseconds(ms), handle, kind, text, brush);
        LastPeek = text;
    }

    void RefreshPeek(Headset h, DateTime now)
    {
        if (!_peeks.TryGetValue(h.Address, out var shown) || now >= shown.Ends) return;
        Replace(shown, PeekText(h, shown.Kind, now), shown.Kind == PeekKind.Low ? "WarningBrush" : "AccentBrush", now);
    }

    void Replace(Shown shown, string text, string brush, DateTime now)
    {
        if (text == shown.Text && brush == shown.Brush) return;
        var left = (int)Math.Max(1000, (shown.Ends - now).TotalMilliseconds);
        if (_ctx.Shell.Peek(Icon, text, brush, left) is not { } handle) return;
        shown.Handle = handle;
        shown.Text = text;
        shown.Brush = brush;
        LastPeek = text;
    }

    void EndCasePeek(Headset h)
    {
        if (!_peeks.TryGetValue(h.Address, out var shown) || shown.Kind != PeekKind.Case || Now >= shown.Ends) return;
        shown.Ends = Now;
        shown.Handle.Dispose();
    }

    // ---------- AirPods broadcasts ----------

    /// <summary>Scanner thread: queue, then drain on the UI thread at most every 150 ms, so a lid-open burst is one update.</summary>
    void Received(ulong address, short rssi, byte[] payload)
    {
        lock (_pending)
        {
            if (_pending.Count >= Pending) _pending.RemoveAt(0);
            _pending.Add((address, rssi, payload));
            if (_drainScheduled) return;
            _drainScheduled = true;
        }
        Task.Delay(150).ContinueWith(_ => _ctx.Bus.Run(Drain));
    }

    void Drain()
    {
        (ulong, short, byte[])[] batch;
        lock (_pending)
        {
            batch = [.. _pending];
            _pending.Clear();
            _drainScheduled = false;
        }
        Feed(batch);
    }

    /// <summary>Runs one batch of broadcasts through the gate and applies those that count. Returns whether any counted. UI thread.</summary>
    internal bool Feed(IEnumerable<(ulong Address, short Rssi, byte[] Payload)> batch)
    {
        var now = Now;
        var models = _devices.Values.Where(h => h.IsAirPods).Select(h => h.ProductId!.Value).ToHashSet();
        var accepted = new List<(ulong Sender, ProximityBroadcast B)>();
        foreach (var (address, rssi, payload) in batch)
            if (ProximityPairing.Parse(payload) is { } b && _gate.Accept(b.ModelId, address, rssi, now, models)) accepted.Add((address, b));
        // Within one batch a later, stronger sender of the same model wins over an earlier one: use what still wins at its end.
        accepted.RemoveAll(a => _gate.Winner(a.B.ModelId, now) != a.Sender);
        foreach (var (_, b) in accepted) Apply(b, now);
        if (accepted.Count == 0) return false;
        Publish();
        if (_burstUntil > now && _devices.Values.Any(h => h.IsAirPods && h.Connected && h.BroadcastAt == now)) EndBurst();
        return true;
    }

    void Apply(ProximityBroadcast b, DateTime now)
    {
        // The paired AirPods with this model: a connected one first.
        var h = _devices.Values.Where(d => d.IsAirPods && d.ProductId == b.ModelId).OrderByDescending(d => d.Connected).ThenByDescending(d => d.ConnectedAt).FirstOrDefault();
        if (h is null) return;
        var before = h.Live(now);
        var wasOpen = before is { InCase: true, LidOpen: true };
        h.Broadcast = b;
        h.BroadcastAt = now;
        // The lid bit means something only while a pod is in the case.
        var open = b is { InCase: true, LidOpen: true };
        if (open && !wasOpen && _set.ShowCase) ShowPeek(h, PeekKind.Case);
        else if (wasOpen && b is { InCase: true, LidOpen: false }) EndCasePeek(h);
    }

    // ---------- when the scan runs ----------

    /// <summary>
    /// Continuous while the case-open peek is on, or while the panel is open and an AirPods is connected. Otherwise, with an AirPods
    /// connected, a scan of up to 10 seconds once a minute that ends at the first broadcast that counts. Never with no AirPods paired,
    /// Bluetooth off, in game mode, or while the session is locked or asleep.
    /// </summary>
    void UpdateScan()
    {
        if (_scanner is null) return;
        var airpods = _devices.Values.Where(h => h.IsAirPods).ToList();
        var allowed = airpods.Count > 0 && _radio == true && !_ctx.Shell.InGameMode && !_locked && !_asleep;
        var connected = airpods.Any(h => h.Connected);
        var continuous = allowed && (_set.ShowCase || connected && _fast);
        var burst = allowed && !continuous && connected;
        if (!burst) { _burst?.Dispose(); _burst = null; _burstUntil = default; }
        else if (_burst is null)
        {
            _burst = new Timer(_ => _ctx.Bus.Run(BurstTick));
            StartBurst();
        }
        if (continuous || burst && _burstUntil > Now) _scanner.Start();
        else _scanner.Stop();
    }

    void BurstTick()
    {
        if (_burst is null) return;
        if (_burstUntil > Now) EndBurst();
        else StartBurst();
        UpdateScan();
    }

    void StartBurst()
    {
        _burstUntil = Now + BurstLength;
        _burst?.Change(BurstLength, Timeout.InfiniteTimeSpan);
    }

    void EndBurst()
    {
        _burstUntil = default;
        _burst?.Change(BurstEvery - BurstLength, Timeout.InfiniteTimeSpan);
        UpdateScan();
    }

    const int WM_WTSSESSION_CHANGE = 0x02B1, WTS_SESSION_LOCK = 7, WTS_SESSION_UNLOCK = 8;
    const int WM_POWERBROADCAST = 0x0218, PBT_APMSUSPEND = 4, PBT_APMRESUMESUSPEND = 7, PBT_APMRESUMEAUTOMATIC = 0x12;

    nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == WM_WTSSESSION_CHANGE && (int)w is WTS_SESSION_LOCK or WTS_SESSION_UNLOCK) { _locked = (int)w == WTS_SESSION_LOCK; UpdateScan(); }
        else if (msg == WM_POWERBROADCAST && (int)w is PBT_APMSUSPEND or PBT_APMRESUMESUSPEND or PBT_APMRESUMEAUTOMATIC) { _asleep = (int)w == PBT_APMSUSPEND; UpdateScan(); }
        return 0;
    }

    [LibraryImport("wtsapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool WTSRegisterSessionNotification(nint hwnd, int flags);
    [LibraryImport("wtsapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool WTSUnRegisterSessionNotification(nint hwnd);

    // ---------- card action ----------

    void OpenBluetoothSettings()
    {
        Analytics.Track("headphones", "open_bluetooth_settings", "ui");
        if (_ctx.Diagnostic) { Log.Info("Headphones: Bluetooth settings (not opened in a diagnostics run)"); return; }
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Headphones: could not open Bluetooth settings", ex); }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _scanner?.Dispose();
        _burst?.Dispose();
        _expiry?.Dispose();
        if (_sessionHook) WTSUnRegisterSessionNotification(_ctx.Shell.Hwnd);
    }
}
