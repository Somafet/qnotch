using System.Runtime.InteropServices;
using System.Windows;

namespace QNotch.Shell.Diagnostics;

/// <summary>
/// Wheel input for the <c>tab-swipe</c> check and the debug channel's <c>swipe</c>: posted to QNotch's own window, so it takes the path real
/// input takes (the message queue, then the window's hooks). The pointer does not move and no other window gets anything.
/// </summary>
internal static partial class SwipeInput
{
    /// <summary>One gesture toward the next tab (1) or the previous one (-1): what a touchpad sends, with a little vertical drift.</summary>
    public static (int Sideways, int Vertical)[] Swipe(int step) => Enumerable.Repeat((step * 40, 4), 6).ToArray();

    /// <summary>Posts one whole gesture over the middle of <paramref name="over"/> (each frame's vertical message first, as drift may come first),
    /// then waits until it is over. <paramref name="buttons"/>: the MK_ flags of the mouse buttons held.</summary>
    public static async Task Send(NotchWindow window, FrameworkElement over, (int Sideways, int Vertical)[] frames, int buttons = 0)
    {
        var at = over.PointToScreen(new Point(over.ActualWidth / 2, over.ActualHeight / 2));
        var lParam = (nint)(((long)(ushort)(short)at.Y << 16) | (ushort)(short)at.X);
        void Post(uint msg, int delta) { if (delta != 0) PostMessage(window.Hwnd, msg, (nint)(((long)(ushort)(short)delta << 16) | (uint)buttons), lParam); }
        foreach (var (sideways, vertical) in frames)
        {
            Post(TabSwipe.WM_MOUSEWHEEL, vertical);
            Post(TabSwipe.WM_MOUSEHWHEEL, sideways);
        }
        await window.Dispatcher.InvokeAsync(static () => { }, System.Windows.Threading.DispatcherPriority.Background); // all posted input handled
        await Task.Delay(SwipeGesture.GapMs + 50); // the next input starts a gesture of its own
    }

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);
}
