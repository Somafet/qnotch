using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Modules;
using QNotch.Shell.GameMode;
using QNotch.Theme;

namespace QNotch.Shell;

public enum ShellMode { Collapsed, Expanded, GameBar }

/// <summary>
/// Owns the shell state machine (Collapsed / Expanded / GameBar), hover timing, hotkeys, cadence and settings reactions.
/// The window is a dumb view; providers never see any of this except through <see cref="IShell"/>.
/// </summary>
public sealed class ShellController : IShell
{
    readonly NotchWindow _w;
    readonly SettingsStore _store;
    readonly Registry<TabDescriptor> _tabs;
    readonly Registry<SettingsSectionDescriptor> _sections;
    readonly Registry<SegmentDescriptor> _segments;
    // Kept alive for their event subscriptions.
    readonly EditModeController _editMode;
    readonly TabReorderController _tabReorder;
    readonly Dictionary<string, Border> _tabViews = new();
    readonly Dictionary<string, RadioButton> _tabButtons = new();
    DispatcherTimer? _dwell, _leave;
    ICadenceAware[] _cadenceAware = [];
    ShellMode _mode;
    bool _hovering, _fileDrag, _built, _wasExpandedBeforeGame, _hoverQuiet, _glancePressed;
    int _holds;
    string _activeTab = "home";

    public ShellController(NotchWindow window, GeneralSettings settings, SettingsStore store, Shortcuts shortcuts, ForegroundWatcher foreground,
        CardLayout layout, Registry<TabDescriptor> tabs, Registry<SettingsSectionDescriptor> sections, Registry<SegmentDescriptor> segments,
        Registry<QuickActionDescriptor>? quickActions = null, Registry<DropSourceDescriptor>? drops = null, Registry<PillState>? states = null, Moments? moments = null, PetChoice? pets = null)
    {
        _w = window; _general = settings; _store = store; _shortcuts = shortcuts; _foreground = foreground;
        _layout = layout; _tabs = tabs; _sections = sections; _segments = segments;
        QuickActions = quickActions ?? new();
        Drops = drops ?? new();
        Presentation = store.Get<WindowsPresentationSettings>("windows-presentation");
        Presentation.Changed += ApplyPresentation;
        States = new PillStates(states ?? new(), Presentation, window.Dispatcher);
        Pet = new PetState(States, moments);
        _pets = pets;
        _vm = new ShellViewModel(settings, () => OpenSettings());
        _w.DataContext = _vm;
        GameMode = new GameModeController(this, store, foreground, segments);
        _editMode = new EditModeController(this, layout);
        Follower = new PetFollower(this, window, Pet, _editMode);
        _tabReorder = new TabReorderController(this, window);
        Swipe = new TabSwipe(window, this);
        TabsTakeKeyboard = !store.ReadOnly;
        Nudge = new NotchNudge(window, this, settings, store, foreground);
        Room = new TitleBarRoom(window, this, Nudge, settings, foreground);
        Displays = new AllDisplays(window, this, settings, segments);
    }

    readonly ShellViewModel _vm;
    readonly Shortcuts _shortcuts;
    readonly CardLayout _layout;
    readonly GeneralSettings _general;
    readonly ForegroundWatcher _foreground;
    public nint Hwnd => _w.Hwnd;
    public nint Monitor => _w.MonitorHandle;
    public ShellMode Mode => _mode;
    public string ActiveTab => _activeTab;
    public WindowsPresentationSettings Presentation { get; }
    /// <summary>The state the pill is in, while the style uses states.</summary>
    internal PillStates States { get; }
    /// <summary>The pet on the notch (spec/pets.md).</summary>
    internal PetState Pet { get; }
    readonly PetChoice? _pets;
    /// <summary>Moves the pet onto a slider or with a card (spec/pets.md, Following).</summary>
    internal PetFollower Follower { get; }
    /// <summary>Home, once the panel was built.</summary>
    internal HomeView? HomeView => _tabViews.TryGetValue("home", out var home) && home.Child is HomeView view ? view : null;
    internal Registry<QuickActionDescriptor> QuickActions { get; }
    internal Registry<DropSourceDescriptor> Drops { get; }
    DropScreen? _drop;
    public bool IsTabVisible(string id) => _tabs.Find(id) is not null && Presentation.TabVisible(id);
    public event Action<ShellMode>? ModeChanged;
    public event Action<bool>? GameModeChanged;
    public bool InGameMode => _mode == ShellMode.GameBar;
    public event Action? EditModeChanged;
    public event Action<string>? TabChanged;
    public event Action? FileDragEntered;
    public event Action<string[]>? FilesDropped;

    /// <summary>Title, fullscreen and display changes of top-level windows (Game mode, making room for tabs). Started on first use.</summary>
    internal ShellHookWatcher ShellHook { get; } = new();
    /// <summary>Game mode: detection, override and the game bar. Started by App after the first frame.</summary>
    internal GameModeController GameMode { get; }
    /// <summary>Moving the notch sideways (grab and fling, remembered per app).</summary>
    internal NotchNudge Nudge { get; }
    /// <summary>Making room for tabs (spec/notch-position.md).</summary>
    internal TitleBarRoom Room { get; }
    /// <summary>The tucked line waits at least this long before a hover opens the panel, so a quick click on a tab under it never does.</summary>
    internal const int TuckedHoverMs = 400;
    /// <summary>The pill on every display (spec/all-displays.md).</summary>
    internal AllDisplays Displays { get; }
    /// <summary>Swiping between tabs (spec/panel-tabs.md).</summary>
    internal TabSwipe Swipe { get; }
    internal System.Windows.Threading.Dispatcher Dispatcher => _w.Dispatcher;

