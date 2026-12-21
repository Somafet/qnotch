using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Stats;

/// <summary>
/// Battery peeks (spec/battery-peeks.md): plugging in, unplugging and a low battery, decided by <see cref="BatteryPeekRule"/> from the
/// readings the stats sampler already takes. No timer of its own. Snapshot and smoke runs feed a stand-in battery instead of the real one.
/// </summary>
public sealed partial class StatsModule : ISmokeChecks
{
    StatsSettings _set = new();
    readonly BatteryPeekRule _batteryRule = new();
    /// <summary>The same rule with its power peeks always on, for a picture theme's <c>charger-in</c> and <c>charger-out</c> (spec/picture-themes.md, Events).</summary>
    readonly BatteryPeekRule _chargerRule = new();
    /// <summary>The line of the last peek this module asked for (smoke check), whether or not the shell showed it.</summary>
    string? _lastPeek;
    IDisposable? _peek;
    /// <summary>When the computer last woke (<see cref="Environment.TickCount64"/>). Readings in the next <see cref="WakeMs"/> are starting points.</summary>
    long _resumedAt = long.MinValue / 2;
    const int WakeMs = 10_000;

    void InitBatteryPeeks()
    {
        _set = _ctx.Settings.Get<StatsSettings>("stats");
        var demo = _ctx.Settings.ReadOnly;
        // Without a battery the section would be empty, so it is not listed at all. The stand-in of a diagnostics run has one. An
        // unknown status (BatteryFlag 255, seen early at login) lists it: only "no system battery" hides it.
        if (demo || HasBattery())
            _ctx.SettingsSections.Register(new SettingsSectionDescriptor("stats", L.T("stats.module.title"), "", 52, () => Section(hasBattery: true)));
        if (demo)
            _ctx.Demos.Register(new DemoState("stats.peek-battery", "battery-peek", 60, () =>
            {
                var (glyph, text, brush) = BatteryPeekRule.Look(BatteryPeek.Charging, 80);
                var handle = _ctx.Shell.Peek(glyph, text, brush);
                return () => handle?.Dispose();
            }, View: "peek-battery"));
    }

    static bool HasBattery() => StatsNative.GetSystemPowerStatus(out var ps) && ps.BatteryFlag != 128;

    /// <summary>UI thread. With both switches off nothing is tracked, so turning one on starts from the next reading.</summary>
    void FeedBattery(BatteryReading r)
    {
        if (!_set.PowerPeek && !_set.LowBattery) { _batteryRule.Restart(); return; }
        // After waking, the OS can report the power source and the level late or out of order: each reading in the window is a starting
        // point, so a cable plugged in while asleep does not peek.
        if (Environment.TickCount64 - _resumedAt < WakeMs) _batteryRule.Restart();
        var peek = _batteryRule.Next(r, _set.PowerPeek, _set.LowBattery);
        // A pending plug-in samples again soon instead of at the next tick. Not in diagnostics, where no sampler feeds the rule.
        if (_batteryRule.Pending && !_ctx.Settings.ReadOnly) _thread.Change(_sampleJob, 1500);
        if (peek == BatteryPeek.None || r.Percent is not { } level) return;
        var (glyph, text, brush) = BatteryPeekRule.Look(peek, level);
        _lastPeek = text;
        _peek = _ctx.Shell.Peek(glyph, text, brush);
    }

    /// <summary>UI thread. The charger's moments come when the power peek would show, also while it is off, and only while a theme wants them.</summary>
    void FeedCharger(BatteryReading r)
    {
        if (!_ctx.Moments.Wants("charger-in") && !_ctx.Moments.Wants("charger-out")) { _chargerRule.Restart(); return; }
        if (Environment.TickCount64 - _resumedAt < WakeMs) _chargerRule.Restart();
        var change = _chargerRule.Next(r, powerPeek: true, lowBattery: false);
        if (_chargerRule.Pending && !_ctx.Settings.ReadOnly) _thread.Change(_sampleJob, 1500);
        if (change is BatteryPeek.Charging or BatteryPeek.PluggedIn) _ctx.Moments.Raise("charger-in");
        else if (change == BatteryPeek.OnBattery) _ctx.Moments.Raise("charger-out");
    }

    void SetSwitch(bool power, bool value)
    {
        if (power) _set.PowerPeek = value; else _set.LowBattery = value;
        _ctx.Settings.Save("stats", _set);
        if (value) _batteryRule.Restart();
    }

