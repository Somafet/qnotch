using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Shell;

namespace QNotch.Modules;

/// <summary>How often a module should refresh. The SHELL decides: Fast while the panel is open, Slow otherwise (collapsed or game bar).</summary>
public enum Cadence { Fast, Slow }

public interface INotchModule
{
    /// <summary>Called once on the UI thread at startup, after the window handle exists. Register cards/tabs/sections and start providers here. Exceptions are caught and logged.</summary>
    void Initialize(ModuleContext ctx);
}

/// <summary>Optional. Called on the UI thread whenever the shell mode changes the refresh cadence, and once after startup.</summary>
public interface ICadenceAware
{
    void SetCadence(Cadence cadence);
}

public interface IRegistryItem { string Id { get; } int Order { get; } }

public sealed record ShareTarget(string Name, Action Send, bool Enabled = true, string? Hint = null);
public sealed record ShareRoute(string Id, int Order, Func<string, Action<string>, ShareTarget[]> Text,
    Func<string, ShareTarget[]> File) : IRegistryItem;
public sealed record FileInbox(string Id, int Order, Action<string, string> Receive) : IRegistryItem;
public sealed record TextInbox(string Id, int Order, Func<string, string, bool> Receive) : IRegistryItem;

public sealed class TransferStatus
{
    public string Message { get; private set; } = "";
    public double? Progress { get; private set; }
    public Action? Cancel { get; private set; }
    public event Action? Changed;
    public void Show(string message, double? progress = null, Action? cancel = null)
    {
        Message = message;
        Progress = progress;
        Cancel = cancel;
        Changed?.Invoke();
    }
}

/// <summary>The agents with a session that is working right now, by kind: "claude", "codex". The Agents module sets it where it already notices a
/// change; with that module off it stays empty, so a reader needs no check for it. UI thread only.</summary>
public sealed class WorkingAgents
{
    HashSet<string> _kinds = [];
    /// <summary>An agent started to work, or the last session of one stopped.</summary>
    public event Action? Changed;
    public bool Contains(string kind) => _kinds.Contains(kind);
    public void Set(IEnumerable<string> kinds)
    {
        var now = kinds.ToHashSet();
        if (now.SetEquals(_kinds)) return;
        _kinds = now;
        Changed?.Invoke();
    }
}

/// <summary>Text owned by a feature. Null Read means not loaded/available yet. Apply must throw
/// if the text could not be applied, so sync cannot acknowledge a failed revision. Main thread only.</summary>
public sealed class SharedTextSource(string id, int order, Func<string?> read, Action<string> apply) : IRegistryItem
{
    public string Id => id;
    public int Order => order;
    public Func<string?> Read => read;
    public Action<string> Apply => apply;
    public event Action<string>? Changed;
    public void Publish(string text) => Changed?.Invoke(text);
}

public enum CardSize { Small = 1, Medium = 2 }

/// <summary>A card on the Home grid. Factory runs once; the body adapts to its arranged width. Every card supports Small.</summary>
public sealed record CardDescriptor(string Id, string Title, int DefaultOrder, Func<FrameworkElement> Factory,
    bool DefaultVisible = true, CardSize DefaultSize = CardSize.Small, IReadOnlyList<CardSize>? Sizes = null) : IRegistryItem
{
    public int Order => DefaultOrder;
    public IReadOnlyList<CardSize> SupportedSizes { get; } = (Sizes ?? [DefaultSize]).Prepend(CardSize.Small)
        .Where(s => Enum.IsDefined(s)).Distinct().OrderBy(s => s).ToArray();
}

/// <summary>Where a segment is hosted: the pill (left or right cluster), the glance strip under the collapsed pill, or the game bar.</summary>
public enum SegmentSlot { PillLeft, PillRight, Glance, GameBar }

