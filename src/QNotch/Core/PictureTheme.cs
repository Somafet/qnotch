using System.Buffers.Binary;
using System.Buffers.Text;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QNotch.Theme;

namespace QNotch.Core;

/// <summary>What the collapsed pill shows and the room it keeps at its ends (spec/picture-themes.md, The pill).</summary>
public sealed record PillPlan(bool Line, int Start, int End, bool Agents = false, bool Keys = false)
{
    public static readonly PillPlan Usual = new(false, 0, 0);
}

public sealed record ThemeLevel(Color Fill, Color Edge);

/// <summary>Artwork and a progress indicator in the coordinates of a part. Angles are clockwise degrees.</summary>
public sealed record PartMedia(string Arm, int CenterX, int CenterY, int Radius, int PivotX, int PivotY, int Parked, int Start, int End);

/// <summary>One step of a move: a picture, and how long it shows in milliseconds.</summary>
public sealed record MoveStep(string Picture, int Ms);

/// <summary>A picture that sits on the notch (spec/picture-themes.md, Parts).</summary>
/// <param name="FromEnd"><paramref name="X"/> counts from the right end of the pill, not the left one.</param>
/// <param name="Panel">Its place in the open panel: from the panel's side and from the top edge of a Home card. Null: not in the panel.</param>
/// <param name="Pointer">Pictures for where the pointer is in the open panel (<see cref="PictureTheme.PointerKeys"/>).</param>
/// <param name="Follow">Pictures for following a slider or a dragged card (<see cref="PictureTheme.FollowKeys"/>).</param>
/// <param name="Inside">Where the edge has no room, it stands inside a card: its top this far below the card's top edge. Null: never inside.</param>
/// <param name="OnPill">False: only in the open panel, where it fades in with the panel's content instead of travelling from the pill.</param>
public sealed record ThemePart(bool FromEnd, int X, int Y, int Width, int Height, IReadOnlyDictionary<string, string> Pictures,
    IReadOnlyDictionary<string, IReadOnlyList<MoveStep>> Moves, (int X, int Y)? Panel, IReadOnlyDictionary<string, string> Pointer,
    IReadOnlyDictionary<string, string> Follow, int? Inside = null, IReadOnlyList<string>? Hours = null, PartMedia? Media = null, bool OnPill = true)
{
    /// <summary>A specific state takes priority over the local hour, then the ordinary rest picture.</summary>
    public string? PictureOf(string state, int hour) =>
        state != "rest" && Pictures.TryGetValue(state, out var own) ? own : Hours?[hour] ?? Pictures.GetValueOrDefault("rest");

    /// <summary>In the panel it takes the pointer on its visible pixels: it has a picture or a sequence for the pointer being on it.</summary>
    public bool TakesPointer => Pointer.ContainsKey("over") || Pointer.ContainsKey("pressed") || Moves.Keys.Any(PictureTheme.IsPointerEvent);

    /// <summary>Every picture it can show, for the shape that steps aside and takes the pointer.</summary>
    public IEnumerable<string> AllPictures => Pictures.Values.Concat(Moves.Values.SelectMany(m => m.Select(s => s.Picture)))
        .Concat(Pointer.Values).Concat(Follow.Values).Concat(Hours ?? []).Concat(Media is null ? [] : new[] { Media.Arm }).Distinct();
}

/// <summary>A picture in place of something the app draws (spec/picture-themes.md, Frames). The slices are in DIPs.</summary>
public sealed record ThemeFrame(string Picture, int Scale, int Left, int Top, int Right, int Bottom, bool RepeatAcross, bool RepeatDown);

/// <summary>A PNG of a theme. Its size is known from the header; it is decoded when something draws it.</summary>
public sealed class ThemePicture(ReadOnlyMemory<byte> png, int width, int height)
{
    BitmapSource? _image;

    public int Width => width;
    public int Height => height;
    internal bool IsDecoded => _image is not null;

    /// <summary>The picture as sRGB with premultiplied alpha, frozen. Throws when the PNG is damaged.</summary>
    public BitmapSource Image => _image ??= Decode();

    internal void Release() => _image = null;

