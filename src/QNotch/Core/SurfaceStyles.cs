using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;

namespace QNotch.Core;

/// <summary>
/// The style of the notch (spec/themes.md): the built-in ones, the one the user imported, and which is on. The selection is saved in
/// general.json, the imported style in its own file next to it. UI thread only.
/// </summary>
public sealed class SurfaceStyles : ObservableObject
{
    public const string Default = "default", CustomId = "custom";
    const string Resource = "QNotch.Themes.";

    /// <summary>Saved values, in the order Settings shows them.</summary>
    public static readonly IReadOnlyList<string> Ids = [Default, "midnight", "lagoon", "ember", "orchid", "graphite", CustomId];

    static readonly Dictionary<string, ThemeFile> Loaded = new();

    readonly GeneralSettings _settings;
    readonly Action<ThemeFile?> _apply;
    readonly string _path;
    readonly bool _readOnly;

    /// <param name="apply">Recolors the notch (null: Default). Called for the saved style now, then once per change.</param>
    /// <param name="readOnly">A diagnostics run: the user's imported style is private, so its file is read only when the run asks for <see cref="CustomId"/>,
    /// and a style imported during the run is kept in memory only.</param>
    public SurfaceStyles(GeneralSettings settings, Action<ThemeFile?> apply, string dataDir, bool readOnly = false)
    {
        (_settings, _apply, _path, _readOnly) = (settings, apply, Path.Combine(dataDir, CustomId + ThemeFile.Extension), readOnly);
        if ((!readOnly || settings.Style == CustomId) && File.Exists(_path))
        {
            Custom = ThemeFile.Load(_path, out var error);
            if (error is not null) Log.Warn($"The imported theme was not loaded ({error.Code})");
        }
        _apply(Current);
    }

    /// <summary>The imported style, if there is a valid one.</summary>
    public ThemeFile? Custom { get; private set; }

    /// <summary>What shows now. A saved value this version does not know, or an imported style that is gone, shows Default and stays saved.</summary>
    public string Selected => Ids.Contains(_settings.Style) && (_settings.Style != CustomId || Custom is not null) ? _settings.Style : Default;

    /// <summary>The colors of the selected style; null with Default.</summary>
    public ThemeFile? Current => Of(Selected);

    /// <summary>The colors of one style; null for Default, a missing imported style and a value this version does not know.</summary>
    public ThemeFile? Of(string id) => id switch { Default => null, CustomId => Custom, _ => Ids.Contains(id) ? BuiltIn(id) : null };

    /// <summary>A built-in style, from the file both apps bundle.</summary>
    public static ThemeFile BuiltIn(string id)
    {
        if (Loaded.TryGetValue(id, out var known)) return known;
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource + id + ".json") ?? throw new ArgumentException($"No built-in style '{id}'");
        var bytes = new byte[source.Length];
        source.ReadExactly(bytes);
        return Loaded[id] = ThemeFile.Read(bytes, out var error) ?? throw new InvalidDataException($"Built-in style '{id}': {error!.Code}");
    }

    /// <summary>Saves and shows a style. The one that shows already does nothing.</summary>
    public void Select(string id)
    {
        if (id == Selected || (id != Default && Of(id) is null)) return;
        Use(id);
    }

    /// <summary>Makes a file the imported style and shows it, or returns the first problem and changes nothing.</summary>
    public ThemeError? Import(string path)
    {
        if (ThemeFile.Load(path, out var error) is not { } theme) { Log.Info($"Theme import refused ({error!.Code})"); return error; }
        if (!_readOnly && !theme.TrySave(_path)) { Log.Warn("The imported theme could not be saved"); return new(ThemeErrorCode.Save); }
        Custom = theme;
        OnPropertyChanged(nameof(Custom));
        Use(CustomId);
        return null;
    }

    /// <summary>Writes the selected style to a file the user chose.</summary>
    public ThemeError? Export(string path)
    {
        if (Current is not { } theme || theme.TrySave(path)) return null;
        Log.Warn("The theme could not be exported");
        return new(ThemeErrorCode.Export);
    }

    void Use(string id)
    {
        _settings.Style = id; // the shell saves general.json on the change
        _apply(Current);
        OnPropertyChanged(nameof(Selected));
        Analytics.Track("settings", "change", target: "theme");
    }
}
