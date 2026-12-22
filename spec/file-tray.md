# File tray

The File tray keeps references to files and folders the user wants within reach. It never copies, moves, changes or deletes them. This file defines pasting into the tray. The rest of the tray is not written down here yet; until it is, each app's source is the reference, and [Drop screen](drop-screen.md) defines the tray's drop target, and [Devices](devices.md#where-received-content-goes) defines received files, the transfer strip and **Send to** in the tile menu.

## Paste

Files and folders copied in File Explorer or Finder can be pasted into the tray. A paste adds references exactly as a drop or **Add files** does. It never copies, moves or changes the files, and it never changes the clipboard.

### What a paste takes

- **Windows:** the clipboard's file list (`CF_HDROP`), which File Explorer's Copy and Cut put there.
- **macOS:** file URLs on the general pasteboard, which Finder's Copy puts there.
- Nothing else. Text, links, images and other data are not pasted; the Clipboard tab keeps those. Text that looks like a path is not a file.
- A copied path that no longer exists is still added, and shows as missing like any stale entry.

### Ways to paste

1. **Tray menu.** A right-click on the Files tab's tray outside a tile, including the empty state, opens a menu with one item: **Paste**. It is not offered while another view replaces the tray (Windows: phone sharing).
2. **Tile menu.** Each tile's menu has **Paste** right after **Copy path**, before the separator and **Remove from tray**. It adds to the tray; it does not paste into that file.
3. **Keyboard.** Ctrl+V on Windows, Cmd+V on macOS, while the Files tab shows the tray and the panel has the keyboard. The panel only has the keyboard after an explicit summon (the toggle hotkey, a tab shortcut, the tray or menu-bar item, Open on Click). Hovering never gives it the keyboard, and the tray never takes the keyboard to receive a paste. A text field that has the focus keeps its own paste.

Both menu items show the shortcut the way the platform shows one (Windows: "Ctrl+V" at the trailing end; macOS: the ⌘V key equivalent). The Home card offers no paste.

### State and result

- **Paste** is enabled when the clipboard names at least one file or folder, and disabled otherwise. The app checks when a menu opens. Nothing watches or polls the clipboard for this. On macOS the check looks at the pasteboard's types only, so it never raises the system's paste privacy prompt. The contents are read when the user chooses Paste.
- **Files on the clipboard:** the result is the same as **Add files**. The items go to the front of the tray (items already in it move to the front), the tray is saved, and the status line shows the platform's existing add text ("Added holiday-photos.zip", "Added 2 files").
- **No files (keyboard only):** the status line shows "No files on the clipboard". The tray does not change.
- **The clipboard can't be read** (another app holds it, or macOS denies access): the status line shows "Could not read the clipboard". The tray does not change.

### Identifiers and checks

- The tray menu's item has the identifier `filetray-paste`. The tile menu's item has `filetray-paste-item`.
- Analytics: module `files`, action `paste`, with no paths or names ([Analytics](analytics.md)). A paste is not also counted as `add`.
- Smoke check `filetray-paste` ([Diagnostics](diagnostics.md#smoke-checks)) uses a stand-in clipboard and never reads or writes the user's. With two demo paths on it, a paste adds both at the front of the tray and the status shows the add text; with no files, a keyboard paste leaves the tray as it was and shows "No files on the clipboard"; the tray menu's `filetray-paste` is enabled with files and disabled without; and Ctrl+V or Cmd+V on a panel opened by hover pastes nothing.

### Wording

| Id | English |
| --- | --- |
| `filetray.paste` | Paste |
| `filetray.no-files-on-the-clipboard` | No files on the clipboard |
| `filetray.could-not-read-the-clipboard` | Could not read the clipboard |

All three are shared text. The status for an added item reuses each platform's existing add strings.
