using System.Diagnostics;
using System.Runtime.InteropServices;

namespace QNotch.Modules.Stats;

/// <summary>
/// GPU utilization: the busiest 3D engine, as the "GPU Engine(*engtype_3D)" counters and Task Manager count it. Read from the graphics
/// kernel: each 3D engine's running time (D3DKMTQueryStatistics, one call per engine, no allocation), instead of the 55 KB the counters
/// spend walking every process's engines. A call still takes about half a millisecond on an NVIDIA driver. The running time is a count
/// that only its changes describe: an RTX 4070 Ti SUPER's 3D engine counts up from about -1200 s, so its sign never means "no reading".
/// The 3D engines come from the node metadata, read once per adapter (it costs milliseconds on some drivers). Engines that refuse the
/// query, such as the Basic Render Driver's, are left out. The adapters are listed again once a minute, so a GPU that appears later counts.
/// Falls back to the counters (PDH) when the kernel calls are unavailable. A sample without a reading is no failure: a driver update takes
/// the adapter away for a while, and the new one's engines need a first reading. Only errors, five in a row, make it give up.
/// </summary>
internal sealed unsafe partial class GpuSampler : IDisposable
{
    const int MaxAdapters = 16, AdapterInfoSize = 20; // D3DKMT_ADAPTERINFO: handle, LUID, sources, precise present flag
    // D3DKMT_QUERYSTATISTICS (x64): Type, AdapterLuid, hProcess, then the result union at 24 and the query union at 0x320.
    const int StatsSize = 0x328, ResultOffset = 24, QueryOffset = 0x320;
    const int QueryStatisticsAdapter = 0, QueryStatisticsNode = 5;
    // D3DKMT_NODEMETADATA: NodeOrdinalAndAdapterIndex, then DXGK_NODEMETADATA (EngineType, FriendlyName[32], Flags, two BOOLEANs), packed.
    const int KMTQAITYPE_NODEMETADATA = 25, NodeMetadataSize = 78, EngineType3D = 1;
    static readonly long RelistTicks = Stopwatch.Frequency * 60;

    [StructLayout(LayoutKind.Sequential)] struct EnumAdapters2 { public uint NumAdapters; public byte* Adapters; }
    [StructLayout(LayoutKind.Sequential)] struct QueryAdapterInfo { public uint Adapter; public int Type; public void* Data; public uint Size; }

    [LibraryImport("gdi32.dll")] private static partial int D3DKMTEnumAdapters2(ref EnumAdapters2 e);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryAdapterInfo(ref QueryAdapterInfo q);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTCloseAdapter(ref uint adapter);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryStatistics(byte* stats);

    (long Luid, uint Node)[] _nodes = [];
    /// <summary>Each adapter's 3D engines by LUID, so listing again only asks about adapters not seen before.</summary>
    readonly Dictionary<long, uint[]> _nodesOf = [];
    /// <summary>Each node's running time (100 ns) at <see cref="_stamp"/>, where <see cref="_read"/> is set: any value, negative included.</summary>
    long[] _running = [];
    bool[] _read = [];
    long _stamp, _listedAt;
    PdhGpu? _pdh;
    bool _dead;
    int _failures;

    public bool Available => !_dead;

    public GpuSampler()
    {
        try
        {
            List();
            var s = stackalloc byte[StatsSize];
            for (var i = 0; i < _nodes.Length; i++) _read[i] = RunningTime(s, _nodes[i], out _running[i]);
            _stamp = Stopwatch.GetTimestamp();
            if (Array.IndexOf(_read, true) >= 0) return;
        }
        catch { }
        // No 3D engine listed, or none answers: the counters.
        _pdh = new PdhGpu();
        _dead = _pdh.Dead;
    }

