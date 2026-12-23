using System.Text;
using System.Text.Json;

namespace QNotch.Core;

/// <summary>
/// A theme collection (spec/themes.md, Theme collection): one to eight styles that install together. Version 1 holds glass styles, version 2 also
/// picture themes (spec/picture-themes.md) and up to eight pets (spec/pets.md). Data only. The whole file passes or nothing does, and the error the user sees never says which entry or
/// check failed.
/// </summary>
/// <param name="Themes">In file order.</param>
/// <param name="Pets">In file order; none without the list.</param>
/// <param name="Installed">The bytes of the installed copy: a version 2 file as it was picked, version 1 in its canonical form.</param>
public sealed record ThemeCollection(IReadOnlyList<ThemeFile> Themes, IReadOnlyList<Pet> Pets, ReadOnlyMemory<byte> Installed)
{
    public const string Extension = ".qnotchpack";
    /// <summary>The most a collection may have, and the most one of version 1 may have.</summary>
    public const int MaxBytes = 8 * 1024 * 1024, MaxBytes1 = 65536, MaxThemes = 8, MaxPets = 8;

    /// <summary>Whether a picked file is read as a collection: its extension, ignoring ASCII case only.</summary>
    public static bool IsCollection(string path) => Ascii.EqualsIgnoreCase(Path.GetExtension(path), Extension);

    /// <summary>Reads at most one byte more than a collection may have, then checks it. The pixels are not looked at (<see cref="PictureTheme.Prepare()"/>).</summary>
    public static ThemeCollection? Load(string path, out ThemeError? error)
    {
        if (ThemeFile.ReadFile(path, MaxBytes) is not { } bytes) { error = new(ThemeErrorCode.Read); return null; }
        return Read(bytes, out error);
    }

    public static ThemeCollection? Read(ReadOnlyMemory<byte> bytes, out ThemeError? error)
    {
        if (bytes.Length > MaxBytes) { error = new(ThemeErrorCode.TooLarge); return null; }
        error = new(ThemeErrorCode.Collection);
        try
        {
            using var json = ThemeFile.Parse(bytes);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var v) || ThemeFile.Whole(v) is not { } version || version < 1) return null;
            if (version > 2) { error = new(ThemeErrorCode.NewerVersion); return null; }
            if (version == 1 && bytes.Length > MaxBytes1) { error = new(ThemeErrorCode.TooLarge); return null; }
            var hasPets = root.TryGetProperty("pets", out var pets);
            if (root.GetPropertyCount() != version + (version == 2 && hasPets ? 2 : 1) || !root.TryGetProperty("themes", out var themes) || themes.ValueKind != JsonValueKind.Array) return null;
            if (version == 2)
            {
                if (themes.EnumerateArray().Any(t => Version(t) > PictureTheme.LatestVersion)) { error = new(ThemeErrorCode.NewerVersion); return null; }
                if (hasPets && pets.ValueKind == JsonValueKind.Array && pets.EnumerateArray().Any(p => Version(p) > Pet.LatestVersion)) { error = new(ThemeErrorCode.NewerVersion); return null; }
                if (!root.TryGetProperty("name", out var name) || ThemeFile.Text(name) is not { } n || !ThemeFile.IsName(n)) { error = error with { At = "name" }; return null; }
            }
            if (themes.GetArrayLength() is < 1 or > MaxThemes) return null;
            var read = new List<ThemeFile>();
            foreach (var entry in themes.EnumerateArray())
            {
                var at = $"themes[{read.Count}]";
                if (version == 2) error = error with { At = at };
                // A version 1 entry is a valid theme but not glass: refused too.
                var theme = version == 2 && Version(entry) is 3 or 4
                    ? PictureTheme.Read(entry, at)
                    : ThemeFile.Check(entry, out _) is { IsGlass: true } glass ? glass : null;
                if (theme is null || read.Any(t => Ascii.EqualsIgnoreCase(t.Name, theme.Name))) return null;
                read.Add(theme);
            }
            var animals = new List<Pet>();
            if (hasPets)
            {
                error = error with { At = "pets" };
                if (pets.ValueKind != JsonValueKind.Array || pets.GetArrayLength() is < 1 or > MaxPets) return null;
                foreach (var entry in pets.EnumerateArray())
                {
                    var at = $"pets[{animals.Count}]";
                    error = error with { At = at };
                    var pet = Pet.Read(entry, at);
                    if (animals.Any(p => Ascii.EqualsIgnoreCase(p.Name, pet.Name))) return null;
                    animals.Add(pet);
                }
            }
            error = null;
            return new(read, animals, version == 2 ? bytes : ThemeFile.Utf8.GetBytes(Write(read)));
        }
        catch (PackReader.Broken broken) { error = error! with { At = broken.At }; return null; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    static double? Version(JsonElement entry) => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("version", out var v) ? ThemeFile.Whole(v) : null;

    /// <summary>Decodes and checks every picture of every theme and pet, as an import does. False: the collection cannot be used.</summary>
    public bool Prepare(out ThemeError? error)
    {
        error = null;
        for (var i = 0; i < Themes.Count && error is null; i++)
        {
            if (Themes[i].Pictures is not { } pictures) continue;
            if (!pictures.Prepare(out var at)) error = new(ThemeErrorCode.Collection, At: $"themes[{i}].{at}");
            pictures.Release(); // only the one that shows stays decoded
        }
        for (var i = 0; i < Pets.Count && error is null; i++)
        {
            if (!Pets[i].Prepare(out var at)) error = new(ThemeErrorCode.Collection, At: $"pets[{i}].{at}");
            Pets[i].Release();
        }
        return error is null;
    }

    /// <summary>The canonical form of a version 1 collection: each theme's canonical form indented by four more spaces.</summary>
    public static string Write(IReadOnlyList<ThemeFile> themes)
    {
        var entries = themes.Select(t => string.Join('\n', t.Write().TrimEnd('\n').Split('\n').Select(l => "    " + l)));
        return "{\n  \"version\": 1,\n  \"themes\": [\n" + string.Join(",\n", entries) + "\n  ]\n}\n";
    }

    /// <summary>Writes the installed copy to a temporary file that then replaces <paramref name="path"/>: a failure leaves the old file as it was.</summary>
    public bool TrySave(string path) => ThemeFile.SaveBytes(path, Installed.Span);
}
