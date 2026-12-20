using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Github;
using QNotch.Modules.Media;
using QNotch.Modules.Weather;
using QNotch.Shell;
using QNotch.Theme;
using QNotch.Theme.Liquid;
using MediaState = QNotch.Modules.Media.MediaState;

/// <summary>An opaque or premultiplied picture in memory, BGRA, for the liquid glass checks. All of them are made up here or drawn by WPF or the shader.</summary>
internal sealed record Picture(int Width, int Height, byte[] Bgra)
{
    public static Picture Make(int width, int height, Func<double, double, Vector3> color)
    {
        var p = new Picture(width, height, new byte[width * height * 4]);
        Parallel.For(0, height, y => { for (var x = 0; x < width; x++) p.Set(x, y, color(x + 0.5, y + 0.5), 1); });
        return p;
    }

    void Set(int x, int y, Vector3 c, float a)
    {
        c = Vector3.Clamp(c, Vector3.Zero, Vector3.One) * 255;
        var i = (y * Width + x) * 4;
        (Bgra[i], Bgra[i + 1], Bgra[i + 2], Bgra[i + 3]) = ((byte)MathF.Round(c.Z), (byte)MathF.Round(c.Y), (byte)MathF.Round(c.X), (byte)MathF.Round(a * 255));
    }

    int At(double x, double y) => (Math.Clamp((int)y, 0, Height - 1) * Width + Math.Clamp((int)x, 0, Width - 1)) * 4;
    public Vector3 this[double x, double y] { get { var i = At(x, y); return new Vector3(Bgra[i + 2], Bgra[i + 1], Bgra[i]) / 255f; } }
    public float Alpha(double x, double y) => Bgra[At(x, y) + 3] / 255f;

    /// <summary>This premultiplied picture over another of the same size, or over the part of a larger one at <paramref name="left"/>, <paramref name="top"/>.</summary>
    public Picture Over(Picture behind, int left = 0, int top = 0)
    {
        var p = new Picture(Width, Height, new byte[Width * Height * 4]);
        Parallel.For(0, Height, y => { for (var x = 0; x < Width; x++) p.Set(x, y, this[x, y] + behind[x + left, y + top] * (1 - Alpha(x, y)), 1); });
        return p;
    }

    public Picture Crop(int left, int top, int width, int height, int zoom = 1) => Make(width * zoom, height * zoom, (x, y) => this[left + x / zoom, top + y / zoom]);

    /// <summary>Pictures next to each other, 8 pixels apart.</summary>
    public static Picture Beside(params Picture[] all)
    {
        var starts = new int[all.Length];
        for (var i = 1; i < all.Length; i++) starts[i] = starts[i - 1] + all[i - 1].Width + 8;
        return Make(starts[^1] + all[^1].Width, all.Max(a => a.Height), (x, y) =>
        {
            for (var i = 0; i < all.Length; i++) if (x >= starts[i] && x < starts[i] + all[i].Width && y < all[i].Height) return all[i][x - starts[i], y];
            return new Vector3(0.5f);
        });
    }

    public void Save(string path)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, Bgra, Width * 4)));
        using var file = File.Create(path);
        png.Save(file);
    }
}

/// <summary>
/// The shipped renderer and shader, drawing into a texture of their own: no window, no swap chain, no compositor and no screen. Only here can a drawn
/// picture come back to the processor, and it only ever holds made-up backgrounds.
/// </summary>
internal sealed unsafe class LiquidBench : IDisposable
{
    readonly Direct3D _d3d;
    readonly LiquidRenderer _renderer;
    public string Driver { get; }

    public LiquidBench(bool software = false)
    {
        try { (_d3d, Driver) = (new Direct3D(software), software ? "WARP" : "hardware"); }
        catch (Exception) when (!software) { (_d3d, Driver) = (new Direct3D(software: true), "WARP"); } // a build server without a graphics card
        _renderer = new LiquidRenderer(_d3d);
    }

    /// <summary>A made-up display as a texture, with its view.</summary>
    public sealed record Screen(ComPointer Texture, ComPointer View, int Width, int Height) : IDisposable { public void Dispose() { View.Dispose(); Texture.Dispose(); } }

