using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace QNotch.Core;

/// <summary>
/// Which pet sits on the notch (spec/pets.md): none, the one that ships with the app, or one of the installed collection's. Chosen apart from the
/// style (<see cref="SurfaceStyles"/>), which reads the collection. The selection is saved in general.json. UI thread only.
/// </summary>
public sealed class PetChoice : ObservableObject
{
    public const string None = "none", TabbyId = "notch-cat";

    /// <summary>The pets that ship with the app, each a file in pets/.</summary>
    public static readonly IReadOnlyList<string> BuiltIns = [TabbyId];

    /// <summary>Saved values, in the order Settings shows them.</summary>
    public static readonly IReadOnlyList<string> Ids = [None, .. BuiltIns, .. SurfaceStyles.PackIds];

    readonly GeneralSettings _settings;
    readonly SurfaceStyles _styles;

    public PetChoice(GeneralSettings settings, SurfaceStyles styles)
    {
        (_settings, _styles) = (settings, styles);
        Selected = Showing(settings.Pet);
        _shown = Selected;
        Current = Of(Selected);
        styles.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SurfaceStyles.Collection)) CollectionChanged(); };
    }

    /// <summary>What shows now. A saved value this version does not know, a collection place without a pet, or a pet with a damaged picture shows
    /// nothing and stays saved.</summary>
    public string Selected { get; private set; }

    volatile string _shown;
    /// <summary><see cref="Selected"/>, for any thread.</summary>
    public string Shown => _shown;

    /// <summary>The pet that shows, or null.</summary>
    public Pet? Current { get; private set; }

    /// <summary>One pet; null for none, an empty collection place and a value this version does not know.</summary>
    public Pet? Of(string id) =>
        BuiltIns.Contains(id) ? Pet.BuiltIn(id) : SurfaceStyles.PackIndex(id) is var n and >= 0 && _styles.CollectionPets is { } pets && n < pets.Count ? pets[n] : null;

    /// <summary>A pet from a file has to have whole pictures. The app's own are checked by the tests, and decoded one by one as they show.</summary>
    string Showing(string id) => Of(id) is { } pet && (BuiltIns.Contains(id) || pet.Prepare()) ? id : None;

    /// <summary>Saves and shows a pet, or none. The one that shows already does nothing.</summary>
    public void Select(string id)
    {
        if (id == Selected || (id != None && Of(id) is null)) return;
        Use(id);
    }

    /// <summary>Another collection is installed. A pet of the old one stays only as the new one's pet of the same name; nothing turns a pet on.</summary>
    void CollectionChanged()
    {
        OnPropertyChanged(nameof(SurfaceStyles.CollectionPets));
        if (SurfaceStyles.PackIndex(_settings.Pet) < 0) return;
        var place = -1;
        if (Current is { } old && _styles.CollectionPets is { } pets)
            for (var i = 0; i < pets.Count && place < 0; i++)
                if (Ascii.EqualsIgnoreCase(pets[i].Name, old.Name)) place = i;
        Use(place < 0 ? None : SurfaceStyles.PackIds[place]);
    }

    void Use(string id)
    {
        _settings.Pet = id; // the shell saves general.json on the change
        var (old, before) = (Current, Selected);
        Selected = Showing(id);
        _shown = Selected;
        Current = Of(Selected);
        OnPropertyChanged(nameof(Current));
        if (!ReferenceEquals(old, Current)) old?.Release(); // only the pictures that show stay decoded
        if (before == Selected) return;
        OnPropertyChanged(nameof(Selected));
        Analytics.Track("settings", "change", target: "pet");
    }
}
