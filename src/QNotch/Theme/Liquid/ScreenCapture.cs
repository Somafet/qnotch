using System.Runtime.InteropServices;
using QNotch.Interop;
using QNotch.Shell;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace QNotch.Theme.Liquid;

/// <summary>Liquid glass cannot run here, and trying again would not help. <see cref="Code"/> goes into the log and picks the text in Settings.</summary>
internal sealed class LiquidUnavailableException(string code, string message) : Exception(message) { public string Code => code; }

/// <summary>The display the notch is on. <paramref name="Change"/> counts Windows' display changes, so the same display starts a new capture after one.</summary>
internal sealed record LiquidDisplay(nint Monitor, RECT Bounds, string Device, int Change);

/// <summary>Where the glass gets the picture behind it: <see cref="ScreenCapture"/>, or a made-up display in a check.</summary>
internal interface ILiquidSource : IDisposable
{
    LiquidDisplay Display { get; }
    int Width { get; }
    int Height { get; }
    /// <summary>0 on an ordinary display; the value of SDR white in the pictures of an HDR one.</summary>
    float White { get; }
    /// <summary>The newest picture taken, whole, as a shader view; null before the first. Made when it is asked for, so a picture nobody looks at costs next to nothing.</summary>
    ComPointer? View { get; }
    /// <summary>A newer picture waits to be taken.</summary>
    bool HasNews { get; }
    /// <summary>The display changed its size or went away: this source is over.</summary>
    bool Ended { get; }
    /// <summary>Where the last picture taken may differ from the one taken before it.</summary>
    DirtyAreas Dirty { get; }
    /// <summary>Pictures may come less often, because the last ones showed nothing new: at most <see cref="ScreenCapture.SlowMs"/> late instead of at once.
    /// Off, the full rate is back with the next picture.</summary>
    bool Slow { get; set; }
    /// <summary>Takes the newest picture in place of the last one.</summary>
    /// <returns>False when there is none.</returns>
    bool Take();
}

/// <summary>
/// The picture of one display as a texture, through Windows.Graphics.Capture (spec/themes.md, Liquid glass (Windows), Screen capture). Windows gives the frames in graphics
/// memory, and there they stay: nothing here maps, saves, logs or sends one. It starts only after it has seen for itself that the notch's windows are
/// left out of captures, both for the user's privacy and because the glass would otherwise show itself. Windows delivers a frame when the display
/// changes, so a still desktop costs nothing. Used on one thread, but for <c>arrived</c>.
/// </summary>
internal sealed unsafe partial class ScreenCapture : ILiquidSource
{
    /// <summary>The longest a first change waits while the capture is <see cref="Slow"/>.</summary>
    internal const int SlowMs = 50;
    const DirectXPixelFormat Sdr = DirectXPixelFormat.B8G8R8A8UIntNormalized, Hdr = DirectXPixelFormat.R16G16B16A16Float;

    readonly Direct3D _d3d;
    /// <summary>Kept for as long as the capture runs: the display's end is reported through this very object.</summary>
    readonly GraphicsCaptureItem _item;
    readonly TypedEventHandler<GraphicsCaptureItem, object> _closed;
    readonly IDirect3DDevice _device;
    readonly Direct3D11CaptureFramePool _pool;
    readonly GraphicsCaptureSession _session;
    readonly TypedEventHandler<Direct3D11CaptureFramePool, object> _arrived;
    Direct3D11CaptureFrame? _frame;
    ComPointer? _view, _pace;
    bool _slow, _reports;
    int _waiting;
    volatile bool _ended;
    bool _disposed;

    public LiquidDisplay Display { get; }
    public int Width { get; }
    public int Height { get; }
    public float White { get; }
    public DirtyAreas Dirty { get; }
    public ComPointer? View
    {
        get
        {
            if (_view is not null || _frame is null) return _view;
            using var texture = TextureOf(_frame);
            return _view = _d3d.CreateView(texture);
        }
    }
    public bool HasNews => Volatile.Read(ref _waiting) != 0;
    public bool Ended => _ended;

