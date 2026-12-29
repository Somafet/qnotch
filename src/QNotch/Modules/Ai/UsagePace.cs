using QNotch.Core;

namespace QNotch.Modules.Ai;

/// <summary>
/// Whether a provider's windows last until their reset at the average pace since they began (spec/ai-usage.md, Pace).
/// Full is the window that is full first, before its reset, and In the time until then. Lasting are the windows with a forecast that last, in order.
/// </summary>
sealed record UsagePace(UsageWindow? Full, TimeSpan In, IReadOnlyList<UsageWindow> Lasting)
{
    /// <summary>The line on the provider card, empty without a forecast.</summary>
    public string Text { get; private init; } = "";
    /// <summary>What replaces the second line of the Usage card's row, empty while nothing fills.</summary>
    public string ShortText { get; private init; } = "";

    public static UsagePace Of(IReadOnlyList<UsageWindow> windows, DateTime now)
    {
        UsageWindow? full = null;
        var fullIn = TimeSpan.Zero;
        var lasting = new List<UsageWindow>();
        foreach (var w in windows)
        {
            if (w.DurationSeconds is not > 0 || w.ResetsAt is not { } at || at <= now || w.UsedPercent >= 100) continue;
            var left = at - now;
            var length = TimeSpan.FromSeconds(w.DurationSeconds.Value);
            var passed = left < length ? length - left : TimeSpan.Zero;
            if (passed < length / 10) continue; // the average says too little yet
            // Compared in seconds: a hardly used window would be full after more time than a TimeSpan holds.
            var seconds = w.UsedPercent <= 0 ? double.PositiveInfinity : (100 - w.UsedPercent) * passed.TotalSeconds / w.UsedPercent;
            if (seconds >= left.TotalSeconds) { lasting.Add(w); continue; }
            var time = TimeSpan.FromSeconds(seconds);
            if (full is null || time < fullIn) (full, fullIn) = (w, time);
        }
        var pace = new UsagePace(full, fullIn, lasting);
        if (full is not null)
        {
            var (name, when) = (L.T(full.Label), AiFormat.In(fullIn));
            return pace with { Text = L.T("ai.pace.full", name, when), ShortText = L.T("ai.pace.full-short", name, when) };
        }
        if (lasting.Count == 0) return pace;
        return pace with
        {
            Text = lasting.Count == windows.Count ? L.T("ai.pace.lasts") : L.T("ai.pace.lasts-named", string.Join(", ", lasting.Select(w => L.T(w.Label)))),
        };
    }
}
