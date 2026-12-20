using System.Runtime.InteropServices;

namespace QNotch.Theme.Liquid;

/// <summary>
/// Where Windows says a display changed since the last picture taken of it (24H2). It only ever saves work: whatever is missing, odd or too much to go through
/// counts as a change everywhere, and then the graphics card compares the pictures. Used on the glass's thread only.
/// </summary>
internal sealed class DirtyAreas(int width, int height)
{
    /// <summary>More areas than this are not worth looking at one by one.</summary>
    internal const int Most = 64;

    readonly List<Area> _areas = [];
    bool _unknown;

    public void Clear() { _areas.Clear(); _unknown = false; }

    /// <summary>It changed, and nobody can say where.</summary>
    public void Unknown() => _unknown = true;

    public void Add(int x, int y, int w, int h)
    {
        // An area that is empty or past the display is not in the display's own pixels: then no other one can be trusted either.
        if (_areas.Count == Most || x < 0 || y < 0 || w <= 0 || h <= 0 || w > width - x || h > height - y) _unknown = true;
        else _areas.Add(new(x, y, x + w, y + h));
    }

    /// <summary>Whether the display may have changed in an area. Yes too when Windows named none: it gives a picture only when something changed.</summary>
    public bool Touches(Area area)
    {
        if (_unknown || _areas.Count == 0) return true;
        foreach (var a in _areas) if (a.Overlaps(area)) return true;
        return false;
    }

    /// <summary>Adds what Windows reports, an <c>IVectorView&lt;RectInt32&gt;</c>, straight through its table: no object per picture is left to the garbage collector.</summary>
    public unsafe void Read(ComPointer list)
    {
        uint count, got = 0;
        if (((delegate* unmanaged[Stdcall]<nint, uint*, int>)list[7])(list.Ptr, &count) < 0 || count is 0 or > Most) { Unknown(); return; }
        var all = stackalloc Rectangle[Most];
        if (((delegate* unmanaged[Stdcall]<nint, uint, uint, Rectangle*, uint*, int>)list[9])(list.Ptr, 0, count, all, &got) < 0 || got != count) { Unknown(); return; }
        for (var i = 0; i < count; i++) Add(all[i].X, all[i].Y, all[i].Width, all[i].Height);
    }

    [StructLayout(LayoutKind.Sequential)] struct Rectangle { public int X, Y, Width, Height; }
}
