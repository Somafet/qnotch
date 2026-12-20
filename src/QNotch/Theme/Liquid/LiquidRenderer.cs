using System.Numerics;
using System.Reflection;

namespace QNotch.Theme.Liquid;

/// <summary>
/// Draws the liquid glass: from a texture of the display into any target, on the graphics card only. It copies the part behind the glass, blurs two
/// smaller copies of it, then bends, splits, tones and lights it in one pass (LiquidGlass.hlsl). It knows nothing of windows or screen capture, so the
/// checks run this very code on pictures they made up. No method gives pixels back to the processor.
/// </summary>
internal sealed unsafe class LiquidRenderer : IDisposable
{
    const string Resource = "QNotch.LiquidGlass.hlsl";
    static readonly (string Entry, string Profile)[] Entries = [("FullScreen", "vs_4_0"), ("Copy", "ps_5_0"), ("Same", "ps_5_0"), ("Bright", "ps_5_0"), ("First", "ps_5_0"), ("Half", "ps_5_0"), ("Blur", "ps_5_0"), ("Glass", "ps_5_0")];
    static byte[][]? _compiled;

    readonly Direct3D _d3d;
    readonly ComPointer _vertex, _copy, _same, _bright, _first, _half, _blur, _glass, _constants, _sampler, _rasterizer, _occlusion;
    readonly Layer[] _layers = new Layer[5]; // the copy, half and its blur's other side, quarter and its blur's other side
    int _width, _height;

    sealed record Layer(ComPointer Texture, ComPointer View, ComPointer Target, int Width, int Height) : IDisposable
    {
        public void Dispose() { Target.Dispose(); View.Dispose(); Texture.Dispose(); }
    }

    public LiquidRenderer(Direct3D d3d)
    {
        _d3d = d3d;
        var code = _compiled ??= [.. Entries.Select(e => Direct3D.Compile(Source, e.Entry, e.Profile))];
        _vertex = d3d.CreateVertexShader(code[0]);
        (_copy, _same, _bright) = (d3d.CreatePixelShader(code[1]), d3d.CreatePixelShader(code[2]), d3d.CreatePixelShader(code[3]));
        (_first, _half, _blur, _glass) = (d3d.CreatePixelShader(code[4]), d3d.CreatePixelShader(code[5]), d3d.CreatePixelShader(code[6]), d3d.CreatePixelShader(code[7]));
        _constants = d3d.CreateConstants(sizeof(LiquidConstants));
        (_sampler, _rasterizer, _occlusion) = (d3d.CreateSampler(), d3d.CreateRasterizer(), d3d.CreateOcclusion());
    }