    /// <summary>The picture in small, for a tile in Settings: about <paramref name="width"/> pixels wide, and not kept here. Null when the PNG is damaged.</summary>
    internal BitmapSource? Small(int width)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width < Width) image.DecodePixelWidth = Math.Max(1, width);
            image.StreamSource = new MemoryStream(png.ToArray(), writable: false);
            image.EndInit();
            image.Freeze();
            return image;
        }
        // What WIC throws on a damaged file is not one kind of exception.
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    BitmapSource Decode()
    {
        if (!HasAllPixels(png.Span)) throw new InvalidDataException("The picture's data is damaged or incomplete");
        var frame = new PngBitmapDecoder(new MemoryStream(png.ToArray(), writable: false), BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        if (frame.PixelWidth != width || frame.PixelHeight != height) throw new InvalidDataException("The picture has another size than its header says");
        // The same pixels at 96 dpi and with nothing of the decoder behind them.
        var pixels = new byte[width * height * 4];
        new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0).CopyPixels(pixels, width * 4, 0);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }

    /// <summary>Whether the pixel data unpacks, with its checksum, to exactly what the header says. The system's decoder draws a damaged picture without a word.</summary>
    static bool HasAllPixels(ReadOnlySpan<byte> png)
    {
        using var packed = new MemoryStream();
        for (var at = 8; at < png.Length;) // whole chunks: checked when the file was read
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png[at..]);
            if (png.Slice(at + 4, 4).SequenceEqual("IDAT"u8)) packed.Write(png.Slice(at + 8, length));
            at += 12 + length;
        }
        int width = BinaryPrimitives.ReadInt32BigEndian(png[16..]), height = BinaryPrimitives.ReadInt32BigEndian(png[20..]);
        var (depth, channels, interlaced) = (png[24], png[25] switch { 0 or 3 => 1, 4 => 2, 2 => 3, 6 => 4, _ => 0 }, png[28] != 0);
        if (channels == 0) return false;
        long want = 0;
        // Each line has one byte more than its pixels. An interlaced picture is seven smaller ones.
        foreach (var (x, y, dx, dy) in interlaced ? Passes : [(0, 0, 1, 1)])
        {
            int w = (width - x + dx - 1) / dx, h = (height - y + dy - 1) / dy;
            if (w > 0 && h > 0) want += (1 + ((long)w * depth * channels + 7) / 8) * h;
        }
        packed.Position = 0;
        using var pixels = new ZLibStream(packed, CompressionMode.Decompress);
        var buffer = new byte[65536];
        long got = 0;
        try { while (got <= want && pixels.Read(buffer) is var n and > 0) got += n; }
        catch (InvalidDataException) { return false; }
        return got == want;
    }

    static readonly (int X, int Y, int Dx, int Dy)[] Passes = [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];
}

/// <summary>
/// What a picture theme adds to its colors (spec/picture-themes.md): its own text colors, pictures, what the pill shows, the parts on the notch and the frames.
/// Data only. <see cref="Read"/> checks all of it but the pixels, which <see cref="Prepare"/> decodes and checks before the theme shows for the first time.
/// </summary>
public sealed class PictureTheme
{
    public const int LatestVersion = 4;
    public const int MaxPictures = 32, MaxSide = 2048, MaxPixels = 4_194_304, MaxParts = 4, MaxRoom = 120, MaxPart = 160, MaxHang = 24, MaxSteps = 16, MaxStepMs = 1000, MaxMoveMs = 3000, MaxInside = 48, MaxSlice = 64, MaxThumb = 24;
    /// <summary>The pill's own margins left and right of its content, and its height (NotchWindow.xaml).</summary>
    internal const int MarginStart = 16, MarginEnd = 18, PillHeight = 38;
    const int PanelWidth = 720;

