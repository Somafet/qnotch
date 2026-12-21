using System.Diagnostics;
using System.Runtime.InteropServices;

namespace QNotch.Modules.Stats;

/// <summary>One immutable sample, posted from the stats thread. Null means "unavailable" (never a fake zero).</summary>
public sealed record StatsSample(int Cpu, int? Gpu, long RamUsed, long RamTotal, double? NetDown, double? NetUp,
    bool HasBattery, int? BatteryPercent, bool Charging)
{
    /// <summary>False once the GPU counter sampler gave up for good.</summary>
    public bool GpuAvailable { get; init; } = true;
    /// <summary>Degrees Celsius; sampled only while the game bar shows the GPU segment.</summary>
    public int? GpuTemp { get; init; }
    /// <summary>On external power (ACLineStatus); null when Windows does not know. The battery peeks use it (spec/battery-peeks.md).</summary>
    public bool? External { get; init; }
    /// <summary>False when the system could not tell us whether this machine has a battery.</summary>
    internal bool BatteryPresenceKnown { get; init; } = true;
}

/// <summary>Win32 sampling: GetSystemTimes, GlobalMemoryStatusEx, GetIfTable2 or GetIfEntry2, GetSystemPowerStatus. Stats thread only, never on the UI thread.</summary>
internal sealed unsafe class SystemSampler
{
    const int RowSize = 1352; // sizeof(MIB_IF_ROW2)
    // Slow samples between reads of the whole interface table: a minute, or ten when Windows reports interface changes.
    readonly int _fullEvery;
    ulong _idle, _kernel, _user, _rx, _tx;
    long _netStamp;
    int _lastCpu;
    bool _netOk;
    readonly List<ulong> _interfaces = [];
    int _sinceFull;
    /// <summary>An interface was added, removed or changed (NotifyIpInterfaceChange, any thread): read the whole table next time.</summary>
    static volatile bool _interfacesChanged;

    public SystemSampler()
    {
        StatsNative.GetSystemTimes(out _idle, out _kernel, out _user);
        _netOk = ReadNet(true, out _rx, out _tx);
        _netStamp = Stopwatch.GetTimestamp();
        _fullEvery = StatsNative.NotifyIpInterfaceChange(0, &OnInterfaceChange, 0, false, out _) == 0 ? 120 : 12; // AF_UNSPEC
    }

    [UnmanagedCallersOnly]
    static void OnInterfaceChange(nint context, nint row, int type) => _interfacesChanged = true;

    /// <param name="fast">The panel is open: every sample looks at all network interfaces.</param>
    public StatsSample Sample(int? gpu, bool fast)
    {
        // CPU: kernel time includes idle time.
        if (StatsNative.GetSystemTimes(out var i, out var k, out var u))
        {
            var total = (k - _kernel) + (u - _user);
            if (total > 0) _lastCpu = (int)Math.Clamp((total - (i - _idle)) * 100.0 / total, 0, 100);
            (_idle, _kernel, _user) = (i, k, u);
        }

        var mem = new MEMORYSTATUSEX { dwLength = (uint)sizeof(MEMORYSTATUSEX) };
        StatsNative.GlobalMemoryStatusEx(ref mem);

        double? down = null, up = null;
        var ok = ReadNet(fast, out var rx, out var tx);
        var now = Stopwatch.GetTimestamp();
        if (ok && _netOk)
        {
            var dt = (now - _netStamp) / (double)Stopwatch.Frequency;
            if (dt > 0.05)
            {
                down = rx >= _rx ? (rx - _rx) / dt : 0;
                up = tx >= _tx ? (tx - _tx) / dt : 0;
            }
        }
        (_rx, _tx, _netStamp, _netOk) = (rx, tx, now, ok);

        var hasBattery = false; int? pct = null; var charging = false; bool? external = null;
        var powerAvailable = StatsNative.GetSystemPowerStatus(out var ps);
        if (powerAvailable)
        {
            hasBattery = ps.BatteryFlag != 128 && ps.BatteryFlag != 255;
            if (hasBattery && ps.BatteryLifePercent <= 100) pct = ps.BatteryLifePercent;
            charging = hasBattery && (ps.BatteryFlag & 8) != 0;
            external = ps.ACLineStatus switch { 0 => false, 1 => true, _ => null };
        }
        return new StatsSample(_lastCpu, gpu, (long)(mem.ullTotalPhys - mem.ullAvailPhys), (long)mem.ullTotalPhys, down, up, hasBattery, pct, charging)
        {
            External = external,
            BatteryPresenceKnown = powerAvailable && ps.BatteryFlag != 255,
        };
    }

    /// <summary>
    /// Sums octet counters of up, hardware (physical) interfaces. Skips loopback, tunnels and virtual adapters. Reading the table of all
    /// interfaces takes over a millisecond, so at the slow cadence the interfaces found last time are read one by one; the table is
    /// read again when Windows reports an interface change, when one of them went away, and every <see cref="_fullEvery"/> reads.
    /// </summary>
    bool ReadNet(bool full, out ulong rx, out ulong tx)
    {
        if (!full && !_interfacesChanged && ++_sinceFull < _fullEvery && ReadKnown(out rx, out tx)) return true;
        _sinceFull = 0;
        _interfacesChanged = false;
        _interfaces.Clear();
        rx = tx = 0;
        if (StatsNative.GetIfTable2(out var table) != 0 || table == 0) return false;
        try
        {
            var n = *(uint*)table;
            var rows = (byte*)table + 8;
            for (uint i = 0; i < n; i++)
            {
                var r = rows + i * RowSize;
                if (!Counts(r)) continue;
                _interfaces.Add(*(ulong*)r);
                rx += *(ulong*)(r + 1208);
                tx += *(ulong*)(r + 1280);
            }
            return true;
        }
        finally { StatsNative.FreeMibTable(table); }
    }

    bool ReadKnown(out ulong rx, out ulong tx)
    {
        rx = tx = 0;
        var row = stackalloc byte[RowSize];
        foreach (var luid in _interfaces)
        {
            new Span<byte>(row, RowSize).Clear();
            *(ulong*)row = luid;
            if (StatsNative.GetIfEntry2(row) != 0 || !Counts(row)) return false;
            rx += *(ulong*)(row + 1208);
            tx += *(ulong*)(row + 1280);
        }
        return _interfaces.Count > 0;
    }

    /// <summary>An up, hardware interface that is not loopback.</summary>
    static bool Counts(byte* row) => (row[1152] & 1) != 0 && *(int*)(row + 1156) == 1 && *(uint*)(row + 1128) != 24;
}
