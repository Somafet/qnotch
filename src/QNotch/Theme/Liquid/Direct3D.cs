using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace QNotch.Theme.Liquid;

/// <summary>An owned COM pointer. <see cref="Dispose"/> releases it once; there is no finalizer, the owner disposes it.</summary>
internal sealed unsafe class ComPointer : IDisposable
{
    public nint Ptr { get; private set; }
    public ComPointer(nint ptr) => Ptr = ptr;

    /// <summary>A method of the object by its place in the interface's table.</summary>
    public void* this[int slot] => (*(void***)Ptr)[slot];

    public ComPointer As(Guid iid)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(Ptr, in iid, out var p));
        return new ComPointer(p);
    }

    public ComPointer? TryAs(Guid iid) => Marshal.QueryInterface(Ptr, in iid, out var p) >= 0 ? new ComPointer(p) : null;

    public void Dispose()
    {
        if (Ptr != 0) Marshal.Release(Ptr);
        Ptr = 0;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct TextureDesc
{
    public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc;
}

/// <summary>A pixel rectangle: left, top, right, bottom.</summary>
internal readonly record struct Area(int Left, int Top, int Right, int Bottom)
{
    public bool IsEmpty => Right <= Left || Bottom <= Top;
    public Area Clip(int w, int h) => new(Math.Clamp(Left, 0, w), Math.Clamp(Top, 0, h), Math.Clamp(Right, 0, w), Math.Clamp(Bottom, 0, h));
    public bool Overlaps(Area o) => Left < o.Right && o.Left < Right && Top < o.Bottom && o.Top < Bottom;
    public Area Grow(int by) => new(Left - by, Top - by, Right + by, Bottom + by);
    /// <summary>The same place in a texture <paramref name="by"/> times smaller, rounded outward.</summary>
    public Area Over(int by) => new((int)Math.Floor(Left / (double)by), (int)Math.Floor(Top / (double)by), (int)Math.Ceiling(Right / (double)by), (int)Math.Ceiling(Bottom / (double)by));
}

/// <summary>
/// The few Direct3D 11 calls the liquid glass needs, straight through the interface tables (d3d11.h), so the app takes no graphics package. One thread
/// at a time: the creator hands the device over to the thread that draws.
/// </summary>
internal sealed unsafe partial class Direct3D : IDisposable
{
    public const uint Bgra8 = 87, Rgba16Float = 10;
    const uint BindConstants = 4, BindShader = 8, BindTarget = 32, BgraSupport = 0x20, SdkVersion = 7;
    const int DriverHardware = 1, DriverWarp = 5;
    static readonly Guid Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), Multithread = new("9b7e4e00-342c-4106-a19f-4f2704f689f0");

    public ComPointer Device { get; }
    public ComPointer Context { get; }
    /// <summary>The reasons a device can be gone (DXGI_ERROR_DEVICE_*): another one can be made.</summary>
    public static bool IsDeviceLost(int hr) => (uint)hr is 0x887A0005 or 0x887A0006 or 0x887A0007 or 0x887A0020;

    /// <param name="software">WARP, Windows' own software renderer: the same shaders on a computer without a graphics card (checks only).</param>
    public Direct3D(bool software = false)
    {
        uint level = 0xb000; // feature level 11.0
        nint device, context;
        Check(D3D11CreateDevice(0, software ? DriverWarp : DriverHardware, 0, BgraSupport, &level, 1, SdkVersion, &device, null, &context));
        (Device, Context) = (new ComPointer(device), new ComPointer(context));
        // The capture session copies on threads of its own with this device.
        using var lock_ = Context.TryAs(Multithread);
        if (lock_ is not null) ((delegate* unmanaged[Stdcall]<nint, int, int>)lock_[5])(lock_.Ptr, 1);
    }

    public static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    // ---------- resources ----------

    public ComPointer CreateTexture(int width, int height, uint format, bool target = true, void* pixels = null, int pitch = 0)
    {
        var desc = new TextureDesc { Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = format, SampleCount = 1, BindFlags = BindShader | (target ? BindTarget : 0) };
        var data = new SubresourceData { Pixels = pixels, Pitch = (uint)pitch };
        nint p;
        Check(((delegate* unmanaged[Stdcall]<nint, TextureDesc*, SubresourceData*, nint*, int>)Device[5])(Device.Ptr, &desc, pixels == null ? null : &data, &p));
        return new ComPointer(p);
    }

    public static TextureDesc Describe(ComPointer texture)
    {
        TextureDesc d;
        ((delegate* unmanaged[Stdcall]<nint, TextureDesc*, void>)texture[10])(texture.Ptr, &d);
        return d;
    }

    public ComPointer CreateView(ComPointer texture) => View(7, texture);
    public ComPointer CreateTarget(ComPointer texture) => View(9, texture);

    ComPointer View(int slot, ComPointer resource)
    {
        nint p;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)Device[slot])(Device.Ptr, resource.Ptr, null, &p));
        return new ComPointer(p);
    }

    public ComPointer CreateVertexShader(ReadOnlySpan<byte> code) => Shader(12, code);
    public ComPointer CreatePixelShader(ReadOnlySpan<byte> code) => Shader(15, code);

    ComPointer Shader(int slot, ReadOnlySpan<byte> code)
    {
        nint p;
        fixed (byte* c = code)
            Check(((delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)Device[slot])(Device.Ptr, c, (nuint)code.Length, 0, &p));
        return new ComPointer(p);
    }

    public ComPointer CreateConstants(int bytes)
    {
        var desc = new BufferDesc { Bytes = (uint)((bytes + 15) & ~15), BindFlags = BindConstants };
        nint p;
        Check(((delegate* unmanaged[Stdcall]<nint, BufferDesc*, void*, nint*, int>)Device[3])(Device.Ptr, &desc, null, &p));
        return new ComPointer(p);
    }

    /// <summary>Bilinear, clamped to the edge.</summary>
    public ComPointer CreateSampler()
    {
        var desc = new SamplerDesc { Filter = 0x15, U = 3, V = 3, W = 3, Anisotropy = 1, Comparison = 8, MaxLod = float.MaxValue };
        nint p;
        Check(((delegate* unmanaged[Stdcall]<nint, SamplerDesc*, nint*, int>)Device[23])(Device.Ptr, &desc, &p));
        return new ComPointer(p);
    }

    /// <summary>No culling, and drawing only inside the scissor rectangle.</summary>
    public ComPointer CreateRasterizer()
    {
        var desc = new RasterizerDesc { Fill = 3, Cull = 1, DepthClip = 1, Scissor = 1 };
        nint p;
        Check(((delegate* unmanaged[Stdcall]<nint, RasterizerDesc*, nint*, int>)Device[22])(Device.Ptr, &desc, &p));
        return new ComPointer(p);
    }

    /// <summary>A query that answers one thing: whether a draw touched any pixel.</summary>
    public ComPointer CreateOcclusion()
    {
        var desc = (Query: 5, Misc: 0); // D3D11_QUERY_OCCLUSION_PREDICATE
        nint p;
        Check(((delegate* unmanaged[Stdcall]<nint, void*, nint*, int>)Device[24])(Device.Ptr, &desc, &p));
        return new ComPointer(p);
    }

    // ---------- drawing ----------

    public void Begin(ComPointer query) => ((delegate* unmanaged[Stdcall]<nint, nint, void>)Context[27])(Context.Ptr, query.Ptr);
    public void End(ComPointer query) => ((delegate* unmanaged[Stdcall]<nint, nint, void>)Context[28])(Context.Ptr, query.Ptr);

    /// <summary>The answer, or null while the graphics card is not there yet.</summary>
    public bool? Answer(ComPointer query)
    {
        int value;
        var hr = ((delegate* unmanaged[Stdcall]<nint, nint, void*, uint, uint, int>)Context[29])(Context.Ptr, query.Ptr, &value, sizeof(int), 0);
        Check(hr);
        return hr == 0 ? value != 0 : null;
    }

    public void Update<T>(ComPointer buffer, in T value) where T : unmanaged
    {
        fixed (T* p = &value) ((delegate* unmanaged[Stdcall]<nint, nint, uint, void*, void*, uint, uint, void>)Context[48])(Context.Ptr, buffer.Ptr, 0, null, p, 0, 0);
    }

    public void Clear(ComPointer target)
    {
        var none = stackalloc float[4];
        ((delegate* unmanaged[Stdcall]<nint, nint, float*, void>)Context[50])(Context.Ptr, target.Ptr, none);
    }

    /// <summary>The state every pass shares.</summary>
    public void Prepare(ComPointer vertex, ComPointer constants, ComPointer sampler, ComPointer rasterizer)
    {
        nint cb = constants.Ptr, s = sampler.Ptr;
        ((delegate* unmanaged[Stdcall]<nint, uint, void>)Context[24])(Context.Ptr, 4); // a triangle list
        ((delegate* unmanaged[Stdcall]<nint, nint, void*, uint, void>)Context[11])(Context.Ptr, vertex.Ptr, null, 0);
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Context[16])(Context.Ptr, 0, 1, &cb);
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Context[10])(Context.Ptr, 0, 1, &s);
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)Context[43])(Context.Ptr, rasterizer.Ptr);
    }

    /// <summary>One pass: the shader over <paramref name="area"/> of a target <paramref name="width"/> x <paramref name="height"/>, reading up to three textures.
    /// Without a target it only answers a query.</summary>
    public void Draw(ComPointer pixel, ComPointer? target, int width, int height, Area area, ComPointer? t0, ComPointer? t1 = null, ComPointer? t2 = null)
    {
        area = area.Clip(width, height);
        if (area.IsEmpty) return;
        var none = stackalloc nint[3];
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Context[8])(Context.Ptr, 0, 3, none); // a texture cannot be read and drawn to at once
        nint rt = target?.Ptr ?? 0;
        ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)Context[33])(Context.Ptr, target is null ? 0u : 1u, &rt, 0);
        var views = stackalloc nint[3] { t0?.Ptr ?? 0, t1?.Ptr ?? 0, t2?.Ptr ?? 0 };
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Context[8])(Context.Ptr, 0, 3, views);
        var port = stackalloc float[6] { 0, 0, width, height, 0, 1 };
        ((delegate* unmanaged[Stdcall]<nint, uint, float*, void>)Context[44])(Context.Ptr, 1, port);
        ((delegate* unmanaged[Stdcall]<nint, uint, Area*, void>)Context[45])(Context.Ptr, 1, &area);
        ((delegate* unmanaged[Stdcall]<nint, nint, void*, uint, void>)Context[9])(Context.Ptr, pixel.Ptr, null, 0);
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, void>)Context[13])(Context.Ptr, 3, 0);
    }

    /// <summary>Lets go of every texture and target, so they can be resized or freed.</summary>
    public void Unbind()
    {
        var none = stackalloc nint[3];
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Context[8])(Context.Ptr, 0, 3, none);
        ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)Context[33])(Context.Ptr, 0, null, 0);
    }

    public void Flush() => ((delegate* unmanaged[Stdcall]<nint, void>)Context[111])(Context.Ptr);

    // ---------- shaders ----------

    /// <summary>Compiles one entry point of a shader with Windows' own compiler.</summary>
    public static byte[] Compile(string source, string entry, string profile)
    {
        var text = System.Text.Encoding.UTF8.GetBytes(source);
        nint code = 0, errors = 0;
        try
        {
            int hr;
            fixed (byte* t = text)
            fixed (byte* e = Ascii(entry), p = Ascii(profile))
                hr = D3DCompile(t, (nuint)text.Length, null, 0, 0, e, p, 1 << 11 /* strict */ | 1 << 15 /* optimize fully */, 0, &code, &errors);
            if (hr < 0) throw new InvalidOperationException($"{entry}: {(errors == 0 ? $"0x{hr:X8}" : System.Text.Encoding.UTF8.GetString(Blob(errors)))}");
            return Blob(code).ToArray();
        }
        finally
        {
            if (code != 0) Marshal.Release(code);
            if (errors != 0) Marshal.Release(errors);
        }
        static byte[] Ascii(string s) => System.Text.Encoding.ASCII.GetBytes(s + "\0");
        static ReadOnlySpan<byte> Blob(nint b)
        {
            var table = *(void***)b;
            return new(((delegate* unmanaged[Stdcall]<nint, void*>)table[3])(b), (int)((delegate* unmanaged[Stdcall]<nint, nuint>)table[4])(b));
        }
    }

    // ---------- the swap chain and the window's composition ----------

    static readonly Guid DxgiDevice1 = new("77db970f-6276-48ba-ba28-070143b4392c"), DxgiFactory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0"),
        CompositionDevice = new("c37ea93a-e7aa-450d-b16f-9746cb0407f3");

    /// <summary>A swap chain for composition with per-pixel transparency: two buffers, the newest one wins.</summary>
    public ComPointer CreateSwapChain(int width, int height)
    {
        using var dxgi = Device.As(DxgiDevice1);
        ((delegate* unmanaged[Stdcall]<nint, uint, int>)dxgi[12])(dxgi.Ptr, 1); // one frame in flight
        nint p;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)dxgi[7])(dxgi.Ptr, &p));
        using var adapter = new ComPointer(p);
        var iid = DxgiFactory2;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)adapter[6])(adapter.Ptr, &iid, &p));
        using var factory = new ComPointer(p);
        var desc = new SwapChainDesc { Width = (uint)width, Height = (uint)height, Format = Bgra8, SampleCount = 1, Usage = 0x20, Buffers = 2, Scaling = 0, SwapEffect = 3 /* flip sequential */, Alpha = 1 /* premultiplied */ };
        Check(((delegate* unmanaged[Stdcall]<nint, nint, SwapChainDesc*, nint, nint*, int>)factory[24])(factory.Ptr, Device.Ptr, &desc, 0, &p));
        return new ComPointer(p);
    }

    public static void Resize(ComPointer chain, int width, int height) =>
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, int>)chain[13])(chain.Ptr, 0, (uint)width, (uint)height, 0, 0));

    public ComPointer BackBuffer(ComPointer chain)
    {
        var iid = Texture2D;
        nint p;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)chain[9])(chain.Ptr, 0, &iid, &p));
        return new ComPointer(p);
    }

    /// <summary>Never waits for the display: a newer frame takes the place of one that was not shown yet.</summary>
    public static void Present(ComPointer chain) => Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)chain[8])(chain.Ptr, 0, 0));

    /// <summary>Shows a swap chain, and nothing else, in a window. The pair is the device and its target: disposing both takes it away again.</summary>
    public (ComPointer Device, ComPointer Target) Show(ComPointer chain, nint hwnd)
    {
        using var dxgi = Device.As(DxgiDevice1);
        var iid = CompositionDevice;
        nint p;
        Check(DCompositionCreateDevice(dxgi.Ptr, &iid, &p));
        var device = new ComPointer(p);
        ComPointer? target = null;
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)device[6])(device.Ptr, hwnd, 1, &p));
            target = new ComPointer(p);
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)device[7])(device.Ptr, &p));
            using var visual = new ComPointer(p);
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)visual[15])(visual.Ptr, chain.Ptr));
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)target[3])(target.Ptr, visual.Ptr));
            Check(((delegate* unmanaged[Stdcall]<nint, int>)device[3])(device.Ptr));
            return (device, target);
        }
        catch { target?.Dispose(); device.Dispose(); throw; }
    }

    public void Dispose()
    {
        ((delegate* unmanaged[Stdcall]<nint, void>)Context[110])(Context.Ptr); // ClearState
        Flush();
        Context.Dispose();
        Device.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] struct SubresourceData { public void* Pixels; public uint Pitch, Slice; }
    [StructLayout(LayoutKind.Sequential)] struct BufferDesc { public uint Bytes, Usage, BindFlags, CpuAccess, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)] struct SamplerDesc { public uint Filter, U, V, W; public float Bias; public uint Anisotropy, Comparison; public float R, G, B, A, MinLod, MaxLod; }
    [StructLayout(LayoutKind.Sequential)] struct RasterizerDesc { public uint Fill, Cull; public int Front, Bias; public float BiasClamp, SlopeBias; public int DepthClip, Scissor, Multisample, Lines; }
    [StructLayout(LayoutKind.Sequential)] struct SwapChainDesc { public uint Width, Height, Format; public int Stereo; public uint SampleCount, SampleQuality, Usage, Buffers, Scaling, SwapEffect, Alpha, Flags; }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, uint* levels, uint levelCount, uint sdk, nint* device, uint* level, nint* context);
    [LibraryImport("d3dcompiler_47.dll")]
    private static partial int D3DCompile(void* source, nuint size, byte* name, nint defines, nint include, byte* entry, byte* target, uint flags1, uint flags2, nint* code, nint* errors);
    [LibraryImport("dcomp.dll")]
    private static partial int DCompositionCreateDevice(nint dxgiDevice, Guid* iid, nint* device);
}
