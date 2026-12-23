using System.Reflection;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace QNotch.Core;

/// <summary>
/// The style of the notch (spec/themes.md): the built-in ones, the installed collection, the one the user imported, and which is on. The selection
/// is saved in general.json, the imported style and the collection in their own files next to it. UI thread only.
/// </summary>
public sealed class SurfaceStyles : ObservableObject
{
    public const string Default = "default", LiquidId = "liquid-glass", CustomId = "custom", PackPrefix = "pack-";
    const string Resource = "QNotch.Themes.";

    /// <summary>The built-in styles, each a file in themes/.</summary>
    public static readonly IReadOnlyList<string> BuiltIns = ["midnight", "lagoon", "ember", "orchid", "graphite", "frost"];

    /// <summary>The colors of Liquid Glass where no glass can be (spec/themes.md, Liquid Glass): neutral and dark. Not a theme file: it is never exported, and
    /// its glass captures the display, which only the user can agree to, on this PC.</summary>
    public static readonly ThemeFile Liquid = new("Liquid Glass", Color.FromRgb(0x29, 0x2A, 0x2C), Color.FromRgb(0x12, 0x13, 0x14), Color.FromRgb(0x1B, 0x1C, 0x1E), Color.FromRgb(0x5C, 0x5E, 0x60),
        Color.FromRgb(0xF1, 0xF3, 0xF5), 96, new GlassFinish(Colors.White, Color.FromRgb(0x83, 0x86, 0x8B), 45));

    /// <summary>The collection's places: <c>pack-1</c> to <c>pack-8</c>, in file order.</summary>
    public static readonly IReadOnlyList<string> PackIds = [.. Enumerable.Range(1, ThemeCollection.MaxThemes).Select(n => PackPrefix + n)];

    /// <summary>Saved values, in the order Settings shows them.</summary>
    public static readonly IReadOnlyList<string> Ids = [Default, .. BuiltIns, LiquidId, .. PackIds, CustomId];

    static readonly Dictionary<string, ThemeFile> Loaded = new();

    readonly GeneralSettings _settings;
    readonly Action<ThemeFile?> _apply;
    readonly string _path, _packPath;
    readonly bool _readOnly;

    /// <param name="apply">Recolors the notch (null: Default). Called for the saved style now, then once per change.</param>
    /// <param name="readOnly">A diagnostics run: the user's imported style and collection are private, so their files are read only when the run asks for
    /// <see cref="CustomId"/> or a collection place, for the style or the pet, and a style or collection imported during the run is kept in memory only.</param>
    /// <remarks>The collection can be large: it is read now only when one of its themes or pets is selected, otherwise when something asks for it.</remarks>
    public SurfaceStyles(GeneralSettings settings, Action<ThemeFile?> apply, string dataDir, bool readOnly = false)
    {
        (_settings, _apply, _readOnly) = (settings, apply, readOnly);
        _path = Path.Combine(dataDir, CustomId + ThemeFile.Extension);
        _packPath = Path.Combine(dataDir, "collection" + ThemeCollection.Extension);
        if ((!readOnly || settings.Style == CustomId) && File.Exists(_path))
        {
            Custom = ThemeFile.Load(_path, out var error);
            if (error is not null) Log.Warn($"The imported theme was not loaded ({error.Code})");
        }
        _packRead = readOnly && !IsPack(settings.Style) && !IsPack(settings.Pet);
        _apply(Current);
        _shown = Current?.Pictures;
        _shownId = Selected;
    }

    /// <summary>The imported style, if there is a valid one.</summary>
    public ThemeFile? Custom { get; private set; }

    ThemeCollection? _collection;
    bool _packRead;

    /// <summary>The installed collection's styles, if there is a valid one. Read from its file the first time.</summary>
    public IReadOnlyList<ThemeFile>? Collection => Pack?.Themes;

    /// <summary>The installed collection's pets, for <see cref="PetChoice"/>. None when it has none.</summary>
    public IReadOnlyList<Pet>? CollectionPets => Pack?.Pets;

    ThemeCollection? Pack
    {
        get
        {
            if (_packRead) return _collection;
            _packRead = true;
            if (!File.Exists(_packPath)) return null;
            _collection = ThemeCollection.Load(_packPath, out var error);
            if (error is not null) Log.Warn($"The theme collection was not loaded ({error.Code})");
            return _collection;
        }
    }

    /// <summary>The collection's file was not needed yet (for checks).</summary>
    internal bool CollectionIsUnread => !_packRead;

    /// <summary>What shows now. A saved value this version does not know, an imported style that is gone, a collection place without a theme, or a
    /// theme with a damaged picture, shows Default and stays saved.</summary>
    public string Selected => Of(_settings.Style) is { } theme && theme.Pictures?.Prepare() != false ? _settings.Style : Default;

