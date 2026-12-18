using System.Text;
using System.Text.Json;

namespace QNotch.Core;

/// <summary>
/// A theme collection (spec/themes.md, Theme collection): one to eight glass styles that install together. Data only. The whole file passes or
/// nothing does, and the error never says which entry or check failed.
/// </summary>
public static class ThemeCollection
{
    public const string Extension = ".qnotchpack";
    public const int MaxBytes = 65536, MaxThemes = 8;

    /// <summary>Whether a picked file is read as a collection: its extension, ignoring ASCII case only.</summary>
    public static bool IsCollection(string path) => Ascii.EqualsIgnoreCase(Path.GetExtension(path), Extension);

    /// <summary>Reads at most one byte more than a collection may have, then checks it.</summary>
    public static IReadOnlyList<ThemeFile>? Load(string path, out ThemeError? error)
    {
        if (ThemeFile.ReadFile(path, MaxBytes) is not { } bytes) { error = new(ThemeErrorCode.Read); return null; }
        return Read(bytes, out error);
    }

    public static IReadOnlyList<ThemeFile>? Read(ReadOnlySpan<byte> bytes, out ThemeError? error)
    {
        if (bytes.Length > MaxBytes) { error = new(ThemeErrorCode.TooLarge); return null; }
        error = new(ThemeErrorCode.Collection);
        try
        {
            using var json = ThemeFile.Parse(bytes);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 2 || !root.TryGetProperty("version", out var version) || !root.TryGetProperty("themes", out var themes)
                || version.ValueKind != JsonValueKind.Number || !version.TryGetDouble(out var v) || v != 1
                || themes.ValueKind != JsonValueKind.Array || themes.GetArrayLength() is < 1 or > MaxThemes) return null;
            var read = new List<ThemeFile>();
            foreach (var entry in themes.EnumerateArray())
            {
                // A version 1 entry is a valid theme but not glass: refused too.
                if (ThemeFile.Check(entry, out _) is not { IsGlass: true } theme) return null;
                if (read.Any(t => Ascii.EqualsIgnoreCase(t.Name, theme.Name))) return null;
                read.Add(theme);
            }
            error = null;
            return read;
        }
        catch (Exception ex) when (ex is DecoderFallbackException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The canonical form of an installed collection: each theme's canonical form indented by four more spaces.</summary>
    public static string Write(IReadOnlyList<ThemeFile> themes)
    {
        var entries = themes.Select(t => string.Join('\n', t.Write().TrimEnd('\n').Split('\n').Select(l => "    " + l)));
        return "{\n  \"version\": 1,\n  \"themes\": [\n" + string.Join(",\n", entries) + "\n  ]\n}\n";
    }

    /// <summary>Writes the canonical form to a temporary file that then replaces <paramref name="path"/>: a failure leaves the old file as it was.</summary>
    public static bool TrySave(IReadOnlyList<ThemeFile> themes, string path) => ThemeFile.SaveText(path, Write(themes));
}
