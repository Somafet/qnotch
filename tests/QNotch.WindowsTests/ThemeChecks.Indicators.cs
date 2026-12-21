using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Agents;
using QNotch.Modules.Stats;
using QNotch.Shell;
using QNotch.Theme;

internal static partial class ThemeChecks
{
    static void PictureIndicators(PictureStage stage)
    {
        var theme = ThemeCollection.Load(Fixture("pictures/valid/mixed-entries.qnotchpack"), out _)!.Themes.Single(t => t.Pictures?.Level is not null);
        var sheen = stage.Window.GlassSheen;
        var agents = stage.Agents;
        var stats = new StatsModule();
        void Sample(int cpu, int? battery, bool present = true, long total = 4) =>
            stats.SetStates(new StatsSample(cpu, null, 1, total, null, null, present, battery, false));
        FramedBorder[] Cells() => [.. stage.Line!.Children.OfType<FramedBorder>().Where(b => b.Visibility == Visibility.Visible)];

        stage.Wear(theme);
        Require(Cells() is [{ Child: StackPanel }] && sheen.Level is null, "absent sources must fall back to the line and no level");
        stage.Sources.Register(stats.Level);
        stage.Sources.Register(agents.Cells);
        stage.States[PillStates.ClockId].Set(true, "10:24");
        Sample(24, 50);
        Settle();
        Require(Cells() is [{ Child: CachedText }, { Child: StackPanel }] && sheen.Level is { Fraction: .5, Bubbles: 1 } && Drawn(sheen) > 0, "a late source did not reach the pill");
        Require(stage.Shown(stage.Window.PillStrip) == "updates.pill capture.pill", "the cells hid a safety indicator");
        CheckPool(sheen.Level!.Value);
        foreach (var (cpu, bubbles) in new[] { (25, 2), (49, 2), (50, 3), (74, 3), (75, 4), (100, 4) })
        {
            Sample(cpu, 50);
            Require(sheen.Level?.Bubbles == bubbles, $"wrong quarter at {cpu}%");
        }

        var waiting = new AgentSession("a") { Cwd = @"C:\project\a", Status = AgentStatus.NeedsYou };
        var working = new AgentSession("b") { Cwd = @"C:\project\b", Status = AgentStatus.Working };
        var done = new AgentSession("c") { Cwd = @"C:\project\c", Status = AgentStatus.Done };
        agents.Sessions.Add(new AgentSession("d") { Cwd = @"C:\project\d", Status = AgentStatus.Ready });
        agents.Raise();
        Settle();
        Require(Cells() is [_, { Slot: "control", Child: TextBlock { Text: "d" } }], "a ready session must have an ordinary cell");
        agents.Sessions.AddRange([working, done, waiting]);
        agents.Raise();
        Settle();
        var row = Cells();
        Require(row is [{ Child: CachedText }, { Slot: "accent", Child: TextBlock { Text: "a" } }, { Slot: "control", Child: TextBlock { Text: "b" } },
            { Child: TextBlock { Text: "\u2713 c" } }] && ((TextBlock)row[1].Child).Foreground == row[1].FindResource("OnAccentBrush"), "three cells, ordering, waiting ink or completion");
        working.Cwd = @"C:\project\" + new string('W', 60);
        agents.Raise();
        Settle();
        Require(Cells()[2].Child is TextBlock { TextTrimming: TextTrimming.CharacterEllipsis, ActualWidth: > 0 and < 60 }, "long session name did not fit");

        Sample(26, null);
        Require(sheen.Level is null, "unknown charge on a laptop became memory");
        Sample(26, null, false, 0);
        Require(sheen.Level is null, "an unavailable memory figure drew a level");
        Sample(26, null, false);
        Require(sheen.Level is { Fraction: .25, Bubbles: 2 }, "no battery must show memory");
        var changes = 0;
        stats.Level.ValueChanged += () => changes++;
        stats.SetStates(new StatsSample(27, null, 2501, 10000, null, null, false, null, false));
        Require(changes == 0, "a sub-percent memory change repainted the level");
        stats.SetStates(new StatsSample(27, null, 1, 4, null, null, false, null, false) { BatteryPresenceKnown = false });
        Require(sheen.Level is null, "an unknown power source fell back to memory");
        Sample(51, 101);
        Require(sheen.Level is { Fraction: 1, Bubbles: 3 }, "level did not stop at full");
        Sample(100, 0);
        Settle();
        Require(sheen.Level is { Fraction: 0 } && Drawn(sheen) == 0, "an empty reading drew a level");
        Sample(76, 80);

        stage.Shell.Presentation.SetSegments(["stats.pill", "agents.pill"], false);
        Settle();
        Require(Cells() is [{ Child: StackPanel }] && sheen.Level is null, "hidden sources still visible");
        stage.Shell.Presentation.SetSegments(["stats.pill", "agents.pill"], true);
        Settle();
        Require(Cells().Length == 4 && sheen.Level is { Fraction: .8, Bubbles: 4 }, "values missing after showing segments");
        ThemeManager.ContrastOverride = true;
        ThemeManager.RefreshTransparency();
        Require(sheen.Level is null, "level visible with increased contrast");
        ThemeManager.ContrastOverride = false;
        ThemeManager.RefreshTransparency();
        Require(sheen.Level is not null, "level missing after contrast changed back");
        Motion.Refresh(userReduce: false);
        Settle();
        double Edge() => VisualTreeHelper.GetDrawing(sheen).Bounds.Top;
        var top = Edge();
        Sample(76, 20);
        Settle();
        var first = Edge();
        Motion.Refresh(userReduce: true);
        Settle();
        Require(Edge() > top + 8 && first < top + 5, "a changed reading teleported to the destination");
        Require(!sheen.Moving, "reduced motion left the level running");
        Motion.Refresh(userReduce: false);
        stage.Window.SetNotchX(80);
        Require(sheen.Moving, "moving the notch did not disturb the surface");
        stage.Window.SetNotchX(0);
        Motion.Refresh(userReduce: true);
        stage.Window.SetOpen(true, false);
        Require(!sheen.Moving, "opening with reduced motion started the surface");
        Motion.Refresh(userReduce: false);
        Require(sheen.Moving, "the open surface is still");
        stage.Window.CoverPanel(true);
        Require(!sheen.Moving, "a covered surface kept drawing");
        stage.Window.CoverPanel(false);
        Require(sheen.Moving, "the uncovered surface did not resume");
        stage.Window.SetOpen(false, false);
        Settle();
        Require(sheen.Moving, "the water on the collapsed pill is still");
        try
        {
            Stillness.Override = true;
            Stillness.Raise();
            Require(!sheen.Moving, "the energy saver, a dark display or a locked session left the water moving");
            Stillness.Override = false;
            Stillness.Raise();
            Require(sheen.Moving, "the water did not move again afterwards");
        }
        finally { Stillness.Override = false; }

        var old = stage.Line!;
        stage.Wear(stage.Theme);
        Require(!sheen.Moving, "changing styles left the surface running");
        Motion.Refresh(userReduce: true);
        stage.Window.SetOpen(false, false);
        CheckKeys(stage, agents);
        CheckLevelMotion();
        CheckBubbles();
        agents.Sessions.Clear();
        agents.Raise();
        Sample(0, 40);
        Settle();
        Require(stage.Line is { Agents: false } && old.Children.Count == 5 && sheen.Level is null, "values still followed after changing line styles");
        stage.Clear();
    }