    FrameworkElement Section(bool hasBattery)
    {
        var page = UiKit.Page(L.T("stats.module.title"));
        var group = new StackPanel { Visibility = hasBattery ? Visibility.Visible : Visibility.Collapsed };
        AutomationProperties.SetAutomationId(group, "stats-battery");
        group.Children.Add(new TextBlock { Text = L.T("stats.battery"), Style = (Style)Application.Current.FindResource("Title"), Margin = new Thickness(0, 8, 0, 14) });
        FrameworkElement Switch(string id, string label, string hint, string target, bool power, bool value)
        {
            var toggle = UiKit.Toggle(value, v => { Analytics.Track("settings", "change", target: target, enabled: v); SetSwitch(power, v); });
            AutomationProperties.SetAutomationId(toggle, id);
            return UiKit.Row(label, hint, toggle);
        }
        group.Children.Add(Switch("stats-power-peek", L.T("stats.show-when-plugged-in-or-unplugged"), L.T("stats.show-when-plugged-in-or-unplugged.hint"), "stats_power_peek", true, _set.PowerPeek));
        group.Children.Add(Switch("stats-low-battery", L.T("stats.warn-when-the-battery-is-low"), L.T("stats.warn-when-the-battery-is-low.hint"), "stats_low_battery", false, _set.LowBattery));
        page.Children.Add(group);
        return page;
    }

    /// <summary>spec/battery-peeks.md, Checks: the stand-in battery through the module's own path, step by step.</summary>
    public IEnumerable<SmokeCheck> SmokeChecks(SmokeContext ctx)
    {
        yield return new("battery-peeks", () => Task.FromResult(BatteryCheck(ctx)));
    }

    string? BatteryCheck(SmokeContext ctx)
    {
            var saved = (_set.PowerPeek, _set.LowBattery);
            try
            {
                _set.PowerPeek = _set.LowBattery = true;
                _batteryRule.Restart();
                string? Step(int level, bool external, bool charging = false)
                {
                    _lastPeek = null;
                    FeedBattery(new BatteryReading(true, level, external, charging));
                    ctx.Log($"{level}% {(external ? charging ? "charging" : "plugged in" : "on battery")}: {_lastPeek ?? "no peek"}");
                    return _lastPeek;
                }
                string Line(string id, int level) => $"{L.T(id)} · {level}%";
                if (Step(80, false) is { } start) return $"the starting reading showed {start}";
                if (Step(80, true, charging: true) != Line("stats.charging", 80)) return "plugging in did not show Charging";
                if (Step(100, true) is { } full) return $"a full battery on external power showed {full}";
                if (Step(80, false) != Line("stats.on-battery", 80)) return "unplugging did not show On battery";
                if (Step(21, false) is { } at21) return $"21% showed {at21}";
                if (Step(20, false) != Line("stats.battery-low", 20)) return "20% did not warn";
                if (Step(15, false) is { } at15) return $"15% showed {at15}";
                if (Step(10, false) != Line("stats.battery-low", 10)) return "10% did not warn";

                _set.PowerPeek = false;
                if (Step(10, true, charging: true) is { } off) return $"with the power peek off, plugging in showed {off}";
                _set.PowerPeek = true;
                _set.LowBattery = false;
                Step(50, false);
                if (Step(20, false) is { } low) return $"with the warning off, 20% showed {low}";

                if (ChargerCheck() is { } charger) return charger;
                if (Find(Section(hasBattery: false), "stats-battery") is not { Visibility: Visibility.Collapsed }) return "without a battery the Battery group shows";
                if (Find(Section(hasBattery: true), "stats-battery") is not { Visibility: Visibility.Visible }) return "with a battery the Battery group is hidden";
                return null;
            }
            finally
            {
                (_set.PowerPeek, _set.LowBattery) = saved;
                _batteryRule.Restart();
                _peek?.Dispose();
                _peek = null;
            }
    }

    /// <summary>spec/picture-themes.md, Events: a theme that wants the charger's moments hears them when the power peek would show, also while it is off.</summary>
    string? ChargerCheck()
    {
        var (wanted, heard, power) = (_ctx.Moments.Wanted, new List<string>(), _set.PowerPeek);
        void Heard(string id) => heard.Add(id);
        _ctx.Moments.Want(new HashSet<string> { "charger-in", "charger-out" });
        _ctx.Moments.Happened += Heard;
        try
        {
            _set.PowerPeek = false;
            _chargerRule.Restart();
            FeedCharger(new BatteryReading(true, 50, false, false));
            if (heard.Count > 0) return "the starting reading is a charger moment";
            FeedCharger(new BatteryReading(true, 50, true, true));
            FeedCharger(new BatteryReading(true, 50, true, true));
            FeedCharger(new BatteryReading(true, 50, false, false));
            return heard.SequenceEqual(["charger-in", "charger-out"]) ? null : "plugging in and out with the power peek off gave " + string.Join(", ", heard);
        }
        finally
        {
            _ctx.Moments.Happened -= Heard;
            _ctx.Moments.Want(wanted);
            _set.PowerPeek = power;
            _chargerRule.Restart();
        }
    }

    static FrameworkElement? Find(FrameworkElement root, string id)
    {
        if (AutomationProperties.GetAutomationId(root) == id) return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<FrameworkElement>())
            if (Find(child, id) is { } hit) return hit;
        return null;
    }
}