    /// <summary>The states, the first true one being the state now (spec/picture-themes.md, States).</summary>
    public static readonly IReadOnlyList<string> States = ["agent-waiting", "timer-ended", "battery-low", "timer", "cpu-high", "agent-working", "playing", "paused", "rest"];
    /// <summary>The move for another song while one plays.</summary>
    public const string Song = "song";
    /// <summary>What else can play a move (spec/picture-themes.md, Events).</summary>
    public static readonly IReadOnlyList<string> Events = [Song, "panel-opened", "panel-closed", "edit-started", "edit-ended", "pointer-in", "pointer-out", "pointer-move",
        "click", "click-2", "click-3", "click-4", "click-5", "charger-in", "charger-out", "agent-done", "muted", "unmuted", "headphones-in", "headphones-out"];
    /// <summary>The pointer's pictures, in the order that settles a tie (spec/picture-themes.md, Pointer).</summary>
    public static readonly IReadOnlyList<string> PointerKeys = ["pressed", "over", "left", "right", "above", "below", "above-left", "above-right", "below-left", "below-right"];
    public static readonly IReadOnlyList<string> FollowKeys = ["slider", "card"];
    /// <summary>An event that only the pointer on the part brings.</summary>
    public static bool IsPointerEvent(string key) => key.StartsWith("pointer-", StringComparison.Ordinal) || key.StartsWith("click", StringComparison.Ordinal);

    /// <summary>The frames, and how far text stands at least from each edge and from a corner (both ways added up); null: no text.</summary>
    public static readonly IReadOnlyDictionary<string, (int Edge, int Corner)?> Slots = new Dictionary<string, (int, int)?>
    { ["card"] = (12, 24), ["control"] = (4, 18), ["accent"] = (4, 18), ["field"] = (6, 14), ["tabs"] = (4, 18), ["track"] = null, ["fill"] = null, ["thumb"] = null };

    /// <summary>How far a frame is mixed toward white under the pointer, and toward black while pressed.</summary>
    public const double CardHover = 0.04, Hover = 0.08, Press = 0.10;

    static readonly string[] Keys = ["version", "name", "top", "bottom", "card", "border", "accent", "opacity", "text", "textSecondary", "textTertiary"];
    static readonly string[] Common = [.. Keys, "pictures", "pill", "parts", "frames"];
    static readonly string[] PartKeys = ["from", "x", "y", "width", "height", "pictures", "moves", "panel", "pointer", "follow"];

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
    public required IReadOnlyList<ThemePart> Parts { get; init; }
    public required IReadOnlyDictionary<string, ThemeFrame> Frames { get; init; }
    /// <summary>Gradient endpoints, card, hovered card and any extra fill colors drawn under them.</summary>
    public required IReadOnlyList<Color> Surfaces { get; init; }

    // ---------- reading ----------

    /// <summary>A rule was broken at this place of the file. It never leaves the reader: the app says only that the file cannot be used.</summary>
    internal sealed class Broken(string at) : Exception(at)
    {
        public string At => Message;
    }