    static void CheckKeys(PictureStage stage, AgentsState agents)
    {
        var strip = stage.Window.PillStrip;
        var song = strip.Children.OfType<Border>().Single(b => (string)b.Tag == "media.pill").Child;
        var keys = ThemeCollection.Load(Fixture("pictures/valid/segment-keys.qnotchpack"), out _)!.Themes.Single();
        stage.Wear(keys);
        var row = strip.Children.OfType<FramedBorder>().Where(b => b.IsVisible).ToArray();
        Require(stage.Line is null && stage.Shown(strip) == "media.pill updates.pill agents.pill stats.pill capture.pill" &&
            row.Length == 5 && row[0].Child == song && row[2].Slot == "accent" &&
            row[2].Child is StackPanel p && p.Children[1] is TextBlock t && t.Text == agents.PillText &&
            t.Foreground == row[2].FindResource("OnAccentBrush"), "framing replaced the native pill or lost the waiting state");
        agents.Sessions.RemoveAll(s => s.Status == AgentStatus.NeedsYou);
        agents.Raise();
        Settle();
        Require(row[2].Slot == "control", "the waiting key did not clear");
        var update = (Button)row[1].Child;
        Require(row[1].Slot == "" && update.RenderSize == new Size(32, 32), "a second key surrounds the update button");
        var title = (TextBlock)song;
        title.Width = 680;
        Settle();
        var bounds = strip.TransformToAncestor(stage.Window.Surface).TransformBounds(new Rect(strip.RenderSize));
        Require(bounds.Left >= 12 && bounds.Right <= stage.Surface.Width - 12, $"wide keys cut off at {bounds} within {stage.Surface.Width}");
        title.ClearValue(FrameworkElement.WidthProperty);
        Settle();
        Require(strip.LayoutTransform.Value.IsIdentity, "a shorter row stayed scaled");
        stage.Wear(stage.Theme);
        Require(update.RenderSize == new Size(22, 22), "the update button kept its key size");
        Require(row.All(b => b.Slot == "" && b.Padding == default), "framing survived a style change");
    }

