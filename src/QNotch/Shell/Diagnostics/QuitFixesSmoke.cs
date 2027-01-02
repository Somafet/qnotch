using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using QNotch.Core;
using QNotch.Shell.Onboarding;
using QNotch.Shell.Settings;

namespace QNotch.Shell.Diagnostics;

internal sealed partial class SmokeTest
{
    /// <summary>Drive the real quit dialog through the optional notes and fixes without recording an event or changing live settings.</summary>
    string? QuitFixes()
    {
        string[] all = ["quit-fix-thin-line", "quit-fix-make-room", "quit-fix-open-on-click"];
        // Presses the buttons in order in a window of its own (off screen, not activated) and returns how it ended. KeepOn is whether Keep using
        // QNotch was enabled after each card; Loops how many pictures were looping before and after the window closed.
        (string? Target, string? Fix, string? Feedback, bool Closed, List<string> Offered, string KeepOn, (int Open, int Closed) Loops) Run(GeneralSettings gs, params string[] press)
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
                    var root = (FrameworkElement)w.Content;
                    if (id == "escape") { Press(w, Key.Escape); break; }
                    if (id == "window-close") { w.Close(); break; }
                    var control = Find(root, id);
                    if (control is TextBox box)
                    {
                        if (box.MaxLength != 200) throw new InvalidOperationException("wrong feedback limit");
                        var send = Find(root, id.Replace("-text", "-send")) as Button;
                        bool Label(string button, string expected) => Find(root, button) is Button b &&
                            b.Content as string == expected && AutomationProperties.GetName(b) == expected;
                        foreach (var text in new[] { "draft", "   ", "  test   note " })
                        {
                            box.Text = text;
                            bool hasNote = !string.IsNullOrWhiteSpace(text);
                            if (send is not null)
                            {
                                if (send.IsEnabled != hasNote) throw new InvalidOperationException("Send must require a note");
                            }
                            else if (!Label("quit-fix-quit", hasNote ? L.T("shell.quit.fix.send-quit") : L.T("shell.quit.fix.quit-anyway")) ||
                                     !Label("quit-fix-keep", hasNote ? L.T("shell.quit.fix.send-stay") : L.T("shell.quit.fix.keep")))
                                throw new InvalidOperationException("fix buttons must say when they send a note");
                        }
                        continue;
                    }
                    if (control is not ButtonBase { IsEnabled: true } b) throw new InvalidOperationException($"no enabled button {id}");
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
                return (w.Target, w.Fix, w.Feedback, closed, offered, keepOn, (open, w.Looping));
            }
            finally { if (!closed) w.Close(); }
        }

        var picked = Run(new GeneralSettings(), "quit-reason-in-the-way", "quit-fix-thin-line", "quit-fix-open-on-click", "quit-fix-thin-line", "quit-fix-open-on-click", "quit-fix-thin-line", "quit-fix-open-on-click", "quit-fix-keep");
        var swapped = Run(new GeneralSettings { MakeRoomForTabs = false }, "quit-reason-in-the-way", "quit-fix-thin-line", "quit-fix-make-room", "quit-fix-keep");
        var anyway = Run(new GeneralSettings { MakeRoomForTabs = false }, "quit-reason-in-the-way", "quit-fix-thin-line", "quit-fix-quit");
        var other = Run(new GeneralSettings(), "quit-reason-not-useful");
        Log($"picked {picked.Target}/{picked.Fix} from [{string.Join(", ", picked.Offered)}], keep enabled {picked.KeepOn}, {picked.Loops.Open} pictures looping, {picked.Loops.Closed} after closing; swapped {swapped.Fix}; quit anyway {anyway.Target}/{anyway.Fix} from [{string.Join(", ", anyway.Offered)}]; another answer {other.Target}/{other.Fix}");
        if (picked is not { Target: "quit_in_the_way", Fix: "thin_line+open_on_click", Closed: true } || !picked.Offered.SequenceEqual(["quit-fix-thin-line", "quit-fix-open-on-click"])) return "Keep using QNotch did not end the question with the cards that were on";
        if (picked.KeepOn != "111011") return "Keep using QNotch was not enabled exactly while a card was on";
        if (swapped.Fix != "make_room_for_tabs") return "the thin line and Stay out of the way did not turn each other off";
        if (picked.Loops != (Motion.Enabled ? 2 : 0, 0)) return "the pictures did not loop only while the window was open";
        if (anyway is not { Target: "quit_in_the_way", Fix: "none", Closed: true } || anyway.Offered.Count != 3) return "Quit anyway did not keep the answer without a fix";
        if (other is not { Target: "quit_not_useful", Fix: null, Closed: true }) return "another answer did not end the question";

        foreach (var (reason, prefix, target, settings) in new[]
        {
            ("quit-reason-not-working", "quit-reason-not-working", "quit_not_working", new GeneralSettings()),
            ("quit-reason-missing-feature", "quit-reason-missing", "quit_missing_feature", new GeneralSettings()),
            ("quit-reason-in-the-way", "quit-reason-in-the-way", "quit_in_the_way", new GeneralSettings { ThinLine = true, OpenOn = PanelOpenTrigger.Click })
        })
        {
            var sent = Run(settings, reason, prefix + "-text", prefix + "-send");
            if (!sent.Closed || sent.Target != target || sent.Feedback != "test note" || sent.Fix is not null) return $"wrong note for {target}";
            foreach (var exit in new[] { prefix + "-skip", "quit-reason-close", "escape", "window-close" })
            {
                var skipped = Run(settings, reason, prefix + "-text", exit);
                if (!skipped.Closed || skipped.Target != target || skipped.Feedback is not null || skipped.Fix is not null) return $"wrong answer or draft retained on {exit}";
            }
        }
        foreach (var (exit, fix, note) in new[]
        {
            ("quit-fix-keep", "open_on_click", "test note"),
            ("quit-fix-quit", "none", "test note"),
            ("quit-reason-close", "none", (string?)null),
            ("escape", "none", null),
            ("window-close", "none", null)
        })
        {
            var result = Run(new(), "quit-reason-in-the-way", "quit-fix-open-on-click", "quit-reason-in-the-way-text", exit);
            if (!result.Closed || result.Target != "quit_in_the_way" || result.Fix != fix || result.Feedback != note) return $"wrong fix or note on {exit}";
        }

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