    /// <summary>Windows 11: the first version that can capture without drawing a frame round the display.</summary>
    public static bool OsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    /// <param name="unseen">The notch's windows. Nothing is captured while one of them would be in the picture.</param>
    /// <param name="arrived">A frame waits: called on a thread of Windows' own.</param>
    /// <param name="wanted">Cancelled as soon as nobody wants this capture any more: it then never starts, however late Windows answers.</param>
    /// <param name="start">False only in a check of this setup: everything is made, and the capture never starts.</param>
    public ScreenCapture(Direct3D d3d, LiquidDisplay display, IReadOnlyList<nint> unseen, Action arrived, CancellationToken wanted, bool start = true)
    {
        if (!OsSupported || !GraphicsCaptureSession.IsSupported()) throw new LiquidUnavailableException("os", "This Windows cannot capture a display without a border");
        (_d3d, Display) = (d3d, display);
        _closed = (_, _) => { _ended = true; arrived(); };
        _arrived = (_, _) => { if (Interlocked.Exchange(ref _waiting, 1) == 0) arrived(); }; // one wake until it is taken
        try
        {
            White = SdrWhite(display.Device);
            _item = ItemFor(display.Monitor);
            (Width, Height) = (_item.Size.Width, _item.Size.Height);
            Dirty = new(Width, Height);
            _item.Closed += _closed;
            _device = DeviceFor(d3d);
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, White > 0 ? Hdr : Sdr, 2, _item.Size);
            _pool.FrameArrived += _arrived;
            _session = _pool.CreateCaptureSession(_item);
            _session.IsCursorCaptureEnabled = false;
            Tune();
            if (!start) return;
            Begin(() => GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless).AsTask(), () =>
            {
                _session.IsBorderRequired = false;
                DwmFlush(); // the exclusion is in the next picture Windows composes
            }, () => unseen.Count > 0 && unseen.All(CaptureExclusion.IsExcluded), _session.StartCapture, wanted);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>The way to a running capture: Windows allows it without a border, the notch is left out of it, and it is still wanted when everything else is
    /// done. Windows may take its time with the answer, or ask the user; nobody has to wait for that once the capture is not wanted any more.</summary>
    internal static void Begin(Func<Task<AppCapabilityAccessStatus>> allow, Action prepare, Func<bool> leftOut, Action start, CancellationToken wanted)
    {
        // Without this Windows draws a yellow frame round the whole display. The user can forbid it in Windows' privacy settings.
        var access = allow().WaitAsync(wanted).GetAwaiter().GetResult();
        if (access != AppCapabilityAccessStatus.Allowed) throw new LiquidUnavailableException("border", $"Windows does not allow capture without a border ({access})");
        prepare();
        if (!leftOut()) throw new LiquidUnavailableException("exclusion", "A window of the notch is not left out of screen capture");
        wanted.ThrowIfCancellationRequested();
        start();
    }

    public bool Take()
    {
        Volatile.Write(ref _waiting, 0);
        Dirty.Clear();
        Direct3D11CaptureFrame? newest = null;
        try
        {
            while (_pool.TryGetNextFrame() is { } f) { newest?.Dispose(); newest = f; ReadDirty(f); } // what changed adds up over the ones passed over
            if (newest is null) return false;
            if (newest.ContentSize.Width != Width || newest.ContentSize.Height != Height) { _ended = true; return false; }
            _view?.Dispose();
            _view = null;
            (_frame, newest) = (newest, _frame);
            return true;
        }
        finally { newest?.Dispose(); } // the last picture, or one that is of no use
    }

