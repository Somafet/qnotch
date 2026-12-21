using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Stats;

/// <summary>Clock text, posted on minute boundaries only.</summary>
internal sealed record ClockTick(string Text);

/// <summary>
/// Samples system stats on its own thread (1 s at Cadence.Fast, 5 s at Cadence.Slow) and posts results through the EventBus.
/// The state is updated with set-if-changed properties, so unchanged text never invalidates a visual.
/// </summary>
public sealed partial class StatsModule : INotchModule, ICadenceAware
{
    ModuleContext _ctx = null!;
    SystemSampler? _sampler;
    GpuSampler? _gpu;
    GpuTemp? _gpuTemp;
    StatsThread _thread = null!;
    int _sampleJob, _clockJob;
    volatile int _intervalMs = 5000;
    volatile bool _fast;
    /// <summary>How many pill and game bar views show the GPU: the sampler then queries it at the slow cadence. Written on the UI thread, read on the stats thread.</summary>
    volatile int _gpuPills, _gpuBars;
    readonly StatsState _st = new();
    /// <summary>The card's copy of <see cref="_st"/>, kept current only while the panel is open. WPF keeps laying out a card that was
    /// shown once even inside the collapsed panel, so updating it on every collapsed sample cost more than the pill itself.</summary>
    readonly StatsState _card = new();

