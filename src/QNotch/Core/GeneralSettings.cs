using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace QNotch.Core;

public enum ThemeChoice { System, Dark, Light }

/// <summary>What opens the panel from the pill: resting the pointer on it (with <see cref="GeneralSettings.HoverDwellMs"/>) or a click.</summary>
public enum PanelOpenTrigger { Hover, Click }

/// <summary>Where a moved pill stays (spec/notch-position.md): one spot whatever app is in front, or a spot per app.</summary>
public enum NotchPositionMode { Everywhere, PerApp }

/// <summary>Shell settings (general.json). Live object: bind to it, mutate it; the shell persists changes automatically.</summary>
public sealed partial class GeneralSettings : ObservableObject
{
    /// <summary>Index into <c>Monitors.List()</c> (primary is always 0).</summary>
    [ObservableProperty] int _monitorIndex;
    /// <summary>Every display shows the pill (spec/all-displays.md). A local preference: never in setup codes.</summary>
    [ObservableProperty] bool _allDisplays;
    [ObservableProperty] int _hoverDwellMs = 120;
    [ObservableProperty] int _leaveDelayMs = 400;
    /// <summary>Click: only a click on the pill opens the panel, with the keyboard; the pointer leaving never closes it.</summary>
    [ObservableProperty] PanelOpenTrigger _openOn = PanelOpenTrigger.Hover;
    [ObservableProperty] bool _pinned;
    // Only the defaults of the "toggle" and "gamemode" shortcuts now (a value saved here before hotkeys.json existed still counts).
    [ObservableProperty] string _toggleHotkey = "Ctrl+Alt+N";
    [ObservableProperty] string _gameModeHotkey = "Ctrl+Alt+G";
    [ObservableProperty] string _accentColor = "#5B9DFF";
    [ObservableProperty] ThemeChoice _theme = ThemeChoice.System;
    /// <summary>Appearance, Style (spec/themes.md): one of <see cref="SurfaceStyles.Ids"/>, and Default for anything else. A local preference: never in setup codes.</summary>
    [ObservableProperty] [property: JsonConverter(typeof(StyleValueConverter))] string _style = SurfaceStyles.Default;
    /// <summary>Appearance, Pet (spec/pets.md): one of <see cref="PetChoice.Ids"/>, and none for anything else. A local preference: never in setup codes.</summary>
    [ObservableProperty] [property: JsonConverter(typeof(StyleValueConverter))] string _pet = PetChoice.None;
    /// <summary>Only read, never written: a switch on top of Frost that became the style <see cref="SurfaceStyles.LiquidId"/>. See <see cref="MoveLiquidGlass"/>.</summary>
    [JsonPropertyName("LiquidGlass")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JsonElement? OldLiquidGlass { get; set; }
    [ObservableProperty] bool _reduceMotion;
    [ObservableProperty] string _profileName = Environment.UserName;
    [ObservableProperty] string _profileImagePath = "";
    [ObservableProperty] bool _startWithWindows;
    /// <summary>General, Hide from screen sharing (spec/screen-capture.md): the notch's windows are left out of screen capture.</summary>
    [ObservableProperty] bool _hideFromCapture;
    // Local preferences only: setup codes never carry update choices or notification history.
    [ObservableProperty] bool _shareUsageData = true;
    [ObservableProperty] bool _checkForUpdates = true;
    [ObservableProperty] bool _updateChecksChoiceMade;
    [ObservableProperty] string _lastNotifiedUpdateVersion = "";
    /// <summary>The welcome tour finished, was skipped or closed (or the settings predate it). A local preference: never in setup codes.</summary>
    [ObservableProperty] bool _onboardingDone;
    /// <summary>When a fresh install first ran (UTC). Empty for installs from before it existed, which are never asked the quit question. A local value: never in setup codes.</summary>
    [ObservableProperty] DateTimeOffset? _firstRunAt;
    /// <summary>The first-week quit question was shown to this install, once. A local value: never in setup codes.</summary>
    [ObservableProperty] bool _quitQuestionAsked;
    [ObservableProperty] string _lastTab = "home";
    /// <summary>Interface language code (spec/localization.md); "" follows the Windows display language. Applies on restart. A local preference: never in setup codes.</summary>
    [ObservableProperty] string _language = "";

    /// <summary>Ids of modules the user turned off (Settings, Features). They are never created; a change applies on restart.</summary>
    public List<string> DisabledModules { get; set; } = new();
    /// <summary>Explicit local opt-ins for default-off modules. Never included in setup codes.</summary>
    [ObservableProperty] List<string> _localEnabledModules = new();

    /// <summary>Card ids in display order, including hidden ones (hidden cards keep their slot).</summary>
    public List<string> CardOrder { get; set; } = new();

    /// <summary>Tab ids in strip order (Edit mode). Tabs not listed follow in their default order; ids of tabs that are gone keep their slot.</summary>
    public List<string> TabOrder { get; set; } = new();

    /// <summary>Where the notch sits while an app is in front: process name ("chrome.exe") to DIPs from the monitor center
    /// (+-10000 means flush with that edge). Missing means centered. Saved by NotchNudge, not through PropertyChanged.</summary>
    public Dictionary<string, double> NotchSpots { get; set; } = new();

    /// <summary>Settings, General, Notch position. Null only until startup decides it (<see cref="NotchPlacement.Resolve"/>). A local preference: never in setup codes.</summary>
    [ObservableProperty] NotchPositionMode? _notchPosition;

    /// <summary>Settings, General, Make room for tabs (spec/notch-position.md): the pill slides off or tucks away from the tabs of the window in front.</summary>
    [ObservableProperty] bool _makeRoomForTabs = true;
    /// <summary>Settings, General, Shrink to a thin line (spec/notch-position.md): the collapsed pill always rests as the tucked line. Make room for tabs has nothing to do then.</summary>
    [ObservableProperty] bool _thinLine;

    /// <summary>The one spot used with <see cref="NotchPositionMode.Everywhere"/>, stored like a <see cref="NotchSpots"/> value. Saved by NotchNudge.</summary>
    public double NotchX { get; set; }

    /// <summary>The one-time "Each app keeps its own pill spot" peek was shown, or the user changed Notch position. Saved by NotchNudge.</summary>
    public bool NotchSpotHintShown { get; set; }

    /// <summary>Explicit visibility overrides by card id; missing means the descriptor default.</summary>
    public Dictionary<string, bool> CardVisible { get; set; } = new();

    /// <summary>Home card size names by id. Unknown or unsupported sizes fall back to the descriptor default.</summary>
    public Dictionary<string, string> CardSizes { get; set; } = new();

    /// <summary>At startup: who had Frost with the old switch on gets the style Liquid Glass. With any other style or value nothing is turned on, and the old
    /// value is dropped either way, so this happens once (spec/themes.md, Liquid Glass).</summary>
    /// <returns>There was an old value, so the settings have to be saved.</returns>
    public bool MoveLiquidGlass()
    {
        if (OldLiquidGlass is not { } old) return false;
        OldLiquidGlass = null;
        if (old.ValueKind == JsonValueKind.True && Style == "frost") Style = SurfaceStyles.LiquidId;
        return true;
    }
}