    /// <summary>Ends the capture, then lets go of its pictures. Also for one that was only half made.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_item is not null) _item.Closed -= _closed;
        if (_pool is not null) _pool.FrameArrived -= _arrived;
        _pace?.Dispose();
        _pace = null;
        try { _session?.Dispose(); }
        finally
        {
            _view?.Dispose();
            _view = null;
            _frame?.Dispose();
            _frame = null;
            _pool?.Dispose();
            _device?.Dispose();
        }
    }

    // ---------- WinRT and Direct3D ----------

    static readonly Guid ItemInterop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"), Item = new("79c3f95b-31f7-4ec2-a464-632ef5d30760"),
        DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), DxgiAccess = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1"), Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"),
        Session4 = new("ae99813c-c257-5759-8ed0-668c9b557ed4"), Session5 = new("67c0ea62-1f85-5061-925a-239be0ac09cb"), Frame2 = new("37869cfa-2b48-5ebf-9afb-dffd805defdb");

    static GraphicsCaptureItem ItemFor(nint monitor)
    {
        const string name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Direct3D.Check(WindowsCreateString(name, name.Length, out var id));
        try
        {
            var iid = ItemInterop;
            nint p;
            Direct3D.Check(RoGetActivationFactory(id, &iid, &p));
            using var factory = new ComPointer(p);
            iid = Item;
            Direct3D.Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)factory[4])(factory.Ptr, monitor, &iid, &p));
            using var item = new ComPointer(p);
            return GraphicsCaptureItem.FromAbi(item.Ptr);
        }
        finally { WindowsDeleteString(id); }
    }

    static IDirect3DDevice DeviceFor(Direct3D d3d)
    {
        using var dxgi = d3d.Device.As(DxgiDevice);
        nint p;
        Direct3D.Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi.Ptr, &p));
        using var device = new ComPointer(p);
        return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(device.Ptr);
    }

    static ComPointer TextureOf(Direct3D11CaptureFrame frame)
    {
        using var surface = frame.Surface;
        using var s = new ComPointer(WinRT.MarshalInterface<IDirect3DSurface>.FromManaged(surface));
        using var access = s.As(DxgiAccess);
        var iid = Texture2D;
        nint p;
        Direct3D.Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)access[3])(access.Ptr, &iid, &p));
        return new ComPointer(p);
    }

    // Windows 11 24H2 has both of these. The app is built against an older SDK, so they go through the interface tables (windows.graphics.capture.idl), and an
    // older Windows, which does not know the interfaces, gives every picture at its own rate, to be compared.

    /// <summary>Whole pictures, each with the areas that changed, at most 60 a second on a faster display.</summary>
    void Tune()
    {
        using var s = new ComPointer(WinRT.MarshalInspectable<object>.FromManaged(_session));
        using (var four = s.TryAs(Session4)) _reports = four is not null && ((delegate* unmanaged[Stdcall]<nint, int, int>)four[7])(four.Ptr, 0 /* ReportOnly */) >= 0;
        _pace = s.TryAs(Session5);
        if (_pace is not null && !SetPace(TimeSpan.TicksPerSecond / 60)) { _pace.Dispose(); _pace = null; }
    }

    bool SetPace(long ticks) => ((delegate* unmanaged[Stdcall]<nint, long, int>)_pace![7])(_pace.Ptr, ticks) >= 0;

    /// <summary>What Windows was really asked for (the setup check): pictures with their changed areas, and the least time between two in milliseconds, 0 when it has no such limit.</summary>
    internal (bool Reports, double Ms) Tuning
    {
        get
        {
            long ticks = 0;
            if (_pace is not null) Direct3D.Check(((delegate* unmanaged[Stdcall]<nint, long*, int>)_pace[6])(_pace.Ptr, &ticks));
            return (_reports, ticks / (double)TimeSpan.TicksPerMillisecond);
        }
    }

    public bool Slow
    {
        get => _slow;
        // Not done is asked again: the next picture or move sets it once more.
        set { if (value != _slow && _pace is not null && SetPace(value ? SlowMs * TimeSpan.TicksPerMillisecond : TimeSpan.TicksPerSecond / 60)) _slow = value; }
    }

    void ReadDirty(Direct3D11CaptureFrame frame)
    {
        if (!_reports) { Dirty.Unknown(); return; }
        using var f = new ComPointer(WinRT.MarshalInspectable<object>.FromManaged(frame));
        using var two = f.TryAs(Frame2);
        nint p = 0;
        if (two is null || ((delegate* unmanaged[Stdcall]<nint, nint*, int>)two[6])(two.Ptr, &p) < 0 || p == 0) { Dirty.Unknown(); return; }
        using var list = new ComPointer(p);
        Dirty.Read(list);
    }

    // ---------- HDR ----------

    /// <summary>The value SDR white has in the frames of a display that composes in linear light, 0 when it does not. Only reads Windows' display settings.</summary>
    internal static float SdrWhite(string device)
    {
        if (GetDisplayConfigBufferSizes(2, out var pathCount, out var modeCount) != 0) return 0;
        var paths = new DisplayPath[pathCount];
        var modes = new byte[64 * modeCount];
        fixed (DisplayPath* p = paths)
        fixed (byte* m = modes)
            if (QueryDisplayConfig(2 /* active paths */, ref pathCount, p, ref modeCount, m, 0) != 0) return 0;
        foreach (var path in paths.AsSpan(0, (int)pathCount))
        {
            var name = new SourceName { Head = new(1, sizeof(SourceName), path.SourceAdapter, path.SourceId) };
            if (DisplayConfigGetDeviceInfo(&name) != 0 || new string(name.Device) != device) continue;
            var color = new ColorInfo { Head = new(9, sizeof(ColorInfo), path.TargetAdapter, path.TargetId) };
            if (DisplayConfigGetDeviceInfo(&color) != 0 || (color.Flags & 2) == 0) return 0;
            var white = new WhiteLevel { Head = new(11, sizeof(WhiteLevel), path.TargetAdapter, path.TargetId) };
            return DisplayConfigGetDeviceInfo(&white) == 0 && white.Level > 0 ? white.Level / 1000f : 1;
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct DisplayPath
    {
        public long SourceAdapter; public uint SourceId, SourceMode, SourceStatus;
        public long TargetAdapter; public uint TargetId, TargetMode, Technology, Rotation, Scaling, RefreshN, RefreshD, ScanLine; public int Available; public uint TargetStatus;
        public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] readonly struct InfoHead(int type, int size, long adapter, uint id) { readonly int _type = type, _size = size; readonly long _adapter = adapter; readonly uint _id = id; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct SourceName { public InfoHead Head; public fixed char Device[32]; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct ColorInfo { public InfoHead Head; public uint Flags, Encoding, Bits; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct WhiteLevel { public InfoHead Head; public uint Level; }

    [LibraryImport("user32.dll")] private static partial int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [LibraryImport("user32.dll")] private static partial int QueryDisplayConfig(uint flags, ref uint paths, DisplayPath* path, ref uint modes, byte* mode, nint topology);
    [LibraryImport("user32.dll")] private static partial int DisplayConfigGetDeviceInfo(void* request);
    [LibraryImport("d3d11.dll")] private static partial int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, nint* device);
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint name, Guid* iid, nint* factory);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int WindowsCreateString(string text, int length, out nint id);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint id);
    [LibraryImport("dwmapi.dll")] private static partial int DwmFlush();
}
