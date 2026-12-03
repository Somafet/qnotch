using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules.Stats;

/// <summary>System stats settings (stats.json): the battery peeks (spec/battery-peeks.md). Both travel in setup codes.</summary>
public sealed class StatsSettings
{
    public bool PowerPeek { get; set; } = true;
    public bool LowBattery { get; set; } = true;
}

public enum BatteryPeek { None, Charging, PluggedIn, OnBattery, Low20, Low10 }

/// <summary>One battery reading as the peeks see it. Null <see cref="Percent"/> or <see cref="External"/>: the OS did not say.</summary>
public readonly record struct BatteryReading(bool HasBattery, int? Percent, bool? External, bool Charging);

/// <summary>
/// Decides which battery peek a new reading shows (spec/battery-peeks.md, When peeks fire). The first reading after <see cref="Restart"/>
/// (start, wake, a switch turned on) only sets the starting point. A change of power source shows Charging, Plugged in or On battery; on
/// battery, dropping to 20% and to 10% warns once each. Thresholds the level is already at or below when the computer goes on battery, or
/// at a starting point, count as shown; plugging in arms both again. A switch that is off still moves the state, it only hides the peek.
/// Windows reports the power source before the charging bit, so plugging in below 95% without charging waits one reading
/// (<see cref="Pending"/>) before it picks Charging or Plugged in.
/// </summary>
public sealed class BatteryPeekRule
{
    bool _started, _external, _shown20, _shown10, _pending;

    /// <summary>The power source just became external and the next reading decides between Charging and Plugged in.</summary>
    public bool Pending => _pending;

    public void Restart() => _started = _pending = false;

    public BatteryPeek Next(BatteryReading r, bool powerPeek, bool lowBattery)
    {
        if (!r.HasBattery || r.Percent is not { } level) { _started = false; return BatteryPeek.None; }
        if (r.External is not { } external) return BatteryPeek.None;
        if (!_started)
        {
            _started = true;
            _external = external;
            Arm(external, level);
            return BatteryPeek.None;
        }
        if (_pending)
        {
            _pending = false;
            // Unplugged again before the charging bit settled: a brief contact, no peek either way.
            if (!external) { _external = false; Arm(false, level); return BatteryPeek.None; }
            return !powerPeek ? BatteryPeek.None : r.Charging ? BatteryPeek.Charging : BatteryPeek.PluggedIn;
        }
        if (external != _external)
        {
            _external = external;
            Arm(external, level);
            if (!external) return powerPeek ? BatteryPeek.OnBattery : BatteryPeek.None;
            if (!r.Charging && level < 95) { _pending = true; return BatteryPeek.None; }
            return !powerPeek ? BatteryPeek.None : r.Charging ? BatteryPeek.Charging : BatteryPeek.PluggedIn;
        }
        if (external) return BatteryPeek.None;
        if (level <= 10 && !_shown10) { _shown10 = _shown20 = true; return lowBattery ? BatteryPeek.Low10 : BatteryPeek.None; }
        if (level <= 20 && !_shown20) { _shown20 = true; return lowBattery ? BatteryPeek.Low20 : BatteryPeek.None; }
        return BatteryPeek.None;
    }

    void Arm(bool external, int level)
    {
        _shown20 = !external && level <= 20;
        _shown10 = !external && level <= 10;
    }

    /// <summary>The peek's glyph, its one line ("Charging · 80%") and its brush.</summary>
    public static (string Glyph, string Text, string Brush) Look(BatteryPeek peek, int level) => peek switch
    {
        BatteryPeek.Charging => (Glyphs.BatteryCharging, $"{L.T("stats.charging")} · {level}%", "SuccessBrush"),
        BatteryPeek.PluggedIn => (Glyphs.BatteryCharging, $"{L.T("stats.plugged-in")} · {level}%", "TextPrimaryBrush"),
        BatteryPeek.OnBattery => (LevelGlyph(level), $"{L.T("stats.on-battery")} · {level}%", "TextPrimaryBrush"),
        BatteryPeek.Low20 => (LevelGlyph(level), $"{L.T("stats.battery-low")} · {level}%", "WarningBrush"),
        BatteryPeek.Low10 => (LevelGlyph(level), $"{L.T("stats.battery-low")} · {level}%", "DangerBrush"),
        _ => throw new ArgumentOutOfRangeException(nameof(peek)),
    };

    /// <summary>Segoe Fluent Battery0 to Battery9 by tens, the full battery from 95%: the glyphs the stats segments use.</summary>
    internal static string LevelGlyph(int level) => level >= 95 ? Glyphs.Battery : ((char)(0xE850 + Math.Clamp(level, 0, 100) / 10)).ToString();
}