    /// <summary>One picture theme object. Throws <see cref="Broken"/> at the first problem.</summary>
    internal static ThemeFile Read(JsonElement root, string at)
    {
        var extended = ThemeFile.Whole(root.GetProperty("version")) == 4;
        var theme = new Node(root, at).Object(extended ? [.. Common, "appearance", "typeface", "level"] : Common, needed: Keys);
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
            Color ReadColor(Node node) => ThemeFile.Hex(ThemeFile.Text(node.Value)) ?? throw node.Broken();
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

        var pictures = new Dictionary<string, ThemePicture>();
        if (theme.Has("pictures"))
        {
            var all = theme["pictures"].Entries(1, MaxPictures);
            long pixels = 0;
            foreach (var (key, node) in all)
            {
                if (!IsPictureName(key)) throw node.Broken();
                var picture = Png(ThemeFile.Text(node.Value)) ?? throw node.Broken();
                if ((pixels += (long)picture.Width * picture.Height) > MaxPixels) throw node.Broken();
                pictures[key] = picture;
            }
        }
        string Picture(Node node) => ThemeFile.Text(node.Value) is { } key && pictures.ContainsKey(key) ? key : throw node.Broken();

        var pill = PillPlan.Usual;
        if (theme.Has("pill"))
        {
            var p = theme["pill"].Object(["content", "start", "end"]);
            var content = p.Has("content") ? p["content"].Choice(extended ? ["segments", "line", "agents", "keys"] : ["segments", "line"]) : 0;
            pill = new(content is 1 or 2, p.Has("start") ? p["start"].Number(0, MaxRoom) : 0, p.Has("end") ? p["end"].Number(0, MaxRoom) : 0,
                Agents: content == 2, Keys: content == 3);
        }

        var parts = new List<ThemePart>();
        if (theme.Has("parts"))
            foreach (var node in theme["parts"].Items(1, MaxParts))
            {
                var p = node.Object(extended ? [.. PartKeys, "hours", "media", "pill"] : PartKeys, needed: ["from", "x", "y", "width", "height", "pictures"]);
                var end = p["from"].Choice("start", "end") == 1;
                int width = p["width"].Number(1, MaxPart), height = p["height"].Number(1, MaxPart);
                // A part only in the panel is never on the pill, so the room the pill keeps free does not bind it.
                var onPill = !p.Has("pill") || p["pill"].Flag();
                int startRoom = onPill ? pill.Start : MaxRoom, endRoom = onPill ? pill.End : MaxRoom;
                // Only in the room the pill keeps free, and at most a little out of it.
                var x = end ? p["x"].Number(-(endRoom + MarginEnd), MaxHang - width) : p["x"].Number(-MaxHang, startRoom + MarginStart - width);
                var y = p["y"].Number(0, PillHeight + MaxHang - height);
                var states = new Dictionary<string, string>();
                foreach (var (key, picture) in p["pictures"].Entries(1, States.Count))
                    states[States.Contains(key) ? key : throw picture.Broken()] = Picture(picture);
                var moves = new Dictionary<string, IReadOnlyList<MoveStep>>();
                if (p.Has("moves"))
                    foreach (var (key, move) in p["moves"].Entries(1, States.Count + Events.Count))
                    {
                        if (!Events.Contains(key) && !States.Contains(key)) throw move.Broken();
                        var steps = new List<MoveStep>();
                        foreach (var step in move.Items(1, MaxSteps))
                        {
                            var pair = step.Items(2, 2);
                            steps.Add(new(Picture(pair[0]), pair[1].Number(30, MaxStepMs)));
                        }
                        if (steps.Sum(s => s.Ms) > MaxMoveMs) throw move.Broken();
                        moves[key] = steps;
                    }
                (int, int)? panel = null;
                int? inside = null;
                if (p.Has("panel"))
                {
                    var place = p["panel"].Object(["x", "y", "inside"], needed: ["x", "y"]);
                    panel = (end ? place["x"].Number(-PanelWidth, -width) : place["x"].Number(0, PanelWidth - width), place["y"].Number(-PanelWidth, Math.Min(0, MaxHang - height)));
                    if (place.Has("inside")) inside = place["inside"].Number(0, MaxInside);
                }
                if (!onPill && panel is null) throw p["pill"].Broken();
                Dictionary<string, string> Named(string key, IReadOnlyList<string> keys)
                {
                    var named = new Dictionary<string, string>();
                    if (p.Has(key))
                        foreach (var (k, picture) in p[key].Entries(1, keys.Count))
                            named[keys.Contains(k) ? k : throw picture.Broken()] = Picture(picture);
                    return named;
                }
                var pointer = Named("pointer", PointerKeys);
                var follow = Named("follow", FollowKeys);
                if (follow.Count > 0 && panel is null) throw p["follow"].Broken();
                var hours = p.Has("hours") ? p["hours"].Items(24, 24).Select(Picture).ToArray() : null;
                PartMedia? media = null;
                if (p.Has("media"))
                {
                    if (hours is not null || panel is not null || pointer.Count != 0 || !states.ContainsKey("rest")) throw p["media"].Broken();
                    var m = p["media"].Object(["arm", "cover", "pivot", "angles"], "arm", "cover", "pivot", "angles");
                    var arm = Picture(m["arm"]);
                    var cover = m["cover"].Items(3, 3);
                    var radius = cover[2].Number(1, Math.Min(width, height) / 2);
                    var pivot = m["pivot"].Items(2, 2);
                    var angles = m["angles"].Items(3, 3);
                    media = new(arm, cover[0].Number(radius, width - radius), cover[1].Number(radius, height - radius), radius,
                        pivot[0].Number(0, width), pivot[1].Number(0, height), angles[0].Number(-180, 180), angles[1].Number(-180, 180), angles[2].Number(-180, 180));
                }
                parts.Add(new(end, x, y, width, height, states, moves, panel, pointer, follow, inside, hours, media, onPill));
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
                Text = text, TextSecondary = secondary, TextTertiary = tertiary, Pictures = pictures, Pill = pill, Parts = parts, Frames = frames, Surfaces = surfaces,
            },
        };
    }

    static bool IsPictureName(string s) => s.Length is >= 1 and <= 24 && char.IsAsciiLetterLower(s[0]) && s.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    /// <summary>A PNG in base64: the signature, whole chunks from IHDR to IEND, and a size within the limits. Nothing is decoded.</summary>
    static ThemePicture? Png(string? base64)
    {
        if (base64 is null || base64.Length % 4 != 0 || base64.AsSpan().IndexOfAny(" \t\r\n") >= 0 || !Base64.IsValid(base64)) return null;
        var bytes = Convert.FromBase64String(base64);
        ReadOnlySpan<byte> png = bytes;
        if (!png.StartsWith(Signature)) return null;
        int width = 0, height = 0;
        for (var at = Signature.Length; ;)
        {
            if (png.Length - at < 12) return null;
            var length = BinaryPrimitives.ReadUInt32BigEndian(png[at..]);
            if (length > png.Length - at - 12) return null;
            var type = png.Slice(at + 4, 4);
            var data = png.Slice(at + 8, (int)length);
            if (at == Signature.Length)
            {
                if (!type.SequenceEqual("IHDR"u8) || length != 13) return null;
                (width, height) = ((int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data), int.MaxValue), (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data[4..]), int.MaxValue));
                if (width is < 1 or > MaxSide || height is < 1 or > MaxSide) return null;
            }
            else if (type.SequenceEqual("IHDR"u8)) return null; // the size is checked once, so a second header cannot say another
            at += 12 + (int)length;
            if (type.SequenceEqual("IEND"u8)) return at == png.Length ? new(bytes, width, height) : null;
        }
    }

    static ReadOnlySpan<byte> Signature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>One value of the file and where it is.</summary>
    readonly struct Node(JsonElement value, string at)
    {
        public JsonElement Value => value;
        public Broken Broken() => new(at);
        public Node this[string key] => new(value.GetProperty(key), at + "." + key);
        public bool Has(string key) => value.TryGetProperty(key, out _);

        /// <summary>An object with no other keys than these and with every needed one.</summary>
        public Node Object(string[] keys, params string[] needed)
        {
            if (value.ValueKind != JsonValueKind.Object) throw Broken();
            foreach (var p in value.EnumerateObject())
                if (!keys.Contains(p.Name)) throw new Broken(at + "." + p.Name);
            foreach (var key in needed)
                if (!Has(key)) throw new Broken(at + "." + key);
            return this;
        }

        /// <summary>An object used as a list of named values.</summary>
        public List<(string Key, Node Value)> Entries(int min, int max)
        {
            if (value.ValueKind != JsonValueKind.Object || value.GetPropertyCount() is var n && (n < min || n > max)) throw Broken();
            var list = new List<(string, Node)>();
            foreach (var p in value.EnumerateObject()) list.Add((p.Name, new(p.Value, at + "." + p.Name)));
            return list;
        }

        public List<Node> Items(int min, int max)
        {
            if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is var n && (n < min || n > max)) throw Broken();
            var list = new List<Node>();
            foreach (var e in value.EnumerateArray()) list.Add(new(e, $"{at}[{list.Count}]"));
            return list;
        }

        public bool Flag() => value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw Broken() };

        public int Number(int min, int max) => ThemeFile.Whole(value) is { } n && n >= min && n <= max ? (int)n : throw Broken();

        public int Choice(params string[] values) => Array.IndexOf(values, ThemeFile.Text(value) ?? "") is var i and >= 0 ? i : throw Broken();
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
        foreach (var (name, picture) in Pictures)
        {
            try { _ = picture.Image; }
            // What WIC throws on a damaged file is not one kind of exception.
            catch (Exception ex) when (ex is not OutOfMemoryException) { at = "pictures." + name; break; }
        }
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

    /// <summary>A color the app did not choose, on one that may not be the app's either: mixed toward black or white, whichever stands out more there.</summary>
    public static Color Readable(Color c, Color behind) => Lifted(c, [behind], Ratio(Colors.Black, behind) >= Ratio(Colors.White, behind));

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