    public Screen Upload(Picture p)
    {
        fixed (byte* b = p.Bgra)
        {
            var t = _d3d.CreateTexture(p.Width, p.Height, Direct3D.Bgra8, target: false, b, p.Width * 4);
            return new Screen(t, _d3d.CreateView(t), p.Width, p.Height);
        }
    }

    /// <summary>The same display as an HDR one has it: linear light, with SDR white at <paramref name="white"/>.</summary>
    public Screen UploadHdr(Picture p, float white)
    {
        static float Lin(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        var half = new Half[p.Width * p.Height * 4];
        for (var i = 0; i < p.Width * p.Height; i++)
        {
            (half[i * 4], half[i * 4 + 1], half[i * 4 + 2], half[i * 4 + 3]) = ((Half)(Lin(p.Bgra[i * 4 + 2] / 255f) * white), (Half)(Lin(p.Bgra[i * 4 + 1] / 255f) * white), (Half)(Lin(p.Bgra[i * 4] / 255f) * white), (Half)1f);
        }
        fixed (Half* b = half)
        {
            var t = _d3d.CreateTexture(p.Width, p.Height, Direct3D.Rgba16Float, target: false, b, p.Width * 8);
            return new Screen(t, _d3d.CreateView(t), p.Width, p.Height);
        }
    }

    /// <param name="light">Light or dark glass; null: what the glass itself chooses there.</param>
    public Picture Draw(LiquidFrame frame, LiquidLook look, Screen source, float white = 0, bool? light = null)
    {
        var shade = (light ?? IsBright(frame, source, LiquidOptics.LightFrom, white)) ? 1 : 0;
        using var texture = _d3d.CreateTexture(frame.Width, frame.Height, Direct3D.Bgra8);
        using (var target = _d3d.CreateTarget(texture)) _renderer.Draw(frame, look, source.View, source.Width, source.Height, white, shade, target);
        return Read(texture, frame.Width, frame.Height);
    }

    /// <summary>Milliseconds one picture takes, its copies and blur included: many in a row, then one read that waits for the last.</summary>
    public double Time(LiquidFrame frame, LiquidLook look, Picture source, int times)
    {
        using var s = Upload(source);
        using var texture = _d3d.CreateTexture(frame.Width, frame.Height, Direct3D.Bgra8);
        using var target = _d3d.CreateTarget(texture);
        void Go(int n) { for (var i = 0; i < n; i++) _renderer.Draw(frame, look, s.View, s.Width, s.Height, 0, 0, target); Read(texture, frame.Width, frame.Height); }
        Go(20);
        var alone = System.Diagnostics.Stopwatch.StartNew();
        Read(texture, frame.Width, frame.Height);
        var read = alone.Elapsed.TotalMilliseconds;
        var all = System.Diagnostics.Stopwatch.StartNew();
        Go(times);
        return (all.Elapsed.TotalMilliseconds - read) / times;
    }

    public Picture Draw(LiquidFrame frame, LiquidLook look, Picture source, bool? light = null)
    {
        using var s = Upload(source);
        return Draw(frame, look, s, light: light);
    }

    /// <summary>The glass's own question: whether it is at least that bright behind the judged part.</summary>
    public bool IsBright(LiquidFrame frame, Screen source, float limit, float white = 0) =>
        _renderer.IsBright(frame, limit, source.View, source.Width, source.Height, white) ?? throw new InvalidOperationException("the graphics card did not answer");

    public bool IsBright(LiquidFrame frame, Picture source, float limit = LiquidOptics.LightFrom)
    {
        using var s = Upload(source);
        return IsBright(frame, s, limit);
    }

    /// <summary>Whether the glass drawn from <paramref name="drawn"/> has to be drawn again for <paramref name="now"/>.</summary>
    public bool Changed(LiquidFrame frame, Screen drawn, Screen now, float white = 0)
    {
        Draw(frame, LiquidLook.Standard, drawn, white);
        return _renderer.Changed(frame, LiquidLook.Standard, now.View, now.Width, now.Height, white);
    }

    Picture Read(ComPointer texture, int width, int height)
    {
        var desc = Direct3D.Describe(texture);
        (desc.Usage, desc.BindFlags, desc.CpuAccess) = (3, 0, 0x20000); // a staging copy
        nint p;
        Direct3D.Check(((delegate* unmanaged[Stdcall]<nint, TextureDesc*, void*, nint*, int>)_d3d.Device[5])(_d3d.Device.Ptr, &desc, null, &p));
        using var copy = new ComPointer(p);
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)_d3d.Context[47])(_d3d.Context.Ptr, copy.Ptr, texture.Ptr);
        var map = stackalloc nint[2];
        Direct3D.Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, void*, int>)_d3d.Context[14])(_d3d.Context.Ptr, copy.Ptr, 0, 1, 0, map));
        var picture = new Picture(width, height, new byte[width * height * 4]);
        var pitch = (int)(map[1] & 0xFFFFFFFF);
        for (var y = 0; y < height; y++) new ReadOnlySpan<byte>((byte*)map[0] + y * pitch, width * 4).CopyTo(picture.Bgra.AsSpan(y * width * 4));
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)_d3d.Context[15])(_d3d.Context.Ptr, copy.Ptr, 0);
        return picture;
    }

    public void Dispose() { _renderer.Dispose(); _d3d.Dispose(); }
}