    static void CheckLevelMotion()
    {
        var m = new LevelMotion(.2);
        m.Aim(1, .8);
        var mid = m.Fraction(1.3);
        Require(mid is > .45 and < .55, "the level skipped its midpoint");
        m.Aim(1.3, 0);
        Require(m.Fraction(1.3) == mid, "retargeting interrupted the level");
        m.Aim(1.6, 0);
        Require(m.Fraction(2) == 0 && !m.Moving(2, 1), "the same reading delayed emptying");
        m.Aim(2, 1);
        Require(m.Fraction(3) == 1 && m.Moving(3, 1), "bubbles stopped in full water");
        m.Aim(3, .5);
        // The water always drifts, slowly and at 12 frames a second on the collapsed pill, more and at 30 in the open panel.
        Require(m.Moving(4, 0) && m.Moving(4, 1) && m.Wave(4, 1).At(.25, 16) != m.Wave(5, 1).At(.25, 16) && m.Wave(4, 0).At(.25, 16) != m.Wave(5, 0).At(.25, 16),
            "the surface did not roll on the pill and in the panel");
        Require(Math.Abs(m.Wave(4, 0).Amplitude - LevelMotion.Rest) < 1e-6 && Math.Abs(m.Wave(4, 1).Amplitude - LevelMotion.Open) < 1e-6 && Math.Abs(m.Wave(4, .5).Amplitude - (LevelMotion.Rest + LevelMotion.Open) / 2) < 1e-6,
            $"wave amplitude {m.Wave(4, 0).Amplitude} on the pill and {m.Wave(4, 1).Amplitude} in the panel");
        Require(m.Interval(4, 0) == TimeSpan.FromSeconds(1 / 12.0) && m.Interval(4, 1) == TimeSpan.FromSeconds(1 / 30.0), "the wrong frame rate on the pill or in the panel");
        m.Push(4, 24);
        var wave = m.Wave(4.05, 0);
        Require(wave.Tilt > 1 && wave.At(0, 16).Height < wave.At(1, 16).Height, "water did not lag the drag");
        foreach (var clearance in new[] { .2, 4, 16 })
        {
            double total = 0;
            for (var i = 0; i <= 64; i++)
            {
                var y = wave.At(i / 64.0, clearance).Height;
                Require(Math.Abs(y) <= clearance, "the wave escaped the surface");
                total += y * (i is 0 or 64 ? .5 : 1);
            }
            Require(Math.Abs(total) < .001, "tilt changed the volume");
        }
        for (var i = 1; i <= 120; i++) m.Push(4 + i / 60.0, 12);
        Require(Math.Abs(m.Wave(6, 0).Tilt) < .1, "a constant speed held the surface at an angle");
        Require(m.Wave(6.15, 0).Tilt < -1 && m.Wave(6.55, 0).Tilt > 0, "missing release or rebound");
        Require(m.Wave(8, 0).Tilt == 0 && m.Interval(8, 0) == TimeSpan.FromSeconds(1 / 12.0), "the slosh did not settle back to the slow drift");
    }

