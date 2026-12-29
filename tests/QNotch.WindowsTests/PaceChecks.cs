using QNotch.Modules.Ai;

/// <summary>spec/ai-usage.md, Pace: its Examples table, and what the table leaves out.</summary>
internal static class PaceChecks
{
    static void Same(string want, string got, string what) { if (want != got) throw new Exception($"{what}: expected \"{want}\", got \"{got}\""); }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }

    static readonly DateTime Noon = new(2026, 10, 30, 12, 0, 0);
    static UsageWindow FiveHour(double used, DateTime now, double hours) => new("ai.5-hour", used, now.AddHours(hours), DurationSeconds: 18_000);
    static UsageWindow Weekly(double used, DateTime now, double days) => new("ai.weekly", used, now.AddDays(days), DurationSeconds: 604_800);

    public static void Run()
    {
        Examples();
        Limits();
        States();
    }

    /// <summary>The table's rows: the line on the provider card, and the Usage card's second line where it changes.</summary>
    static void Examples()
    {
        const string Lasts = "Lasts until the reset at this pace";
        (string Name, Func<DateTime, UsageWindow[]> Windows, string Line, string Short)[] rows =
        [
            ("5-hour 60%, 3h", t => [FiveHour(60, t, 3)], "5-hour: full in 1h 20m at this pace", "5-hour: full in 1h 20m"),
            ("5-hour 30%, 1h", t => [FiveHour(30, t, 1)], Lasts, ""),
            ("5-hour 5%, 4h 45m; Weekly 20%, 3d 12h", t => [FiveHour(5, t, 4.75), Weekly(20, t, 3.5)], "Weekly: lasts until the reset at this pace", ""),
            ("5-hour 50%, 2h 30m; Weekly 90%, 1d", t => [FiveHour(50, t, 2.5), Weekly(90, t, 1)], "Weekly: full in 16h 0m at this pace", "Weekly: full in 16h 0m"),
            ("5-hour 80%, 2h 30m; Weekly 90%, 1d", t => [FiveHour(80, t, 2.5), Weekly(90, t, 1)], "5-hour: full in 37m at this pace", "5-hour: full in 37m"),
            ("5-hour 100%, 1h", t => [FiveHour(100, t, 1)], "", ""),
            ("5-hour 0%, 2h", t => [FiveHour(0, t, 2)], Lasts, ""),
            ("5-hour 40%, 4h 40m", t => [FiveHour(40, t, 4 + 40 / 60.0)], "", ""),
            ("no known length, 70%", t => [new("ai.5-hour", 70, t.AddHours(1))], "", ""),
        ];
        foreach (var (name, windows, line, brief) in rows)
        {
            var pace = UsagePace.Of(windows(Noon), Noon);
            Same(line, pace.Text, name);
            Same(brief, pace.ShortText, name + ", short");

            // The same through the views' own model. The clock runs on meanwhile, which never shortens a time here.
            var item = Item(windows(DateTime.Now));
            Same(line, item.PaceText, name + ", provider card");
            Check(item.HasPace == line.Length > 0 && item.PaceFills == brief.Length > 0, name + ": shown and in the warning color");
            if (brief.Length > 0) Same(brief, item.SubText, name + ", Usage card");
            else Check(item.SubText.Contains("resets in") && !item.SubText.Contains("full"), name + ": the usual second line, not " + item.SubText);
        }
    }

    static void Limits()
    {
        string Line(params UsageWindow[] windows) => UsagePace.Of(windows, Noon).Text;
        Check(Line(FiveHour(1, Noon, 4.5)).Length > 0 && Line(FiveHour(1, Noon, 4.501)) == "", "a forecast from exactly a tenth of the window");
        Check(Line(FiveHour(50, Noon, 0)) == "" && Line(FiveHour(50, Noon, -1)) == "", "no forecast after the reset");
        Check(Line(FiveHour(50, Noon, 6)) == "", "a reset further away than the window is long: nothing has passed");
        Check(Line(new UsageWindow("ai.5-hour", 50, null, DurationSeconds: 18_000)) == "" && Line(new UsageWindow("ai.5-hour", 50, Noon.AddHours(1), DurationSeconds: 0)) == "", "no reset or no length");
        Same("5-hour: full in under a minute at this pace", Line(FiveHour(99.9, Noon, 1)), "under a minute");
        Same("Lasts until the reset at this pace", Line(FiveHour(1e-300, Noon, 1)), "hardly used");
        Same("5-hour, Weekly: lasts until the reset at this pace", Line(FiveHour(10, Noon, 1), Weekly(10, Noon, 1), new UsageWindow("Other", 10, null)), "two of three");
        Same("5-hour: full in 1h 20m at this pace", Line(FiveHour(60, Noon, 3), Weekly(100, Noon, 1)), "a full window beside one that fills");
    }

    static void States()
    {
        var item = new AiProviderItem("claude", "Claude Code");
        void NoLine(string what) { item.RefreshTexts(); Check(item is { PaceText: "", HasPace: false, PaceFills: false }, what + " has no pace line"); }
        NoLine("a pending provider");
        Same("", item.SubText, "pending, Usage card");
        item.Apply(UsageResult.Ok([FiveHour(60, DateTime.Now, 3)], null, DateTime.Now));
        Check(item.PaceFills, "fills");
        item.Apply(UsageResult.Unavailable("ai.timed-out-will-retry-on-the"));
        NoLine("an unavailable provider");
        Same("Timed out. Will retry on the next refresh.", item.SubText, "unavailable, Usage card");
    }

    static AiProviderItem Item(UsageWindow[] windows)
    {
        var item = new AiProviderItem("claude", "Claude Code");
        item.Apply(UsageResult.Ok(windows, null, DateTime.Now));
        return item;
    }
}