    public bool IsPinned => _general.Pinned;
    public bool HasKeyboard => _w.HasKeyboard;
    public bool IsEditMode { get => _vm.IsEditMode; set => _vm.IsEditMode = value && _mode == ShellMode.Expanded; }

    // ---------- startup ----------

    bool _started;

    /// <summary>Declares the shell's own shortcuts. Called before the welcome tour (it shows and changes the toggle gesture) and before any
    /// module, so the shell's keys win a clash. They do nothing until <see cref="Start"/>.</summary>
    public void AddShortcuts()
    {
        _shortcuts.Add("toggle", L.T("shell.toggle-panel"), L.T("shell.opens-or-closes-the-panel-and"), _general.ToggleHotkey, ToggleFromUser, 0, allowDuringInput: true);
        _shortcuts.Add("gamemode", L.T("shell.cycle-game-mode"), L.T("shell.auto-force-on-force-off"), _general.GameModeHotkey, () => { if (_started) GameMode.CycleOverride(); }, 10, allowDuringInput: true);
    }

    static readonly ShortcutGroup TabKeys = new(L.T("shell.tabs"), L.T("shell.opens-the-panel-on-that-tab"));
    readonly List<(string Tab, Shortcut Key)> _tabKeys = [];
    bool _keepEmptyTab;

    /// <summary>Declares an unbound shortcut per tab, in strip order. Called once, after every module registered its tabs. A tab whose
    /// module declared a shortcut under the tab's own id already has one.</summary>
    internal void AddTabShortcuts()
    {
        var order = 1000;
        foreach (var t in OrderedTabs())
        {
            if (_shortcuts.Find(t.Id) is not null) continue;
            var id = t.Id;
            _tabKeys.Add((id, _shortcuts.Add($"tab.{id}", L.T("shell.open", t.Title), "", "", () => ToggleTabFromHotkey(id), order++, IsTabVisible(id), allowDuringInput: true, group: TabKeys)));
        }
    }

    /// <summary>Opens the panel on the tab with the keyboard, even when the tab is empty because the user asked for it by name. On that tab already, closes.</summary>
    void ToggleTabFromHotkey(string id)
    {
        if (!_started || _mode == ShellMode.GameBar || _drop is { IsShown: true } || !IsTabVisible(id)) return;
        if (_mode == ShellMode.Expanded && _activeTab == id) { QNotch.Core.Analytics.Track("shell", "close_panel"); ClosePanel(); return; }
        if (_mode == ShellMode.Collapsed) QNotch.Core.Analytics.Track("shell", "open_panel");
        QNotch.Core.Analytics.Track("shell", "select_tab", target: id);
        _keepEmptyTab = true;
        try { OpenPanelWithKeyboard(id); }
        finally { _keepEmptyTab = false; }
    }

