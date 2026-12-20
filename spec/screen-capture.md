# Hide from screen sharing

Status: Windows and macOS implement it. The macOS [prototype](#macos-prototype-first) found every capture path it could run honors the setting.

The `{surface}` and its panel show agents, clipboard entries, notifications and file names. Someone who shares their screen in a call, records it, or takes a screenshot may not want those in the picture. This setting leaves QNotch's windows out of screen sharing, recordings and screenshots. The user still sees QNotch on their own display as usual.

The idea comes from boring.notch's "Hide from screen recording" option. QNotch applies it to every window the notch shows, on every display.

## Setting

On Windows the row is on the General page, after **Start with Windows**. On macOS it is in its own group on General, after the group with **Open at login**.

| Row | Control | Shown | Description |
| --- | --- | --- | --- |
| Hide from screen sharing | Switch, default off; identifier `hide-from-capture` | Always | "Leaves the `{surface}` and its panel out of screen sharing, recordings and screenshots." |

- The change applies at once, to windows already on screen and to windows that open later. No restart.
- Storage: Windows saves `HideFromCapture` in `general.json`; macOS saves `hideFromCapture` in its general settings. It travels in setup codes with the other General settings, under the Windows name `HideFromCapture` on both platforms.
- Analytics: `settings`/`change` with target `hide_from_capture`; `enabled` carries the new value.
- Windows: while the [Liquid Glass](themes.md#liquid-glass-windows) style is on, the same windows are left out whatever this setting says. The switch is then disabled, keeps its value, and has the description listed in [Wording](#wording).

## What it covers

Covered, on every display:

- The `{surface}`, its peek and glance strip, and the panel.
- [All displays](all-displays.md) satellites.
- The game bar or game wings.
- The drop screen.
- The colour picker's magnifier.
- Menus, tooltips and pop-ups opened from any of these, where the platform lets an app set it on them. The [platform notes](#platform-notes) list the gaps.

Not covered: the Settings window, the welcome tour, alerts and file dialogs, and anything the OS draws itself (the tray icon and its menu, the menu-bar item, system notifications). The user opens those on purpose, and a screenshot of Settings is how most bug reports start.

The setting does not change how QNotch looks or behaves. It does not hide QNotch from the user. It only changes what other apps receive when they capture the screen: the area where a covered window is shows what is behind it. One effect inside QNotch: the colour picker reads the screen the same way, so with the setting on, a colour picked over the `{surface}` or the panel is the colour behind it.

QNotch's own diagnostics (`--snapshot`, `--smoke-test`) render their views themselves and are not affected. Recording the README GIFs with a screen recorder needs the setting off.

## Platform notes

| | Windows | macOS |
| --- | --- | --- |
| API | `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)`; off is `WDA_NONE`. Needs Windows 10 version 2004, QNotch's minimum. | `NSWindow.sharingType = .none`; off restores the default, `.readOnly`. |
| Honored by | Every capture that goes through the desktop compositor: Windows.Graphics.Capture, desktop duplication, screen `BitBlt`, Print Screen, Snipping Tool, and the call and recording apps built on them. | Every path tested on macOS 26.3: ScreenCaptureKit screenshots and streams, the system screenshot and recording tools, and the legacy CoreGraphics capture. See [the results](#macos-prototype-first). |
| Menus and tooltips | Set on each pop-up window (context menus, tooltips, drop-downs) as it shows, so a capture can catch a pop-up's first frame. Covered windows get it before they first show. | `NSMenu` and tooltip windows, the File tray share picker (`NSSharingServicePicker`) and drag images belong to the system and cannot be set. Covered windows get it when they are made, before they first show. |
| Colour picker | Its magnifier is a QNotch window and is covered. | The loupe is the system `NSColorSampler`, which QNotch cannot set. |
| Covered windows | Each covered window is listed in the code. | Every covered window is a `NotchPanel` (surface, peek, glance, panel, drop screen, game wings, All displays satellites), so a new one picks up the setting when it is made. The File tray's Quick Look preview, a system panel QNotch can set, gets it when it opens and when the setting changes. |

### macOS prototype first

There are reports that ScreenCaptureKit, which the system screenshot tools and most call apps use from macOS 15, ignores `sharingType`. Before building the row, the Mac work checks it on real hardware, with the setting forced on:

1. Cmd-Shift-3 and Cmd-Shift-5 screenshots.
2. A Cmd-Shift-5 screen recording.
3. A browser's screen share (`getDisplayMedia` in Safari or Chrome).
4. QuickTime screen recording, and Zoom or Teams when available.

Record the macOS version and each result in this file. Then:

- **All four leave QNotch out:** macOS shows the row with the shared text.
- **Some do:** macOS shows the row, and its description adds one sentence that names what still captures QNotch. Put that sentence in this file as a deliberate difference.
- **None do:** macOS does not show the row. List it under [Deliberate platform differences](ui-conventions.md#deliberate-platform-differences) as a capability.

#### Results

Tested on macOS 26.3 (25D125), Apple silicon, built-in display, on 2026-12-03. A test window filled with magenta was captured once with the default `sharingType` (`.readOnly`) as a control, and once with `.none`. Each capture was checked at the window's centre and looked at by eye.

| Capture | Default | `.none` |
| --- | --- | --- |
| Cmd-Shift-3 (keystroke sent to the system, screenshot to the clipboard) | Captured | Left out |
| `screencapture` full screen (the tool behind Cmd-Shift-3 and Cmd-Shift-5) | Captured | Left out |
| `screencapture -v` screen recording (the Cmd-Shift-5 recorder), a frame at 1 s | Captured | Left out |
| ScreenCaptureKit `SCStream` frame of the display (what browsers' `getDisplayMedia` and call apps use from macOS 15) | Captured | Left out |
| ScreenCaptureKit `SCScreenshotManager.captureImage`, display filter and screen rectangle | Captured | Left out |
| Legacy `CGWindowListCreateImage` and `CGDisplayCreateImage` | Captured | Left out |
| `NSColorSampler`, QNotch's colour picker (a click sent to the window's centre) | Picked the window | Picked the colour behind it |
| A browser's screen share in Chrome (1) | Not run | Not run |
| QuickTime screen recording (2) | Not run | Not run |
| Zoom or Teams (3) | Not run | Not run |

1. Chrome could not start a capture source without its own Screen Recording permission.
2. On current macOS, QuickTime's screen recording opens the Cmd-Shift-5 recorder tested above.
3. Not installed.

The File tray's Quick Look preview is checked by its `sharingType` only; a capture with a preview open was not run.

Every capture that ran left the window out, so macOS shows the row with the shared text. Steps 3 and 4 of the prototype list were not run as such: browsers and call apps capture through ScreenCaptureKit streams on macOS 15 and later, and that stream was tested directly. Run a real browser or call-app share when one is available, and record it here.

## Checks

- Smoke check `hide-from-capture` ([Diagnostics](diagnostics.md#smoke-checks)). With the setting on, every covered window that exists reports itself excluded (Windows: `GetWindowDisplayAffinity` gives `WDA_EXCLUDEFROMCAPTURE`; macOS: `sharingType == .none`), and so does a covered window opened afterwards. The Settings window does not. Turned off, every covered window reports the default again. A platform that does not offer the setting reports `skip: not offered`.
- The snapshot includes the row in `settings-general.png`.

## Wording

| Id | English |
| --- | --- |
| `settings.general.hide-from-screen-sharing` | Hide from screen sharing |
| `settings.general.hide-from-screen-sharing.hint` | Leaves the `{surface}` and its panel out of screen sharing, recordings and screenshots. |
| `settings.general.hide-from-screen-sharing.liquid-glass` (Windows) | Liquid Glass leaves the pill and its panel out of screen sharing, recordings and screenshots while it is on. |

The label is shared text. The hint names the surface, so it is platform text: Windows says "pill", macOS says "notch". Each lives in its platform's catalog under the same id, in English and Italian. The macOS hint is added with the macOS code, so the catalogs never hold a string no code uses.
