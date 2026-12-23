using System.Buffers.Binary;
using System.Buffers.Text;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QNotch.Core;

/// <summary>A PNG of a theme or a pet. Its size is known from the header; it is decoded when something draws it.</summary>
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

/// <summary>What the entries of a theme collection have in common: strict JSON values that know where they are, and pictures.</summary>
internal static class PackReader
{
    public const int MaxPictures = 32, MaxSide = 2048, MaxPixels = 4_194_304;

    /// <summary>A rule was broken at this place of the file. It never leaves the reader: the app says only that the file cannot be used.</summary>
    internal sealed class Broken(string at) : Exception(at)
    {
        public string At => Message;
    }

    /// <summary>An entry's <c>pictures</c>. Nothing is decoded.</summary>
    public static Dictionary<string, ThemePicture> Pictures(Node list)
    {
        var pictures = new Dictionary<string, ThemePicture>();
        long pixels = 0;
        foreach (var (key, node) in list.Entries(1, MaxPictures))
        {
            if (!IsPictureName(key)) throw node.Broken();
            var picture = Png(ThemeFile.Text(node.Value)) ?? throw node.Broken();
            if ((pixels += (long)picture.Width * picture.Height) > MaxPixels) throw node.Broken();
            pictures[key] = picture;
        }
        return pictures;
    }

    /// <summary>The cover and the arm of something that plays the song, in a box of this size (spec/pets.md, Media).</summary>
    public static RecordPlan Record(Node m, int width, int height, IReadOnlyDictionary<string, ThemePicture> pictures)
    {
        var arm = m["arm"].NameIn(pictures);
        var cover = m["cover"].Items(3, 3);
        var radius = cover[2].Number(1, Math.Min(width, height) / 2);
        var pivot = m["pivot"].Items(2, 2);
        var angles = m["angles"].Items(3, 3);
        return new(arm, cover[0].Number(radius, width - radius), cover[1].Number(radius, height - radius), radius,
            pivot[0].Number(0, width), pivot[1].Number(0, height), angles[0].Number(-180, 180), angles[1].Number(-180, 180), angles[2].Number(-180, 180));
    }

    /// <summary>Decodes every picture. The place of the first damaged one in its entry, for authors' tools only; null when all are good.</summary>
    public static string? Damaged(IReadOnlyDictionary<string, ThemePicture> pictures)
    {
        foreach (var (name, picture) in pictures)
        {
            try { _ = picture.Image; }
            // What WIC throws on a damaged file is not one kind of exception.
            catch (Exception ex) when (ex is not OutOfMemoryException) { return "pictures." + name; }
        }
        return null;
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
    internal readonly struct Node(JsonElement value, string at)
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

        public int Number(int min, int max) => ThemeFile.Whole(value) is { } n && n >= min && n <= max ? (int)n : throw Broken();

        public int Choice(params string[] values) => Array.IndexOf(values, ThemeFile.Text(value) ?? "") is var i and >= 0 ? i : throw Broken();

        /// <summary>The name of one of these pictures.</summary>
        public string NameIn(IReadOnlyDictionary<string, ThemePicture> pictures) => ThemeFile.Text(value) is { } key && pictures.ContainsKey(key) ? key : throw Broken();
    }
}