    // Calm bubbles from the contract: how many take turns, a slow rise from the bottom, a rest in every period, never twice up the same column, and where they stay in still water.
    static void CheckBubbles()
    {
        var colors = new ThemeLevel(System.Windows.Media.Color.FromRgb(6, 69, 101), System.Windows.Media.Color.FromRgb(0, 119, 125));
        Require(new LevelFill(colors, .5, 1).Count(false) == 1 && new LevelFill(colors, .5, 1).Count(true) == 1 && new LevelFill(colors, .5, 4).Count(false) == 4 && new LevelFill(colors, .5, 4).Count(true) == 2,
            "one bubble for each quarter of the processor, at most two on the pill");

        // Two minutes of the busiest pill. The bubbles of 3b streamed up, four at a time, without a pause.
        const double step = .05;
        var busy = new LevelFill(colors, .7, 4);
        var frames = Enumerable.Range(0, 2400).Select(k => busy.BubblesAt(240, 38, default, k * step, pill: true).ToArray()).ToArray();
        Require(frames.All(f => f.Length <= 2 && f.All(b => LevelFill.PillRadii.Contains(b.R))), "more than two bubbles, or panel-sized ones, on the pill");
        for (var slot = 0; slot < 2; slot++)
        {
            var r = LevelFill.PillRadii[slot];
            var seen = frames.Select(f => f.Where(b => b.R == r).Select(b => ((double X, double Y)?)(b.X, b.Y)).FirstOrDefault()).ToArray();
            var shown = seen.Count(b => b is not null) * step;
            Require(shown > 10 && shown <= 120 * (LevelFill.Periods[slot] - LevelFill.MinRest) / LevelFill.Periods[slot] + 1, $"pill bubble {slot} rose for {shown:0.#} s of 120: no rest between rises");
            var lanes = new List<double>();
            for (var k = 1; k < seen.Length; k++)
            {
                if (seen[k] is not { } now) continue;
                if (seen[k - 1] is not { } before || now.Y > before.Y) { lanes.Add(now.X); continue; }
                Require(before.Y - now.Y <= LevelFill.PillSpeed * step + 1e-9, $"pill bubble {slot} rose faster than {LevelFill.PillSpeed} a second");
            }
            Require(lanes.Count >= 5 && lanes.Zip(lanes.Skip(1)).All(p => Math.Abs(p.First - p.Second) >= .1 * 240), $"pill bubble {slot} went up the same column twice in a row");
        }

        // Two minutes of the busiest panel: bubbles rising together never share a column (slots once could take the same lane at once).
        var panel = new LevelFill(colors, .6, 4);
        Require(Enumerable.Range(0, 2400).All(k => panel.BubblesAt(720, 380, default, k * step, false).ToArray() is var f
                && f.All(a => f.All(b => a.R == b.R || Math.Abs(a.X - b.X) >= .04 * 720 - 3 - 1e-9))),
            "two panel bubbles rose in the same column at once");

        // One panel bubble through a whole period: from below the bottom edge, up its lane, fading just under the surface, then resting.
        var fill = new LevelFill(colors, .6, 4);
        var (w, h) = (720.0, 380.0);
        var surface = h - .6 * h;
        var r0 = LevelFill.PanelRadii[0];
        var path = Enumerable.Range(0, 300).Select(k => fill.BubblesAt(w, h, default, k * LevelFill.Periods[0] / 300, false).FirstOrDefault(b => b.R == r0)).ToArray();
        var risen = path.Where(b => b.R > 0).ToArray();
        Require(risen.Length > 0 && risen.Length < path.Length && risen.Max(b => b.Y) > h - 4 && risen.All(b => b.Y <= h + r0 && b.Y >= surface - 2)
            && risen.Any(b => b.Alpha is > 0 and < 1) && risen.All(b => b.Alpha == 1 || b.Y < surface + 2 + r0 + 4 + 2) && risen.All(b => Math.Abs(b.X - LevelFill.Lane(0, 0) * w) <= 1.5 + 1e-9),
            "a panel bubble does not start at the bottom, fade under the surface, keep its lane and then rest");

        var still = fill.BubblesAt(w, h, default, null, false).ToArray();
        Require(still.Length == 4 && still.Select((b, i) => Math.Abs(b.Y - (h - LevelFill.StillHeights[i] * .6 * h)) < 1e-9 && b.X == LevelFill.Lane(i, 0) * w && b.Alpha == 1).All(x => x),
            "still bubbles not at their resting heights");

        // Light enough to read as bubbles on dark water: a whole ring's worth of pixels stands out (these light 21 to 36; faint rings in the water's own edge colour lit 8).
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) fill.Draw(dc, w, h, default);
        var picture = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        foreach (var b in still)
        {
            var water = Pixel(picture, (int)(b.X + b.R + 8), (int)b.Y).G;
            var lit = 0;
            for (var y = (int)(b.Y - b.R - 1); y <= (int)(b.Y + b.R + 1); y++)
                for (var x = (int)(b.X - b.R - 1); x <= (int)(b.X + b.R + 1); x++)
                    if (Pixel(picture, x, y).G >= water + 40) lit++;
            Require(lit >= Math.Tau * b.R, $"a bubble of radius {b.R} barely shows on the water ({lit} light pixels)");
        }
    }

    static void CheckPool(LevelFill fill)
    {
        var sheen = new GlassSheen { Level = fill, BottomRadius = 16 };
        foreach (var (w, h) in new[] { (240, 38), (720, 380) })
        {
            sheen.Measure(new Size(w, h));
            sheen.Arrange(new Rect(0, 0, w, h));
            sheen.UpdateLayout();
            var picture = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            picture.Render(sheen);
            Require(Pixel(picture, w / 2, h / 4).A == 0 && Pixel(picture, w / 2, 3 * h / 4).A == 255 && Pixel(picture, 0, h - 1).A == 0,
                $"the half-full surface at {w} × {h} is empty, overfilled or spills outside its corner");
            if (h > 100)
                Require(Pixel(picture, 0, 3 * h / 4) == Pixel(picture, w - 1, 3 * h / 4), "the meniscus drew an extra stroke on one wall");
        }
    }
}
