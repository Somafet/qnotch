using System.Windows;
using System.Windows.Media;

namespace QNotch.Theme;

/// <summary>Segoe Fluent Icons / Segoe MDL2 Assets code points. Render with Style="{StaticResource Glyph}".</summary>
public static class Glyphs
{
    public const string Home = "";
    public const string Music = "";
    public const string Clipboard = "";
    public const string Robot = "\uE99A";
    public const string Volume = "\uE767";
    public const string Folder = "";
    public const string Settings = "";
    public const string Pin = "";
    public const string Unpin = "";
    public const string Edit = "";
    public const string Play = "";
    public const string Pause = "";
    public const string Next = "";
    public const string Previous = "";
    public const string Close = "";
    public const string Add = "";
    public const string Delete = "";
    public const string Refresh = "";
    public const string Accept = "";
    public const string Link = "";
    public const string Chevron = "";
    public const string Battery = "";
    public const string BatteryCharging = "";
    public const string Bolt = "";
    public const string Color = "";
    public const string Game = "";
    public const string Github = "";
    public const string Note = "";
    public const string Warning = "";
    public const string Person = "";
    public const string Apps = "";
    public const string Photo = "";

    /// <summary>
    /// QNotch's own earbud, for AirPods (spec/headphones.md, Icons): a rounded bud with a short straight stem and the ear tip's opening,
    /// a line icon on a 16 px grid in the Segoe Fluent style. Drawn here, not traced from any product image. Stroke it with
    /// <c>UiKit.LineIcon</c>.
    /// </summary>
    public static readonly Geometry Earbud = MakeEarbud();

    static Geometry MakeEarbud()
    {
        var bud = new EllipseGeometry(new Point(7.75, 7), 4.5, 4.5);
        var stem = new RectangleGeometry(new Rect(9.75, 7, 2.5, 6.75), 1.25, 1.25);
        var outline = new GeometryGroup { Children = { Geometry.Combine(bud, stem, GeometryCombineMode.Union, null), new EllipseGeometry(new Point(6.5, 6.75), 1.25, 1.25) } };
        outline.Freeze();
        return outline;
    }
}