/// <summary>A display made of one picture, in place of the capture. Textures are made where the glass asks for them, on its own thread.</summary>
/// <param name="first">Null: it has no picture until <see cref="Post"/>.</param>
internal sealed class MadeUp(Direct3D d3d, LiquidDisplay display, Action arrived, int width, int height, Picture? first) : ILiquidSource
{
    readonly Lock _gate = new();
    readonly List<Area[]?> _reports = [];
    Picture? _next = first, _now = first, _taken;
    ComPointer? _texture, _view;
    public static MadeUp? Last;
    public volatile bool Disposed, Lost;
    volatile bool _ended, _slow;
    /// <summary>How many pictures were taken, and how many of them were made into a texture because the glass asked for one.</summary>
    public int Takes, Views;
    public LiquidDisplay Display => display;
    public int Width => width;
    public int Height => height;
    public float White => 0;
    public DirtyAreas Dirty { get; } = new(width, height);
    public bool Slow { get => _slow; set => _slow = value; }
    public bool HasNews { get { lock (_gate) return _next is not null; } }
    public bool Ended => _ended;
    public Picture Now => _now!;
    /// <summary>The picture of the last texture: what the glass really looked at.</summary>
    public volatile Picture? Seen;

    /// <param name="dirty">Where the display says it changed; null: it cannot say, as before Windows 11 24H2.</param>
    public void Post(Picture p, Area[]? dirty = null)
    {
        lock (_gate) { _now = _next = p; _reports.Add(dirty); }
        arrived();
    }
    public void End() { _ended = true; arrived(); }

    public bool Take()
    {
        if (Lost) throw new System.Runtime.InteropServices.COMException("check: the graphics device is gone", unchecked((int)0x887A0005));
        Dirty.Clear();
        lock (_gate)
        {
            if (_next is null) return false;
            foreach (var report in _reports)
                if (report is null) Dirty.Unknown(); else foreach (var a in report) Dirty.Add(a.Left, a.Top, a.Right - a.Left, a.Bottom - a.Top);
            _reports.Clear();
            (_taken, _next) = (_next, null);
        }
        Free();
        Interlocked.Increment(ref Takes);
        return true;
    }

    public unsafe ComPointer? View
    {
        get
        {
            if (_view is not null || _taken is not { } p) return _view;
            fixed (byte* b = p.Bgra) _texture = d3d.CreateTexture(p.Width, p.Height, Direct3D.Bgra8, target: false, b, p.Width * 4);
            Seen = p;
            Interlocked.Increment(ref Views);
            return _view = d3d.CreateView(_texture);
        }
    }

    void Free() { _view?.Dispose(); _texture?.Dispose(); _view = _texture = null; }
    public void Dispose() { Free(); _taken = null; Disposed = true; }
}

/// <summary>A real notch window with a real Home and made-up data, never shown, and WPF's own picture of what it draws. The window's place on the made-up
/// display is <see cref="Left"/>, 0.</summary>
internal static class LiquidStage
{
    public const int Left = 100;
    public static int Wide(double scale) => (int)Math.Round(NotchWindow.WinW * scale);
    public static int High(double scale) => (int)Math.Round(NotchWindow.WinH * scale);

