using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using QNotch.Core;
using QNotch.Interop;

namespace QNotch.Shell;

/// <summary>
/// General, Hide from screen sharing (spec/screen-capture.md): leaves the notch's windows out of screen capture with
/// <c>WDA_EXCLUDEFROMCAPTURE</c>. The covered windows are the ones marked with <see cref="Cover"/> (the pill and panel, All displays
/// satellites, the colour picker's magnifier) and every pop-up opened from them (menus, tooltips, drop-downs). The Settings window, the tour and dialogs are never marked, so they stay capturable.
/// While the setting is on, an EVENT_OBJECT_SHOW hook limited to this process sets the flag on covered windows as they appear; it is
/// removed while the setting is off, so the setting costs nothing then.
/// <para>Liquid glass (spec/themes.md) needs the same for as long as it captures the display, whatever the setting says: <see cref="Require"/>.</para>
/// </summary>
internal static unsafe partial class CaptureExclusion
{
    const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11, EVENT_OBJECT_SHOW = 0x8002;

    static readonly DependencyProperty CoveredProperty =
        DependencyProperty.RegisterAttached("Covered", typeof(bool), typeof(CaptureExclusion), new PropertyMetadata(false));

    static bool _on, _setting, _required;
    static nint _hook;
    /// <summary>Native windows of the notch that WPF does not know: the liquid glass's own.</summary>
    static readonly HashSet<nint> Natives = [];
    /// <summary>The covered windows, until they close. One that has a handle but was never shown has no root yet, so <see cref="Covers"/> cannot tell.</summary>
    static readonly HashSet<Window> Windows = [];

    /// <summary>Marks a window as part of the notch. Call before it is shown: the flag is set as soon as its handle exists, so its first frame
    /// is already left out (the show hook alone would act a frame later).</summary>
    public static void Cover(Window w)
    {
        w.SetValue(CoveredProperty, true);
        if (Windows.Add(w)) w.Closed += (_, _) => Windows.Remove(w);
        if (new WindowInteropHelper(w).Handle is var h and not 0) { if (_on) Apply(h, true); }
        else w.SourceInitialized += (_, _) => { if (_on) Apply(new WindowInteropHelper(w).Handle, true); };
    }

    /// <summary>A native window that is part of the notch, until <see cref="Unfollow"/>. Call before it is shown.</summary>
    internal static void Follow(nint hwnd) { if (Natives.Add(hwnd) && _on) Apply(hwnd, true); }
    internal static void Unfollow(nint hwnd) => Natives.Remove(hwnd);

    /// <summary>The notch's windows are left out of screen capture now, by the setting or for liquid glass.</summary>
    internal static bool IsOn => _on;

    /// <summary>Turns the setting on or off for every covered window now and for the ones that open later.</summary>
    public static void Set(bool on) { _setting = on; Update(); }

    /// <summary>Liquid glass captures the display, so the notch has to stay out of the picture; afterwards the setting decides again.</summary>
    internal static void Require(bool on) { _required = on; Update(); }

    static void Update()
    {
        var on = _setting || _required;
        if (on == _on) return;
        _on = on;
        if (on && _hook == 0)
        {
            _hook = Native.SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, 0, &OnShow, (uint)Environment.ProcessId, 0, Native.WINEVENT_OUTOFCONTEXT);
            if (_hook == 0) Log.Warn("Hide from screen sharing: the show hook failed, so menus and tooltips opened from now on stay capturable");
        }
        else if (!on && _hook != 0) { Native.UnhookWinEvent(_hook); _hook = 0; }
        foreach (var w in Windows)
            if (new WindowInteropHelper(w).Handle is var h and not 0) Apply(h, on);
        foreach (var source in PresentationSource.CurrentSources.OfType<HwndSource>().ToList())
            if (source.Handle != 0 && source.RootVisual is not Window && Covers(source.Handle)) Apply(source.Handle, on);
        foreach (var hwnd in Natives) Apply(hwnd, on);
        Log.Info($"Hide from screen sharing {(on ? "on" : "off")}");
    }

    /// <summary>The window is excluded from capture right now (smoke check).</summary>
    public static bool IsExcluded(nint hwnd) => GetWindowDisplayAffinity(hwnd, out var a) && a == WDA_EXCLUDEFROMCAPTURE;

    /// <summary>
    /// A covered window, or a pop-up opened from one. WPF gives pop-up windows no Win32 owner, so a pop-up is followed through WPF: its
    /// root holds the Popup's child, whose logical parent is the Popup; the element it opened from is the menu's or tooltip's placement
    /// target, else the Popup's own target or the Popup itself (a drop-down sits in its control's template). A submenu leads to its menu's
    /// pop-up, and on to the window.
    /// </summary>
    internal static bool Covers(nint hwnd, int depth = 0)
    {
        if (depth > 8 || HwndSource.FromHwnd(hwnd)?.RootVisual is not { } root) return false;
        if (root is Window w) return (bool)w.GetValue(CoveredProperty);
        return OpenedFrom(root) is { } from && PresentationSource.FromVisual(from) is HwndSource s && s.Handle != hwnd && Covers(s.Handle, depth + 1);
    }

    static Visual? OpenedFrom(Visual popupRoot)
    {
        var level = new List<DependencyObject> { popupRoot };
        for (var d = 0; d < 6 && level.Count > 0; d++)
        {
            var next = new List<DependencyObject>();
            foreach (var e in level)
            {
                if (LogicalTreeHelper.GetParent(e) is Popup p)
                    return (e as ContextMenu)?.PlacementTarget ?? (e as ToolTip)?.PlacementTarget ?? p.PlacementTarget ?? p;
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(e); i++) next.Add(VisualTreeHelper.GetChild(e, i));
            }
            level = next;
        }
        return null;
    }

    static void Apply(nint hwnd, bool on)
    {
        if (!SetWindowDisplayAffinity(hwnd, on ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE))
            Log.Warn($"SetWindowDisplayAffinity failed ({Marshal.GetLastPInvokeError()})");
    }

    /// <summary>Runs on the UI thread, which installed the hook. Only whole top-level windows of this process count.</summary>
    [UnmanagedCallersOnly]
    static void OnShow(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try { if (_on && idObject == 0 && idChild == 0 && hwnd != 0 && Covers(hwnd) && !IsExcluded(hwnd)) Apply(hwnd, true); }
        catch { /* never throw into native code */ }
    }

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
}