    public void Initialize(ModuleContext ctx)
    {
        _ctx = ctx;
        ctx.Cards.Register(new CardDescriptor("stats", L.T("stats.system"), 10, () => new StatsCard { DataContext = _card }));
        ctx.Segments.Register(new SegmentDescriptor("stats.pill", SegmentSlot.PillRight, 10, () => StatsSegments.Pill(_st, on => _gpuPills += on ? 1 : -1)));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.cpu", SegmentSlot.GameBar, 20, () => StatsSegments.GameCpu(_st), "CPU"));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.gpu", SegmentSlot.GameBar, 30, () => StatsSegments.GameGpu(_st, on => _gpuBars += on ? 1 : -1), "GPU", L.T("stats.usage-and-temperature-only-when-the")));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.ram", SegmentSlot.GameBar, 40, () => StatsSegments.GameRam(_st), L.T("stats.memory")));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.net", SegmentSlot.GameBar, 50, () => StatsSegments.GameNet(_st), L.T("stats.network")));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.battery", SegmentSlot.GameBar, 60, () => StatsSegments.GameBattery(_st), L.T("stats.battery"), L.T("stats.only-on-devices-with-a-battery")));
        ctx.Segments.Register(new SegmentDescriptor("stats.game.clock", SegmentSlot.GameBar, 70, () => StatsSegments.GameClock(_st), L.T("stats.clock")));
        ctx.Bus.Subscribe<StatsSample>(Apply);
        InitBatteryPeeks();
        ctx.Bus.Subscribe<ClockTick>(t => { _st.Clock = t.Text; _clock.Set(true, t.Text); });
        ctx.States.Register(_clock);
        ctx.States.Register(_batteryLow);
        ctx.States.Register(_cpuHigh);
        ctx.States.Register(Level);

        // The jobs are added before they are scheduled: a job must never see a null field.
        _thread = new StatsThread();
        _sampleJob = _thread.Add(SampleTick);
        _clockJob = _thread.Add(ClockTickCb);
        _thread.Change(_sampleJob, 300);
        _thread.Change(_clockJob, 0);

        // Run both at once on resume and on clock or time-zone changes.
        ctx.Shell.AddHwndHook(OnHwndMessage);
    }

    readonly PillState _clock = new(Shell.PillStates.ClockId, "stats.pill", ""), _batteryLow = new("battery-low", "stats.pill", "\uE851"), _cpuHigh = new("cpu-high", "stats.pill", "\uE950");
    internal PillState BatteryLow => _batteryLow;
    internal PillState CpuHigh => _cpuHigh;
    internal PillValue<PillLevel?> Level { get; } = new("level", "stats.pill", "");
    int _hot;

    /// <summary>What a style may show by itself. The limits are the contract's (spec/picture-themes.md, States): busy from two readings in a row, until it is clearly over.</summary>
    internal void SetStates(StatsSample s)
    {
        _batteryLow.Set(s is { HasBattery: true, Charging: false, BatteryPercent: <= 20 }, $"{s.BatteryPercent}%");
        _hot = s.Cpu >= 85 ? Math.Min(2, _hot + 1) : s.Cpu < 70 || _hot < 2 ? 0 : 2;
        _cpuHigh.Set(_hot == 2, $"CPU {s.Cpu}%");
        // A missing charge reading on a laptop is not a switch to memory.
        // Match the system card. A change of a few bytes must not repaint the whole surface.
        int? percent = !s.BatteryPresenceKnown ? null : s.HasBattery ? s.BatteryPercent : MemoryPercent(s);
        Level.SetValue(percent is { } p ? new PillLevel(Math.Clamp(p, 0, 100) / 100.0, Math.Clamp(1 + s.Cpu / 25, 1, 4)) : null);
    }

    static int? MemoryPercent(StatsSample s) => s.RamTotal > 0 ? (int)(s.RamUsed * 100 / s.RamTotal) : null;

    const int WM_TIMECHANGE = 0x1E, WM_POWERBROADCAST = 0x218, PBT_APMRESUMEAUTOMATIC = 0x12, PBT_APMPOWERSTATUSCHANGE = 0x0A;

    nint OnHwndMessage(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        // A cable change samples at once, so its peek does not wait for the next sample. After waking, the next reading is a new starting point.
        if (msg == WM_POWERBROADCAST && (int)w == PBT_APMPOWERSTATUSCHANGE) _thread.Change(_sampleJob, 0);
        if (msg == WM_POWERBROADCAST && (int)w == PBT_APMRESUMEAUTOMATIC) _resumedAt = Environment.TickCount64;
        if (msg == WM_TIMECHANGE || (msg == WM_POWERBROADCAST && (int)w == PBT_APMRESUMEAUTOMATIC))
        {
            _thread.Change(_clockJob, 0);
            _thread.Change(_sampleJob, 0);
        }
        return 0;
    }

    public void SetCadence(Cadence cadence)
    {
        _fast = cadence == Cadence.Fast;
        _intervalMs = _fast ? 1000 : 5000;
        if (!_fast) return;
        _card.CopyFrom(_st); // the latest sample at once, then a fresh one
        _thread?.Change(_sampleJob, 0); // refresh immediately when the panel opens
    }

    // ---------- stats thread ----------

    /// <summary>Immediate samples (power events, the panel opening) asked for while one runs follow it at once: none is lost.</summary>
    void SampleTick()
    {
        try
        {
            _sampler ??= new SystemSampler();
            _gpu ??= new GpuSampler();
            // The GPU engine query is the expensive part (half a millisecond on some drivers): only while the panel is open or a GPU segment shows.
            int? gpu = _gpu.Available && (_fast || _gpuPills > 0 || _gpuBars > 0) ? _gpu.Sample() : null;
            int? temp = _gpuBars > 0 ? (_gpuTemp ??= new GpuTemp()).Sample() : null;
            _ctx.Bus.Post(_sampler.Sample(gpu, _fast) with { GpuAvailable = _gpu.Available, GpuTemp = temp });
        }
        catch (Exception ex) { Log.Warn("Stats sample failed", ex); }
        finally { _thread.Next(_sampleJob, _intervalMs); }
    }

    void ClockTickCb()
    {
        try
        {
            var now = DateTime.Now;
            _ctx.Bus.Post(new ClockTick(now.ToString("HH:mm")));
            _thread.Next(_clockJob, 60_000 - (now.Second * 1000 + now.Millisecond) + 30);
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
        st.RamPercent = MemoryPercent(s) ?? 0;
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
        SetStates(s);
        if (_fast) _card.CopyFrom(st);
        if (_ctx.Settings.ReadOnly) return;
        var reading = new BatteryReading(s.HasBattery, s.BatteryPercent, s.External, s.Charging);
        FeedBattery(reading);
        FeedCharger(reading);
    }

    static string Rate(double? bps) => bps switch
    {
        null => L.T("stats.n-a"),
        >= 1024 * 1024 => $"{bps / 1048576.0:0.0} MB/s",
        _ => $"{bps / 1024.0:0} KB/s",
    };
}
