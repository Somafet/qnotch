using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace QNotch.Core;

/// <summary>Why a theme file was refused, or could not be written (spec/themes.md, Errors).</summary>
public enum ThemeErrorCode { Read, TooLarge, NotATheme, NewerVersion, Fields, Name, Opacity, Color, Material, Sheen, Collection, Save, Export }

/// <param name="Field">The key of the color that cannot be used; only with <see cref="ThemeErrorCode.Color"/>.</param>
/// <param name="At">The place of the first problem in a version 2 collection, for authors' tools. Never shown or logged.</param>
public sealed record ThemeError(ThemeErrorCode Code, string? Field = null, string? At = null);

/// <summary>The edge light of a glass style (spec/themes.md, Glass): the rim's colors and how strong its light is, 0 to 100.</summary>
public sealed record GlassFinish(Color RimStart, Color RimEnd, int Sheen);

/// <summary>
/// One theme file (spec/themes.md, Theme file): the colors of a style, and for a version 2 file its glass. Data only. Reading checks everything
/// before it returns and never repairs a value, so an instance read from a file always holds colors the app's fixed text stays readable on.
/// A picture entry, which only a collection can hold, brings its own text colors and pictures (<see cref="PictureTheme"/>).
/// </summary>
public sealed record ThemeFile(string Name, Color Top, Color Bottom, Color Card, Color Border, Color Accent, int Opacity, GlassFinish? Glass = null)
{
    public const string Extension = ".qnotchtheme";
    public const int MaxBytes = 8192;

    static readonly string[] Keys = ["version", "name", "top", "bottom", "card", "border", "accent", "opacity"];
    static readonly string[] GlassKeys = [.. Keys, "material", "rimStart", "rimEnd", "sheen"];
    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Version 2: glass (spec/themes.md, Glass).</summary>
    public bool IsGlass => Glass is not null;

    /// <summary>What a picture entry has besides its colors (spec/picture-themes.md). Null for every theme file.</summary>
    public PictureTheme? Pictures { get; init; }

    /// <summary>Reads at most one byte more than a theme may have, then checks it.</summary>
    public static ThemeFile? Load(string path, out ThemeError? error)
    {
        if (ReadFile(path, MaxBytes) is not { } bytes) { error = new(ThemeErrorCode.Read); return null; }
        return Read(bytes, out error);
    }

    /// <summary>At most <paramref name="max"/> + 1 bytes of a file, so a larger one is told apart without reading it all; null when it cannot be read.</summary>
    internal static byte[]? ReadFile(string path, int max)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            var buffer = new byte[Math.Min(file.Length, max) + 1];
            return buffer[..file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>Checks the bytes of a file in the contract's order and reports the first problem.</summary>
    public static ThemeFile? Read(ReadOnlyMemory<byte> bytes, out ThemeError? error)
    {
        if (bytes.Length > MaxBytes) { error = new(ThemeErrorCode.TooLarge); return null; }
        try
        {
            using var json = Parse(bytes);
            return Check(json.RootElement, out error);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // the last: an escaped half of a surrogate pair in a key
        {
            error = new(ThemeErrorCode.NotATheme);
            return null;
        }
    }

    /// <summary>The encoding rules both file kinds share: one byte order mark skipped, strict UTF-8, no NUL, JSON. Throws on any problem.</summary>
    internal static JsonDocument Parse(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Span.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
        if (!System.Text.Unicode.Utf8.IsValid(bytes.Span) || bytes.Span.Contains((byte)0)) throw new JsonException();
        return JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
    }

    /// <summary>One theme object, in the contract's order (steps 3 to 10).</summary>
    internal static ThemeFile? Check(JsonElement root, out ThemeError? error)
    {
        ThemeFile? Fail(out ThemeError? e, ThemeErrorCode code, string? field = null) { e = new(code, field); return null; }

        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var v) || Whole(v) is not { } version || version < 1) return Fail(out error, ThemeErrorCode.NotATheme);
        if (version > 2) return Fail(out error, ThemeErrorCode.NewerVersion);
        // Every key is there and there are no more: with duplicates refused, these are exactly the ones of that version.
        var keys = version == 2 ? GlassKeys : Keys;
        if (root.GetPropertyCount() != keys.Length || !keys.All(k => root.TryGetProperty(k, out _))) return Fail(out error, ThemeErrorCode.Fields);
        if (Text(root.GetProperty("name")) is not { } name || !IsName(name)) return Fail(out error, ThemeErrorCode.Name);
        if (Whole(root.GetProperty("opacity")) is not { } percent || percent is < 85 or > 100) return Fail(out error, ThemeErrorCode.Opacity);
        var opacity = (int)percent;

        // A see-through background is blended over a white window here, so it has to be darker.
        bool Background(Color c) => Blended(c.R) <= 100 * 52 && Blended(c.G) <= 100 * 52 && Blended(c.B) <= 100 * 80;
        int Blended(byte c) => c * opacity + 255 * (100 - opacity);
        var colors = new Color[5];
        for (var i = 0; i < colors.Length; i++)
        {
            var key = Keys[i + 2];
            if (Hex(Text(root.GetProperty(key))) is not { } c || !(key switch
                {
                    "card" => c is { R: <= 44, G: <= 44, B: <= 72 },
                    "border" => c is { R: <= 96, G: <= 96, B: <= 128 },
                    "accent" => IsAccent(c),
                    _ => Background(c),
                })) return Fail(out error, ThemeErrorCode.Color, key);
            colors[i] = c;
        }
        GlassFinish? glass = null;
        if (version == 2)
        {
            if (Text(root.GetProperty("material")) != "glass") return Fail(out error, ThemeErrorCode.Material);
            // The rim and its glow carry no text, so any color will do.
            if (Hex(Text(root.GetProperty("rimStart"))) is not { } rimStart) return Fail(out error, ThemeErrorCode.Color, "rimStart");
            if (Hex(Text(root.GetProperty("rimEnd"))) is not { } rimEnd) return Fail(out error, ThemeErrorCode.Color, "rimEnd");
            if (Whole(root.GetProperty("sheen")) is not { } sheen || sheen is < 0 or > 100) return Fail(out error, ThemeErrorCode.Sheen);
            glass = new(rimStart, rimEnd, (int)sheen);
        }
        error = null;
        return new(name, colors[0], colors[1], colors[2], colors[3], colors[4], opacity, glass);
    }