    public int? Sample()
    {
        if (_dead) return null;
        if (_pdh is { } pdh)
        {
            var v = pdh.Sample();
            _dead = pdh.Dead;
            return v;
        }
        try
        {
            var t = Stopwatch.GetTimestamp();
            if (t - _listedAt >= RelistTicks) List();
            var seconds = (t - _stamp) / (double)Stopwatch.Frequency;
            var best = -1.0;
            var s = stackalloc byte[StatsSize];
            for (var i = 0; i < _nodes.Length; i++)
            {
                if (!RunningTime(s, _nodes[i], out var r))
                {
                    // An engine that answered last time went away with its adapter (the replacement has another LUID): list again next
                    // time. Its last reading is too old to count from.
                    if (_read[i]) _listedAt = 0;
                    _read[i] = false;
                    continue;
                }
                if (_read[i] && Busy(_running[i], r, seconds) is { } busy) best = Math.Max(best, busy);
                (_running[i], _read[i]) = (r, true);
            }
            _stamp = t;
            if (best < 0) return null; // no engine answered, or this was the first reading of new ones: no value this time, and no failure
            _failures = 0;
            return (int)Math.Clamp(best, 0, 100);
        }
        catch { return Fail(); }
    }

    /// <summary>The percentage of <paramref name="seconds"/> an engine ran between two readings of its running time (100 ns), or null.
    /// Only the change counts, so a negative count works. A count that went back or ran more than twice the time between the readings
    /// was reset: no value from this pair.</summary>
    internal static double? Busy(long before, long after, double seconds)
    {
        if (seconds <= 0) return null;
        var share = unchecked(after - before) / (seconds * 1e7);
        return share is >= 0 and <= 2 ? Math.Min(share, 1) * 100 : null;
    }

    int? Fail()
    {
        if (++_failures >= 5) _dead = true;
        return null;
    }

    /// <summary>Lists every adapter's 3D engines that answer, keeping the last reading of the ones already known. An adapter with no
    /// answering 3D engine is asked again at the next listing (30 µs for the Basic Render Driver), in case its driver was still starting.</summary>
    void List()
    {
        _listedAt = Stopwatch.GetTimestamp();
        var buf = stackalloc byte[MaxAdapters * AdapterInfoSize];
        var e = new EnumAdapters2 { NumAdapters = MaxAdapters, Adapters = buf };
        if (D3DKMTEnumAdapters2(ref e) != 0) return;
        var nodes = new List<(long, uint)>();
        var s = stackalloc byte[StatsSize];
        var meta = stackalloc byte[NodeMetadataSize];
        for (var a = 0; a < e.NumAdapters; a++)
        {
            var handle = *(uint*)(buf + a * AdapterInfoSize);
            var luid = *(long*)(buf + a * AdapterInfoSize + 4);
            try
            {
                if (!_nodesOf.TryGetValue(luid, out var known))
                {
                    new Span<byte>(s, StatsSize).Clear();
                    *(int*)s = QueryStatisticsAdapter;
                    *(long*)(s + 4) = luid;
                    if (D3DKMTQueryStatistics(s) != 0) continue;
                    var count = *(uint*)(s + ResultOffset + 4); // D3DKMT_QUERYSTATISTICS_ADAPTER_INFORMATION: NbSegments, NodeCount
                    var found = new List<uint>();
                    for (uint n = 0; n < count && n < 256; n++)
                    {
                        new Span<byte>(meta, NodeMetadataSize).Clear();
                        *(uint*)meta = n; // node ordinal, physical adapter 0
                        var q = new QueryAdapterInfo { Adapter = handle, Type = KMTQAITYPE_NODEMETADATA, Data = meta, Size = NodeMetadataSize };
                        if (D3DKMTQueryAdapterInfo(ref q) == 0 && *(int*)(meta + 4) == EngineType3D && RunningTime(s, (luid, n), out _)) found.Add(n);
                    }
                    known = found.ToArray();
                    if (known.Length > 0) _nodesOf[luid] = known;
                }
                foreach (var n in known) nodes.Add((luid, n));
            }
            finally { D3DKMTCloseAdapter(ref handle); }
        }
        if (nodes.Count == 0) return; // keep what was listed before
        var running = new long[nodes.Count];
        var read = new bool[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var at = Array.IndexOf(_nodes, nodes[i]);
            if (at >= 0) (running[i], read[i]) = (_running[at], _read[at]);
        }
        (_nodes, _running, _read) = (nodes.ToArray(), running, read);
    }

