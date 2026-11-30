using System.Windows;

namespace QNotch.Shell.Diagnostics;

internal sealed partial class SmokeTest
{
    /// <summary>spec/all-displays.md: one surface at the top edge of every display, the panel moves to a satellite's display, off removes the satellites.</summary>
    async Task<string?> AllDisplaysCheck()
    {
        var monitors = Monitors.List();
        if (monitors.Count < 2) return "skip: one display";
        // Each display's surfaces: the notch window's when it is there, and the satellites that show.
        string? Surfaces()
        {
            foreach (var (m, i) in monitors.Select((m, i) => (m, i)))
            {
                var satellites = S.Displays.Shown.Where(s => s.Display.Device == m.Device).ToList();
                var main = W.MonitorHandle == m.Handle;
                if (satellites.Count + (main ? 1 : 0) != 1) return $"display {i + 1} has {satellites.Count} satellites{(main ? " and the pill" : "")}";
                var surface = main ? W.Surface : satellites[0].Surface;
                if (!main && System.Windows.Automation.AutomationProperties.GetAutomationId(surface) != $"pill-{i + 1}") return $"the satellite on display {i + 1} has another id";
                var top = surface.PointToScreen(new Point(0, 0));
                var right = surface.PointToScreen(new Point(surface.ActualWidth, 0));
                Log($"display {i + 1}: {(main ? "pill" : "satellite")} from {top.X:0} to {right.X:0} at {top.Y:0}");
                if (Math.Abs(top.Y - m.Bounds.Top) > 1 || top.X < m.Bounds.Left - 1 || right.X > m.Bounds.Right + 1) return $"the surface on display {i + 1} is not at its top edge";
            }
            return null;
        }
        try
        {
            _h.Settings.AllDisplays = true;
            await Task.Delay(500);
            if (Surfaces() is { } wrong) return wrong;
            var from = W.MonitorHandle;
            if (S.Displays.Shown.FirstOrDefault() is not { } satellite) return "no satellite shows";
            S.SatelliteClick(satellite);
            if (!await Until(() => S.Mode == ShellMode.Expanded && !S.Displays.Moving && !W.IsAnimating, 2000)) return "pressing a satellite did not open the panel";
            if (W.MonitorHandle != satellite.Display.Handle || W.IsCloaked) return "the panel did not move to the satellite's display";
            if (Surfaces() is { } after) return after;
            if (monitors.Find(m => m.Handle == from) is { } left && S.Displays.Shown.All(s => s.Display.Device != left.Device)) return "the old display lost its surface";
            S.ClosePanel();
            await Task.Delay(300);
            _h.Settings.AllDisplays = false;
            await Task.Delay(300);
            if (S.Displays.On || Application.Current.Windows.OfType<Satellite>().Any()) return "turning All displays off left satellites behind";
            return W.MonitorHandle == Monitors.Get(_h.Settings.MonitorIndex).Handle && !W.IsCloaked ? null : "the pill did not go back to the chosen display";
        }
        finally { _h.Settings.AllDisplays = false; }
    }
}
