using System.Text.Json;
using System.Windows.Media;
using QNotch.Theme;

namespace QNotch.Core;

/// <summary>What the collapsed pill shows (spec/picture-themes.md, The pill).</summary>
public sealed record PillPlan(bool Line, bool Agents = false, bool Keys = false)
{
    public static readonly PillPlan Usual = new(false);
}

public sealed record ThemeLevel(Color Fill, Color Edge);

/// <summary>A cover and an arm in the coordinates of a box (spec/pets.md, Media). Angles are clockwise degrees.</summary>
public sealed record RecordPlan(string Arm, int CenterX, int CenterY, int Radius, int PivotX, int PivotY, int Parked, int Start, int End);

/// <summary>Something that plays the song in place of the cover in Now playing (spec/picture-themes.md, Record).</summary>
public sealed record ThemeRecord(string Picture, int Width, int Height, RecordPlan Plan);

/// <summary>A picture in place of something the app draws (spec/picture-themes.md, Frames). The slices are in DIPs.</summary>
public sealed record ThemeFrame(string Picture, int Scale, int Left, int Top, int Right, int Bottom, bool RepeatAcross, bool RepeatDown);

/// <summary>
/// What a picture theme adds to its colors (spec/picture-themes.md): its own text colors, pictures, what the pill shows and the frames.
/// Data only. <see cref="Read"/> checks all of it but the pixels, which <see cref="Prepare"/> decodes and checks before the theme shows for the first time.
/// </summary>
public sealed class PictureTheme
{
    public const int LatestVersion = 4;
    public const int MaxRecord = 160, MaxSlice = 64, MaxThumb = 24;

    /// <summary>The states, the first true one being the state now (spec/picture-themes.md, States).</summary>
    public static readonly IReadOnlyList<string> States = ["agent-waiting", "timer-ended", "battery-low", "timer", "cpu-high", "agent-working", "playing", "paused", "rest"];
    /// <summary>The frames, and how far text stands at least from each edge and from a corner (both ways added up); null: no text.</summary>
    public static readonly IReadOnlyDictionary<string, (int Edge, int Corner)?> Slots = new Dictionary<string, (int, int)?>
    { ["card"] = (12, 24), ["control"] = (4, 18), ["accent"] = (4, 18), ["field"] = (6, 14), ["tabs"] = (4, 18), ["track"] = null, ["fill"] = null, ["thumb"] = null };

    /// <summary>How far a frame is mixed toward white under the pointer, and toward black while pressed.</summary>
    public const double CardHover = 0.04, Hover = 0.08, Press = 0.10;

    static readonly string[] Keys = ["version", "name", "top", "bottom", "card", "border", "accent", "opacity", "text", "textSecondary", "textTertiary"];
    static readonly string[] Common = [.. Keys, "pictures", "pill", "frames"];

    public int Version { get; init; } = 3;
    public bool Light { get; init; }
    public bool Rounded { get; init; }
    public ThemeLevel? Level { get; init; }
    public Color OnAccent => Light ? Colors.White : Ink;
    public required Color Text { get; init; }
    public required Color TextSecondary { get; init; }
    public required Color TextTertiary { get; init; }
    public required IReadOnlyDictionary<string, ThemePicture> Pictures { get; init; }
    public required PillPlan Pill { get; init; }
    public ThemeRecord? Record { get; init; }
    public required IReadOnlyDictionary<string, ThemeFrame> Frames { get; init; }
    /// <summary>Gradient endpoints, card, hovered card and any extra fill colors drawn under them.</summary>
    public required IReadOnlyList<Color> Surfaces { get; init; }

    // ---------- reading ----------

