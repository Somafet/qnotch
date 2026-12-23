using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using QNotch.Core;
using QNotch.Core.Consumers;
using QNotch.Core.Updates;
using QNotch.Modules;
using QNotch.Shell;
using QNotch.Shell.Diagnostics;
using QNotch.Shell.GameMode;
using QNotch.Shell.Settings;
using QNotch.Theme;

namespace QNotch;

public partial class App : Application
{
    // Cold start: the UI thread spends ~200 ms in first-use costs (font cache, text stack, control type loads). A pool thread pays
    // them in parallel. Nothing here touches a DispatcherObject.
    static App()
    {
        // English UI text: numbers ("20.8/31.9 GB") and dates must not come out in the OS language either.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = UiCulture.Value;
        System.Globalization.CultureInfo.CurrentCulture = UiCulture.Value;
        Warm();
    }

    static void Warm() => Task.Run(() =>
    {
        try
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var (family, text) in new[] { ("Segoe UI Variable Text, Segoe UI", "CPU 12% RAM 4.2/15.7 GB 09:41"), ("Segoe Fluent Icons, Segoe MDL2 Assets", "") })
            {
                var tf = new System.Windows.Media.Typeface(new System.Windows.Media.FontFamily(family), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                _ = new System.Windows.Media.FormattedText(text, inv, FlowDirection.LeftToRight, tf, 12, null!, 1.0).Width;
            }
            foreach (var t in new[] { typeof(Window), typeof(Button), typeof(ToggleButton), typeof(TextBox), typeof(ComboBox), typeof(Slider), typeof(ScrollViewer), typeof(Border), typeof(Grid), typeof(StackPanel), typeof(TextBlock), typeof(Image) })
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(t.TypeHandle);
            _ = System.Text.Json.JsonSerializer.Deserialize<GeneralSettings>("{}", SettingsStore.Json);
        }
        catch { /* warm-up only */ }
    });

    Mutex? _mutex;
    HotkeyService? _hotkeys;
    ForegroundWatcher? _foreground;
    TrayIcon? _tray;
    SettingsStore? _store;
    ShellController? _shell;
    UpdateService? _updates;
    // --debug-control: the debug channel (Shell/Diagnostics/DebugChannel.cs) opens once the shell and every module are up.
    bool _debugControl;
    IDisposable? _debug;
    ConsumerHost? _consumers;
    readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);
    readonly List<IDisposable> _moduleResources = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Log.InstallHandlers(this);
        // No ProcessRenderMode here or anywhere: WPF draws with the graphics card and falls back to its software renderer by itself where there is none.
        // What a software frame of the open panel costs at 200%: ARCHITECTURE.md, Performance rules.
        // Dev tool: QNotch.exe --snapshot <dir> [--appearance light|dark] renders every view to PNG and exits (see Shell/Snapshot.cs).
        var diag = DiagnosticOptions.Parse(e.Args);
        // --smoke-test and --measure boot the same way (read-only, no mutex, demo data) and hand over to Shell/Diagnostics/DiagnosticRun.cs.
        var snapDir = diag.RunsOnce ? diag.Dir : null;
        _debugControl = diag.Mode == DiagnosticMode.DebugControl;
        if (snapDir is null)
        {
            // QNOTCH_INSTANCE keeps parallel test runs apart. --restart: the previous instance is shutting down, wait for its mutex.
            var m = new Mutex(true, @"Local\QNotch.SingleInstance" + (Environment.GetEnvironmentVariable("QNOTCH_INSTANCE") is { Length: > 0 } i ? "." + i : ""), out var first);
            if (!first)
            {
                var ok = false;
                if (e.Args.Contains("--restart"))
                {
                    try { ok = m.WaitOne(10_000); }
                    catch (AbandonedMutexException) { ok = true; }
                }
                if (!ok) { m.Dispose(); Shutdown(); return; }
            }
            _mutex = m;
        }
        try { Boot(snapDir, diag); }
        catch (Exception ex)
        {
            Log.Crash("Startup", ex);
            Shutdown(1);
        }
    }
    void Boot(string? snapDir, DiagnosticOptions diag)
    {
        _store = new SettingsStore { ReadOnly = snapDir is not null };
        var fresh = !_store.Exists("general");
        var gs = _store.Get<GeneralSettings>("general");
        if (gs.MoveLiquidGlass() && snapDir is null) _store.Save("general", gs);
        Analytics.Start(gs, snapDir is not null || _debugControl);
        gs.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(GeneralSettings.ShareUsageData) && !gs.ShareUsageData) Analytics.Current?.Clear(); };
        // --measure loads like a normal start (early modules first, the rest and Game mode at idle); snapshot and smoke load everything at once.
        var measure = diag.Mode == DiagnosticMode.Measure;
        if (snapDir is not null) // snapshots load every module, follow the system appearance unless told otherwise and show a demo profile
        {
            gs.Pinned = false; gs.DisabledModules = DiagnosticRun.BootDisabled(diag); gs.ProfileName = "Alex"; gs.ProfileImagePath = "";
            gs.LocalEnabledModules = ModuleList.All.Where(i => !i.DefaultEnabled && !gs.DisabledModules.Contains(i.Id)).Select(i => i.Id).ToList();
            (gs.Style, gs.Pet) = (diag.Style ?? SurfaceStyles.Default, diag.Pet ?? PetChoice.None); // whatever is saved, so the pictures and numbers stay comparable
            gs.Theme = diag.Appearance switch { "light" => ThemeChoice.Light, "dark" => ThemeChoice.Dark, _ => ThemeChoice.System };
        }
        // Welcome tour: only on a fresh install. Settings from before it existed record it as done, silently.
        var tour = FirstRun.Decide(!fresh, gs.OnboardingDone, snapDir is not null);
        if (tour == TourStart.MarkDone) { gs.OnboardingDone = true; _store.Save("general", gs); }
        // A fresh install records its first run, whether the tour is finished or skipped; it is saved with the tour's own save. Installs from
        // before this have no value and are never asked the quit question. Set before the shell exists, so nothing writes general.json early.
        if (tour == TourStart.Show && !_debugControl) gs.FirstRunAt = DateTimeOffset.UtcNow;
        // Notch position: settings from before it existed keep their per-app spots; everyone else gets one spot. Saved with the next save.
        gs.NotchPosition ??= NotchPlacement.Resolve(null, gs.NotchSpots.Count);
        Motion.Refresh(gs.ReduceMotion);
        ThemeManager.Apply(gs);
        var styles = new SurfaceStyles(gs, ThemeManager.SetStyle, Paths.DataDir, _store.ReadOnly);
        var pets = new PetChoice(gs, styles);
        var bus = new EventBus(Dispatcher);
        var cards = new Registry<CardDescriptor>();
        var tabs = new Registry<TabDescriptor>();
        var sections = new Registry<SettingsSectionDescriptor>();
        var segments = new Registry<SegmentDescriptor>();
        var states = new Registry<PillState>();
        var demos = new Registry<DemoState>();
        var debugCommands = new Registry<DebugCommand>();
        var quickActions = new Registry<QuickActionDescriptor>();
        var drops = new Registry<DropSourceDescriptor>();

        var window = new NotchWindow { Offscreen = snapDir is not null, LiquidForbidden = snapDir is not null }; // a diagnostics run never captures the screen
        window.InitHandle();
        CaptureExclusion.Cover(window);
        CaptureExclusion.Set(gs.HideFromCapture);
        gs.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(GeneralSettings.HideFromCapture)) CaptureExclusion.Set(gs.HideFromCapture); };
        window.FollowLiquidStyle(gs, styles);
        _hotkeys = new HotkeyService(window.Source);
        _foreground = new ForegroundWatcher();
        _foreground.Start();
        var layout = new CardLayout(cards, gs);
        var shortcuts = new Shortcuts(_hotkeys, _store);
        var sounds = new Sounds(_store);
        var moments = new Moments();
        _shell = new ShellController(window, gs, _store, shortcuts, _foreground, layout, tabs, sections, segments, quickActions, drops, states, moments, pets);
        if (snapDir is not null) _shell.Room.Frozen = true; // the window that happens to be in front must not tuck or move the pill in the images
        var shell = _shell;
        shell.AddShortcuts();
        // Before any module and the update service: the feature choices apply now, and a completed or skipped tour has made the update choice.
        // A --debug-control run never opens the tour by itself (spec/diagnostics.md); the onboarding command does.
        var openAfterTour = tour == TourStart.Show && !_debugControl && RunTour(gs, _store, shortcuts);
        _updates = new UpdateService(gs, Dispatcher, _store, () => Shutdown());
        var updates = _updates;
        segments.Register(new SegmentDescriptor("updates.pill", SegmentSlot.PillRight, 2,
            () => UpdatesSection.Indicator(updates, () => shell.OpenSettings("about"))));

        // Modules the user turned off are never created. A change in Settings, Features applies on the next start.
        foreach (var (old, ids) in ModuleList.Renamed)
            if (gs.DisabledModules.RemoveAll(x => string.Equals(x, old, StringComparison.OrdinalIgnoreCase)) > 0) gs.DisabledModules.AddRange(ids);
        var bootDisabled = (snapDir is not null ? DiagnosticRun.BootDisabled(diag) : ModuleList.All.Where(i => !i.IsEnabled(gs)).Select(i => i.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var enabled = ModuleList.All.Where(i => !bootDisabled.Contains(i.Id)).ToList();
        var consumers = new ConsumerRegistry();
        foreach (var (command, endpoint) in ModuleList.ConsumerModules) consumers.Define(command, endpoint.Module, bootDisabled.Contains(endpoint.Module), endpoint.Validate);
        Log.Info($"Modules: {string.Join(", ", enabled.Select(i => i.Id))} (off: {(bootDisabled.Count == 0 ? "none" : string.Join(", ", bootDisabled))})");

        // Built-in tab and settings sections (modules add theirs in Initialize).
        tabs.Register(new TabDescriptor("home", L.T("shell.home"), Glyphs.Home, 0, () => new HomeView(layout, shell)));
        sections.Register(new SettingsSectionDescriptor("features", L.T("settings.features.title"), Glyphs.Apps, 5, () => FeaturesSection.Create(gs, _store!, ModuleList.All, bootDisabled, Restart, layout, tabs, segments)));
        sections.Register(new SettingsSectionDescriptor("general", L.T("settings.general.title"), Glyphs.Settings, 0, () => GeneralSection.Create(gs, _store!, SetupCode.All(ModuleList.All), Restart, shell.Nudge.ResetAll, shell.Nudge.SetMode)));
        sections.Register(new SettingsSectionDescriptor("about", L.T("settings.about.title"), "\uE946", 1000, () => AboutSection.Create(gs, updates, () => ShowTour(gs, _store!, shortcuts, shell), () => QuitByUser(gs, "ui"))));
        sections.Register(new SettingsSectionDescriptor("appearance", L.T("settings.appearance.title"), Glyphs.Color, 2, () => AppearanceSection.Create(gs, layout, styles, pets)));
        sections.Register(new SettingsSectionDescriptor("hotkeys", L.T("settings.hotkeys.title"), "", 7, () => HotkeysSection.Create(shortcuts)));
        sections.Register(new SettingsSectionDescriptor("sounds", L.T("settings.sounds.title"), Glyphs.Volume, 8, () => SoundsSection.Create(sounds)));
        sections.Register(new SettingsSectionDescriptor("gamemode", L.T("settings.gamemode.title"), Glyphs.Game, 20, () => GameModeSection.Create(shell.GameMode, shortcuts, segments)));

        var ctx = new ModuleContext
        {
            Bus = bus, Settings = _store, Hotkeys = _hotkeys, Shell = shell, Dispatcher = Dispatcher,
            Cards = cards, Tabs = tabs, SettingsSections = sections, Segments = segments, States = states, Search = new(), Shortcuts = shortcuts, Sounds = sounds, Demos = demos, DebugCommands = debugCommands, QuickActions = quickActions, Drops = drops,
            Consumers = consumers, Diagnostic = snapDir is not null || _debugControl, Moments = moments,
        };
        var built = new List<(string Id, INotchModule Module)>();
        List<INotchModule> Init(IEnumerable<ModuleInfo> list)
        {
            var done = new List<INotchModule>();
            foreach (var info in list)
            {
                INotchModule m;
                try { m = info.Create(); }
                catch (Exception ex) { consumers.Complete(info.Id, false); Log.Error($"Module '{info.Id}' failed to create", ex); continue; }
                done.Add(m);
                built.Add((info.Id, m));
                if (m is IDisposable resource) _moduleResources.Add(resource);
                cards.RegistrationOwner = tabs.RegistrationOwner = segments.RegistrationOwner = info.Id;
                try { m.Initialize(ctx); _running.Add(info.Id); consumers.Complete(info.Id, true); }
                catch (Exception ex) { consumers.Complete(info.Id, false); Log.Error($"Module '{info.Id}' failed to initialize", ex); }
                finally { cards.RegistrationOwner = tabs.RegistrationOwner = segments.RegistrationOwner = ""; }
            }
            return done;
        }
        // Cold start: the pill needs only the Early modules (they register pill and glance segments). The rest, and Game mode, start right
        // after the first frame. Queued before shell.Start so late modules register their tabs and cards before the panel is first built.
        var early = Init(enabled.Where(i => i.Early || (snapDir is not null && !measure)));
        if (snapDir is null || measure)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
            {
                shell.GameMode.Start();
                shell.SetCadenceAware(early.Concat(Init(enabled.Where(i => !i.Early))).OfType<ICadenceAware>());
                shell.AddTabShortcuts();
            });
        shell.Start();
        if (snapDir is not null && !measure) { shell.GameMode.Start(); shell.AddTabShortcuts(); }
        shell.SetCadenceAware(early.OfType<ICadenceAware>());
        window.Show();
        window.Reposition();

        // Any text input in the panel activates the window on mouse down so typing works despite WS_EX_NOACTIVATE.
        var handler = new MouseButtonEventHandler(OnTextMouseDown);
        EventManager.RegisterClassHandler(typeof(TextBoxBase), UIElement.PreviewMouseDownEvent, handler);
        EventManager.RegisterClassHandler(typeof(PasswordBox), UIElement.PreviewMouseDownEvent, handler);

        if (snapDir is not null)
        {
            var scene = new SnapshotScene(window, shell, tabs, sections, layout, demos, save => SnapshotTour(gs, _store, shortcuts, save));
            if (diag.Mode == DiagnosticMode.Snapshot) Snapshot.Run(scene, diag, Shutdown);
            else DiagnosticRun.Start(diag, new DiagnosticHost(scene, gs, _store, shortcuts, layout, cards, sections, segments, ctx.Search, built,
                pipe => DebugChannel.Start(new DebugHost(window, shell, shortcuts, tabs, sections, debugCommands, bootDisabled, _running, () => ShowTour(gs, _store!, shortcuts, shell), () => { }), pipe)), Shutdown);
            return;
        }
        _tray = new TrayIcon(window, shell, shortcuts, () => QuitByUser(gs, "tray"), updates);
        try
        {
            _consumers = new ConsumerHost((request, ct) => Dispatcher.InvokeAsync(() => consumers.Capture(request),
                System.Windows.Threading.DispatcherPriority.Background, ct).Task);
        }
        catch (Exception ex) { Log.Error("Consumer service failed to start", ex); }
        updates.Start();
        // One qnotch_active per start (spec/analytics.md): the configured modules, the style, the pet, the install channel and how the last run ended.
        if (Analytics.Current is { } analytics)
        {
            var launched = enabled.Select(i => i.Id).ToArray();
            Task.Run(() => analytics.Launched(launched, Analytics.CurrentChannel(), Path.Combine(Paths.DataDir, "analytics-run-state"), () => styles.Shown, () => pets.Shown));
        }
        if (updates.State.NeedsPreferenceChoice)
        {
            var promptPending = true;
            void PromptUpdateChoice(ShellMode mode)
            {
                if (!promptPending || mode == ShellMode.GameBar) return;
                promptPending = false;
                shell.ModeChanged -= PromptUpdateChoice;
                if (updates.State.NeedsPreferenceChoice) { using (Analytics.Surface("automatic")) shell.OpenSettings("about"); }
            }
            shell.ModeChanged += PromptUpdateChoice;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => PromptUpdateChoice(shell.Mode));
        }
        // Open QNotch: the panel on Home with the keyboard, once the late modules registered their cards (queued after them).
        if (openAfterTour)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => shell.OpenPanelWithKeyboard("home"));
        if (_debugControl)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => StartDebug(window, shell, shortcuts, tabs, sections, debugCommands, bootDisabled, gs));
        Log.Info($"Started in {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms");
    }

    // The tour lives in its own methods (never inlined into Boot), so a normal start does not load its types.

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static bool RunTour(GeneralSettings gs, SettingsStore store, Shortcuts shortcuts)
    {
        var open = Shell.Onboarding.Tour.RunFirst(gs, store, shortcuts, ModuleList.All);
        if (gs.StartWithWindows) Autostart.Set(true); // the shell's settings reaction is not wired up yet
        return open;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void ShowTour(GeneralSettings gs, SettingsStore store, Shortcuts shortcuts, ShellController shell) =>
        Shell.Onboarding.Tour.ShowOnDemand(gs, store, shortcuts, ModuleList.All, id => shell.OpenSettings(id), () => shell.OpenPanelWithKeyboard("home"));

    bool _quitting;

    /// <summary>The two quit paths a user takes (tray menu, Settings, About): asks the first-week question when it is due, then quits, unless
    /// the user picked a fix there (spec/analytics.md, Fixes). Every
    /// other exit (sign-out, restart, update, the debug channel's quit) calls Shutdown directly and never asks.</summary>
    void QuitByUser(GeneralSettings gs, string surface)
    {
        if (_quitting) return; // a second Quit while the question is open
        _quitting = true;
        try
        {
            var analyticsOn = gs.ShareUsageData && Analytics.EnvironmentAllows && Analytics.Current is not null;
            var normalRun = _store is { ReadOnly: false } && !_debugControl;
            if (QuitQuestion.ShouldAsk(gs.FirstRunAt, gs.QuitQuestionAsked, analyticsOn, normalRun, _shell?.Mode == ShellMode.GameBar, DateTimeOffset.UtcNow))
                if (AskQuitReason(gs, surface)) { _quitting = false; return; }
        }
        catch (Exception ex) { Log.Error("Quit question failed", ex); }
        Shutdown();
    }

    /// <summary>Returns whether a fix was applied, so QNotch keeps running.</summary>
    // The dialog lives in its own method (never inlined), so a normal start does not load its types.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    bool AskQuitReason(GeneralSettings gs, string surface)
    {
        // Asked once: on disk before the window opens, because the app exits right after (saves are debounced; OnExit flushes as well).
        gs.QuitQuestionAsked = true;
        _store!.Save("general", gs);
        _store.Flush();
        if (Shell.Onboarding.QuitQuestionWindow.Ask(gs) is not ({ } target, var missing, var fix)) return false;
        Analytics.TrackQuitReason(surface, target, missing, fix); // OnExit's Analytics.Dispose flushes the queue, this event included
        return QuitQuestion.ApplyFix(gs, fix);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void SnapshotTour(GeneralSettings gs, SettingsStore store, Shortcuts shortcuts, Action<FrameworkElement, string> save) =>
        Shell.Onboarding.Tour.Snapshot(gs, store, shortcuts, ModuleList.All, save);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void StartDebug(NotchWindow window, ShellController shell, Shortcuts shortcuts, Registry<TabDescriptor> tabs, Registry<SettingsSectionDescriptor> sections, Registry<DebugCommand> debugCommands,
        HashSet<string> bootDisabled, GeneralSettings gs)
    {
        try { _debug = DebugChannel.Start(new DebugHost(window, shell, shortcuts, tabs, sections, debugCommands, bootDisabled, _running, () => ShowTour(gs, _store!, shortcuts, shell), () => Shutdown())); }
        catch (Exception ex) { Log.Error("Debug channel failed to start", ex); }
    }

    /// <summary>Starts a fresh instance (it waits for our mutex, released last in OnExit) and quits.</summary>
    public static void Restart()
    {
        // The new instance reads general.json (the interface language) before it waits for this one: write pending changes first.
        (Current as App)?._store?.Flush();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "--restart") { UseShellExecute = false });
        Current.Shutdown();
    }

    void OnTextMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DependencyObject d || Window.GetWindow(d) is not NotchWindow) return;
        _shell?.RequestKeyboardFocus();
        Dispatcher.BeginInvoke(() => Keyboard.Focus((IInputElement)sender));
    }

    /// <summary>Sign-out, restart and shutdown: WPF only queues Shutdown here, and Windows may end the process before OnExit runs.
    /// Mark the clean exit now (one small local file write) so the next launch does not report previous_exit=unclean.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) Analytics.Current?.Exited();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Analytics.Current?.Dispose();
            _debug?.Dispose();
            _consumers?.Dispose();
            foreach (var resource in _moduleResources)
                try { resource.Dispose(); } catch (Exception ex) { Log.Warn("Module cleanup failed", ex); }
            _updates?.Dispose();
            _tray?.Dispose();
            _hotkeys?.UnregisterAll();
            _foreground?.Dispose();
            _store?.Flush();
            _mutex?.ReleaseMutex();
        }
        catch (Exception ex) { Log.Warn("Exit cleanup failed", ex); }
        base.OnExit(e);
    }
}
