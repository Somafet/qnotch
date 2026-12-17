using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using QNotch.Core;
using QNotch.Shell.Onboarding;
using QNotch.Shell.Settings;

namespace QNotch.Shell.Diagnostics;

internal sealed partial class SmokeTest
{
    /// <summary>The quit question's fixes (spec/analytics.md): "It gets in my way" offers what is not in effect yet as cards, Keep using
    /// QNotch and Quit anyway end the question with the right answer, the thin line and Stay out of the way turn each other off, the pictures loop
    /// only while the window is open, with nothing left to offer it quits at once, and an open General page follows the fixes.</summary>
    string? QuitFixes()
    {
        string[] all = ["quit-fix-thin-line", "quit-fix-make-room", "quit-fix-open-on-click"];
        // Presses the buttons in order in a window of its own (off screen, not activated) and returns how it ended. KeepOn is whether Keep using
        // QNotch was enabled after each card; Loops how many pictures were looping before and after the window closed.
        (string? Target, string? Fix, bool Closed, List<string> Offered, string KeepOn, (int Open, int Closed) Loops) Run(GeneralSettings gs, params string[] press)
        {
            var w = new QuitQuestionWindow(gs) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false, Topmost = false };
            var closed = false;
            w.Closed += (_, _) => closed = true;
            w.Show();
            var offered = new List<string>();
            var keepOn = "";
            var open = 0;
            try
            {
                foreach (var id in press)
                {
                    w.UpdateLayout();
                    if (Find((FrameworkElement)w.Content, id) is not ButtonBase { IsEnabled: true } b) throw new InvalidOperationException($"no enabled button {id}");
                    open = Math.Max(open, w.Looping);
                    if (b is ToggleButton card)
                    {
                        card.IsChecked = card.IsChecked != true;
                        keepOn += (Find((FrameworkElement)w.Content, "quit-fix-keep") as Button)?.IsEnabled == true ? "1" : "0";
                    }
                    else b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    if (closed) break;
                    w.UpdateLayout();
                    offered = all.Where(f => Find((FrameworkElement)w.Content, f) is not null).ToList();
                }
                return (w.Target, w.Fix, closed, offered, keepOn, (open, w.Looping));
            }
            finally { if (!closed) w.Close(); }
        }

        var picked = Run(new GeneralSettings(), "quit-reason-in-the-way", "quit-fix-thin-line", "quit-fix-open-on-click", "quit-fix-thin-line", "quit-fix-open-on-click", "quit-fix-thin-line", "quit-fix-open-on-click", "quit-fix-keep");
        var swapped = Run(new GeneralSettings { MakeRoomForTabs = false }, "quit-reason-in-the-way", "quit-fix-thin-line", "quit-fix-make-room", "quit-fix-keep");
        var anyway = Run(new GeneralSettings { MakeRoomForTabs = false }, "quit-reason-in-the-way", "quit-fix-thin-line", "quit-fix-quit");
        var nothing = Run(new GeneralSettings { ThinLine = true, OpenOn = PanelOpenTrigger.Click }, "quit-reason-in-the-way");
        var other = Run(new GeneralSettings(), "quit-reason-not-useful");
        Log($"picked {picked.Target}/{picked.Fix} from [{string.Join(", ", picked.Offered)}], keep enabled {picked.KeepOn}, {picked.Loops.Open} pictures looping, {picked.Loops.Closed} after closing; swapped {swapped.Fix}; quit anyway {anyway.Target}/{anyway.Fix} from [{string.Join(", ", anyway.Offered)}]; nothing to offer {nothing.Target}/{nothing.Fix}; another answer {other.Target}/{other.Fix}");
        if (picked is not { Target: "quit_in_the_way", Fix: "thin_line+open_on_click", Closed: true } || !picked.Offered.SequenceEqual(["quit-fix-thin-line", "quit-fix-open-on-click"])) return "Keep using QNotch did not end the question with the cards that were on";
        if (picked.KeepOn != "111011") return "Keep using QNotch was not enabled exactly while a card was on";
        if (swapped.Fix != "make_room_for_tabs") return "the thin line and Stay out of the way did not turn each other off";
        if (picked.Loops != (Motion.Enabled ? 2 : 0, 0)) return "the pictures did not loop only while the window was open";
        if (anyway is not { Target: "quit_in_the_way", Fix: "none", Closed: true } || anyway.Offered.Count != 3) return "Quit anyway did not keep the answer without a fix";
        if (nothing is not { Target: "quit_in_the_way", Fix: null, Closed: true }) return "with every fix in effect the answer did not quit at once";
        if (other is not { Target: "quit_not_useful", Fix: null, Closed: true }) return "another answer did not end the question";

        var gs = new GeneralSettings();
        var page = GeneralSection.Create(gs, _h.Store, SetupCode.ShellSections, () => { }, () => { }, _ => { });
        if (Find(page, "open-on") is not ComboBox openOn || Find(page, "thin-line") is not CheckBox thin) return "the General page has no Open on or thin line control";
        QuitQuestion.ApplyFix(gs, "thin_line+open_on_click");
        page.Measure(new Size(600, double.PositiveInfinity));
        page.Arrange(new Rect(page.DesiredSize));
        page.UpdateLayout();
        Log($"General page after the fixes: Open on {openOn.SelectedIndex}, thin line {thin.IsChecked}");
        return openOn.SelectedIndex == 1 && thin.IsChecked == true ? null : "an open General page did not follow the fixes";
    }
}