    /// <summary>Reads the node's running time in 100 ns units (NodeInformation.GlobalInformation.RunningTime). False when the node
    /// does not answer.</summary>
    static bool RunningTime(byte* s, (long Luid, uint Node) node, out long time)
    {
        new Span<byte>(s, StatsSize).Clear();
        *(int*)s = QueryStatisticsNode;
        *(long*)(s + 4) = node.Luid;
        *(uint*)(s + QueryOffset) = node.Node;
        var answered = D3DKMTQueryStatistics(s) == 0;
        time = answered ? *(long*)(s + ResultOffset) : 0;
        return answered;
    }

    public void Dispose() => _pdh?.Dispose();

    /// <summary>The fallback: the "GPU Engine" performance counters through PDH, 3D engine utilization summed per engine over all processes.</summary>
    sealed class PdhGpu : IDisposable
    {
        const string Path = @"\GPU Engine(*engtype_3D)\Utilization Percentage";
        nint _query, _counter;
        bool _primed;
        int _failures;

        public bool Dead { get; private set; }

        public PdhGpu()
        {
            try
            {
                if (Pdh.PdhOpenQueryW(null, 0, out _query) != 0 || Pdh.PdhAddEnglishCounterW(_query, Path, 0, out _counter) != 0) Dead = true;
                else _primed = Pdh.PdhCollectQueryData(_query) == 0; // rate counters need two samples: take the first one now
            }
            catch { Dead = true; }
        }

        public int? Sample()
        {
            if (Dead) return null;
            try
            {
                if (Pdh.PdhCollectQueryData(_query) != 0) return Fail();
                if (!_primed) { _primed = true; return null; } // rate counters need two samples

                uint size = 0, count = 0;
                if (Pdh.PdhGetFormattedCounterArrayW(_counter, Pdh.PDH_FMT_DOUBLE | Pdh.PDH_FMT_NOCAP100, ref size, ref count, 0) != Pdh.PDH_MORE_DATA) return Fail();
                var buf = NativeMemory.Alloc(size);
                try
                {
                    if (Pdh.PdhGetFormattedCounterArrayW(_counter, Pdh.PDH_FMT_DOUBLE | Pdh.PDH_FMT_NOCAP100, ref size, ref count, (nint)buf) != 0) return Fail();
                    if (count == 0) return null;
                    var perEngine = new Dictionary<string, double>();
                    for (uint i = 0; i < count; i++)
                    {
                        var item = (byte*)buf + i * 24; // PDH_FMT_COUNTERVALUE_ITEM_W: name ptr, status, double
                        var status = *(uint*)(item + 8);
                        if (status > 1) continue;
                        var name = Marshal.PtrToStringUni(*(nint*)item) ?? "";
                        var at = name.IndexOf("_luid_", StringComparison.Ordinal);
                        var key = at >= 0 ? name[at..] : name;
                        perEngine[key] = perEngine.GetValueOrDefault(key) + *(double*)(item + 16);
                    }
                    _failures = 0;
                    return perEngine.Count == 0 ? null : (int)Math.Clamp(perEngine.Values.Max(), 0, 100);
                }
                finally { NativeMemory.Free(buf); }
            }
            catch { return Fail(); }
        }

        int? Fail()
        {
            if (++_failures >= 5) Dead = true;
            return null;
        }

        public void Dispose()
        {
            if (_query != 0) { Pdh.PdhCloseQuery(_query); _query = 0; }
        }
    }
}
