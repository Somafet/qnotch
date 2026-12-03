using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Stats;

/// <summary>Clock text, posted on minute boundaries only.</summary>
internal sealed record ClockTick(string Text);

/// <summary>
/// Samples system stats on the thread pool (1 s at Cadence.Fast, 5 s at Cadence.Slow) and posts results through the EventBus.
/// The state is updated with set-if-changed properties, so unchanged text never invalidates a visual.
/// </summary>
public sealed partial class StatsModule : INotchModule, ICadenceAware
{
    ModuleContext _ctx = null!;
    SystemSampler? _sampler;
    GpuSampler? _gpu;
    GpuTemp? _gpuTemp;
    Timer _sampleTimer = null!, _clockTimer = null!;
    volatile int _intervalMs = 5000;
    volatile bool _fast;
    /// <summary>1 while a sample runs; <see cref="_again"/> asks it for another at once when it ends (a power event during a sample).</summary>
    int _sampling, _again;
    /// <summary>How many pill and game bar views show the GPU: the sampler then queries it at the slow cadence. Written on the UI thread, read on the thread pool.</summary>
    volatile int _gpuPills, _gpuBars;
    readonly StatsState _st = new();

    public void Initialize(ModuleContext ctx)
    {
        _ctx = ctx;
        ctx.Cards.Register(new CardDescriptor("stats", L.T("stats.system"), 10, () => new StatsCard { DataContext = _st }));
        ctx.Segments.Register(new SegmentDescriptor("stats.pill", SegmentSlot.PillRight, 10, () => StatsSegments.Pill(_st, on => _gpuPills += on ? 1 : -1)));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.cpu", SegmentSlot.GameBar, 20, () => StatsSegments.GameCpu(_st), "CPU"));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.gpu", SegmentSlot.GameBar, 30, () => StatsSegments.GameGpu(_st, on => _gpuBars += on ? 1 : -1), "GPU", L.T("stats.usage-and-temperature-only-when-the")));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.ram", SegmentSlot.GameBar, 40, () => StatsSegments.GameRam(_st), L.T("stats.memory")));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.net", SegmentSlot.GameBar, 50, () => StatsSegments.GameNet(_st), L.T("stats.network")));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.battery", SegmentSlot.GameBar, 60, () => StatsSegments.GameBattery(_st), L.T("stats.battery"), L.T("stats.only-on-devices-with-a-battery")));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.clock", SegmentSlot.GameBar, 70, () => StatsSegments.GameClock(_st), L.T("stats.clock")));
        ctx.Bus.Subscribe<StatsSample>(Apply);
        InitBatteryPeeks();
        ctx.Bus.Subscribe<ClockTick>(t => _st.Clock = t.Text);

        // Timers are created idle and armed after assignment: a callback must never see a null field.
        _sampleTimer = new Timer(SampleTick, null, Timeout.Infinite, Timeout.Infinite);
        _clockTimer = new Timer(_ => ClockTickCb(), null, Timeout.Infinite, Timeout.Infinite);
        _sampleTimer.Change(300, Timeout.Infinite);
        _clockTimer.Change(0, Timeout.Infinite);

        // A one-shot timer does not count time asleep: re-arm on resume and on clock or time-zone changes.
        ctx.Shell.AddHwndHook(OnHwndMessage);
    }

    const int WM_TIMECHANGE = 0x1E, WM_POWERBROADCAST = 0x218, PBT_APMRESUMEAUTOMATIC = 0x12, PBT_APMPOWERSTATUSCHANGE = 0x0A;

    nint OnHwndMessage(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        // A cable change samples at once, so its peek does not wait for the next sample. After waking, the next reading is a new starting point.
        if (msg == WM_POWERBROADCAST && (int)w == PBT_APMPOWERSTATUSCHANGE) _sampleTimer.Change(0, Timeout.Infinite);
        if (msg == WM_POWERBROADCAST && (int)w == PBT_APMRESUMEAUTOMATIC) _resumedAt = Environment.TickCount64;
        if (msg == WM_TIMECHANGE || (msg == WM_POWERBROADCAST && (int)w == PBT_APMRESUMEAUTOMATIC))
        {
            _clockTimer.Change(0, Timeout.Infinite);
            _sampleTimer.Change(0, Timeout.Infinite);
        }
        return 0;
    }

    public void SetCadence(Cadence cadence)
    {
        _fast = cadence == Cadence.Fast;
        _intervalMs = _fast ? 1000 : 5000;
        if (_fast) _sampleTimer?.Change(0, Timeout.Infinite); // refresh immediately when the panel opens
    }

    // ---------- thread pool ----------

    void SampleTick(object? _)
    {
        // Immediate samples (power events, the panel opening) can land while one runs: never two at once, and none lost.
        if (Interlocked.Exchange(ref _sampling, 1) == 1) { Volatile.Write(ref _again, 1); return; }
        try
        {
            _sampler ??= new SystemSampler();
            _gpu ??= new GpuSampler();
            // The PDH GPU query is the expensive part: only while the panel is open or a GPU segment shows.
            int? gpu = _gpu.Available && (_fast || _gpuPills > 0 || _gpuBars > 0) ? _gpu.Sample() : null;
            int? temp = _gpuBars > 0 ? (_gpuTemp ??= new GpuTemp()).Sample() : null;
            _ctx.Bus.Post(_sampler.Sample(gpu, _fast) with { GpuAvailable = _gpu.Available, GpuTemp = temp });
        }
        catch (Exception ex) { Log.Warn("Stats sample failed", ex); }
        finally
        {
            Volatile.Write(ref _sampling, 0);
            _sampleTimer.Change(Interlocked.Exchange(ref _again, 0) == 1 ? 0 : _intervalMs, Timeout.Infinite);
        }
    }

    void ClockTickCb()
    {
        try
        {
            var now = DateTime.Now;
            _ctx.Bus.Post(new ClockTick(now.ToString("HH:mm")));
            _clockTimer.Change(60_000 - (now.Second * 1000 + now.Millisecond) + 30, Timeout.Infinite);
        }
        catch (Exception ex) { Log.Warn("Clock tick failed", ex); }
    }

    // ---------- UI thread ----------

    void Apply(StatsSample s)
    {
        var st = _st;
        st.HasSample = true;
        st.CpuPercent = s.Cpu;
        st.CpuText = $"{s.Cpu}%";
        st.GpuAvailable = s.GpuAvailable;
        st.GpuPercent = s.Gpu;
        st.GpuText = s.Gpu is { } g ? $"{g}%" : L.T("stats.n-a");
        st.GpuTempText = s.GpuTemp is { } c ? $" {c}°C" : "";
        st.RamUsedBytes = s.RamUsed;
        st.RamTotalBytes = s.RamTotal;
        st.RamPercent = s.RamTotal > 0 ? (int)(s.RamUsed * 100 / s.RamTotal) : 0;
        st.RamText = s.RamTotal > 0 ? $"{s.RamUsed / 1073741824.0:0.0}/{s.RamTotal / 1073741824.0:0.0} GB" : L.T("stats.n-a");
        st.NetDownBps = s.NetDown ?? 0;
        st.NetUpBps = s.NetUp ?? 0;
        st.NetDownText = Rate(s.NetDown);
        st.NetUpText = Rate(s.NetUp);
        st.HasBattery = s.HasBattery;
        st.IsCharging = s.Charging;
        st.BatteryPercent = s.BatteryPercent;
        st.BatteryText = s.BatteryPercent is { } b ? $"{b}%" : "";
        st.BatteryGlyph = !s.HasBattery ? "" : s.Charging ? Glyphs.BatteryCharging
            : s.BatteryPercent is { } p ? (p >= 95 ? Glyphs.Battery : ((char)(0xE850 + p / 10)).ToString()) : Glyphs.Battery;
        if (!_ctx.Settings.ReadOnly) FeedBattery(new BatteryReading(s.HasBattery, s.BatteryPercent, s.External, s.Charging));
    }

    static string Rate(double? bps) => bps switch
    {
        null => L.T("stats.n-a"),
        >= 1024 * 1024 => $"{bps / 1048576.0:0.0} MB/s",
        _ => $"{bps / 1024.0:0} KB/s",
    };
}
