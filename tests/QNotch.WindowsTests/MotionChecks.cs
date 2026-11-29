using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using QNotch.Core;

/// <summary>spec/ui-conventions.md, Motion: pressed buttons shrink to 0.97 (not text links), not with reduced motion; keyboard actions run instant.</summary>
internal static class MotionChecks
{
    static readonly MethodInfo SetIsPressed = typeof(ButtonBase).GetMethod("SetIsPressed", BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>Runs on the STA thread of <see cref="CardRenderingChecks"/>, which owns the one Application with the styles merged.</summary>
    public static void Run(Application app)
    {
        Motion.Refresh(userReduce: false);
        var full = Motion.Enabled; // false when Windows animation effects are off on this machine
        foreach (var (control, scales) in new (ButtonBase, bool)[]
        {
            (new Button { Content = "Plain" }, true),
            (new Button { Content = "Accent", Style = (Style)app.FindResource("AccentButton") }, true),
            (new Button { Content = "", ToolTip = "Icon", Style = (Style)app.FindResource("IconButton") }, true),
            (new ToggleButton { Content = "", ToolTip = "Toggle", Style = (Style)app.FindResource("IconToggle") }, true),
            (new RadioButton { Content = "", Style = (Style)app.FindResource("TabButton") }, true),
            (new Button { Content = "Link", Style = (Style)app.FindResource("LinkButton") }, false),
        })
        {
            var name = control.Style is null ? "Button" : control.Content.ToString()!;
            var host = new Border { Child = control };
            host.Measure(new Size(200, 40)); host.Arrange(new Rect(0, 0, 200, 40));
            var bd = (Border)control.Template.FindName("Bd", control);
            if (bd.RenderTransform is ScaleTransform { ScaleX: not 1 }) throw new InvalidOperationException($"{name} is scaled at rest");
            Press(control, bd, name, scales && full ? 0.97 : 1, "pressed");
            Motion.Refresh(userReduce: true);
            Press(control, bd, name, 1, "pressed with reduced motion");
            Motion.Refresh(userReduce: false);
            Press(control, bd, name, scales && full ? 0.97 : 1, "pressed after motion returned");
        }

        var seen = new List<bool>();
        Motion.FromKeyboard(() => { seen.Add(Motion.Instant); Motion.FromKeyboard(() => seen.Add(Motion.Instant)); seen.Add(Motion.Instant); });
        try { Motion.FromKeyboard(() => throw new InvalidOperationException("thrown")); } catch (InvalidOperationException) { }
        if (seen is not [true, true, true] || Motion.Instant) throw new InvalidOperationException("Motion.FromKeyboard did not scope Instant to the action");
    }

    static void Press(ButtonBase control, Border bd, string name, double scale, string state)
    {
        SetIsPressed.Invoke(control, [true]);
        Require(name, bd, scale, state);
        SetIsPressed.Invoke(control, [false]);
        Require(name, bd, 1, state + ", then released");
    }

    static void Require(string name, Border bd, double scale, string state)
    {
        var actual = bd.RenderTransform.Value.M11;
        if (Math.Abs(actual - scale) > 1e-9) throw new InvalidOperationException($"{name} {state}: scale {actual}, expected {scale}");
    }
}