    internal static string Source
    {
        get
        {
            using var s = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource) ?? throw new InvalidOperationException(Resource));
            return s.ReadToEnd();
        }
    }

    /// <summary>Draws one picture of <paramref name="scene"/> into <paramref name="target"/>, which has the scene's size.</summary>
    /// <param name="source">The display, as a shader view.</param>
    /// <param name="white">0 when the source is sRGB; SDR white's value when it is linear scRGB (an HDR display).</param>
    /// <param name="shade">0 is dark glass, 1 light glass; in between while one becomes the other.</param>
    public void Draw(LiquidFrame scene, LiquidLook look, ComPointer source, int sourceWidth, int sourceHeight, float white, float shade, ComPointer target)
    {
        Fit(scene.Width, scene.Height);
        float s = (float)scene.Scale;
        var c = new LiquidConstants
        {
            Origin = new(scene.Left, scene.Top), SourceSize = new(sourceWidth, sourceHeight), Size = new(_width, _height), Dpr = s, White = white,
            Shade = shade, Spread = (float)look.Spread, Light = (float)look.Light, Dim = (float)look.Dim, Frost = (float)look.Frost,
            Tone = new(LiquidOptics.DarkWhite, LiquidOptics.LightBlack, LiquidOptics.GlowTop, LiquidOptics.GlowBottom),
            Fall = new(LiquidOptics.DarkTop, LiquidOptics.DarkBottom, LiquidOptics.LightTop, LiquidOptics.LightBottom),
        };
        (c.BoxA, c.LensA, c.RimA) = Pack(scene.Surface);
        if (scene.Glance is { } g) (c.BoxB, c.LensB, c.RimB) = Pack(g);

        var region = scene.Region();
        var around = scene.Sampled(look);
        _d3d.Prepare(_vertex, _constants, _sampler, _rasterizer);
        Layer full = _layers[0], half = _layers[1], halfB = _layers[2], quarter = _layers[3], quarterB = _layers[4];

        void Pass(ComPointer shader, Layer to, Area area, ComPointer from)
        {
            _d3d.Update(_constants, c);
            _d3d.Draw(shader, to.Target, to.Width, to.Height, area, from);
        }
        void Blur(Layer a, Layer b, Area area, double sigma)
        {
            c.Sigma = (float)sigma;
            c.Step = new(1f / a.Width, 0); Pass(_blur, b, area, a.View);
            c.Step = new(0, 1f / a.Height); Pass(_blur, a, area, b.View);
        }
        Pass(_copy, full, around, source);
        // A third of the blur on the half-size copy, the rest on the quarter-size one: sigmas add up as squares.
        double first = look.Blur / 3, rest = Math.Sqrt(look.Blur * look.Blur - first * first);
        c.Step = new(1f / half.Width, 1f / half.Height); Pass(_first, half, around.Over(2), full.View);
        Blur(half, halfB, around.Over(2), first * s / 2);
        c.Step = new(1f / quarter.Width, 1f / quarter.Height); Pass(_half, quarter, around.Over(4), half.View);
        Blur(quarter, quarterB, around.Over(4), rest * s / 4);

        _d3d.Update(_constants, c);
        _d3d.Clear(target);
        _d3d.Draw(_glass, target, scene.Width, scene.Height, region, full.View, half.View, quarter.View);
        _d3d.Unbind();
    }

    /// <summary>Whether the display looks different now from what the glass was last drawn from, anywhere the glass looks. The graphics card compares them and
    /// answers yes or no; that answer is all that comes back. Without it every picture this window puts on the display would ask for the next one, forever.
    /// It compares with the copy the last <see cref="Draw"/> made, not with the picture before this one, so nothing is missed over pictures nobody compared.</summary>
    /// <param name="scene">The one that was last drawn, with the same <paramref name="look"/>.</param>
    public bool Changed(LiquidFrame scene, LiquidLook look, ComPointer source, int sourceWidth, int sourceHeight, float white)
    {
        var area = scene.Sampled(look);
        if (_layers[0] is not { } drawn || area.Right > _width || area.Bottom > _height) return true;
        return Ask(_same, new() { Origin = new(scene.Left, scene.Top), SourceSize = new(sourceWidth, sourceHeight), White = white }, _width, _height, area, source, drawn.View)
            ?? true; // a busy graphics card: draw rather than show an old picture
    }

    /// <summary>Whether the display is at least <paramref name="limit"/> bright on average where <see cref="LiquidFrame.Judge"/> says (0 to 1). The graphics card works it
    /// out and answers yes or no; that answer is all that comes back. Null: it was too busy to say.</summary>
    public bool? IsBright(LiquidFrame scene, float limit, ComPointer source, int sourceWidth, int sourceHeight, float white)
    {
        var at = scene.Judge();
        if (at.IsEmpty) return null;
        return Ask(_bright, new()
        {
            Origin = new(scene.Left, scene.Top), SourceSize = new(sourceWidth, sourceHeight), White = white,
            Judged = new((float)at.Left, (float)at.Top, (float)at.Right, (float)at.Bottom), Limit = new(limit, 0, 0, 0),
        }, 1, 1, new(0, 0, 1, 1), source);
    }

    /// <summary>Draws into nothing and asks whether any pixel would have been touched. Null: no answer in time.</summary>
    bool? Ask(ComPointer shader, in LiquidConstants constants, int width, int height, Area area, ComPointer t0, ComPointer? t1 = null)
    {
        _d3d.Prepare(_vertex, _constants, _sampler, _rasterizer);
        _d3d.Update(_constants, constants);
        _d3d.Begin(_occlusion);
        _d3d.Draw(shader, null, width, height, area, t0, t1);
        _d3d.End(_occlusion);
        _d3d.Unbind();
        _d3d.Flush();
        for (var i = 0; i < 200; i++)
        {
            if (_d3d.Answer(_occlusion) is { } any) return any;
            if (i < 20) Thread.Yield(); else Thread.Sleep(1);
        }
        return null;
    }

    static (Vector4 Box, Vector4 Lens, Vector4 Rim) Pack(LiquidShape s) =>
        (new((float)s.Box.Left, (float)s.Box.Top, (float)s.Box.Right, (float)s.Box.Bottom), new((float)s.Radius, (float)s.Depth, (float)s.Ior, 1), new((float)s.Rim, (float)s.Bend, 0, 0));

    /// <summary>Copies a whole number of quarters: every copy's texels line up, and texture coordinates are shares of the texture's real size.</summary>
    void Fit(int width, int height)
    {
        int w = (width + 3) / 4 * 4, h = (height + 3) / 4 * 4;
        if (_width == w && _height == h) return;
        FreeLayers();
        (_width, _height) = (w, h);
        for (var i = 0; i < _layers.Length; i++)
        {
            var by = i == 0 ? 1 : i < 3 ? 2 : 4;
            var t = _d3d.CreateTexture(w / by, h / by, Direct3D.Bgra8);
            _layers[i] = new(t, _d3d.CreateView(t), _d3d.CreateTarget(t), w / by, h / by);
        }
    }

    void FreeLayers()
    {
        for (var i = 0; i < _layers.Length; i++) { _layers[i]?.Dispose(); _layers[i] = null!; }
        _width = _height = 0;
    }

    public void Dispose()
    {
        FreeLayers();
        foreach (var c in new[] { _occlusion, _rasterizer, _sampler, _constants, _glass, _blur, _half, _first, _bright, _same, _copy, _vertex }) c.Dispose();
    }
}
