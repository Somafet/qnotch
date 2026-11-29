using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows.Markup;

namespace QNotch.Core;

/// <summary>
/// Interface language (spec/localization.md). Code names every text by a stable id; the text is in the catalogs under
/// <c>locales/</c>, embedded as <c>QNotch.Locales.shared.&lt;code&gt;.json</c> (text both apps show) and
/// <c>QNotch.Locales.windows.&lt;code&gt;.json</c> (Windows text, which wins). A text the active language lacks shows in English.
/// The language is chosen once at startup (<see cref="Init"/>), so a change applies on restart.
/// Give an id only to what the user sees: never to identifiers, saved values, analytics names, log lines or CLI output.
/// Write each id as a whole literal in <c>L.T</c>, <c>L.P</c> or <c>L.Id</c>, so <c>scripts/ui-strings.mjs</c> finds it.
/// </summary>
public static class L
{
    public sealed record Language(string Code, string Name);

    const string Shared = "QNotch.Locales.shared.", Windows = "QNotch.Locales.windows.", Suffix = ".json";

    static Dictionary<string, string> _english = new(StringComparer.Ordinal);
    static Dictionary<string, string> _active = _english;
    static IReadOnlyList<Language>? _languages;

    /// <summary>The Windows display language. <see cref="Init"/> leaves the UI culture alone, so the Calculator can still follow it.</summary>
    public static CultureInfo SystemCulture => CultureInfo.CurrentUICulture;

    /// <summary>The active language code ("en" until <see cref="Init"/> runs).</summary>
    public static string Code { get; private set; } = "en";

    /// <summary>The saved choice this run started with: "" for System default, else a code. Settings compares the saved choice with it.</summary>
    public static string StartChoice { get; private set; } = "";

    /// <summary>The language the user picked (or a diagnostics run forces), or null with System default. The Calculator's System language follows it.</summary>
    public static string? Explicit { get; private set; }

    /// <summary>Culture for day and month names in the active language. Numbers keep the English format everywhere.</summary>
    public static CultureInfo Culture { get; private set; } = UiCulture.Value;

    /// <summary>Codes of the languages that have a shared catalog, English first, then by code.</summary>
    public static IReadOnlyList<string> Codes { get; } = Assembly.GetExecutingAssembly().GetManifestResourceNames()
        .Where(n => n.StartsWith(Shared, StringComparison.Ordinal) && n.EndsWith(Suffix, StringComparison.Ordinal))
        .Select(n => n[Shared.Length..^Suffix.Length])
        .OrderBy(c => c == "en" ? 0 : 1).ThenBy(c => c, StringComparer.Ordinal).ToArray();

    /// <summary>The languages Settings offers, each with its own name from its shared catalog. Read on first use.</summary>
    public static IReadOnlyList<Language> Languages => _languages ??= Codes.Select(c => new Language(c, NameOf(c))).ToArray();

    /// <summary>The text of <paramref name="id"/> in the active language, else in English, else the id itself.</summary>
    public static string T(string id) => _active.TryGetValue(id, out var t) || _english.TryGetValue(id, out t) ? t : id;

    /// <summary><see cref="T(string)"/> with its <c>{0}</c> placeholders filled. Numbers and dates are formatted by the caller.</summary>
    public static string T(string id, params object?[] args) => string.Format(UiCulture.Value, T(id), args);

    /// <summary>A counted text: the member of the family <paramref name="id"/> (<c>id.one</c>, <c>id.other</c>) for <paramref name="count"/>,
    /// which is <c>{0}</c>; <paramref name="args"/> follow from <c>{1}</c>. A member the active language lacks uses its <c>other</c>.</summary>
    public static string P(string id, long count, params object?[] args)
    {
        var text = Member(_active, Code, id, count) ?? Member(_english, "en", id, count) ?? id;
        return string.Format(UiCulture.Value, text, [count, .. args]);
    }

    /// <summary>Marks an id without looking it up: for a table whose entries are shown later with <c>L.T(entry)</c>.</summary>
    public static string Id(string id) => id;

    /// <summary>The English text, whatever the active language: for the CLI, consumer JSON and logs.</summary>
    public static string En(string id, params object?[] args)
    {
        var text = _english.TryGetValue(id, out var t) ? t : id;
        return args.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, args);
    }

    /// <summary>System default: the first supported language in the display language's chain (it-IT, then it); otherwise English.</summary>
    static string FromSystem(CultureInfo system)
    {
        for (var c = system; !string.IsNullOrEmpty(c.Name); c = c.Parent)
            if (Known(c.Name) is { } match) return match;
        return "en";
    }

    /// <summary>Selects the language before any text is built. A missing or unknown saved choice counts as System default.
    /// A diagnostics run passes <paramref name="forced"/>, which wins over the saved choice and the system.</summary>
    public static void Init(string? saved, string? forced = null)
    {
        StartChoice = Known(saved) ?? "";
        Explicit = Known(forced) ?? (StartChoice.Length > 0 ? StartChoice : null);
        Code = Explicit ?? FromSystem(SystemCulture);
        _english = Load("en");
        _active = Code == "en" ? _english : Load(Code);
        Culture = Code == "en" ? UiCulture.Value : CultureInfo.GetCultureInfo(Code);
    }

    /// <summary>The saved choice in general.json ("" or missing: System default). Read directly: the settings store does not exist yet.</summary>
    public static string? SavedPreference()
    {
        try
        {
            var path = Path.Combine(Paths.DataDir, "general.json");
            if (!File.Exists(path)) return null;
            // The same leniency as SettingsStore.Json: comments, trailing commas, any case of the name.
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (string.Equals(p.Name, "Language", StringComparison.OrdinalIgnoreCase)) return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    static string? Known(string? code) => Codes.FirstOrDefault(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>CLDR plural category of <paramref name="count"/>. Every language shipped so far has one (exactly 1) and other.</summary>
    static string Category(string code, long count) => count == 1 ? "one" : "other";

    static string? Member(Dictionary<string, string> strings, string code, string id, long count) =>
        strings.TryGetValue(id + "." + Category(code, count), out var t) || strings.TryGetValue(id + ".other", out t) ? t : null;

    /// <summary>One language: the shared catalog, then the Windows one over it. An empty text counts as missing.</summary>
    static Dictionary<string, string> Load(string code)
    {
        var strings = new Dictionary<string, string>(1536, StringComparer.Ordinal);
        foreach (var layer in (ReadOnlySpan<string>)[Shared, Windows])
        {
            using var doc = Open(layer + code + Suffix);
            if (doc is null || !doc.RootElement.TryGetProperty("strings", out var entries)) continue;
            foreach (var entry in entries.EnumerateObject())
                if (entry.Value.GetString() is { Length: > 0 } text) strings[entry.Name] = text;
        }
        return strings;
    }

    static string NameOf(string code)
    {
        using var doc = Open(Shared + code + Suffix);
        return doc is not null && doc.RootElement.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } n ? n : code;
    }

    static JsonDocument? Open(string resource)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        return s is null ? null : JsonDocument.Parse(s);
    }
}

/// <summary>XAML text in the active language: <c>Text="{core:T shell.settings.tip}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string id) : MarkupExtension
{
    public string Id { get; set; } = id;
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Id);
}
