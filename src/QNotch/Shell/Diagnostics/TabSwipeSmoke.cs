using System.Windows;
using System.Windows.Controls;
using Calc.Windows;
using QNotch.Calculator;
using QNotch.Interop;

namespace QNotch.Shell.Diagnostics;

internal sealed partial class SmokeTest
{
    /// <summary>Wheel messages over the open panel (spec/panel-tabs.md): one tab per sideways gesture, nothing past the ends, none for a
    /// vertical gesture, in edit mode or with a button held, no keyboard for a hovered panel, and an overflowing sheet strip scrolls instead.</summary>
    async Task<string?> TabSwipeCheck()
    {
        var shown = W.TabStrip.Children.OfType<FrameworkElement>().Where(t => t.Visibility == Visibility.Visible).Select(t => (string)t.Tag).ToList();
        Log($"tabs: {string.Join(", ", shown)}");
        if (shown.Count < 3) return $"skip: {shown.Count} tabs show, the check needs three";
        // What the gestures let through to WPF, and so to the content. It stops here: the check must not scroll or set anything.
        var wheel = 0;
        nint Content(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
        {
            if (msg == TabSwipe.WM_MOUSEWHEEL) { wheel += (short)((long)wParam >> 16); handled = true; }
            return 0;
        }
        async Task<string?> Gesture(string what, (int Sideways, int Vertical)[] frames, string tab, int vertical = 0, int buttons = 0)
        {
            var from = S.ActiveTab;
            wheel = 0;
            await SwipeInput.Send(W, W.TabHost, frames, buttons);
            Log($"{what}: {from} to {S.ActiveTab}; {wheel} vertical wheel units reached the content");
            if (S.ActiveTab != tab) return $"{what} went from {from} to {S.ActiveTab}, not {tab}";
            return wheel == vertical ? null : $"{what}: {wheel} vertical wheel units reached the content, not {vertical}";
        }
        static (int, int)[] Frames(int count, int sideways, int vertical) => Enumerable.Repeat((sideways, vertical), count).ToArray();

        // Hooks run newest first: the swipe's, then this one, then WPF's own.
        W.Source.RemoveHook(S.Swipe.Hook);
        W.Source.AddHook(Content);
        W.Source.AddHook(S.Swipe.Hook);
        try
        {
            S.SelectTab(shown[0]);
            S.Hover(true); // the hover path, so the panel has no keyboard
            if (!await Until(() => S.Mode == ShellMode.Expanded, _h.Settings.HoverDwellMs + 1500)) return "the hover dwell did not open the panel";
            _h.Settings.Pinned = true; // the real pointer is elsewhere and must not close it meanwhile
            await Task.Delay(300);

            var problem = await Gesture("a swipe toward the right end", SwipeInput.Swipe(1), shown[1])
                ?? await Gesture("a swipe back", SwipeInput.Swipe(-1), shown[0])
                ?? await Gesture("a swipe past the first tab", SwipeInput.Swipe(-1), shown[0])
                ?? await Gesture("one gesture with eight thresholds of travel", Frames(8, SwipeGesture.Threshold, 10), shown[1])
                ?? await Gesture("one click of a tilt wheel", Frames(1, SwipeGesture.Threshold, 0), shown[2])
                ?? await Gesture("a fast swipe with the drift reported first", Frames(3, -100, 40), shown[1])
                ?? await Gesture("a swipe back to the right", SwipeInput.Swipe(1), shown[2])
                ?? await Gesture("a mostly vertical gesture", Frames(6, 25, 40), shown[2], vertical: 240)
                ?? await Gesture("a vertical nudge", Frames(1, 0, 5), shown[2], vertical: 5)
                ?? await Gesture("a swipe with a mouse button held", SwipeInput.Swipe(-1), shown[2], buttons: 1);
            if (problem is not null) return problem;

            S.SelectTab("home");
            S.IsEditMode = true;
            if (await Gesture("a swipe in edit mode", SwipeInput.Swipe(1), "home") is { } edit) return edit;
            if (!S.IsEditMode) return "edit mode did not stay on";
            S.IsEditMode = false;

            // Through the whole strip. In a normal run a click on Terminal or Calculator takes the keyboard; a swipe onto them must not.
            S.SelectTab(shown[0]);
            S.TabsTakeKeyboard = true;
            var ours = Ours(Native.GetForegroundWindow());
            foreach (var id in shown.Skip(1))
            {
                if (await Gesture($"a swipe onto {id}", SwipeInput.Swipe(1), id) is { } wrong) return wrong;
                if (W.HasKeyboard || (!ours && Ours(Native.GetForegroundWindow()))) return $"a swipe onto {id} gave a hovered panel the keyboard";
            }
            S.TabsTakeKeyboard = false;
            if (await Gesture("a swipe past the last tab", SwipeInput.Swipe(1), shown[^1]) is { } last) return last;
            return await SheetStrip();
        }
        finally
        {
            S.TabsTakeKeyboard = false;
            W.Source.RemoveHook(Content);
            S.Hover(false);
        }
    }

    async Task<string?> SheetStrip()
    {
        if (!S.IsTabVisible("calculator")) { Log("no Calculator tab: the sheet strip part did not run"); return null; }
        S.SelectTab("calculator");
        await Task.Delay(100);
        if (Strip(W.TabHost) is not { } strip) return "the Calculator has no sheet tab strip";
        var (sheets, active, _) = strip.Showing;
        try
        {
            if (strip.OverflowsSideways) return $"{sheets.Count} sheets do not fit the strip";
            strip.Show(Enumerable.Range(1, 20).Select(n => new SheetTab(Guid.NewGuid(), $"Sheet {n}")).ToList(), active);
            if (!strip.OverflowsSideways) return "20 sheets fit the strip";
            await SwipeInput.Send(W, strip, SwipeInput.Swipe(1));
            var right = strip.Showing.Offset;
            await SwipeInput.Send(W, strip, Enumerable.Repeat((SwipeGesture.Threshold * 4, 0), 12).ToArray()); // far past the last sheet
            var end = strip.Showing.Offset;
            await SwipeInput.Send(W, strip, SwipeInput.Swipe(-1));
            var left = strip.Showing.Offset;
            Log($"20 sheets: offset {right:0.#} after a swipe, {end:0.#} at the right end, {left:0.#} after a swipe back; tab {S.ActiveTab}");
            if (S.ActiveTab != "calculator") return $"a swipe over the overflowing sheet strip went to {S.ActiveTab}";
            return right > 0 && end > right && left < end ? null : "a swipe over the overflowing sheet strip did not scroll it";
        }
        finally { strip.Show(sheets, active); }
    }

    static SheetTabStrip? Strip(DependencyObject root)
    {
        if (root is SheetTabStrip strip) return strip;
        for (int i = 0, n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i < n; i++)
            if (Strip(System.Windows.Media.VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }
}
