using System.Windows;
using QNotch.Interop;

namespace QNotch.Shell.Diagnostics;

internal sealed partial class SmokeTest
{
    /// <summary>Shrink to a thin line (spec/notch-position.md): every collapsed pill is the tucked line at its own spot, a peek shows at full
    /// height, the panel opens from the line and closes back into it, and turning it off brings the pill back.</summary>
    async Task<string?> ThinLineCheck()
    {
        var all = Monitors.List().Count > 1;
        bool At(double height) => Math.Abs(W.Surface.ActualHeight - height) < 0.5 && S.Displays.Shown.All(s => Math.Abs(s.Surface.ActualHeight - height) < 0.5);
        string Heights() => $"pill {W.Surface.ActualHeight:0.#}, satellites [{string.Join(", ", S.Displays.Shown.Select(s => $"{s.Surface.ActualHeight:0.#}"))}]";
        double Middle() => W.Surface.PointToScreen(new Point(W.Surface.ActualWidth / 2, 0)).X;
        try
        {
            if (all) { _h.Settings.AllDisplays = true; await Task.Delay(500); }
            var spot = Middle();
            _h.Settings.ThinLine = true;
            if (!await Until(() => At(NotchWindow.TuckH), 1500)) return $"turned on, the pill is not a thin line: {Heights()}";
            if (Math.Abs(Middle() - spot) > 2) return "the line is not at the pill's spot";
            if (!await Until(() => W.Glance is { Opacity: 0, IsHitTestVisible: false }, 500)) return "the glance strip still shows or takes clicks";
            using (S.Peek("\uE756", "Smoke peek", "AccentBrush"))
                if (!await Until(() => At(NotchWindow.PillH), 1500)) return $"a peek did not show at full height: {Heights()}";
            if (!await Until(() => At(NotchWindow.TuckH), 1500)) return $"the pill did not tuck again after a peek: {Heights()}";

            S.Hover(true);
            await Task.Delay(ShellController.TuckedHoverMs / 2);
            var early = S.Mode == ShellMode.Expanded;
            var opened = await Until(() => S.Mode == ShellMode.Expanded && !W.IsAnimating, 2000);
            S.Hover(false);
            if (early) return "passing over the line opened the panel";
            if (!opened) return "resting on the line did not open the panel";
            S.ClosePanel();
            if (!await Until(() => S.Mode == ShellMode.Collapsed && !W.IsAnimating && At(NotchWindow.TuckH), 1500)) return $"the panel did not close back into the line: {Heights()}";
            if (S.Displays.Shown.FirstOrDefault() is { } satellite)
            {
                S.SatelliteClick(satellite);
                if (!await Until(() => S.Mode == ShellMode.Expanded && !S.Displays.Moving && !W.IsAnimating, 2000)) return "pressing a satellite's line did not open the panel";
                S.ClosePanel();
                if (!await Until(() => S.Mode == ShellMode.Collapsed && !W.IsAnimating && At(NotchWindow.TuckH), 1500)) return $"after a move between displays a pill is not the line: {Heights()}";
            }
            S.GameMode.Override = QNotch.Shell.GameMode.GameModeOverride.ForceOn;
            await Task.Delay(400);
            S.GameMode.Override = QNotch.Shell.GameMode.GameModeOverride.ForceOff;
            if (!await Until(() => S.Mode == ShellMode.Collapsed && At(NotchWindow.TuckH), 1500)) return $"after the game bar the pill is not the line: {Heights()}";

            _h.Settings.ThinLine = false;
            if (!await Until(() => At(NotchWindow.PillH), 1500)) return $"turned off, the pill did not come back: {Heights()}";
            Log($"thin line on and off; {S.Displays.Shown.Count()} satellites");
            return null;
        }
        finally { _h.Settings.ThinLine = false; _h.Settings.AllDisplays = false; }
    }
}
