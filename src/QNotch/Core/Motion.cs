using System.Windows.Media;

namespace QNotch.Core;

/// <summary>Motion rules (spec/ui-conventions.md, Motion). <see cref="Enabled"/>: movement allowed (user setting AND OS setting);
/// without it changes are short fades, never slides or scales. <see cref="Instant"/>: a keyboard shortcut is running, so what it
/// opens, closes or switches appears at once.</summary>
public static class Motion
{
    public static bool Enabled { get; private set; } = true;
    public static bool Instant { get; private set; }
    public static event Action? Changed;

    /// <summary>The fade length: <paramref name="ms"/> with motion, 120 ms with reduced motion.</summary>
    public static TimeSpan Fade(int ms) => TimeSpan.FromMilliseconds(Enabled ? ms : 120);

    /// <summary>Checks put Windows' own animation setting here. It is off on some computers, such as build servers.</summary>
    internal static bool? WindowsOverride;

    public static void Refresh(bool userReduce)
    {
        var e = !userReduce && (WindowsOverride ?? Interop.Native.ClientAreaAnimation);
        if (e == Enabled) return;
        Enabled = e;
        // Styles.xaml: pressed buttons shrink to 0.97 only while movement is allowed.
        if (System.Windows.Application.Current is { } app) app.Resources["PressScale"] = e ? Pressed : Transform.Identity;
        Changed?.Invoke();
    }

    /// <summary>Runs a keyboard-triggered action with every shell transition it causes cut.</summary>
    public static void FromKeyboard(Action action)
    {
        var was = Instant;
        Instant = true;
        try { action(); }
        finally { Instant = was; }
    }

    static readonly Transform Pressed = Frozen(new ScaleTransform(0.97, 0.97));
    static Transform Frozen(Transform t) { t.Freeze(); return t; }
}
