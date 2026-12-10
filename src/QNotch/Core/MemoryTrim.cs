using System.Runtime;
using System.Windows.Threading;
using QNotch.Interop;

namespace QNotch.Core;

/// <summary>
/// Overlay apps sit idle for hours. The working set is emptied once after startup and then after every long collapsed idle
/// (<see cref="IdleMs"/>, again each time it passes while the panel stays closed: background work such as reading agent sessions slowly
/// faults the GC heap's free space back in); emptying it after every close would make each hover-open fault ~80 MB back in during the
/// first frames. After a close only the GC heap is compacted. One-shot timer, re-armed only while the panel is closed: an open panel
/// (Keep panel open holds it for hours) would hitch at every trim.
/// </summary>
public static class MemoryTrim
{
    const int IdleMs = 10 * 60 * 1000;
    static DispatcherTimer? _timer;
    static bool _trimWorkingSet;
    static bool _initialTrimPending;
    static bool _panelOpen;

    /// <summary>Startup: compact and empty the working set once after <paramref name="delayMs"/>.</summary>
    public static void Schedule(int delayMs) { _initialTrimPending = true; Arm(delayMs, true); }

    /// <summary>After a big allocation: compact the heap soon, then empty the working set after a long idle with the panel closed.</summary>
    public static void AfterActivity(int delayMs = 3000) => Arm(delayMs, false);

    /// <summary>An early keyboard open can cancel startup trimming. Preserve that one initial trim until an idle close;
    /// later closes retain the existing heap-only policy. Opening again cancels this same one-shot timer.</summary>
    public static void AfterPanelClose(int delayMs = 3000) { _panelOpen = false; Arm(delayMs, _initialTrimPending); }

    /// <summary>The panel opened: drop any pending trim. None re-arms itself until the panel closes.</summary>
    public static void PanelOpened() { _panelOpen = true; _timer?.Stop(); }

    static void Arm(int delayMs, bool trimWorkingSet)
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle);
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                var ws = _trimWorkingSet;
                Compact();
                if (ws) { Native.SetProcessWorkingSetSize(-1, -1, -1); _initialTrimPending = false; }
                if (!_panelOpen) Arm(IdleMs, true);
            };
        }
        _timer.Stop();
        _trimWorkingSet = trimWorkingSet;
        _timer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _timer.Start();
    }

    static void Compact()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers(); // WPF bitmaps free their native pixel copies in finalizers
        GC.Collect(2, GCCollectionMode.Aggressive, true, true); // also decommits the freed regions
    }
}
