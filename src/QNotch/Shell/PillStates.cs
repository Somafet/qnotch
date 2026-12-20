using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;

namespace QNotch.Shell;

/// <summary>
/// The state the pill is in (spec/picture-themes.md, States): the first true one in the contract's order, with its icon and text, and the clock.
/// Modules keep their <see cref="PillState"/>s current; this only reads them, and only while a style uses states (<see cref="Follow"/>).
/// </summary>
internal sealed class PillStates(Registry<PillState> registry, WindowsPresentationSettings presentation, Dispatcher dispatcher)
{
    /// <summary>Nothing happens, and what is behind every state.</summary>
    public const string Rest = "rest";
    /// <summary>A <see cref="PillState"/> that is no state: the clock in the line.</summary>
    public const string ClockId = "clock";
    const string Playing = "playing", Calendar = "\uE787";

    readonly List<PillState> _hooked = [];
    DispatcherTimer? _midnight;
    bool _on, _queued, _song;

    public string State { get; private set; } = Rest;
    public string Glyph { get; private set; } = Calendar;
    public string Text { get; private set; } = "";
    /// <summary>"10:24", or empty without one.</summary>
    public string Clock { get; private set; } = "";

    /// <summary>Anything above is new. UI thread, once for everything that changed together.</summary>
    public event Action? Changed;
    /// <summary>After <see cref="Changed"/>: a state began (true), another song plays (true), or both.</summary>
    public event Action<bool, bool>? Began;

    /// <summary>Starts or stops following the modules.</summary>
    public void Follow(bool on)
    {
        if (_on == on) return;
        _on = on;
        if (on)
        {
            registry.Changed += Hook;
            Hook();
            Read();
            return;
        }
        registry.Changed -= Hook;
        foreach (var s in _hooked) { s.Changed -= Queue; s.Renewed -= Song; }
        _hooked.Clear();
        _midnight?.Stop();
        _midnight = null;
    }

    /// <summary>The user showed or hid a segment: a hidden one's states are never true.</summary>
    public void Refresh() { if (_on) Read(); }

    void Hook()
    {
        foreach (var s in registry.Items.Except(_hooked).ToList())
        {
            _hooked.Add(s);
            s.Changed += Queue;
            s.Renewed += Song;
        }
        Queue();
    }

    void Song() { _song = true; Queue(); }

    void Queue()
    {
        if (_queued || !_on) return;
        _queued = true;
        dispatcher.BeginInvoke(DispatcherPriority.Normal, () => { _queued = false; if (_on) Read(); }); // a song's title, artist and play state come one after the other
    }

    PillState? Find(string id) => registry.Find(id) is { On: true } s && presentation.SegmentVisible(s.Segment) ? s : null;

    void Read()
    {
        var now = PictureTheme.States.Select(Find).FirstOrDefault(s => s is not null);
        var next = (State: now?.Id ?? Rest, Glyph: now?.Glyph ?? Calendar, Text: now?.Text ?? DateTime.Now.ToString(L.T("shell.date-format"), UiCulture.Dates), Clock: Find(ClockId)?.Text ?? "");
        var began = next.State != State;
        var song = _song && next.State == Playing;
        _song = false;
        if (next.Clock.Length == 0) WaitForMidnight(); // with a clock every minute looks at the date
        if (next != (State, Glyph, Text, Clock))
        {
            (State, Glyph, Text, Clock) = next;
            Changed?.Invoke();
        }
        if (began || song) Began?.Invoke(began, song);
    }

    /// <summary>One timer a day, and only when there is no clock: the date of <see cref="Rest"/> is read again when the next day begins.</summary>
    void WaitForMidnight()
    {
        if (_midnight is null)
        {
            _midnight = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            _midnight.Tick += (_, _) => Read();
        }
        _midnight.Stop();
        _midnight.Interval = DateTime.Today.AddDays(1) - DateTime.Now + TimeSpan.FromSeconds(1);
        _midnight.Start();
    }
}
