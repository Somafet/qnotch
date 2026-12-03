using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using QNotch.Core;

namespace QNotch.Modules.FileTray;

public sealed partial class FileTrayModule : ISmokeChecks
{
    public IEnumerable<SmokeCheck> SmokeChecks(SmokeContext ctx)
    {
        // spec/file-tray.md, Identifiers and checks: a stand-in clipboard, never the user's.
        yield return new("filetray-paste", async () =>
        {
            if (_svc is not { } svc || _state is not { } state || _shell is not { } shell) return "the File tray did not start";
            var demo = Path.Combine(Path.GetTempPath(), "QNotch demo");
            string[] copied = [Path.Combine(demo, "pasted-notes.txt"), Path.Combine(demo, "pasted-photos")];
            IReadOnlyList<string> clip = copied;
            var (has, read) = (svc.ClipboardHasFiles, svc.ReadClipboardFiles);
            svc.ClipboardHasFiles = () => clip.Count > 0;
            svc.ReadClipboardFiles = () => clip;
            string[] Paths() => state.Items.Select(i => i.Path).ToArray();
            // Phone sharing replaces the tray (and takes no paste); the demo data may leave it shown.
            var sharing = state.Share.IsOpen;
            _share?.Close();
            try
            {
                if (!shell.TryOpenPanel("files")) return "the panel did not open on Files";
                await Task.Delay(300);
                if (_view is not { IsVisible: true } view) return "the Files tab did not show the tray";
                var menu = view.PasteMenu;
                var item = menu.Items.OfType<MenuItem>().SingleOrDefault(i => AutomationProperties.GetAutomationId(i) == "filetray-paste");
                if (item is null) return "the tray menu has no filetray-paste item";
                view.PreparePaste(menu);
                if (!item.IsEnabled) return "Paste is disabled with files on the clipboard";

                var before = Paths();
                if (view.TryPasteKey(Key.V, ModifierKeys.Control) || !Paths().SequenceEqual(before)) return "a panel opened by hover took Ctrl+V";

                svc.Paste();
                var after = Paths();
                if (!after.Take(2).SequenceEqual(copied, StringComparer.OrdinalIgnoreCase)) return $"the pasted files are not at the front: {string.Join(", ", after.Take(3))}";
                if (state.Status != L.P("filetray.added-items", 2)) return $"the status after a paste is '{state.Status}'";

                clip = [];
                view.PreparePaste(menu);
                if (item.IsEnabled) return "Paste is enabled with no files on the clipboard";
                if (!shell.OpenPanelWithKeyboard("files")) return "the panel did not open with the keyboard";
                await Task.Delay(300);
                if (!shell.HasKeyboard) return "the panel opened with the keyboard does not hold it";
                before = Paths();
                if (!view.TryPasteKey(Key.V, ModifierKeys.Control)) return $"Ctrl+V did nothing on a panel with the keyboard (focus: {Keyboard.FocusedElement?.GetType().Name ?? "none"})";
                if (!Paths().SequenceEqual(before)) return "a paste with no files changed the tray";
                if (state.Status != L.T("filetray.no-files-on-the-clipboard")) return $"the status after an empty paste is '{state.Status}'";
                ctx.Log("Stand-in clipboard: menu Paste enabled only with files, two paths added at the front, hovered panel ignores Ctrl+V, keyboard paste without files reports it.");
                return null;
            }
            finally
            {
                svc.ClipboardHasFiles = has;
                svc.ReadClipboardFiles = read;
                if (sharing) _share?.Open();
                foreach (var it in state.Items.Where(i => copied.Contains(i.Path, StringComparer.OrdinalIgnoreCase)).ToList()) svc.Remove(it);
                shell.ClosePanel();
            }
        });
    }
}