    /// <summary>One picture theme object. Throws <see cref="PackReader.Broken"/> at the first problem.</summary>
    internal static ThemeFile Read(JsonElement root, string at)
    {
        var extended = ThemeFile.Whole(root.GetProperty("version")) == 4;
        var theme = new PackReader.Node(root, at).Object(extended ? [.. Common, "appearance", "typeface", "level", "record"] : Common, needed: Keys);
        var light = theme.Has("appearance") && theme["appearance"].Choice("light") == 0;
        var rounded = theme.Has("typeface") && theme["typeface"].Choice("rounded") == 0;
        var name = ThemeFile.Text(theme["name"].Value) is { } n && ThemeFile.IsName(n) ? n : throw theme["name"].Broken();
        var opacity = theme["opacity"].Number(light || theme.Has("level") ? 100 : 85, 100);
        Color Color(string key) => ThemeFile.Hex(ThemeFile.Text(theme[key].Value)) ?? throw theme[key].Broken();
        var (top, bottom, card, border, accent) = (Color("top"), Color("bottom"), Color("card"), Color("border"), Color("accent"));
        if (!light && border is not { R: <= 96, G: <= 96, B: <= 128 }) throw theme["border"].Broken();

        // The worst case behind text: what is see-through has a white window behind it.
        Color OverWhite(Color c) => ThemeManager.Mix(Colors.White, c, opacity / 100.0);
        Color[] surfaces = [OverWhite(top), OverWhite(bottom), card, ThemeManager.Mix(card, Colors.White, CardHover)];
        ThemeLevel? level = null;
        if (theme.Has("level"))
        {
            if (light) throw theme["level"].Broken();
            var l = theme["level"].Object(["fill", "edge"], "fill", "edge");
            Color ReadColor(PackReader.Node node) => ThemeFile.Hex(ThemeFile.Text(node.Value)) ?? throw node.Broken();
            level = new(ReadColor(l["fill"]), ReadColor(l["edge"]));
            surfaces = [.. surfaces, level.Fill, level.Edge];
        }
        Color Foreground(string key)
        {
            var c = Color(key);
            return surfaces.All(s => (Contrast.Luminance(c) < Contrast.Luminance(s)) == light && Contrast.Ratio(c, s) >= Contrast.Text) ? c : throw theme[key].Broken();
        }
        var (text, secondary, tertiary) = (Foreground("text"), Foreground("textSecondary"), Foreground("textTertiary"));
        _ = Foreground("accent");
        if (light ? Contrast.Ratio(Colors.White, accent) < Contrast.Text : !ThemeFile.IsAccent(accent)) throw theme["accent"].Broken();

        var pictures = theme.Has("pictures") ? PackReader.Pictures(theme["pictures"]) : [];
        string Picture(PackReader.Node node) => node.NameIn(pictures);

        var pill = PillPlan.Usual;
        if (theme.Has("pill"))
        {
            var p = theme["pill"].Object(["content"]);
            var content = p.Has("content") ? p["content"].Choice(extended ? ["segments", "line", "agents", "keys"] : ["segments", "line"]) : 0;
            pill = new(content is 1 or 2, Agents: content == 2, Keys: content == 3);
        }

        ThemeRecord? record = null;
        if (theme.Has("record"))
        {
            string[] keys = ["picture", "width", "height", "arm", "cover", "pivot", "angles"];
            var r = theme["record"].Object(keys, keys);
            var (picture, width, height) = (Picture(r["picture"]), r["width"].Number(1, MaxRecord), r["height"].Number(1, MaxRecord));
            record = new(picture, width, height, PackReader.Record(r, width, height, pictures));
        }

        var frames = new Dictionary<string, ThemeFrame>();
        if (theme.Has("frames"))
            foreach (var (slot, node) in theme["frames"].Entries(1, Slots.Count))
            {
                if (!Slots.ContainsKey(slot)) throw node.Broken();
                var thumb = slot == "thumb";
                var f = node.Object(thumb ? ["picture", "scale"] : ["picture", "scale", "slice", "across", "down"], needed: ["picture"]);
                var picture = Picture(f["picture"]);
                var (w, h) = (pictures[picture].Width, pictures[picture].Height);
                var scale = f.Has("scale") ? f["scale"].Number(1, 4) : 2;
                if (thumb && (w > MaxThumb * scale || h > MaxThumb * scale)) throw f["picture"].Broken();
                var slice = f.Has("slice") ? f["slice"].Items(4, 4).Select(s => s.Number(0, MaxSlice)).ToArray() : [0, 0, 0, 0];
                if ((slice[0] + slice[2]) * scale >= w || (slice[1] + slice[3]) * scale >= h) throw (f.Has("slice") ? f["slice"] : f["picture"]).Broken();
                frames[slot] = new(picture, scale, slice[0], slice[1], slice[2], slice[3], f.Has("across") && f["across"].Choice("stretch", "repeat") == 1, f.Has("down") && f["down"].Choice("stretch", "repeat") == 1);
            }

        return new ThemeFile(name, top, bottom, card, border, accent, opacity)
        {
            Pictures = new PictureTheme
            {
                Version = extended ? 4 : 3, Light = light, Rounded = rounded, Level = level,
                Text = text, TextSecondary = secondary, TextTertiary = tertiary, Pictures = pictures, Pill = pill, Record = record, Frames = frames, Surfaces = surfaces,
            },
        };
    }

    // ---------- pixels ----------

    bool? _ready;

    /// <summary>Decodes every picture and checks that text stays readable on the frames, once. False: this theme cannot show.</summary>
    public bool Prepare() => Prepare(out _);