    /// <summary>What is behind the notch. Lengths are in DIPs, and so are x and y.</summary>
    public static readonly (string Name, Func<double, double, Vector3> Color)[] Backgrounds =
    [
        ("mixed", Mixed), ("white", (_, _) => Vector3.One), ("black", (_, _) => Vector3.Zero), ("gray", (_, _) => new(0.5f)),
        ("grid", Grid),
        ("cyan", (_, _) => new(0, 1, 1)), ("magenta", (_, _) => new(1, 0, 1)), ("gold", (_, _) => new(1, 0.75f, 0)), ("yellow", (_, _) => new(1, 1, 0)), ("green", (_, _) => new(0, 1, 0)),
    ];

    public static readonly string[] Names = [.. Backgrounds.Select(b => b.Name), "page", "code"];
    static readonly Dictionary<(string, double), Picture> Made = [];

    public static Picture Background(string name, double scale) => Made.TryGetValue((name, scale), out var made) ? made : Made[(name, scale)] = name is "page" or "code" ? Text(name == "code", scale) : Plain(name, scale);

    /// <summary>A made-up web page or editor, in real type, drawn by WPF.</summary>
    static Picture Text(bool code, double scale)
    {
        int width = Wide(scale) + (int)(2 * Left * scale), height = High(scale) + (int)(60 * scale);
        static Brush Of(uint c) => new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c));
        var v = new DrawingVisual();
        using (var d = v.RenderOpen())
        {
            d.DrawRectangle(Of(code ? 0x16161Eu : 0xFAFAF8), null, new Rect(0, 0, 2000, 1000));
            void Line(string s, double x, double y, double size, uint color, string font, bool bold = false) => d.DrawText(new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(font), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, Of(color), scale), new Point(x, y));
            if (code)
            {
                string[] lines = ["export async function tide(harbour: Harbour, at: Date) {", "  const high = await harbour.nextHighWater(at);", "  if (!high) return { level: 0, rising: false };", "",
                    "  // Half a cosine between two turns of the tide.", "  const phase = (at.getTime() - high.before) / high.period;", "  return {", "    level: high.mean + high.range * Math.cos(phase * Math.PI),", "    rising: phase > 0.5,", "  };", "}"];
                uint[] colors = [0xBB9AF7, 0x7AA2F7, 0xC0CAF5, 0xC0CAF5, 0x7D86B2, 0x9ECE6A, 0xC0CAF5, 0x7DCFFF, 0xFF9E64, 0xC0CAF5, 0xC0CAF5];
                for (var i = 0; i < 23; i++) Line($"{i + 1,3}   {lines[i % lines.Length]}{(i % 4 == 1 ? "   // harbours without tide tables use the nearest one" : "")}", 30, 4 + i * 21, 14, colors[i % colors.Length], "Consolas");
            }
            else
            {
                Line("Light bends where the glass is curved", 60, 8, 30, 0x1B1D22, "Georgia", true);
                string[] lines = ["Through the flat middle of a lens you see straight ahead. Near the rim the surface turns away, and light that enters there leaves",
                    "at another angle. A line of text that crosses the rim is pulled toward the middle, squeezed, and finally turned over.", "A drop of water on a printed page does the same to the letters under it, and so does a paperweight on a map."];
                for (var i = 0; i < 4; i++) Line(lines[i % 3], 60, 58 + i * 26, 15.5, 0x2A2D34, "Segoe UI");
                for (var i = 0; i < 7; i++) d.DrawRectangle(Of(new[] { 0xE53E5Du, 0xF2A20Cu, 0x12A37Bu, 0x3566E8u }[i % 4]), null, new Rect(20 + i * 134, 186, 120, 110));
                Line("What a blur does instead", 60, 318, 26, 0x1B1D22, "Georgia", true);
                for (var i = 0; i < 5; i++) Line(lines[(i + 1) % 3], 60, 362 + i * 26, 15.5, 0x2A2D34, "Segoe UI");
            }
        }
        var target = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(v);
        var p = new Picture(width, height, new byte[width * height * 4]);
        target.CopyPixels(p.Bgra, width * 4, 0);
        return p;
    }

    static Picture Plain(string name, double scale)
    {
        var color = Backgrounds.First(b => b.Name == name).Color;
        return Picture.Make(Wide(scale) + (int)(2 * Left * scale), High(scale) + (int)(60 * scale), (x, y) => color(x / scale, y / scale));
    }

    static Vector3 Hex(uint c) => new Vector3(c >> 16 & 255, c >> 8 & 255, c & 255) / 255f;

    static Vector3 Mixed(double x, double y)
    {
        var c = Vector3.Lerp(Hex(0x0B1733), Hex(0x35125A), (float)Math.Clamp(y / 480, 0, 1));
        foreach (var (cx, cy, r, color) in new (double, double, double, uint)[] { (190, 90, 150, 0xFF3D81), (470, 230, 170, 0x12C7B5), (760, 80, 160, 0xFFB020), (300, 400, 140, 0x3B6BFF), (860, 380, 150, 0xF2F4FF) })
            c = Vector3.Lerp(c, Hex(color), (float)Math.Clamp((r - Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy))) / 3 + 0.5, 0, 1));
        return c;
    }

    static Vector3 Grid(double x, double y)
    {
        const double a = 0.35;
        double u = x * Math.Cos(a) + y * Math.Sin(a), v = -x * Math.Sin(a) + y * Math.Cos(a);
        double Line(double w) => Math.Clamp(1.6 - Math.Abs((w % 34 + 34) % 34 - 17), 0, 1);
        return Vector3.Lerp(Vector3.Lerp(Hex(0x101318), Hex(0xFFA51F), (float)Line(v)), Vector3.One, (float)Line(u));
    }

    /// <summary>HomeView with Weather, Now playing, GitHub and a note, in the open panel with the header's own text, and a clock in the pill.</summary>
    public static void Fill(NotchWindow w)
    {
        var general = new GeneralSettings { ProfileName = "Sam Taylor", CardSizes = new() { ["weather"] = "Small", ["github"] = "Medium", ["note"] = "Small" } };
        var model = new ShellViewModel(general, () => { }) { ProfileInitial = "S", DateText = "Fri, Dec 18" };
        w.DataContext = model;
        var weather = new WeatherState { Status = WeatherStatus.Ready, TempText = "21°", ConditionText = "Partly cloudy", PlaceName = "Lisbon" };
        var github = new GithubState { GithubStatus = GithubStatus.Ready, GithubTotalText = "1,284 contributions", GithubStreakText = "12 day streak", GithubGraph = GithubData.Demo() };
        var media = new MediaState(new MediaModule()) { Title = "Weightless", Artist = "Marconi Union", HasTimeline = true, IsReady = true, HasSession = true, IsAvailable = true };
        var cards = new Registry<CardDescriptor>();
        cards.Register(new("weather", "Weather", 1, () => new WeatherCard(weather, new WeatherService(null!, weather, new WeatherSettings()), null!), DefaultSize: CardSize.Medium));
        cards.Register(new("media", "Now playing", 2, () => new MediaCard(media, null!), DefaultSize: CardSize.Medium));
        cards.Register(new("github", "GitHub", 3, () => new GithubCard(github, null!, null!), DefaultSize: CardSize.Medium));
        cards.Register(new("note", "Note", 4, () => new TextBlock { Text = "Pick up the parcel before six.", TextWrapping = TextWrapping.Wrap }, DefaultSize: CardSize.Small));
        // HomeView only asks the shell whether the layout is being edited and says when its cards moved. A real controller would start hooks and timers.
        var shell = (ShellController)RuntimeHelpers.GetUninitializedObject(typeof(ShellController));
        typeof(ShellController).GetField("_vm", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(shell, model);
        typeof(ShellController).GetField("_w", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(shell, w);
        w.TabHost.Children.Add(new HomeView(new CardLayout(cards, general), shell));
        // The header's tabs as the shell builds them, with Home selected.
        foreach (var glyph in new[] { Glyphs.Home, Glyphs.Music, Glyphs.Clipboard, Glyphs.Robot, Glyphs.Folder })
            w.TabStrip.Children.Add(new RadioButton { Style = (Style)Application.Current.FindResource("TabButton"), Content = glyph, GroupName = "liquid-tabs", IsChecked = glyph == Glyphs.Home,
                Width = NotchWindow.TabW, Margin = new Thickness(glyph == Glyphs.Home ? 0 : NotchWindow.TabGap, 0, 0, 0) });
        w.TabIndicator.Width = NotchWindow.TabW;
        w.MoveTabIndicator(0, animate: false);
        TextBlock Pill(string text, string style) => new() { Text = text, Style = (Style)Application.Current.FindResource(style), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var t in new[] { Pill("14:32", "Title"), Pill("Weightless", "Muted"), Pill("21°", "Caption"), Pill("CPU 12%", "Muted") }) w.PillStrip.Children.Add(t);
        w.PillStrip.Children.OfType<TextBlock>().First().FontSize = 13;
        w.GlanceStrip.Children.Add(new TextBlock { Text = "Standup in 12 min", Style = (Style)Application.Current.FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center });
        Glance(w, false);
        Layout(w);
        w.InitPill();
        Layout(w);
    }

    public static void Glance(NotchWindow w, bool on) => w.Glance.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    public static void Layout(NotchWindow w)
    {
        w.RootElement.Measure(new Size(NotchWindow.WinW, NotchWindow.WinH));
        w.RootElement.Arrange(new Rect(0, 0, NotchWindow.WinW, NotchWindow.WinH));
        w.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Puts the window at a moment of its opening: 0 the pill, 1 the panel.</summary>
    public static void Open(NotchWindow w, double at)
    {
        w.SetOpen(at > 0, animate: false);
        if (at is > 0 and < 1)
        {
            w.PillLayer.Visibility = Visibility.Visible;
            typeof(NotchWindow).GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, [at]);
        }
        Layout(w);
    }

    /// <summary>What WPF draws for the window: premultiplied, clear where the glass shows.</summary>
    public static Picture Draw(NotchWindow w, double scale)
    {
        int width = Wide(scale), height = High(scale);
        var target = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(w.RootElement);
        var p = new Picture(width, height, new byte[width * height * 4]);
        target.CopyPixels(p.Bgra, width * 4, 0);
        return p;
    }

    public static LiquidFrame Frame(NotchWindow w, double scale, LiquidLook? look = null) =>
        w.LiquidNow(look ?? LiquidLook.Standard, scale, (int)(Left * scale), 0, Wide(scale), High(scale));

    /// <summary>The whole notch over a background, as it is on a display: the background, the shader's glass and WPF's drawing.</summary>
    /// <param name="light">Light or dark glass; null: what the glass itself chooses there. The notch wears the look for it.</param>
    public static Picture Compose(LiquidBench bench, NotchWindow w, string background, double scale, LiquidLook? look = null, bool? light = null)
    {
        look ??= LiquidLook.Standard;
        var behind = Background(background, scale);
        var frame = Frame(w, scale, look);
        var bright = light ?? bench.IsBright(frame, behind);
        if (w.IsLiquidLight != bright) { w.LiquidToned(bright); Layout(w); }
        var glass = bench.Draw(frame, look, behind, bright);
        return Draw(w, scale).Over(glass.Over(behind, (int)(Left * scale)));
    }

    /// <summary>An element's place in the window, in DIPs.</summary>
    public static Rect Box(NotchWindow w, FrameworkElement e)
    {
        var r = e.TransformToAncestor(w.RootElement).TransformBounds(new Rect(e.RenderSize));
        r.Offset(VisualTreeHelper.GetOffset(w.RootElement));
        return r;
    }

    /// <summary>Everything that is drawn in <paramref name="parent"/>. The checks' windows are never shown, so <c>IsVisible</c> says no to all of it.</summary>
    public static IEnumerable<DependencyObject> Tree(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement ui && (ui.Visibility != Visibility.Visible || ui.Opacity == 0)) continue;
            yield return child;
            foreach (var nested in Tree(child)) yield return nested;
        }
    }

    public static Vector3 Rgb(Color c) => new Vector3(c.R, c.G, c.B) / 255f;
    public static double Contrast(Vector3 a, Vector3 b)
    {
        double x = LiquidOptics.Luminance(a), y = LiquidOptics.Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}