    /// <summary>A JSON number with a whole value, however it is written (94, 94.0, 9.4e1).</summary>
    internal static double? Whole(JsonElement e) => e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var d) && d == Math.Floor(d) ? d : null;

    internal static string? Text(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.String) return null;
        try { return e.GetString(); }
        catch (InvalidOperationException) { return null; } // an escaped half of a surrogate pair
    }

    /// <summary>Bright enough for the text on it.</summary>
    internal static bool IsAccent(Color c) => 21 * c.R + 72 * c.G + 7 * c.B >= 16100;

    internal static bool IsName(string s) => s.Length is >= 1 and <= 24 && char.IsAsciiLetterOrDigit(s[0]) && char.IsAsciiLetterOrDigit(s[^1])
        && s.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-');

    internal static Color? Hex(string? s) => s is { Length: 7 } && s[0] == '#' && s.AsSpan(1).IndexOfAnyExcept(HexDigits) < 0
        ? Color.FromRgb(Convert.ToByte(s[1..3], 16), Convert.ToByte(s[3..5], 16), Convert.ToByte(s[5..7], 16)) : null;

    static readonly System.Buffers.SearchValues<char> HexDigits = System.Buffers.SearchValues.Create("0123456789abcdefABCDEF");

    /// <summary>The canonical form both apps write. No value needs escaping: a name has none of the characters that do.</summary>
    public string Write()
    {
        static string Hex(Color c) => $"\"#{c.R:X2}{c.G:X2}{c.B:X2}\"";
        static string Number(string key, int n) => string.Create(CultureInfo.InvariantCulture, $"  \"{key}\": {n}");
        var lines = new List<string>
        {
            "{", $"  \"version\": {(IsGlass ? 2 : 1)},", $"  \"name\": \"{Name}\",", $"  \"top\": {Hex(Top)},", $"  \"bottom\": {Hex(Bottom)},", $"  \"card\": {Hex(Card)},",
            $"  \"border\": {Hex(Border)},", $"  \"accent\": {Hex(Accent)},", Number("opacity", Opacity),
        };
        if (Glass is { } g)
        {
            lines[^1] += ",";
            lines.AddRange(["  \"material\": \"glass\",", $"  \"rimStart\": {Hex(g.RimStart)},", $"  \"rimEnd\": {Hex(g.RimEnd)},", Number("sheen", g.Sheen)]);
        }
        lines.AddRange(["}", ""]);
        return string.Join('\n', lines);
    }

    /// <summary>Writes the canonical form to a temporary file that then replaces <paramref name="path"/>: a failure leaves the old file as it was.</summary>
    public bool TrySave(string path) => SaveText(path, Write());

    /// <summary>Writes UTF-8 text without a byte order mark to a temporary file next to <paramref name="path"/>, then replaces it.</summary>
    internal static bool SaveText(string path, string text) => SaveBytes(path, Utf8.GetBytes(text));

    internal static bool SaveBytes(string path, ReadOnlySpan<byte> bytes)
    {
        string? temp = null;
        try
        {
            temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            try { if (temp is not null) File.Delete(temp); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            return false;
        }
    }
}

/// <summary>Reads <see cref="GeneralSettings.Style"/>: a value that is not text counts as Default instead of failing the whole settings file.</summary>
sealed class StyleValueConverter : JsonConverter<string>
{
    public override bool HandleNull => true;
    public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            try { return reader.GetString()!; }
            catch (InvalidOperationException) { return SurfaceStyles.Default; } // an escaped half of a surrogate pair
        }
        reader.Skip();
        return SurfaceStyles.Default;
    }
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}