    /// <param name="at">The first problem, as a place in the theme, for authors' tools only.</param>
    internal bool Prepare(out string? at)
    {
        at = null;
        if (_ready is { } known) return known;
        at = PackReader.Damaged(Pictures);
        if (at is null)
            foreach (var (slot, frame) in Frames)
                if (Slots[slot] is { } room && !IsReadable(slot, frame, room.Edge, room.Corner)) { at = "frames." + slot; break; }
        _ready = at is null;
        if (at is not null) Release();
        return at is null;
    }

    /// <summary>Another style shows: the decoded pictures go. They come back from the file's bytes when they are needed.</summary>
    public void Release()
    {
        foreach (var p in Pictures.Values) p.Release();
    }

    /// <summary>Every pixel that text can stand on, over whatever can be behind it, also under the pointer and while pressed.</summary>
    bool IsReadable(string slot, ThemeFrame frame, int edge, int corner)
    {
        var image = Pictures[frame.Picture].Image;
        int w = image.PixelWidth, h = image.PixelHeight;
        // What is between the slices is drawn as large as the element, so only the edges and the corners can be out of the text's way.
        int Edge(int slice) => Math.Min(slice, edge) * frame.Scale;
        bool IsCorner(int x, int y)
        {
            var across = x < frame.Left * frame.Scale ? x : x >= w - frame.Right * frame.Scale ? w - 1 - x : int.MaxValue / 2;
            var down = y < frame.Top * frame.Scale ? y : y >= h - frame.Bottom * frame.Scale ? h - 1 - y : int.MaxValue / 2;
            return across + down < corner * frame.Scale;
        }
        int left = Edge(frame.Left), top = Edge(frame.Top), right = w - Edge(frame.Right), bottom = h - Edge(frame.Bottom);
        var pixels = new byte[w * h * 4];
        image.CopyPixels(pixels, w * 4, 0);
        Color[] texts = slot == "accent" ? [OnAccent] : [Text, TextSecondary, TextTertiary];
        var behind = slot == "card" ? Surfaces.Take(2).Concat(Surfaces.Skip(4)).ToArray() : [.. Surfaces];
        (Color To, double T)[] faces = slot switch
        {
            "card" => [(Colors.White, 0), (Colors.White, CardHover)],
            "field" => [(Colors.White, 0), (Colors.White, Hover)],
            _ => [(Colors.White, 0), (Colors.White, Hover), (Colors.Black, Press)],
        };
        var last = (Pixel: 0u, Seen: false);
        for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++)
            {
                var i = (y * w + x) * 4;
                var pixel = BitConverter.ToUInt32(pixels, i);
                if (last.Seen && pixel == last.Pixel) continue; // most pictures have long runs of one color
                if (IsCorner(x, y)) continue;
                last = (pixel, true);
                var clear = 255 - pixels[i + 3];
                foreach (var b in behind)
                {
                    byte Over(byte premultiplied, byte under) => (byte)Math.Min(255, premultiplied + (under * clear + 127) / 255);
                    var seen = Color.FromRgb(Over(pixels[i + 2], b.R), Over(pixels[i + 1], b.G), Over(pixels[i], b.B));
                    foreach (var (to, t) in faces)
                    {
                        var face = t == 0 ? seen : ThemeManager.Mix(seen, to, t);
                        foreach (var text in texts)
                            if (Contrast.Ratio(text, face) < Contrast.Text) return false;
                    }
                    if (clear == 0) break;
                }
            }
        return true;
    }

    /// <summary>Text on an accent.</summary>
    static readonly Color Ink = Color.FromRgb(0x0B, 0x0B, 0x0D);
}

/// <summary>WCAG contrast of opaque sRGB colors.</summary>
internal static class Contrast
{
    /// <summary>The least for text.</summary>
    public const double Text = 4.5;

    static readonly double[] Linear = [.. Enumerable.Range(0, 256).Select(v => v / 255.0).Select(x => x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4))];

    public static double Luminance(Color c) => 0.2126 * Linear[c.R] + 0.7152 * Linear[c.G] + 0.0722 * Linear[c.B];

    public static double Ratio(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Mix toward the high-contrast ink in steps of 0.05 until the color reaches 4.5:1 on every surface.</summary>
    public static Color Lifted(Color c, IReadOnlyList<Color> surfaces, bool light = false)
    {
        var ink = light ? Colors.Black : Colors.White;
        for (var step = 0; step < 20; step++)
        {
            var lifted = step == 0 ? c : ThemeManager.Mix(c, ink, step * 0.05);
            if (surfaces.All(s => Ratio(lifted, s) >= Text)) return lifted;
        }
        return ink;
    }
}
