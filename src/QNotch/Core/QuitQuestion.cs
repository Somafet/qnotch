namespace QNotch.Core;

/// <summary>
/// The first-week quit question (spec/analytics.md, Quit question): when QNotch is quit by the user on a new install it asks once for the main
/// reason. Pure decision and fixed answers, so a normal start loads none of the dialog.
/// </summary>
public static class QuitQuestion
{
    /// <summary>The question only goes to installs whose first run was less than this many days ago.</summary>
    public const int Days = 7;

    /// <summary>The fixed answers in display order: the analytics target and the button text. Skip, Esc and closing record <see cref="Skipped"/>.</summary>
    public static readonly IReadOnlyList<(string Target, string Label)> Answers =
    [
        (InTheWay, L.T("shell.quit.it-gets-in-my-way")),
        ("quit_not_useful", L.T("shell.quit.nothing-in-it-id-use")),
        ("quit_missing_feature", L.T("shell.quit.its-missing-something-i-need")),
        ("quit_not_working", L.T("shell.quit.something-didnt-work")),
        ("quit_just_trying", L.T("shell.quit.just-having-a-look")),
        ("quit_back_later", L.T("shell.quit.closing-it-for-now-ill-be")),
    ];

    public const string Skipped = "quit_skipped";

    /// <summary>The answer that opens the second step with the settings that get the pill out of the way (<see cref="Fixes"/>).</summary>
    public const string InTheWay = "quit_in_the_way";

    /// <summary>What <see cref="InTheWay"/> sends as <c>fix</c> when the user quits anyway.</summary>
    public const string NoFix = "none";

    /// <summary>Every fix in display order, with its <c>fix</c> value, button text and description.</summary>
    static readonly IReadOnlyList<(string Id, string Label, string Hint, Func<GeneralSettings, bool> Offer, Action<GeneralSettings> Apply)> AllFixes =
    [
        ("thin_line", L.T("settings.general.thin-line"), L.T("shell.quit.fix.thin-line.hint"), gs => !gs.ThinLine, gs => gs.ThinLine = true),
        ("make_room_for_tabs", L.T("settings.general.make-room-for-tabs"), L.T("shell.quit.fix.make-room.hint"), gs => !gs.MakeRoomForTabs && !gs.ThinLine, gs => gs.MakeRoomForTabs = true),
        ("open_on_click", L.T("shell.quit.fix.open-on-click"), L.T("shell.quit.fix.open-on-click.hint"), gs => gs.OpenOn != PanelOpenTrigger.Click, gs => gs.OpenOn = PanelOpenTrigger.Click),
    ];

    /// <summary>The fixes that are not in effect yet.</summary>
    public static IReadOnlyList<(string Id, string Label, string Hint)> Fixes(GeneralSettings gs) =>
        AllFixes.Where(f => f.Offer(gs)).Select(f => (f.Id, f.Label, f.Hint)).ToList();

    /// <summary>The thin line already stays clear of what is under it, so it and Stay out of the way turn each other off.</summary>
    public static bool Excludes(string a, string b) => (a, b) is ("thin_line", "make_room_for_tabs") or ("make_room_for_tabs", "thin_line");

    /// <summary>The <c>fix</c> value for the fixes that are on: their ids in display order joined by +, or <see cref="NoFix"/>.</summary>
    public static string FixValue(IReadOnlyCollection<string> on) =>
        string.Join('+', AllFixes.Select(f => f.Id).Where(on.Contains)) is { Length: > 0 } value ? value : NoFix;

    /// <summary>Applies the fixes of a <see cref="FixValue"/> to the live settings. False for <see cref="NoFix"/>, null or an unknown value: the app quits.</summary>
    public static bool ApplyFix(GeneralSettings gs, string? value)
    {
        if (value is null or NoFix || !FixIds.Contains(value)) return false;
        var ids = value.Split('+');
        foreach (var f in AllFixes) if (ids.Contains(f.Id)) f.Apply(gs);
        return true;
    }

    /// <summary>Every value <c>fix</c> can have.</summary>
    public static readonly IReadOnlyList<string> FixIds =
        ["thin_line", "make_room_for_tabs", "open_on_click", "thin_line+open_on_click", "make_room_for_tabs+open_on_click", NoFix];

    /// <summary>The answer that opens the second step, which asks what was missing.</summary>
    public const string MissingFeature = "quit_missing_feature";

    /// <summary>The most characters of what-was-missing text that are sent.</summary>
    public const int MissingMaxLength = 200;

    /// <summary>The text the second step sends as <c>missing_feature</c>: trimmed, every run of whitespace or control characters made one
    /// space, cut to <see cref="MissingMaxLength"/> without splitting a surrogate pair. Null when nothing is left.</summary>
    public static string? CleanMissing(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var sb = new System.Text.StringBuilder(Math.Min(text.Length, MissingMaxLength));
        var gap = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) { gap = sb.Length > 0; continue; }
            if (gap) { sb.Append(' '); gap = false; }
            sb.Append(c);
            if (sb.Length >= MissingMaxLength) break;
        }
        if (sb.Length > MissingMaxLength) sb.Length = MissingMaxLength;
        if (sb.Length > 0 && char.IsHighSurrogate(sb[^1])) sb.Length--;
        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--; // the cut fell just after a gap
        return sb.Length == 0 ? null : sb.ToString();
    }

    /// <summary>Every target this question can record.</summary>
    public static IEnumerable<string> Targets => Answers.Select(a => a.Target).Append(Skipped);

    /// <param name="firstRun">When this install's first run was recorded (UTC); null for installs from before it existed.</param>
    /// <param name="asked">The question was shown to this install before.</param>
    /// <param name="analyticsOn">Usage data is enabled (preference and environment) and delivery is configured: otherwise the answer goes nowhere.</param>
    /// <param name="normalRun">Not a --snapshot, --smoke-test, --measure, --debug-control or read-only run.</param>
    /// <param name="gameMode">The shell is showing the game bar.</param>
    /// <param name="now">The current time. A clock earlier than <paramref name="firstRun"/> is not trusted: no question.</param>
    public static bool ShouldAsk(DateTimeOffset? firstRun, bool asked, bool analyticsOn, bool normalRun, bool gameMode, DateTimeOffset now)
    {
        if (firstRun is not { } first || asked || !analyticsOn || !normalRun || gameMode) return false;
        var age = now - first;
        return age >= TimeSpan.Zero && age < TimeSpan.FromDays(Days);
    }
}