/// <summary>
/// A small view the shell hosts outside the panel. Segments are read once: pill and glance segments at startup, game bar segments on the
/// first entry into game mode, so register them in <c>Initialize</c> of an Early module (pill, glance) or any module (game bar) and never
/// later. Factory: UI thread, can run more than once, and its views can be thrown away: the module updates every live view, holds none of
/// them strongly and keeps no state that assumes one view. It sets its own DataContext (or binds with Source).
/// The element owns its Visibility for data availability ("no battery" collapses the battery). The shell owns Margin and, in the game bar,
/// the per-segment user toggle. Segments never set their own outer Margin. Ids are unique across slots (module.slot.name); game bar ids
/// are persisted keys. Title and Hint: game bar only (Settings, Game mode, Segments).
/// </summary>
public sealed record SegmentDescriptor(string Id, SegmentSlot Slot, int Order, Func<FrameworkElement> Factory,
    string Title = "", string? Hint = null, Func<bool>? Presented = null, Action<bool>? SetPresented = null) : IRegistryItem;

/// <summary>
/// Something a style can show in the pill by itself, in place of the segments, or answer with a picture (spec/picture-themes.md, States). Id is one of
/// the contract's states (or the shell's clock), Segment the pill segment that shows the same: while the user hides that, the state is never true. Register in
/// <c>Initialize</c> and keep it current with what the module knows already: never read, count or wait for something because of it. UI thread only.
/// </summary>
public class PillState(string id, string segment, string glyph) : IRegistryItem
{
    public string Id => id;
    public int Order => 0; // the contract has the order
    public string Segment => segment;
    /// <summary>Segoe Fluent Icons string.</summary>
    public string Glyph => glyph;
    public bool On { get; private set; }
    /// <summary>What the segment says, in its short form. Empty while it is off.</summary>
    public string Text { get; private set; } = "";

    /// <summary><see cref="On"/> or <see cref="Text"/> is new.</summary>
    public event Action? Changed;
    /// <summary>The same state, but for something else: another song.</summary>
    public event Action? Renewed;

    public void Set(bool on, string text)
    {
        if (!on) text = "";
        if (On == on && Text == text) return;
        (On, Text) = (on, text);
        Changed?.Invoke();
    }

    public void Renew() => Renewed?.Invoke();
}

/// <summary>Extra data for styles that use it, independent of which state wins the line. Updated with the segment, on the UI thread.</summary>
internal sealed class PillValue<T>(string id, string segment, string glyph) : PillState(id, segment, glyph)
{
    public T Value { get; private set; } = default!;
    public event Action? ValueChanged;

    public void SetValue(T value)
    {
        if (EqualityComparer<T>.Default.Equals(value, Value)) return;
        Value = value;
        ValueChanged?.Invoke();
    }
}

/// <summary>One short session label. The source supplies at most three in display order.</summary>
internal readonly record struct PillCell(string Label, bool Waiting, bool Done);

/// <summary>The filled fraction of the surface and its secondary indicator, in quarters.</summary>
internal readonly record struct PillLevel(double Fraction, int Bubbles);

/// <summary>Progress at a monotonic timestamp and the fraction per second. Show shares the composed image with the panel, or clears it.</summary>
internal readonly record struct PillPlayback(ImageSource? Cover, bool Playing, double Fraction, double PerSecond, long At, Action<ImageSource?>? Show);

