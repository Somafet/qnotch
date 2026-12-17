using System.Net.Http;
using QNotch.Core;
using QNotch.Shell;
using static QNotch.Shell.SwipeGesture;

/// <summary>The gesture behind swiping between tabs (spec/panel-tabs.md, Input): axis, threshold, one switch per gesture, its end, and the ends of the strip.</summary>
static class SwipeChecks
{
    public static void Run()
    {
        Axis();
        Turns();
        Ends();
        Strip();
        Recorded();
    }

    static void Axis()
    {
        Require(After((true, 12)) == Axes.Sideways && After((false, 12)) == Axes.Vertical);
        Require(After((true, 11)) == Axes.Undecided && After((false, -11)) == Axes.Undecided);  // too little travel to tell
        Require(After((false, 10), (true, -20)) == Axes.Sideways);                              // exactly twice, vertical first
        Require(After((false, 10), (true, 19)) == Axes.Vertical);                               // just under twice
        Require(After((true, 8), (false, 8)) == Axes.Vertical);                                 // a diagonal scrolls
        // The other axis is in the queue already: neither order decides from half of the movement.
        var g = new SwipeGesture();
        g.Add(false, 30, 0, otherWaits: true);
        Require(g.Axis == Axes.Undecided);
        g.Add(true, 90, 0);
        Require(g.Axis == Axes.Sideways);
        g = new SwipeGesture();
        g.Add(true, 30, 0, otherWaits: true);
        g.Add(false, 90, 0);
        Require(g.Axis == Axes.Vertical);
        // The start decides for the whole gesture.
        g = new SwipeGesture();
        g.Add(false, 40, 0);
        for (var t = 10; t < 500; t += 10) { g.Add(true, 200, t); Require(g.Axis == Axes.Vertical && g.Turn() == 0); }
        g = new SwipeGesture();
        g.Add(true, 40, 0);
        for (var t = 10; t < 150; t += 10) { g.Add(false, 500, t); Require(g.Axis == Axes.Sideways); }
        // A nudge that ends before the travel decides: what there is decides.
        g = new SwipeGesture();
        g.Add(false, 5, 0);
        g.Decide();
        Require(g.Axis == Axes.Vertical);
    }

    static void Turns()
    {
        Require(Turn(120) == 1 && Turn(-120) == -1);             // one notch: one click of a tilt wheel
        Require(Turn(119) == 0 && Turn(60, 59) == 0 && Turn(60, 60) == 1);
        Require(Turn(100, -200) == 0 && Turn(100, -220) == -1);  // the net travel counts
        // Several thresholds of travel and the momentum after it: still one switch.
        var g = new SwipeGesture();
        var turns = 0;
        for (var t = 0; t < 3000; t += 100) { g.Add(true, 120, t); turns += g.Turn(); }
        Require(turns == 1);
        // Turning back within the gesture does not switch back.
        g.Add(true, -9000, 3000);
        Require(g.Turn() == 0);
        // A scrolled view takes each bit of travel once, from the start of the gesture.
        g = new SwipeGesture();
        g.Add(true, 8, 0);
        g.Add(true, 8, 10);
        Require(g.Axis == Axes.Sideways && g.Take() == 16 && g.Take() == 0);
        g.Add(true, -5, 20);
        Require(g.Take() == -5);
    }

    static void Ends()
    {
        var g = new SwipeGesture();
        Require(g.IsOver(0));
        g.Add(true, 120, 0);
        Require(g.Turn() == 1 && !g.IsOver(GapMs - 1) && g.IsOver(GapMs));
        // A second swipe after the pause switches again; one before it belongs to the first.
        g.Add(true, 120, GapMs - 1);
        Require(g.Turn() == 0);
        g.Add(true, 120, 2 * GapMs);
        Require(g.Turn() == 1);
        // Only horizontal input keeps a sideways gesture going: vertical scrolling works again after the pause.
        g.Add(false, 40, 2 * GapMs + 150);
        Require(g.Axis == Axes.Sideways);
        g.Add(false, 40, 3 * GapMs);
        Require(g.Axis == Axes.Vertical);
        // Vertical input keeps a vertical one going, so drift in a long scroll never starts a swipe.
        for (var t = 3 * GapMs; t < 6 * GapMs; t += 50) g.Add(false, 40, t);
        g.Add(true, 500, 6 * GapMs);
        Require(g.Axis == Axes.Vertical && g.Turn() == 0);
        // Message times wrap around after 24.9 days.
        g = new SwipeGesture();
        g.Add(true, 60, int.MaxValue - 10);
        Require(!g.IsOver(int.MinValue + 10) && g.IsOver(int.MinValue + GapMs));
    }

    static void Strip()
    {
        string[] shown = ["home", "files", "search"];
        Require(Neighbour(shown, "home", 1) == "files" && Neighbour(shown, "files", 1) == "search" && Neighbour(shown, "files", -1) == "home");
        Require(Neighbour(shown, "home", -1) is null && Neighbour(shown, "search", 1) is null);
        Require(Neighbour(["home"], "home", 1) is null && Neighbour(shown, "gone", 1) is null);
    }

    /// <summary>A swipe records with the surface "gesture" (spec/panel-tabs.md, Identifiers and checks).</summary>
    static void Recorded()
    {
        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true, () => ("distinct", "install", "anonymous"), new HttpClient(), false);
        analytics.Record("shell", "select_tab", "gesture", "files");
        Require(analytics.Buffered == 1);
        analytics.Record("shell", "select_tab", "touchpad", "files");
        Require(analytics.Buffered == 1);
    }

    static Axes After(params (bool Sideways, int Delta)[] input)
    {
        var g = new SwipeGesture();
        foreach (var (sideways, delta) in input) g.Add(sideways, delta, 0);
        return g.Axis;
    }

    static int Turn(params int[] deltas)
    {
        var g = new SwipeGesture();
        foreach (var d in deltas) g.Add(true, d, 0);
        return g.Turn();
    }

    static void Require(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    { if (!condition) throw new InvalidOperationException("assertion failed: " + what); }
}
