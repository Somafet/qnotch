using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace QNotch.Shell.Diagnostics;

internal sealed partial class SmokeTest
{
    /// <summary>
    /// spec/screen-capture.md, Checks: with Hide from screen sharing on, the pill window, every satellite and a menu opened from the panel
    /// afterwards are excluded from capture and the Settings window is not; turned off, all of them are capturable again.
    /// </summary>
    async Task<string?> HideFromCapture()
    {
        var was = _h.Settings.HideFromCapture;
        ContextMenu? menu = null;
        try
        {
            _h.Settings.HideFromCapture = true;
            S.OpenPanel();
            await Task.Delay(300);
            var covered = new List<(string Name, nint Hwnd)> { ("pill", new WindowInteropHelper(W).Handle) };
            foreach (var s in Application.Current.Windows.OfType<Satellite>()) covered.Add(("satellite", new WindowInteropHelper(s).Handle));
            if (covered.FirstOrDefault(c => !CaptureExclusion.IsExcluded(c.Hwnd)) is { Name: { } missed }) return $"the {missed} window is not excluded from capture";

            // A pop-up opened after the setting: the show hook must reach it.
            menu = new ContextMenu { PlacementTarget = W.RootElement, Items = { new MenuItem { Header = "Probe" } } };
            menu.IsOpen = true;
            nint MenuHwnd() => (PresentationSource.FromVisual(menu) as HwndSource)?.Handle ?? 0;
            var excluded = await Until(() => MenuHwnd() != 0 && CaptureExclusion.IsExcluded(MenuHwnd()), 2000);
            if (!excluded)
                return MenuHwnd() == 0 ? "the probe menu did not open" : "a menu opened from the panel is not excluded from capture";
            Log($"covered: {covered.Count} window(s) and a menu excluded");

            S.OpenSettings("general");
            if (!await Until(() => SettingsWindow.Current is { IsVisible: true }, 3000)) return "Settings did not open";
            var settings = new WindowInteropHelper(SettingsWindow.Current!).Handle;
            if (CaptureExclusion.IsExcluded(settings)) return "the Settings window is excluded from capture";
            if (!await Until(() => SettingsWindow.Current is { } sw && Find(sw, "hide-from-capture") is not null, 3000)) return "Settings, General has no hide-from-capture switch";

            _h.Settings.HideFromCapture = false;
            if (covered.Append((Name: "menu", Hwnd: MenuHwnd())).FirstOrDefault(c => c.Hwnd != 0 && CaptureExclusion.IsExcluded(c.Hwnd)) is { Name: { } stuck })
                return $"turned off, the {stuck} window is still excluded from capture";
            return null;
        }
        finally
        {
            if (menu is not null) menu.IsOpen = false;
            SettingsWindow.Current?.Close();
            _h.Settings.HideFromCapture = was;
        }
    }
}