/// <summary>One entry of <see cref="ModuleList.All"/>. Create is called only when the module is enabled. Early: registers pill or glance segments, so it initializes before the first frame.
/// Shared: the fields of the module's settings file (named Id) that a setup code carries, or null for none.
/// Glyph: its icon in the welcome tour's feature tiles (Segoe Fluent Icons).
/// Setup: optional static factory for the tour's Connect step (see <see cref="SetupContext"/>); null when there is nothing to set up right now.
/// Tip: optional one-line tip for the tour's last step, with real gestures; null for none.</summary>
public sealed record ModuleInfo(string Id, string Title, string Description, Func<INotchModule> Create, bool Early = false, SharedSettings? Shared = null,
    string Glyph = "", Func<SetupContext, SetupRow?>? Setup = null, Func<SetupContext, string?>? Tip = null, bool DefaultEnabled = true)
{
    public bool IsEnabled(GeneralSettings settings) => DefaultEnabled
        ? !settings.DisabledModules.Contains(Id, StringComparer.OrdinalIgnoreCase)
        : settings.LocalEnabledModules.Contains(Id, StringComparer.OrdinalIgnoreCase);

    public void SetEnabled(GeneralSettings settings, bool on)
    {
        if (DefaultEnabled)
        {
            settings.DisabledModules.RemoveAll(id => string.Equals(id, Id, StringComparison.OrdinalIgnoreCase));
            if (!on) settings.DisabledModules.Add(Id);
        }
        else
        {
            var local = settings.LocalEnabledModules.Where(id => !string.Equals(id, Id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (on) local.Add(Id);
            settings.LocalEnabledModules = local;
        }
    }
}

/// <summary>A tab with custom input. The shell restores focus after a keyboard summon.</summary>
public interface IPanelKeyboardInput { void FocusInput(); }
/// <summary>Module shortcuts are released while this custom input surface owns the keyboard.</summary>
public interface IExclusiveKeyboardInput
{
    string Text { get; }
    void InsertText(string text);
}

/// <summary>A control with its own middle-click action. The debug channel presses it through the action a real click would reach.</summary>
public interface IMiddleClickTarget { void MiddleClick(bool releasedInside); }

/// <summary>A view whose content can be wider than the view. While it is, a sideways swipe that starts over it scrolls it and the panel keeps
/// its tab (spec/panel-tabs.md, Where it works).</summary>
public interface ISidewaysScroll
{
    bool OverflowsSideways { get; }
    /// <summary>Scrolls by <paramref name="delta"/> wheel units, positive toward the right end.</summary>
    void ScrollSideways(int delta);
}

/// <summary>
/// What a setup row (<see cref="ModuleInfo.Setup"/>) and a tip may use. The welcome tour builds rows before the module exists, so a row
/// uses only static helpers, these settings and the credential store: no providers, bus, shell or timers. The running module picks up what
/// a row saved when it starts; a module that is already running learns about it through its own static event. UI thread only.
/// </summary>
public sealed class SetupContext
{
    public required SettingsStore Settings { get; init; }
    /// <summary>Gestures by shortcut id, also for modules that are not created yet (saved gesture or the given default).</summary>
    public required Shortcuts Shortcuts { get; init; }
    /// <summary>Snapshot run: show demo values (a connected account, a chosen place), never write files or go online.</summary>
    public bool Demo => Settings.ReadOnly;
}

/// <summary>
/// One row of the tour's Connect step. The module keeps Status current (text and foreground brush): "Not connected", "Connected as @login".
/// Action sits on the right (buttons, a box). Detail, if any, shows under the row (a sign-in code, search results) and the module collapses it
/// while it has nothing to show. Work a row starts (GitHub polling) must stop when its elements unload.
/// </summary>
public sealed record SetupRow(string Title, string Glyph, TextBlock Status, FrameworkElement Action, FrameworkElement? Detail = null)
{
    /// <summary>Raised by <see cref="Success"/>; the tour plays its success moment (a check spring, the hero card).</summary>
    public event Action? Succeeded;

    /// <summary>Call when the row just connected something (signed in, picked a place), not for a state that was already there.</summary>
    public void Success() => Succeeded?.Invoke();
}

/// <summary>
/// Settings fields a setup code may carry (Settings, General, Share your setup). A field is its property name, with "Name:min..max" for a
/// number. Only plain preferences: never personal data, paths, history, or anything that starts a program or opens a port.
/// </summary>
public sealed record SharedSettings(Type Type, params string[] Fields);

/// <summary>A panel tab. Glyph is a Segoe Fluent Icons string (see Theme/Glyphs.cs). Factory is called once, lazily.
/// IsEmpty: true while the tab has nothing to show; the panel then opens on Home instead of this tab.</summary>
public sealed record TabDescriptor(string Id, string Title, string Glyph, int Order, Func<FrameworkElement> Factory, Func<bool>? IsEmpty = null) : IRegistryItem;

/// <summary>A section in the Settings window left nav. Factory is called once, lazily.</summary>
public sealed record SettingsSectionDescriptor(string Id, string Title, string Glyph, int Order, Func<FrameworkElement> Factory) : IRegistryItem;

/// <summary>One place dragged files can go, a tile on the drop screen. Drop runs on the UI thread after the screen closed, with the
/// dropped paths. A disabled target is dimmed, shows Subtitle as its reason and refuses the drop.</summary>
public sealed record DropTarget(string Id, string Title, string Glyph, Action<string[]> Drop, string? Subtitle = null, bool Enabled = true);

/// <summary>
/// What a module offers on the drop screen, the view the shell shows while files are dragged over the notch (spec/drop-screen.md).
/// Targets gets the dragged paths (empty when the source app does not say yet) and runs on the UI thread every time the screen shows:
/// filter what is in memory, no I/O. A source that returns no targets is left out. Glyph and Title head the source's group.
/// </summary>
public sealed record DropSourceDescriptor(string Id, string Title, string Glyph, int Order, Func<IReadOnlyList<string>, IReadOnlyList<DropTarget>> Targets) : IRegistryItem;

/// <summary>Module-owned quick control in the panel header, optionally repeated in the tray menu. Factories run on the UI thread.</summary>
public sealed record QuickActionDescriptor(string Id, int Order, Func<FrameworkElement> Factory, Func<MenuItem>? TrayFactory = null) : IRegistryItem;

/// <summary>
/// A collapsed pill state a module shows with demo data in a snapshot run (spec/diagnostics.md, <c>pill-&lt;State&gt;.png</c>). State <c>idle</c>
/// hides what the module adds to the resting pill; any other (<c>running</c>, <c>capture</c>, <c>waiting</c>, <c>agent</c>) shows it. Show
/// applies the state and returns the action that undoes it. Register only when <c>Settings.ReadOnly</c>. With <paramref name="View"/> set the
/// snapshot renders the collapsed pill in this state as <c>&lt;View&gt;.png</c> instead (<c>peek-headphones</c>): a module's own view of the
/// pill that is not one of the contract's pill states.
/// </summary>
public sealed record DemoState(string Id, string State, int Order, Func<Action> Show, string? View = null, string? Tab = null, string? Section = null) : IRegistryItem;

/// <summary>
/// A module's own debug channel command (<c>QNotch.exe debug &lt;Id&gt; --name value</c>), registered only when <c>ModuleContext.Diagnostic</c>.
/// Run gets the arguments as strings on the UI thread and returns the answer as a JSON object (empty for none); throw
/// <see cref="ArgumentException"/> with a message for bad arguments. Ids never shadow the shell's own commands.
/// </summary>
public sealed record DebugCommand(string Id, Func<IReadOnlyDictionary<string, string>, System.Text.Json.Nodes.JsonObject> Run) : IRegistryItem
{
    public int Order => 0;
}

/// <summary>One search result. Run (UI thread) does the whole action when the user picks it, including SelectTab or ClosePanel.</summary>
public sealed record SearchHit(string Title, string Subtitle, Action Run)
{
    /// <summary>One line of <paramref name="text"/> around the first match of <paramref name="query"/>, for a hit title.</summary>
    public static string Snippet(string text, string query, int max = 90)
    {
        var at = Math.Max(0, text.IndexOf(query, StringComparison.OrdinalIgnoreCase));
        var from = at > max / 3 ? at - max / 3 : 0;
        var s = text.AsSpan(from, Math.Min(max, text.Length - from)).ToString().ReplaceLineEndings(" ").Trim();
        return (from > 0 ? "…" : "") + s + (from + max < text.Length ? "…" : "");
    }
}

/// <summary>
/// What a module offers to the Search tab (the search module reads the registry; without it nobody does). Find runs on the UI thread on
/// every keystroke with the trimmed query (never empty): filter what is already in memory, case-insensitive, no I/O. The search module
/// caps the count and draws Glyph and Title next to each hit.
/// </summary>
public sealed record SearchSource(string Id, string Title, string Glyph, int Order, Func<string, IEnumerable<SearchHit>> Find) : IRegistryItem;

public sealed class Registry<T> where T : class, IRegistryItem
{
    readonly List<T> _items = new();
    readonly Dictionary<string, string> _owners = new();
    internal string RegistrationOwner { get; set; } = "";
    public string OwnerOf(string id) => _owners.GetValueOrDefault(id, "");
    IReadOnlyList<T>? _sorted;

    /// <summary>Raised (UI thread) after any registration.</summary>
    public event Action? Changed;

    /// <summary>Registering an existing Id replaces it.</summary>
    public void Register(T item)
    {
        _items.RemoveAll(i => i.Id == item.Id);
        _items.Add(item);
        _owners[item.Id] = RegistrationOwner;
        _sorted = null;
        Changed?.Invoke();
    }

    /// <summary>A registered item has new content: whoever shows this registry should read it again. UI thread.</summary>
    public void Invalidate() => Changed?.Invoke();

    public IReadOnlyList<T> Items => _sorted ??= _items.OrderBy(i => i.Order).ToList();
    public T? Find(string id) => _items.FirstOrDefault(i => i.Id == id);
}

/// <summary>Everything a module may touch. Do not reach for App.Current or shell internals instead.</summary>
public sealed class ModuleContext
{
    public required EventBus Bus { get; init; }
    public required SettingsStore Settings { get; init; }
    /// <summary>Raw RegisterHotKey, for a key held only for a moment (Esc while picking a color). Anything lasting goes in <see cref="Shortcuts"/>.</summary>
    public required HotkeyService Hotkeys { get; init; }
    /// <summary>Global hotkeys the user can change in Settings, Hotkeys: declare each with <c>Shortcuts.Add</c> in <c>Initialize</c>.</summary>
    public required Shortcuts Shortcuts { get; init; }
    /// <summary>Sounds the user can replace with a file in Settings, Sounds: declare each with <c>Sounds.Add</c> in <c>Initialize</c>, play with <c>Sounds.Play</c>.</summary>
    public required Sounds Sounds { get; init; }
    public required IShell Shell { get; init; }
    public required Dispatcher Dispatcher { get; init; }
    public required Registry<CardDescriptor> Cards { get; init; }
    public required Registry<TabDescriptor> Tabs { get; init; }
    public required Registry<SettingsSectionDescriptor> SettingsSections { get; init; }
    /// <summary>Small views hosted by the shell outside the panel: pill clusters, glance strip, game bar. Read once, see <see cref="SegmentDescriptor"/>.</summary>
    public required Registry<SegmentDescriptor> Segments { get; init; }
    /// <summary>What a style can show in the pill in place of the segments, see <see cref="PillState"/>.</summary>
    public Registry<PillState> States { get; init; } = new();
    /// <summary>Moments a picture theme can play a sequence for (spec/picture-themes.md, Events): raise them where the module notices them.</summary>
    public Moments Moments { get; init; } = new();
    /// <summary>Content the Search tab can find, see <see cref="SearchSource"/>. Register in <c>Initialize</c>.</summary>
    public required Registry<SearchSource> Search { get; init; }
    /// <summary>Snapshot run only: pill states the snapshot shows one at a time, see <see cref="DemoState"/>.</summary>
    public Registry<DemoState> Demos { get; init; } = new();
    /// <summary>Diagnostic runs only: module commands for the debug channel, see <see cref="DebugCommand"/>.</summary>
    public Registry<DebugCommand> DebugCommands { get; init; } = new();
    public Registry<QuickActionDescriptor> QuickActions { get; init; } = new();
    /// <summary>Where files dragged onto the notch can go: the drop screen lists every source's targets. Register in <c>Initialize</c>.</summary>
    public Registry<DropSourceDescriptor> Drops { get; init; } = new();
    /// <summary>Read-only local consumer snapshots. Register module-owned projections during Initialize.</summary>
    public Core.Consumers.ConsumerRegistry Consumers { get; init; } = new();
    /// <summary>A --snapshot, --smoke-test, --measure or --debug-control run: nothing may change files outside the app's own data folder.</summary>
    public bool Diagnostic { get; init; }
    public Registry<FileInbox> FileInboxes { get; init; } = new();
    public Registry<TextInbox> TextInboxes { get; init; } = new();
    public TransferStatus Transfer { get; } = new();
    /// <summary>Which agents work right now, for a module that shows it beside its own data (the AI usage views).</summary>
    public WorkingAgents WorkingAgents { get; } = new();
    public Registry<ShareRoute> ShareRoutes { get; init; } = new();
    public Registry<SharedTextSource> SharedText { get; init; } = new();
}
