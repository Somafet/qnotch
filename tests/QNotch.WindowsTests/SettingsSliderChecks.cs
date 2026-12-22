using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Shell;
using QNotch.Shell.GameMode;
using QNotch.Shell.Settings;

/// <summary>Sliders on the real settings pages: every step applies at once, a whole drag records one action (spec/analytics.md).</summary>
internal static class SettingsSliderChecks
{
    const int Steps = 8;

    /// <summary>Runs on the STA thread of an app with the theme loaded.</summary>
    public static void Run()
    {
        var store = new SettingsStore { ReadOnly = true };
        store.Save("gamemode", new GameModeSettings());
        store.Save("windows-presentation", new WindowsPresentationSettings());
        store.Save("hotkeys", new ShortcutSettings());
        var general = new GeneralSettings();
        var cards = new Registry<CardDescriptor>();
        var segments = new Registry<SegmentDescriptor>();
        var window = new NotchWindow { Offscreen = true };
        window.InitHandle();
        var shortcuts = new Shortcuts(new HotkeyService(window.Source), store);
        var shell = new ShellController(window, general, store, shortcuts, new ForegroundWatcher(), new CardLayout(cards, general), new(), new(), segments);

        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true,
            () => ("distinct", "install", "anonymous"), new HttpClient(), false);
        var previous = Analytics.Current;
        Analytics.Current = analytics;
        try
        {
            DeviceViewChecks.Run(shell);
            var page = GeneralSection.Create(general, store, [], () => { }, () => { }, _ => { });
            var delays = Sliders(page);
            Require(delays.Count == 2, $"General has {delays.Count} sliders: add the new one here and record it with TrackGesture");
            var applied = new List<string?>();
            general.PropertyChanged += (_, e) => applied.Add(e.PropertyName);
            Drag(delays[0], 1);
            Require(applied.Count(p => p == nameof(GeneralSettings.HoverDwellMs)) == Steps && general.HoverDwellMs == (int)delays[0].Value, "the hover delay did not follow the drag");
            Drag(delays[1], 1); // another setting right after it is its own action
            Require(applied.Count(p => p == nameof(GeneralSettings.LeaveDelayMs)) == Steps && general.LeaveDelayMs == (int)delays[1].Value, "the close delay did not follow the drag");

            page = GameModeSection.Create(shell.GameMode, shortcuts, segments);
            var bar = Sliders(page);
            var settings = shell.GameMode.Settings;
            Require(bar.Count == 4, $"Game mode has {bar.Count} sliders: add the new one here and record it with TrackGesture");
            var saves = 0;
            store.Saved += (id, _) => { if (id == "gamemode") saves++; };
            Drag(bar[0], 1);
            Drag(bar[1], 1);
            Drag(bar[2], 1);
            Drag(bar[3], 0); // both offsets are game_position, so moving one right after the other is one gesture
            Require(saves == Steps * 4, $"{saves} of {Steps * 4} slider steps were applied");
            Require(Math.Abs(settings.Opacity - bar[0].Value / 100) < 1e-9 && settings.Height == bar[1].Value && settings.OffsetX == bar[2].Value && settings.OffsetY == bar[3].Value, "the game bar did not follow the drag");

            // A preset is a click of its own, also right after a drag, and the slider it moves records nothing more.
            var before = analytics.Buffered;
            Logical(page).OfType<Button>().Single(b => Equals(b.Content, L.T("settings.gamemode.right"))).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Require(analytics.Buffered == before + 1 && settings.OffsetX == 10000 && bar[2].Value == bar[2].Maximum, "a position preset did not record once");
        }
        finally
        {
            Analytics.Current = previous;
            window.Close();
        }

        void Drag(Slider slider, int records)
        {
            var before = analytics.Buffered;
            var step = slider.Value + Steps * slider.SmallChange <= slider.Maximum ? slider.SmallChange : -slider.SmallChange;
            for (var i = 0; i < Steps; i++) slider.Value += step;
            Require(analytics.Buffered - before == records, $"a drag of {Steps} steps recorded {analytics.Buffered - before} actions, expected {records}");
        }
    }

    static List<Slider> Sliders(FrameworkElement page) => Logical(page).OfType<Slider>().ToList();

    static IEnumerable<object> Logical(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            yield return child;
            if (child is DependencyObject d)
                foreach (var nested in Logical(d)) yield return nested;
        }
    }

    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