    volatile string _shownId = Default;
    /// <summary><see cref="Selected"/> as of the last change, for any thread: it reads no file and decodes no picture.</summary>
    public string Shown => _shownId;

    /// <summary>The colors the notch wears now; null with Default.</summary>
    public ThemeFile? Current => _frostStandsIn && Selected == LiquidId ? BuiltIn("frost") : Of(Selected);

    bool _frostStandsIn;
    /// <summary>Liquid Glass cannot show here now: the notch wears Frost while it stays selected.</summary>
    public bool FrostStandsIn
    {
        get => _frostStandsIn;
        set
        {
            if (_frostStandsIn == value) return;
            _frostStandsIn = value;
            if (Selected == LiquidId) _apply(Current);
        }
    }

    /// <summary>A theme file can hold the selected style: not Default, not Liquid Glass and no pictures.</summary>
    public bool CanExport => Selected is not (Default or LiquidId) && Current?.Pictures is null;

    /// <summary>The colors of one style; null for Default, a missing imported style, an empty collection place and a value this version does not know.</summary>
    public ThemeFile? Of(string id)
    {
        if (id == CustomId) return Custom;
        if (id == LiquidId) return Liquid;
        if (PackIndex(id) is var n and >= 0) return Collection is { } pack && n < pack.Count ? pack[n] : null;
        return BuiltIns.Contains(id) ? BuiltIn(id) : null;
    }

    /// <summary>The place in a collection (0 for <c>pack-1</c>), or -1.</summary>
    internal static int PackIndex(string id)
    {
        for (var i = 0; i < PackIds.Count; i++)
            if (PackIds[i] == id) return i;
        return -1;
    }

    static bool IsPack(string id) => PackIndex(id) >= 0;

    /// <summary>The pictures the notch wears now.</summary>
    PictureTheme? _shown;

    /// <summary>A built-in style, from the file both apps bundle.</summary>
    public static ThemeFile BuiltIn(string id)
    {
        if (Loaded.TryGetValue(id, out var known)) return known;
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource + id + ".json") ?? throw new ArgumentException($"No built-in style '{id}'");
        var bytes = new byte[source.Length];
        source.ReadExactly(bytes);
        return Loaded[id] = ThemeFile.Read(bytes, out var error) ?? throw new InvalidDataException($"Built-in style '{id}': {error!.Code}");
    }

    /// <summary>Saves and shows a style. The one that shows already does nothing. <see cref="LiquidId"/> only when the user clicks its tile: it captures the screen.</summary>
    public void Select(string id)
    {
        if (id == Selected || (id != Default && Of(id) is null)) return;
        Use(id);
    }

    /// <summary>Makes a file the imported style, or a collection file the installed collection, and shows it (the collection's first theme);
    /// or returns the first problem and changes nothing.</summary>
    public ThemeError? Import(string path)
    {
        if (ThemeCollection.IsCollection(path)) return ImportCollection(path);
        if (ThemeFile.Load(path, out var error) is not { } theme) { Log.Info($"Theme import refused ({error!.Code})"); return error; }
        if (!_readOnly && !theme.TrySave(_path)) { Log.Warn("The imported theme could not be saved"); return new(ThemeErrorCode.Save); }
        Custom = theme;
        OnPropertyChanged(nameof(Custom));
        Analytics.Track("settings", "import_style", target: "theme_file");
        Use(CustomId);
        return null;
    }

    ThemeError? ImportCollection(string path)
    {
        if (ThemeCollection.Load(path, out var error) is not { } pack || !pack.Prepare(out error)) { Log.Info($"Theme collection import refused ({error!.Code})"); return error; }
        if (!_readOnly && !pack.TrySave(_packPath)) { Log.Warn("The theme collection could not be saved"); return new(ThemeErrorCode.Save); }
        (_collection, _packRead) = (pack, true);
        OnPropertyChanged(nameof(Collection));
        Analytics.Track("settings", "import_style", target: "theme_collection");
        Use(PackIds[0]);
        return null;
    }

    /// <summary>Writes the selected style to a file the user chose, as an ordinary theme file: version 2 when it is glass.</summary>
    public ThemeError? Export(string path)
    {
        if (Selected != LiquidId && (Current is not { } theme || (theme.Pictures is null && theme.TrySave(path)))) return null;
        Log.Warn("The theme could not be exported");
        return new(ThemeErrorCode.Export);
    }

    void Use(string id)
    {
        _settings.Style = id; // the shell saves general.json on the change
        var shown = Current;
        _apply(shown);
        if (_shown != shown?.Pictures) _shown?.Release(); // only the pictures that show stay decoded
        _shown = shown?.Pictures;
        _shownId = Selected;
        OnPropertyChanged(nameof(Selected));
        Analytics.Track("settings", "change", target: "style");
    }
}
