using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace QNotch.Theme;

/// <summary>
/// When continuous decoration rests although movement is allowed (spec/picture-themes.md, Cost): Windows' energy saver is on, the display is
/// off, or the session is locked. Watching starts with the first subscriber, so nothing is registered while no style moves by itself.
/// <see cref="Changed"/> is raised on the UI thread.
/// </summary>
internal static partial class Stillness
{
    /// <summary>Checks set this in place of what Windows says.</summary>
    internal static bool? Override;

    static bool _watching, _saver, _displayOff, _locked;
    static HwndSource? _window;
    static Action? _changed;

    /// <summary>Decoration rests now.</summary>
    public static bool Now => Override ?? (_saver || _displayOff || _locked);

    public static event Action Changed
    {
        add { Watch(); _changed += value; }
        remove => _changed -= value;
    }

    /// <summary>For checks: tells the subscribers as if Windows had changed something.</summary>
    internal static void Raise() => _changed?.Invoke();

    static void Watch()
    {
        if (_watching || Application.Current?.Dispatcher is not { } ui) return;
        _watching = true;
        try
        {
            _saver = Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On;
            Windows.System.Power.PowerManager.EnergySaverStatusChanged += (_, _) => ui.BeginInvoke(() =>
            {
                try { Set(ref _saver, Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On); }
                catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
            });
        }
        // Without the power manager (older builds, some servers) there is no energy saver to follow.
        catch (Exception ex) when (ex is COMException or InvalidOperationException or TypeLoadException) { }

        SystemEvents.SessionSwitch += (_, e) => ui.BeginInvoke(() =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock) Set(ref _locked, e.Reason == SessionSwitchReason.SessionLock);
        });

        // The display's state comes as a power setting to a window: a message-only one of our own.
        _window = new HwndSource(new HwndSourceParameters("QNotch.Stillness") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _window.AddHook(Hook);
        var display = ConsoleDisplayState;
        RegisterPowerSettingNotification(_window.Handle, ref display, 0);
    }

    static void Set(ref bool field, bool value)
    {
        if (field == value) return;
        var was = Now;
        field = value;
        if (Now != was) _changed?.Invoke();
    }

    const int WM_POWERBROADCAST = 0x218, PBT_POWERSETTINGCHANGE = 0x8013;
    static Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_POWERBROADCAST || wParam != PBT_POWERSETTINGCHANGE || lParam == IntPtr.Zero) return IntPtr.Zero;
        // POWERBROADCAST_SETTING: the setting's GUID, the data's length, then the data: 0 off, 1 on, 2 dimmed.
        if (Marshal.PtrToStructure<Guid>(lParam) == ConsoleDisplayState && Marshal.ReadInt32(lParam, 16) >= 4)
            Set(ref _displayOff, Marshal.ReadInt32(lParam, 20) == 0);
        return IntPtr.Zero;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
}
