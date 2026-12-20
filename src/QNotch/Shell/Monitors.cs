using System.Runtime.InteropServices;
using QNotch.Interop;

namespace QNotch.Shell;

/// <summary><c>Device</c> is the GDI device name: it outlives the handle when displays come and go.</summary>
public sealed record MonitorInfo(nint Handle, RECT Bounds, bool IsPrimary, double Scale, string Device = "")
{
    public string Label(int index) => IsPrimary
        ? Core.L.T("shell.display-x-primary", index + 1, Bounds.Width, Bounds.Height)
        : Core.L.T("shell.display-x", index + 1, Bounds.Width, Bounds.Height);
}

public static unsafe class Monitors
{
    /// <summary>All connected monitors, primary first. Bounds are full monitor rectangles (not work area) in physical pixels.</summary>
    public static List<MonitorInfo> List()
    {
        var list = new List<MonitorInfo>();
        var handle = GCHandle.Alloc(list);
        try { Native.EnumDisplayMonitors(0, 0, &Enum, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }
        return list.OrderByDescending(m => m.IsPrimary).ToList();
    }

    public static MonitorInfo Get(int index)
    {
        var all = List();
        return all.Count == 0 ? new MonitorInfo(0, default, true, 1) : all[index >= 0 && index < all.Count ? index : 0];
    }

    public static MonitorInfo? Find(string device) => List().Find(m => m.Device == device);

    /// <summary>Time between two refreshes of the display a window is on: 1/60 s when Windows does not say.</summary>
    public static TimeSpan RefreshOf(nint hwnd)
    {
        var mi = new MONITORINFOEX { Info = { cbSize = (uint)sizeof(MONITORINFOEX) } };
        var mode = stackalloc byte[DevMode];
        new Span<byte>(mode, DevMode).Clear();
        *(ushort*)(mode + DevModeSize) = DevMode;
        var known = Native.GetMonitorInfoEx(Native.MonitorFromWindow(hwnd, 2 /* nearest */), ref mi) && Native.EnumDisplaySettings(mi.szDevice, -1 /* current */, mode);
        return RefreshAt(known ? *(uint*)(mode + DevModeFrequency) : 0);
    }

    /// <summary>0 and 1 are Windows' words for "the display's default".</summary>
    internal static TimeSpan RefreshAt(uint hz) => TimeSpan.FromSeconds(1.0 / (hz is >= 20 and <= 1000 ? hz : 60));

    // DEVMODEW: its size, and where it has that size and dmDisplayFrequency.
    const int DevMode = 220, DevModeSize = 68, DevModeFrequency = 184;

    [UnmanagedCallersOnly]
    static int Enum(nint hMonitor, nint hdc, nint rect, nint data)
    {
        var list = (List<MonitorInfo>)GCHandle.FromIntPtr(data).Target!;
        var mi = new MONITORINFOEX { Info = { cbSize = (uint)sizeof(MONITORINFOEX) } };
        if (Native.GetMonitorInfoEx(hMonitor, ref mi))
        {
            Native.GetDpiForMonitor(hMonitor, 0, out var dpi, out _);
            list.Add(new MonitorInfo(hMonitor, mi.Info.rcMonitor, (mi.Info.dwFlags & 1) != 0, dpi == 0 ? 1 : dpi / 96.0, new string(mi.szDevice)));
        }
        return 1;
    }
}
