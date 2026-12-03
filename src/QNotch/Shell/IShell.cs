using System.Windows.Interop;
using System.Windows.Media;

namespace QNotch.Shell;

/// <summary>The shell as seen by modules. Modules never read shell internals or window state directly. All members: UI thread only.</summary>
public interface IShell
{
    /// <summary>Notch window handle (for clipboard listeners, message hooks). Never the foreground window unless a text box has focus.</summary>
    nint Hwnd { get; }
    /// <summary>Add a message hook on the notch window (WM_CLIPBOARDUPDATE, WM_DISPLAYCHANGE, ...). Set handled=true only if you consumed the message.</summary>
    void AddHwndHook(HwndSourceHook hook);

    /// <summary>Id of the selected tab ("home", "media", ...), and its change event.</summary>
    string ActiveTab { get; }
    event Action<string>? TabChanged;
    /// <summary>Whether a registered tab is currently available for navigation.</summary>
    bool IsTabVisible(string tabId);
    /// <summary>Switch the panel to a tab id (opens nothing by itself).</summary>
    void SelectTab(string tabId);
    /// <summary>Opens the panel without taking the keyboard, optionally on a tab. Returns false in game mode (nothing opens).
    /// When the pointer is elsewhere the panel closes again after <paramref name="lingerMs"/> (at least the leave delay).</summary>
    bool TryOpenPanel(string? tabId = null, int lingerMs = 0);
    /// <summary>Opens the panel, optionally on a tab, and takes the keyboard like the toggle hotkey does: Esc or a click elsewhere
    /// closes it. Returns false in game mode. Only for an explicit summon by the user (a module hotkey).</summary>
    bool OpenPanelWithKeyboard(string? tabId = null);
    void ClosePanel();
    void OpenSettings(string? sectionId = null);

    /// <summary>Widens the collapsed pill for a moment to show one line in place of its segments ("api: Needs you"), for something the
    /// user should notice whatever app is in front. A newer peek replaces the shown one; disposing the handle ends it early. Shows
    /// nothing while the panel is open. Returns null in game mode, where the caller should stay quiet too (no sound).</summary>
    IDisposable? Peek(string glyph, string text, string brushKey, int ms = 4000);
    /// <summary>A peek with a drawn icon or a battery ring (<see cref="PeekContent"/>); otherwise like the text peek. Calling it again while
    /// the same caller's peek shows replaces it in place, and a ring then moves from its old level to the new one.</summary>
    IDisposable? Peek(PeekContent content, int ms = 4000);

    /// <summary>Game mode: the game bar replaces the pill while a fullscreen app is in front, and the event fires on entry (true) and exit
    /// (false). Only for work a game should never pay for, such as a radio scan; refresh rates still follow <c>SetCadence</c>.</summary>
    bool InGameMode { get; }
    event Action<bool>? GameModeChanged;

    /// <summary>The panel is pinned open (Settings, General).</summary>
    bool IsPinned { get; }
    /// <summary>The panel holds the keyboard: after an explicit summon or a click in a text box, never from hovering.</summary>
    bool HasKeyboard { get; }

    /// <summary>Keeps the panel open (no auto close on pointer leave or focus loss) until the returned handle is disposed.
    /// Use it around drag-out (DoDragDrop), file dialogs, menus and card drags.</summary>
    IDisposable HoldOpen();

    /// <summary>Files are being dragged over the notch. The shell opens the panel itself; a module may switch to its tab here.</summary>
    event Action? FileDragEntered;
    /// <summary>Files dropped anywhere on the panel that no element handled. Absolute paths. While nobody subscribes, the panel refuses file drops.</summary>
    event Action<string[]>? FilesDropped;
}

/// <summary>
/// What a peek shows: a glyph (or <paramref name="Icon"/>, a line icon drawn on a 16 px grid) in <paramref name="BrushKey"/>, the text, and
/// an optional <paramref name="Gauge"/>: a battery ring after the text, in place of trailing text, with no separator before it.
/// </summary>
public sealed record PeekContent(string Glyph, string Text, string BrushKey, PeekGauge? Gauge = null, Geometry? Icon = null);

/// <summary>A peek's ring: a level from 0 to 100, whether it charges (the arc is then the success colour, with a bolt before the ring),
/// and the ring's accessible name ("Battery 80%").</summary>
public sealed record PeekGauge(int Level, bool Charging, string Name);