    public void Start()
    {
        _strips = new SegmentStrips(_segments, Presentation, _w.PillStrip, _w.GlanceStrip, any => { _anyGlance = any; UpdateGlance(); });
        _w.PillStrip.SizeChanged += (_, _) => _w.InvalidatePill(); // content changed (segment data): re-measure once, coalesced
        _w.CardUnderPet = () => _activeTab == "home" && HomeView is { HasCardAtTop: true };
        if (_pets is not null)
        {
            Pet.Wear(_pets.Current);
            _pets.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PetChoice.Current)) WearPet(_pets.Current); };
        }
        _w.ShowPet(Pet);
        ApplyStyle();
        ThemeManager.StyleChanged += ApplyStyle;
        _w.InitPill();
        _w.SetMonitor(_general.MonitorIndex);
        Nudge.Start();
        LoadProfile();
        _vm.MotionEnabled = Motion.Enabled;

        _w.HoverEntered += OnHoverEnter;
        _w.HoverLeft += OnHoverLeave;
        _w.EscPressed += () => Motion.FromKeyboard(ClosePanel);
        _w.KeyboardFocusLost += KeyboardFocusLost;
        // The glance strip, and what of a pet hangs out of the pill, open on a click too: a press and its release on it.
        foreach (var part in new UIElement[] { _w.Glance, _w.PetView! })
        {
            part.MouseLeftButtonDown += (_, e) => _glancePressed = !e.Handled;
            part.MouseLeftButtonUp += (_, e) =>
            {
                if (!_glancePressed || e.Handled) return;
                _glancePressed = false;
                e.Handled = true;
                OpenFromClick();
            };
            part.MouseLeave += (_, _) => _glancePressed = false;
        }
        // In the open panel the pet is in it: the pointer on the pet is on the panel.
        _w.PetView!.MouseEnter += (_, _) => { if (!_w.PetView.Opened) OnHoverEnter(); };
        _w.PetView.MouseLeave += (_, _) => { if (!_w.PetView.Opened) OnHoverLeave(); };
        _w.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
            _shortcuts.InputCaptured = _w.HasKeyboard && e.NewFocus is IExclusiveKeyboardInput));
        _w.FileDragOver += OnFileDragOver;
        _w.DragLeft += OnHoverLeave;
        _w.FilesDropped += files =>
        {
            _fileDrag = false;
            try { FilesDropped?.Invoke(files); } catch (Exception ex) { Log.Error("FilesDropped handler failed", ex); }
        };
        _w.DragEnded += () => { _fileDrag = false; HideDropScreen(); };

        _general.PropertyChanged += OnSetting;
        _layout.Changed += () => _store.Save("general", _general);
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ShellViewModel.IsEditMode)) return;
            EditModeChanged?.Invoke();
            _w.PetView!.Editing = _vm.IsEditMode;
            Pet.Play(_vm.IsEditMode ? "edit-started" : "edit-ended");
            if (!_vm.IsEditMode && !_hovering) StartLeave();
        };
        Motion.Changed += () => { _vm.MotionEnabled = Motion.Enabled; if (!Motion.Enabled) IsEditMode = false; };
        _foreground.Changed += h =>
        {
            if (h != _w.Hwnd) { _w.ReassertTopmost(); Displays.ReassertTopmost(); }
            if (!Ours(h)) _otherForeground = h;
        };
        _w.Source.AddHook(SettingsHook);
        _w.Source.AddHook(Swipe.Hook);
        _started = true;

        _w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            Displays.Start();
            Room.Start();
            EnsurePanelBuilt();
            if (_general.Pinned) OpenPanel();
            MemoryTrim.Schedule(4000);
        });
    }

    public void SetCadenceAware(IEnumerable<ICadenceAware> modules)
    {
        _cadenceAware = modules.ToArray();
        NotifyCadence();
    }

    void NotifyCadence()
    {
        var c = _mode == ShellMode.Expanded ? Cadence.Fast : Cadence.Slow;
        foreach (var m in _cadenceAware)
        {
            try { m.SetCadence(c); } catch (Exception ex) { Log.Error($"SetCadence failed in {m.GetType().Name}", ex); }
        }
    }

    void SetMode(ShellMode m)
    {
        if (_mode == m) return;
        var (game, was) = (_mode == ShellMode.GameBar, _mode);
        _mode = m;
        if (_record is not null) _record.Running = m == ShellMode.Expanded;
        if (m == ShellMode.Expanded) Pet.Play("panel-opened");
        else if (was == ShellMode.Expanded) Pet.Play("panel-closed");
        if (m != ShellMode.Expanded) _shortcuts.InputCaptured = false;
        _peek?.Dispose(); // the panel or the game bar takes over the pill: a peek never comes back afterwards
        UpdateGlance();
        ModeChanged?.Invoke(m);
        if (game != (m == ShellMode.GameBar)) GameModeChanged?.Invoke(!game);
        NotifyCadence();
    }

    // ---------- pill and glance: hosted segments ----------

    SegmentStrips? _strips;
    bool _anyGlance;

    void ApplyPresentation()
    {
        _store.Save("windows-presentation", Presentation);
        foreach (var (tab, key) in _tabKeys) _shortcuts.Enable(key, IsTabVisible(tab));
        States.Refresh();
        _strips?.Sync();
        Displays.SyncSegments();
        _w.InvalidatePill(exact: true);
        if (!_built) return;
        foreach (var (id, button) in _tabButtons) button.Visibility = IsTabVisible(id) ? Visibility.Visible : Visibility.Collapsed;
        SpaceTabs();
        if (!IsTabVisible(_activeTab)) SelectTab("home");
        else UpdateTabIndicator(false);
        if (!IsTabVisible(_general.LastTab)) _general.LastTab = "home";
    }

    PictureTheme? _pictures;
    RecordPlayer? _record;
    bool _styled;
    ThemeLevel? _level;
    IDisposable? _reading;

    /// <summary>The style is another one: what the pill shows and what plays the song in Now playing (spec/picture-themes.md). Nothing of it without a picture theme.</summary>
    void ApplyStyle()
    {
        var pictures = ThemeManager.Style?.Pictures;
        // Contrast can change while the picture theme stays the same.
        var level = pictures?.Level is { } colors && !ThemeManager.ContrastIsOn ? colors : null;
        if (_level != level)
        {
            _reading?.Dispose();
            _level = level;
            _reading = level is null ? null : States.Watch<PillLevel?>("level", ShowLevel);
            if (level is null) ShowLevel(null);
        }
        if (_styled && ReferenceEquals(pictures, _pictures)) return;
        (_styled, _pictures) = (true, pictures);
        _record?.Dispose();
        _record = pictures?.Record is not { } r ? null
            : new(States, r.Plan, r.Width, r.Height, pictures.Pictures[r.Picture].Image, pictures.Pictures[r.Plan.Arm].Image, () => Environment.TickCount64, inNowPlaying: true) { Running = _mode == ShellMode.Expanded };
        FillPill();
    }

    /// <summary>Another pet, or none (spec/pets.md).</summary>
    internal void WearPet(Pet? pet)
    {
        if (ReferenceEquals(pet, Pet.Pet)) return;
        if (pet is not null) States.Follow(true); // so it begins with the state now
        Pet.Wear(pet);
        FillPill();
    }

    /// <summary>What the pill shows and its room, on every display, for the style and the pet there are now.</summary>
    void FillPill()
    {
        var plan = _pictures?.Pill ?? PillPlan.Usual;
        States.Follow(plan.Line || Pet.Pet is not null);
        _strips!.SetPlan(plan, States, NotchWindow.PillMargin(Pet.Pet));
        _w.SetPetRoom(Pet.Pet);
        foreach (var (id, slot) in _tabViews)
            if (_tabs.Find(id) is { } tab) slot.Padding = RoomAbove(tab);
        Displays.ApplyStyle(plan);
    }

    /// <summary>What plays the song in Now playing, for a style that brings it (for checks).</summary>
    internal RecordPlayer? Record => _record;

    void ShowLevel(PillLevel? reading)
    {
        _w.GlassSheen.Level = reading is { } value && _level is { } colors
            ? new LevelFill(colors, value.Fraction, value.Bubbles) : null;
        Displays.SyncLevel();
    }

    /// <summary>Another tab shows, or the cards changed: there may be a card under the pet now, or no longer.</summary>
    internal void PanelContentMoved() => _w.SyncPet();

    void UpdateGlance() => _vm.ShowGlance = _mode == ShellMode.Collapsed && _anyGlance;

    // ---------- panel open / close ----------

    public void OpenPanel()
    {
        if (_mode != ShellMode.Collapsed) return;
        EnsurePanelBuilt();
        // Never reopen on a tab with nothing to show (a file drag selects the empty Files tab on purpose).
        if (!_fileDrag && !_keepEmptyTab && IsTabEmpty(_activeTab)) SelectTab("home");
        StopTimers();
        MemoryTrim.PanelOpened();
        var now = DateTime.Now;
        _vm.DateText = now.ToString(L.T("shell.date-format"), UiCulture.Dates);
        SetMode(ShellMode.Expanded);
        Displays.WhenArrived(AnimateOpen);
    }

    void AnimateOpen() { if (_mode == ShellMode.Expanded) _w.SetOpen(true); }

    bool IsTabEmpty(string id)
    {
        try { return _tabs.Find(id)?.IsEmpty?.Invoke() == true; }
        catch (Exception ex) { Log.Error($"Tab '{id}' IsEmpty failed", ex); return false; }
    }

    public void ClosePanel()
    {
        if (_mode != ShellMode.Expanded) return;
        StopTimers();
        IsEditMode = false;
        HideDropScreen();
        _w.DisableKeyboard();
        SetMode(ShellMode.Collapsed);
        _w.SetOpen(false);
        MemoryTrim.AfterPanelClose();
    }

    public bool TryOpenPanel(string? tabId = null, int lingerMs = 0) => Open(Displays.UnderPointer, tabId, lingerMs);

    bool Open(string? display, string? tabId, int lingerMs)
    {
        if (_mode == ShellMode.GameBar) return false;
        if (tabId is not null && !IsTabVisible(tabId)) return false;
        var open = _mode == ShellMode.Collapsed;
        if (open) EnsurePanelBuilt();
        if (tabId is not null) SelectTab(tabId);
        if (!open) return true;
        Displays.MoveTo(display);
        OpenPanel();
        // Nobody hovered: without this the panel would stay open until the pointer visits it.
        if (!_w.IsPointerOver()) StartLeave(Math.Max(lingerMs, _general.LeaveDelayMs));
        return true;
    }

    public IDisposable? Peek(string glyph, string text, string brushKey, int ms = 4000) => Peek(new PeekContent(glyph, text, brushKey), ms);

    public IDisposable? Peek(PeekContent content, int ms = 4000)
    {
        if (_mode == ShellMode.GameBar) return null;
        if (_mode != ShellMode.Collapsed) return new PeekHandle(null);
        // A newer peek takes over the shown one in place (no flash back to the segments): the old handle just goes stale.
        PeekHandle h = null!;
        h = _peek = new PeekHandle(() =>
        {
            if (_peek != h) return;
            _peekTimer!.Stop();
            _peek = null;
            ShowPeek(null);
        });
        if (_peekTimer is null)
        {
            _peekTimer = new DispatcherTimer(DispatcherPriority.Normal, _w.Dispatcher);
            _peekTimer.Tick += (_, _) => _peek?.Dispose();
        }
        _peekTimer.Stop();
        _peekTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(ms, 1000, 10000));
        ShowPeek(content);
        _peekTimer.Start();
        return h;
    }

    void ShowPeek(PeekContent? content)
    {
        _w.ShowPeek(content);
        Displays.ShowPeek(content);
    }

    PeekHandle? _peek;
    DispatcherTimer? _peekTimer;

    sealed class PeekHandle(Action? end) : IDisposable
    {
        Action? _end = end;
        public void Dispose() { var e = _end; _end = null; e?.Invoke(); }
    }

    public bool OpenPanelWithKeyboard(string? tabId = null) => OpenWithKeyboard(Displays.UnderPointer, tabId);

    bool OpenWithKeyboard(string? display, string? tabId)
    {
        if (!Open(display, tabId, 0)) return false;
        _leave?.Stop();
        _w.EnableKeyboard();
        FocusActiveInput();
        return true;
    }

    /// <summary>Hotkey and tray: an explicit summon also takes keyboard focus, so Esc works and a click elsewhere dismisses.</summary>
    internal void ToggleFromUser()
    {
        if (!_started || _mode == ShellMode.GameBar) return;
        QNotch.Core.Analytics.Track("shell", "open_panel", "ui");
        if (_mode == ShellMode.Expanded) { QNotch.Core.Analytics.Track("shell", "close_panel", "ui"); ClosePanel(); return; }
        Displays.MoveTo(Displays.UnderPointer);
        OpenPanel();
        _w.EnableKeyboard();
        FocusActiveInput();
    }

    void FocusActiveInput()
    {
        if (_tabViews.TryGetValue(_activeTab, out var slot) && slot.Child is IPanelKeyboardInput input) input.FocusInput();
        _shortcuts.InputCaptured = _w.HasKeyboard && Keyboard.FocusedElement is IExclusiveKeyboardInput;
    }

    public void RequestKeyboardFocus() => _w.EnableKeyboard();

    public void OpenSettings(string? sectionId = null) { QNotch.Core.Analytics.Track("shell", "open_settings", target: sectionId == "updates" ? "about" : sectionId ?? "general");  SettingsWindow.Show(_sections, _general, sectionId); }

    public IDisposable HoldOpen()
    {
        _holds++;
        _leave?.Stop();
        return new Hold(this);
    }

    sealed class Hold(ShellController s) : IDisposable
    {
        bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            s._holds--;
            // WPF hover state is stale after a drag or modal dialog: ask the OS where the pointer is.
            s._hovering = s._w.IsPointerOver();
            if (!s._hovering) s.StartLeave();
        }
    }

    // ---------- hover ----------

    bool OpensOnClick => _general.OpenOn == PanelOpenTrigger.Click;
    long _focusClosedAt = long.MinValue / 2;

    /// <summary>Tray left click. With Open on Click the press on the tray already took the focus and closed the panel
    /// (<see cref="KeyboardFocusLost"/>), so this release must not open it again.</summary>
    internal void ToggleFromTray()
    {
        if (_mode == ShellMode.Collapsed && Environment.TickCount64 - _focusClosedAt < 1000) return;
        ToggleFromUser();
    }

    /// <summary>The window gave up the keyboard (it was deactivated). The smoke test calls it after <see cref="NotchWindow.DisableKeyboard"/>, as Deactivated does.</summary>
    internal void KeyboardFocusLost()
    {
        _shortcuts.InputCaptured = false;
        if (OpensOnClick)
        {
            // Focus went elsewhere (a click outside, another app): close now, without the leave grace period, wherever the pointer is.
            _hovering = false;
            if (!CanAutoClose) return;
            ClosePanel();
            _focusClosedAt = Environment.TickCount64;
        }
        else if (!_w.IsPointerOver()) { _hovering = false; StartLeave(); }
    }

    /// <summary>A plain click on the pill or the glance strip (a release without a drag). With Open on Click it is the only way the
    /// pointer opens the panel, so it takes the keyboard: Esc, the hotkey or a click outside closes it, and leaving never does.</summary>
    internal void OpenFromClick()
    {
        if (!_started || _mode != ShellMode.Collapsed) return;
        QNotch.Core.Analytics.Track("shell", "open_panel", "ui");
        if (OpensOnClick) OpenWithKeyboard(null, null);
        else OpenPanel();
    }

    // ---------- satellites ----------

    DispatcherTimer? _satelliteDwell;

    internal void SatelliteHover(Satellite s, bool over)
    {
        _satelliteDwell?.Stop();
        if (over && !_hoverQuiet && !OpensOnClick) Start(ref _satelliteDwell, HoverDwell(s.Tucked), () => UseSatellite(s, click: false, stay: !CanAutoClose));
    }

    internal void SatelliteClick(Satellite s) => UseSatellite(s, click: true, stay: false);

    nint _otherForeground;
    static bool Ours(nint hwnd) => Native.GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == Environment.ProcessId;

    /// <summary>Assistive technology pressed a satellite. Windows made the satellite the foreground window for that: give it back first.</summary>
    internal void SatellitePressed(Satellite s)
    {
        if (!_w.HasKeyboard && Ours(Native.GetForegroundWindow()) && Native.IsWindowVisible(_otherForeground)) Native.SetForegroundWindow(_otherForeground);
        SatelliteClick(s);
    }

    /// <summary>Files are dragged over a satellite. A drag that started in the panel holds it where it is.</summary>
    internal bool SatelliteDrag(Satellite s, bool enter, string[] files)
    {
        if (_holds > 0) return false;
        var accepted = OnFileDragOver(enter, files, s);
        if (_fileDrag && _satelliteDwell?.IsEnabled != true && !Displays.Moving) Start(ref _satelliteDwell, _general.HoverDwellMs, () => UseSatellite(s, click: false, stay: false));
        return accepted;
    }

    internal void SatelliteDragLeft() => _satelliteDwell?.Stop();

    /// <summary>Opens the panel on the satellite's display, or moves the open panel there (spec/all-displays.md, Opening and moving the panel).
    /// <paramref name="stay"/>: an open panel stays where it is.</summary>
    void UseSatellite(Satellite s, bool click, bool stay)
    {
        _satelliteDwell?.Stop();
        if (!_started || _mode == ShellMode.GameBar || Nudge.Held) return;
        var display = s.Display.Device;
        if (_mode == ShellMode.Collapsed)
        {
            QNotch.Core.Analytics.Track("shell", "open_panel", "ui");
            if (click && OpensOnClick) { OpenWithKeyboard(display, null); return; }
            Displays.MoveTo(display);
            OpenPanel();
        }
        else if (!stay && _holds == 0 && !_vm.IsEditMode)
        {
            Displays.MoveTo(display);
            Displays.WhenArrived(AnimateOpen);
        }
    }

    /// <summary>The panel arrived on another display: the pointer may have left meanwhile.</summary>
    internal void Arrived()
    {
        _hovering = _w.IsPointerOver();
        if (!_hovering && _leave?.IsEnabled != true) StartLeave();
    }

    int HoverDwell(bool tucked) => tucked ? Math.Max(_general.HoverDwellMs, TuckedHoverMs) : _general.HoverDwellMs;

    void OnHoverEnter()
    {
        _hovering = true;
        _leave?.Stop();
        if (_mode == ShellMode.Collapsed && !_hoverQuiet && !OpensOnClick) Start(ref _dwell, HoverDwell(_w.Tucked), () => { QNotch.Core.Analytics.Track("shell", "open_panel", "ui"); OpenPanel(); });
    }

    /// <summary>While the pill is pressed or sliding (NotchNudge), the pointer being over it does not open the panel.</summary>
    internal void SuppressHover(bool on)
    {
        _hoverQuiet = on;
        if (!on) return;
        _dwell?.Stop();
        _satelliteDwell?.Stop();
    }

    /// <summary>Smoke test: the pointer entered or left the surface, as the window reports it.</summary>
    internal void Hover(bool over) { if (over) OnHoverEnter(); else OnHoverLeave(); }

    void OnHoverLeave()
    {
        _hovering = false;
        _dwell?.Stop();
        StartLeave();
    }

    /// <summary>Files are over the notch. With drop sources registered the drop screen lists where they can go and only its tiles take the
    /// drop; without any, a drop anywhere goes to <see cref="FilesDropped"/>. Returns whether an untaken drop goes there.</summary>
    bool OnFileDragOver(bool enter, string[] files) => OnFileDragOver(enter, files, null);

    bool OnFileDragOver(bool enter, string[] files, Satellite? satellite)
    {
        var screen = Drops.Items.Count > 0;
        if ((!screen && FilesDropped is null) || _mode == ShellMode.GameBar) return false;
        _hovering = true;
        _leave?.Stop();
        if (satellite is null && _mode == ShellMode.Collapsed && _dwell?.IsEnabled != true) Start(ref _dwell, _general.HoverDwellMs, () => { QNotch.Core.Analytics.Track("shell", "open_panel", "ui"); OpenPanel(); });
        if (!_fileDrag)
        {
            _fileDrag = true;
            if (screen) ShowDropScreen(files);
            try { FileDragEntered?.Invoke(); } catch (Exception ex) { Log.Error("FileDragEntered handler failed", ex); }
        }
        // The source app may name the files only after the first enter.
        else if (screen && enter && files.Length > 0 && _drop is { IsShown: true } d && d.FileCount == 0) ShowDropScreen(files);
        return !screen && FilesDropped is not null;
    }

    /// <summary>Shows the drop screen for <paramref name="files"/> (built on first use). It shows inside the panel, so it is seen once the panel opens.</summary>
    internal void ShowDropScreen(IReadOnlyList<string> files)
    {
        EnsurePanelBuilt();
        if (_drop is null)
        {
            _drop = new DropScreen(Drops);
            _drop.Dropped += (target, paths) =>
            {
                _fileDrag = false;
                IsEditMode = false;
                try { target.Drop(paths); } catch (Exception ex) { Log.Error($"Drop target '{target.Id}' failed", ex); }
            };
            _drop.ShownChanged += _w.CoverPanel;
            _w.DropLayer.Children.Add(_drop);
        }
        _drop.Show(files);
    }

    internal void HideDropScreen() => _drop?.Hide();

    /// <summary>Smoke test: what the window reports for a file drag entering, and for one that ended without a drop.</summary>
    internal void FileDrag(string[] files) => OnFileDragOver(true, files);
    internal void FileDragEnd() { _fileDrag = false; HideDropScreen(); OnHoverLeave(); }
    internal DropScreen? DropView => _drop;

    bool CanAutoClose => _mode == ShellMode.Expanded && !_general.Pinned && !_w.HasKeyboard && _holds == 0 && !_vm.IsEditMode;

    void StartLeave(int? ms = null)
    {
        if (!CanAutoClose) return;
        Start(ref _leave, ms ?? _general.LeaveDelayMs, () =>
        {
            _fileDrag = false;
            if (!_hovering && CanAutoClose && !_w.IsPointerOver()) ClosePanel();
        });
    }

    void Start(ref DispatcherTimer? t, int ms, Action action)
    {
        if (t is null)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Input);
            timer.Tick += (_, _) => { timer.Stop(); ((Action)timer.Tag!)(); };
            t = timer;
        }
        t.Stop();
        t.Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        t.Tag = action;
        t.Start();
    }

    void StopTimers() { _dwell?.Stop(); _leave?.Stop(); }

    // ---------- game bar plumbing ----------

    internal void SetGameBarActive(bool active)
    {
        if (active == (_mode == ShellMode.GameBar)) return;
        if (active)
        {
            _wasExpandedBeforeGame = _mode == ShellMode.Expanded;
            StopTimers();
            IsEditMode = false;
            _w.DisableKeyboard();
            _w.EnterGameBar();
            _w.SetClickThrough(true);
            SetMode(ShellMode.GameBar);
        }
        else
        {
            _w.SetClickThrough(false);
            _w.ExitGameBar();
            SetMode(ShellMode.Collapsed);
            if (_wasExpandedBeforeGame && _general.Pinned) OpenPanel();
        }
    }

    internal void SetGameBarView(UIElement? view) => _w.SetGameBarView(view);
    internal void SetGameBarLayout(double height, double opacity, double offsetX, double offsetY) => _w.SetGameBarLayout(height, opacity, offsetX, offsetY);
    public void AddHwndHook(HwndSourceHook hook) => _w.Source.AddHook(hook);

    // ---------- tabs ----------

    void EnsurePanelBuilt()
    {
        if (_built) return;
        _built = true;
        foreach (var action in QuickActions.Items.Reverse())
        {
            try { _w.PanelActions.Children.Insert(0, action.Factory()); }
            catch (Exception ex) { Log.Error($"Quick action '{action.Id}' failed", ex); }
        }
        var strip = _w.TabStrip;
        foreach (var t in OrderedTabs())
        {
            var id = t.Id;
            var rb = new RadioButton { Style = (Style)Application.Current.FindResource("TabButton"), Content = t.Glyph, ToolTip = t.Title, GroupName = "tabs", Tag = id };
            System.Windows.Automation.AutomationProperties.SetAutomationId(rb, $"tab-{id}");
            rb.Click += (_, _) => { QNotch.Core.Analytics.Track("shell", "select_tab", target: id); SelectTab(id); };
            rb.Checked += (_, _) => SelectTab(id);
            strip.Children.Add(rb);
            _tabButtons[id] = rb;
            rb.Visibility = IsTabVisible(id) ? Visibility.Visible : Visibility.Collapsed;
        }
        SpaceTabs();
        SelectTab(IsTabVisible(_general.LastTab) ? _general.LastTab : "home");
        _w.WarmUpPanel();
        _w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, PrebuildNext);
    }

    /// <summary>Builds one remaining tab per idle slot; when all exist, lays the whole panel out once (inactive tabs are Hidden, so they get layout).</summary>
    void PrebuildNext()
    {
        var next = _tabs.Items.FirstOrDefault(t => !_tabViews.ContainsKey(t.Id));
        if (next is null) { if (_mode != ShellMode.Expanded) _w.WarmUpPanel(); return; }
        EnsureView(next);
        _w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, PrebuildNext);
    }

    Border EnsureView(TabDescriptor t)
    {
        if (_tabViews.TryGetValue(t.Id, out var slot)) return slot;
        FrameworkElement v;
        try { v = t.Factory(); }
        catch (Exception ex)
        {
            Log.Error($"Tab '{t.Id}' failed to build", ex);
            v = Placeholder.Create(Glyphs.Warning, t.Title, L.T("shell.this-tab-failed-to-load-see"));
        }
        // Shell-owned slot: the fade/slide transition never touches the module's own element.
        slot = new Border { Child = v, Visibility = Visibility.Hidden, RenderTransform = new TranslateTransform(), Padding = RoomAbove(t) };
        _tabViews[t.Id] = slot;
        _w.TabHost.Children.Add(slot);
        return slot;
    }

    /// <summary>A tab whose text begins at its very top begins lower with a pet, so what hangs below its feet covers none of it.</summary>
    Thickness RoomAbove(TabDescriptor t) => new(0, t.TextAtTop && Pet.Pet is not null ? PetLayer.TextRoom : 0, 0, 0);

    public void SelectTab(string id)
    {
        if (!IsTabVisible(id)) return;
        var t = _tabs.Find(id);
        if (t is null) return;
        var slot = EnsureView(t);
        var changed = id != _activeTab || slot.Visibility != Visibility.Visible;
        if (id != _activeTab && _tabViews.TryGetValue(_activeTab, out var previous) && previous.IsKeyboardFocusWithin)
        {
            if (_w.HasKeyboard) Keyboard.Focus(_w); else Keyboard.ClearFocus();
        }
        foreach (var (k, el) in _tabViews) el.Visibility = k == id ? Visibility.Visible : Visibility.Hidden;
        if (_tabButtons.TryGetValue(id, out var rb) && rb.IsChecked != true) rb.IsChecked = true;
        // A tab a keyboard shortcut chose appears at once (spec/ui-conventions.md, Motion).
        UpdateTabIndicator(changed && !Motion.Instant, id);
        if (changed && _mode == ShellMode.Expanded && !Motion.Instant) FadeIn(slot);
        else if (Motion.Instant)
        {
            slot.BeginAnimation(UIElement.OpacityProperty, null);
            ((TranslateTransform)slot.RenderTransform).BeginAnimation(TranslateTransform.YProperty, null);
        }
        _vm.IsHomeSelected = id == "home";
        if (id != "home") IsEditMode = false;
        _general.LastTab = id;
        if (id == _activeTab) return;
        _activeTab = id;
        PanelContentMoved();
        TabChanged?.Invoke(id);
        if (_mode == ShellMode.Expanded && TabsTakeKeyboard && (!_swiping || _w.HasKeyboard) && slot.Child is IPanelKeyboardInput) { _w.EnableKeyboard(); FocusActiveInput(); }
    }

    bool _swiping;

    /// <summary>Selecting a tab with its own input takes the keyboard. Off in a diagnostic run, except while the tab-swipe check needs it.</summary>
    internal bool TabsTakeKeyboard { get; set; }

    /// <summary>A sideways swipe over the panel (spec/panel-tabs.md): does what a click on the neighbouring tab does, except that it never
    /// gives the panel the keyboard. Past the first or last tab it does nothing.</summary>
    internal void SwipeTab(int step)
    {
        var shown = _w.TabStrip.Children.OfType<FrameworkElement>().Where(b => b.Visibility == Visibility.Visible).Select(b => (string)b.Tag).ToList();
        if (SwipeGesture.Neighbour(shown, _activeTab, step) is not { } id) return;
        QNotch.Core.Analytics.Track("shell", "select_tab", "gesture", id);
        _swiping = true; // selecting checks the tab's button, which selects again: the flag covers both
        try { SelectTab(id); }
        finally { _swiping = false; }
    }

    /// <summary>Registered tabs in strip order: the saved order first, then the rest by their default Order.</summary>
    IEnumerable<TabDescriptor> OrderedTabs()
    {
        var byId = _tabs.Items.ToDictionary(t => t.Id);
        foreach (var id in _general.TabOrder)
            if (byId.Remove(id, out var t)) yield return t;
        foreach (var t in _tabs.Items)
            if (byId.ContainsKey(t.Id)) yield return t;
    }

    void SpaceTabs()
    {
        var count = _w.TabStrip.Children.OfType<FrameworkElement>().Count(b => b.Visibility == Visibility.Visible);
        var width = count >= 8 ? 32d : NotchWindow.TabW;
        var i = 0;
        foreach (FrameworkElement child in _w.TabStrip.Children)
        {
            child.Width = width;
            child.Margin = new Thickness(child.Visibility != Visibility.Visible || i++ == 0 ? 0 : 2, 0, 0, 0);
        }
        _w.TabIndicator.Width = width;
    }

    void UpdateTabIndicator(bool animate, string? id = null)
    {
        var visible = _w.TabStrip.Children.OfType<FrameworkElement>().Where(b => b.Visibility == Visibility.Visible).ToList();
        var index = Math.Max(0, visible.FindIndex(b => (string)b.Tag == (id ?? _activeTab)));
        _w.MoveTabIndicator(index * ((visible.FirstOrDefault()?.Width ?? NotchWindow.TabW) + NotchWindow.TabGap), animate);
    }

    /// <summary>Edit mode: moves tab <paramref name="id"/> into the slot held by <paramref name="targetId"/> and saves the order
    /// (ids of tabs that are gone, module off, keep their slot).</summary>
    internal void MoveTab(string id, string targetId)
    { QNotch.Core.Analytics.Track("shell", "reorder_tabs", "ui");
        var order = _general.TabOrder.ToList();
        foreach (var t in OrderedTabs()) if (!order.Contains(t.Id)) order.Add(t.Id);
        var from = order.IndexOf(id);
        var to = order.IndexOf(targetId);
        if (from < 0 || to < 0 || from == to) return;
        order.RemoveAt(from);
        order.Insert(to, id);
        _general.TabOrder = order;
        _store.Save("general", _general);
        var keyOrder = 1000;
        foreach (var t in OrderedTabs())
            if (_tabKeys.FirstOrDefault(k => k.Tab == t.Id).Key is { } key) _shortcuts.SetOrder(key, keyOrder++);

        var strip = _w.TabStrip.Children;
        var rb = _tabButtons[id];
        var slot = strip.IndexOf(_tabButtons[targetId]);
        strip.Remove(rb);
        strip.Insert(slot, rb);
        SpaceTabs();
    }

    /// <summary>Tab switch: a 150 ms fade with a 6 DIP rise, no delay; with reduced motion a 120 ms fade only.</summary>
    static void FadeIn(Border slot)
    {
        var d = Motion.Fade(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        slot.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        if (Motion.Enabled)
            ((TranslateTransform)slot.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(6, 0, d) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    // ---------- settings reactions ----------

    void OnSetting(object? s, PropertyChangedEventArgs e)
    {
        _store.Save("general", _general);
        switch (e.PropertyName)
        {
            case nameof(GeneralSettings.AllDisplays): Displays.Sync(); break;
            case nameof(GeneralSettings.ThinLine): Displays.SyncThinLine(); break; // the notch window's own pill: TitleBarRoom
            case nameof(GeneralSettings.MonitorIndex): _w.SetMonitor(_general.MonitorIndex); break;
            case nameof(GeneralSettings.AccentColor) or nameof(GeneralSettings.Theme): ThemeManager.Apply(_general); break;
            case nameof(GeneralSettings.ReduceMotion): Motion.Refresh(_general.ReduceMotion); break;
            case nameof(GeneralSettings.ProfileName) or nameof(GeneralSettings.ProfileImagePath): LoadProfile(); break;
            case nameof(GeneralSettings.StartWithWindows): if (!_store.ReadOnly) Autostart.Set(_general.StartWithWindows); break; // never in a snapshot run
            case nameof(GeneralSettings.OpenOn): if (OpensOnClick && !_fileDrag) _dwell?.Stop(); break; // a file drag still opens after the dwell
            case nameof(GeneralSettings.Pinned):
                if (_general.Pinned) _leave?.Stop();
                else if (!_hovering) StartLeave();
                break;
        }
    }

    nint SettingsHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        const int WM_TIMECHANGE = 0x1E, WM_POWERBROADCAST = 0x218, PBT_APMRESUMEAUTOMATIC = 0x12;
        if (msg == WM_TIMECHANGE || (msg == WM_POWERBROADCAST && (int)wParam == PBT_APMRESUMEAUTOMATIC))
        {
            if (msg == WM_TIMECHANGE) TimeZoneInfo.ClearCachedData();
            Pet.RefreshHour();
        }
        if (msg == Native.WM_SETTINGCHANGE)
        {
            Motion.Refresh(_general.ReduceMotion);
            if (lParam != 0 && System.Runtime.InteropServices.Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
            {
                if (_general.Theme == ThemeChoice.System) ThemeManager.Apply(_general);
                ThemeManager.RefreshTransparency();
            }
        }
        return 0;
    }

    void LoadProfile()
    {
        var name = _general.ProfileName?.Trim() ?? "";
        _vm.ProfileInitial = name.Length > 0 ? name[..1].ToUpperInvariant() : "?";
        _vm.ProfileImage = null;
        var p = _general.ProfileImagePath;
        if (string.IsNullOrEmpty(p) || !File.Exists(p)) return;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(p);
            bmp.DecodePixelWidth = 96;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            _vm.ProfileImage = bmp;
        }
        catch (Exception ex) { Log.Warn("Profile image unreadable", ex); }
    }
}
