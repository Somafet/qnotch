namespace QNotch.Core;

/// <summary>
/// Pure rules for where a moved pill stays (spec/notch-position.md). NotchNudge does the moving; this decides the mode, the spot
/// and the one-time per-app hint.
/// </summary>
public static class NotchPlacement
{
    public static readonly string HintText = L.T("shell.each-app-keeps-its-own-pill");
    public const int HintMs = 6000;

    /// <summary>The saved choice, or for settings from before it existed: per app when app spots were already saved
    /// (nobody's layout changes on update), otherwise one spot for every app.</summary>
    public static NotchPositionMode Resolve(NotchPositionMode? saved, int savedAppSpots) =>
        saved ?? (savedAppSpots > 0 ? NotchPositionMode.PerApp : NotchPositionMode.Everywhere);

    /// <summary>Where the pill sits while <paramref name="app"/> is in front (DIPs from the display center, ±10000 for an edge).</summary>
    public static double Spot(NotchPositionMode mode, double everywhere, IReadOnlyDictionary<string, double> appSpots, string app) =>
        mode == NotchPositionMode.Everywhere ? everywhere : appSpots.TryGetValue(app, out var x) ? x : 0;

    /// <summary>The hint peeks once, the first time the pill moves by itself because another app came to the front, and only where a
    /// peek can show (collapsed, not in game mode). A move it could not show on leaves it for the next one.</summary>
    public static bool ShouldHint(NotchPositionMode mode, bool shown, double from, double to, bool collapsed, bool gameMode) =>
        mode == NotchPositionMode.PerApp && !shown && Math.Abs(from - to) > 0.5 && collapsed && !gameMode;

    // ---------- making room for tabs (Windows) ----------

    /// <summary>Room the pill keeps on each side inside an empty stretch, in DIPs.</summary>
    public const double RoomPad = 8;

    /// <summary>A point of the window in front is empty when it reports its title bar (HTCAPTION), a border or nothing of its own
    /// (outside it, or HTTRANSPARENT). Tabs, window buttons, menus and content (HTCLIENT and the rest) are taken.</summary>
    public static bool IsEmpty(long hit) => hit is 0 or 2 or -1 || hit is >= 10 and <= 18;

    /// <summary>Where the pill sits while the window in front has <paramref name="empty"/> points along the pill's middle line: its own
    /// <paramref name="spot"/> when that is empty, else the point nearest it in the nearest stretch wide enough for <paramref name="width"/>,
    /// else tucked at its own spot. Samples are <paramref name="step"/> DIPs apart, the first at <paramref name="first"/> DIPs from the
    /// display's center; <paramref name="max"/> is the farthest the pill's center can go. A stretch that reaches the end of the samples
    /// (the display's edge) needs no room on that side.</summary>
    public static RoomChoice Room(IReadOnlyList<bool> empty, double first, double step, double spot, double width, double max)
    {
        var own = Math.Clamp(spot, -max, max);
        double? best = null;
        for (var i = 0; i < empty.Count; i++)
        {
            if (!empty[i]) continue;
            var j = i;
            while (j + 1 < empty.Count && empty[j + 1]) j++;
            var lo = i == 0 ? -max : Math.Max(-max, first + i * step + RoomPad + width / 2);
            var hi = j == empty.Count - 1 ? max : Math.Min(max, first + j * step - RoomPad - width / 2);
            if (lo <= hi)
            {
                var x = Math.Clamp(own, lo, hi);
                if (best is null || Math.Abs(x - own) < Math.Abs(best.Value - own)) best = x;
            }
            i = j;
        }
        if (best is not { } b) return new RoomChoice(true, spot);
        return new RoomChoice(false, Math.Abs(b - own) < 0.5 ? spot : b);
    }

    /// <summary>The least time between the two answers that confirm a new place, and the most extra checks one change gets.</summary>
    public const int ConfirmMs = 150, MaxConfirms = 3;

    /// <summary>What a check's <paramref name="choice"/> does, given where the pill was <paramref name="placed"/> (null: not yet on this
    /// display) and the place an earlier answer asked for (<paramref name="pending"/>, at <paramref name="pendingAt"/> ms). An app
    /// redrawing its title bar as it gains or loses focus can for a moment report all of it as taken, so one answer alone never moves
    /// the pill: a new place needs a second answer that agrees, at least <see cref="ConfirmMs"/> later.</summary>
    public static RoomStep Confirm(RoomChoice choice, RoomChoice? placed, RoomChoice? pending, long pendingAt, long now) =>
        placed is null || choice == placed ? RoomStep.Apply
        : choice != pending ? RoomStep.Ask
        : now - pendingAt >= ConfirmMs ? RoomStep.Apply
        : RoomStep.Wait;
}

/// <summary>Making room for tabs: place the pill as the answer says, ask again later before moving it, or keep waiting for the check
/// already asked for.</summary>
public enum RoomStep { Apply, Ask, Wait }

/// <summary>Making room for tabs: the pill tucks into a line (at <see cref="X"/>, its own spot), or sits at <see cref="X"/>.</summary>
public readonly record struct RoomChoice(bool Tuck, double X);
