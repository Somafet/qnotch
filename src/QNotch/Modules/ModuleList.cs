using QNotch.Modules.Agents;
using QNotch.Modules.Ai;
using QNotch.Modules.Calculator;
using QNotch.Modules.Capture;
using QNotch.Modules.Clipboard;
using QNotch.Modules.ColorPicker;
using QNotch.Modules.FileTray;
using QNotch.Modules.Github;
using QNotch.Modules.Headphones;
using QNotch.Modules.Media;
using QNotch.Modules.Notes;
using QNotch.Modules.Notifications;
using QNotch.Modules.Pomodoro;
using QNotch.Modules.Scheduled;
using QNotch.Modules.Search;
using QNotch.Modules.Stats;
using QNotch.Modules.Taildrop;
using QNotch.Modules.Terminal;
using QNotch.Modules.Volume;
using QNotch.Modules.Weather;
using QNotch.Core;
using QNotch.Theme;

namespace QNotch.Modules;

/// <summary>The ONE place that names modules. A module the user turned off (general.json, DisabledModules) is never created.</summary>
public static class ModuleList
{
    public static readonly IReadOnlyList<ModuleInfo> All =
    [
        new("stats", L.Id("stats.module.title"), L.Id("stats.module.description"), () => new StatsModule(), Early: true,
            Shared: new(typeof(StatsSettings), "PowerPeek", "LowBattery"), Glyph: ""),
        new("media", L.Id("media.module.title"), L.Id("media.module.description"), () => new MediaModule(), Early: true, Glyph: Glyphs.Music),
        new("clipboard", L.Id("clipboard.module.title"), L.Id("clipboard.module.description"), () => new ClipboardModule(), Glyph: Glyphs.Clipboard),
        new("ai", L.Id("ai.module.title"), L.Id("ai.module.description"), () => new AiModule(), Shared: new(typeof(AiSettings), "RefreshMinutes:5..60"),
            Glyph: Glyphs.Robot),
        new("agents", L.Id("agents.module.title"), L.Id("agents.module.description"), () => new AgentsModule(), Early: true,
            Shared: new(typeof(AgentsConfig), "SoundNeedsYou", "SoundDone"), Glyph: AgentsModule.Icon, Setup: c => AgentsSetup.Create(c)),
        new("calculator", L.Id("calculator.module.title"), L.Id("calculator.module.description"), () => new CalculatorModule(),
            Glyph: CalculatorModule.Icon, Tip: _ => L.T("calculator.module.tour-tip")),
        new("note", L.Id("note.module.title"), L.Id("note.module.description"), () => new NoteModule(), Glyph: Glyphs.Note),
        new("github", L.Id("github.module.title"), L.Id("github.module.description"), () => new GithubModule(), Glyph: Glyphs.Github, Setup: c => GithubSetup.Create(c)),
        new("filetray", L.Id("filetray.module.title"), L.Id("filetray.module.description"), () => new FileTrayModule(), Glyph: Glyphs.Folder,
            Tip: _ => L.T("filetray.module.tour-tip")),
        new("devices", L.Id("devices.module.title"), L.Id("devices.module.description"), () => new Devices.DevicesModule(), Glyph: "", DefaultEnabled: false),
        new("taildrop", L.Id("taildrop.module.title"), L.Id("taildrop.module.description"), () => new TaildropModule(),
            Glyph: TaildropModule.Icon, Tip: _ => L.T("taildrop.module.tour-tip"), DefaultEnabled: false),
        new("notifications", L.Id("notifications.module.title"), L.Id("notifications.module.description"), () => new NotificationsModule(), Early: true,
            Shared: new(typeof(NotificationSettings), "ToastSeconds:0..60", "RetentionDays:1..30", "OpenOnError", "Sound", "QuietDuringCalls"), Glyph: NotifyIcons.Bell),
        new("capture", L.Id("capture.module.title"), L.Id("capture.module.description"), () => new CaptureModule(), Early: true, Glyph: ""),
        new("scheduled", L.Id("scheduled.module.title"), L.Id("scheduled.module.description"), () => new ScheduledModule(), Glyph: ScheduledModule.Icon),
        new("volume", L.Id("volume.module.title"), L.Id("volume.module.description"), () => new VolumeModule(), Glyph: Glyphs.Volume),
        new("headphones", L.Id("headphones.module.title"), L.Id("headphones.module.description"), () => new HeadphonesModule(),
            Shared: new(typeof(HeadphonesSettings), "ShowConnected", "ShowCase", "LowBattery"), Glyph: HeadphonesModule.Icon),
        new("timer", L.Id("timer.module.title"), L.Id("timer.module.description"), () => new PomodoroModule(), Early: true, Shared: new(typeof(TimerSettings), "Minutes:1..180"),
            Glyph: ""),
        new("colorpicker", L.Id("colorpicker.module.title"), L.Id("colorpicker.module.description"), () => new ColorPickerModule(), Glyph: ""),
        new("weather", L.Id("weather.module.title"), L.Id("weather.module.description"), () => new WeatherModule(), Early: true,
            Shared: new(typeof(WeatherSettings), "Units", "ShowInPill"), Glyph: WeatherModule.Sun, Setup: c => WeatherSetup.Create(c)),
        new("search", L.Id("search.module.title"), L.Id("search.module.description"), () => new SearchModule(),
            Glyph: "", Tip: ctx => ctx.Shortcuts.GestureOf("search", SearchModule.DefaultKey) is { Length: > 0 } g ? L.T("tour.group.press-to-search-clipboard-files-notes", g) : null),
        new("terminal", L.Id("terminal.module.title"), L.Id("terminal.module.description"),
            () => new TerminalModule(), Glyph: "", DefaultEnabled: false),
    ];

    /// <summary>The welcome tour's Features step: groups in order, each with module ids in order. A module missing here joins the last group.</summary>
    public static readonly IReadOnlyList<(string Title, string[] Ids)> TourGroups =
    [
        (L.Id("tour.group.at-a-glance"), ["stats", "media", "weather", "capture", "timer", "volume", "headphones"]),
        (L.Id("tour.group.get-things-done"), ["clipboard", "search", "calculator", "note", "filetray", "devices", "colorpicker", "scheduled"]),
        (L.Id("tour.group.for-developers"), ["agents", "ai", "github", "notifications", "taildrop", "terminal"]),
    ];

    /// <summary>Old module id to the ids it was split into. An old id in DisabledModules turns all of them off.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Renamed = new Dictionary<string, string[]>
    {
        ["notegithub"] = ["note", "github"],
    };

    /// <summary>Command line verbs (<c>QNotch.exe &lt;verb&gt; ...</c>). They run in Program.Main before WPF starts and return the exit code.</summary>
    public static readonly IReadOnlyDictionary<string, Func<string[], int>> Verbs = new Dictionary<string, Func<string[], int>>
    {
        ["notify"] = NotifyCli.Run,
        ["agent"] = AgentHook.Run,
        ["usage"] = UsageCli.Run,
        ["agents"] = AgentsCli.Run,
    };

    public static readonly IReadOnlyDictionary<string, (string Module, Action<Core.Consumers.ConsumerRequest> Validate)> ConsumerModules = new Dictionary<string, (string, Action<Core.Consumers.ConsumerRequest>)>
    {
        ["usage"] = ("ai", UsageCli.Validate), ["agents"] = ("agents", AgentsCli.Validate),
    };
}
