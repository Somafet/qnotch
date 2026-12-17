# All displays

Status: Windows and macOS implement step 1 of [Delivery](#delivery). Game mode per display (step 2) is not built yet on either. Requested in [#161](https://github.com/Somafet/QNotch/issues/161).

With All displays on, every connected display shows the collapsed `{surface}` with its status. There is still one panel. It opens on the display the user is using. Platform terms (`{surface}`, `{escape}`) are in [UI conventions](ui-conventions.md#platform-terms).

## Terms

- **Active display:** the display the panel opens on now. At launch it is the display the saved single choice would use. It changes only as described under [Opening and moving the panel](#opening-and-moving-the-panel) and [Displays coming and going](#displays-coming-and-going), and is not saved.
- **Satellite:** the collapsed `{surface}` on any other display. It looks and answers like the one on the active display, but holds no panel, tabs or cards.

## Settings: display

All displays is a choice in the existing display pop-up on the General page. Its label stays "Monitor" on Windows and "Display" on macOS.

| Row | Control | Shown | Description |
| --- | --- | --- | --- |
| Monitor (Windows), Display (macOS) | The existing pop-up, plus "All displays" after the connected displays; identifier `display` | Always. "All displays" is listed while more than one display is connected, or while it is the saved choice | One display: unchanged.<br>All displays: "Every display shows the `{surface}`. The panel opens on the display where you use it." |

Behavior:

- **Default.** Off, for new and existing installs.
- **Changing the choice** applies at once, and the description swaps. Choosing one display removes the satellites. Nothing else about the setting changes.
- **Analytics.** `settings`/`change` with target `display`, as today. Nothing new is recorded.
- **Storage.** `general.json` holds `AllDisplays` on Windows and `allDisplays` on macOS, a boolean; missing means off. Choosing All displays keeps the saved single choice (`MonitorIndex`, `displayID`), which an older version still reads. It is local and setup codes do not carry it.
- The macOS "Selected display unavailable" message does not show while All displays is on.

## What a satellite shows

- The same status segments, in the same order and with the same visibility, as the collapsed `{surface}` on the active display. On Windows that includes the glance strip.
- Its own display's layout: scale on Windows, camera housing or virtual notch on macOS. On macOS, a wing that is narrower on one display drops segments there only. The Windows pill never drops segments.
- The thin line on every display while [Shrink to a thin line](notch-position.md#the-thin-line-windows) is on (Windows).
- The same hover feedback, menu-bar yielding (macOS) and position rules as the `{surface}` has today.
- While the panel is open, satellites keep showing status.
- A peek shows on every display at once and ends on all of them at once. As today, no peek shows anywhere while the panel is open.

## Opening and moving the panel

| What the user does | Panel closed | Panel open on another display |
| --- | --- | --- |
| Rests the pointer on a satellite (Open on Hover) | Opens there after the hover delay | Moves there after the hover delay, only if the pointer leaving would close the panel. A pinned panel or one using the keyboard stays |
| Clicks a satellite, or a segment on it | Opens there, as a click on the `{surface}` does | Moves there and keeps the selected tab, also when a segment was clicked. The Windows update button on a satellite opens Settings, as it does on the pill |
| Drags files from another app onto a satellite | Opens there on the [drop screen](drop-screen.md), with the usual timing | Moves there |
| Uses a hotkey, the tray or the menu-bar item | Opens on the display with the pointer | Does what it does today, where the panel is. The toggle closes it |
| Nothing: a module opens the panel | Opens on the display with the pointer | Stays |
| Nothing: Keep panel open at launch | Opens on the active display | Does not apply |
| Presses a satellite with assistive technology (VoiceOver, UI Automation) | Opens on that satellite's display, as a click does | Moves there |

- While something holds the panel open (edit mode, a drag that started in the panel, a dialog, menu or share sheet, the drop screen), nothing moves it. The drop screen's own hold ends when the drag leaves it, so one drag from another app can cross from display to display.
- Moving keeps the selected tab and all of its state: typed text, scroll position, running sessions.
- A move makes the display it opens on the active one. Closing the panel leaves the active display as it is.
- On a move, the old display shows its collapsed `{surface}` at once, with no close animation. The new display plays the normal open animation. No frame shows the `{surface}` missing on either display, or shown twice on one.
- Keyboard focus follows the same rules as today: hovering never takes it, and closing gives it back.

## Position

- Dragging stays on its own display while All displays is on. The `{surface}` settles flush with the edge.
- **macOS:** each display keeps its own spot, as in [Notch position](notch-position.md).
- **Windows, Same for every app:** one spot for every display. Dragging one pill moves all of them when it is dropped.
- **Windows, Each app has its own:** the pill on the front app's display moves to that app's spot. Other pills stay where they are, and start centered.
- **Windows descriptions** of the Notch position row while All displays is on:
  - Same for every app: "Drag the pill sideways to move it out of the way. Every display's pill moves to the same spot and stays there whatever app is in front. Double-click it to center it again."
  - Each app has its own: "Drag the pill sideways to move it out of the way. Each app keeps its own spot, and the pill on its display moves there when that app comes to the front. Double-click it to center it again."

## Game mode

- **Detected:** only the display the game covers is in game mode. It shows the game bar (Windows) or wings (macOS), and nothing opens or moves there. Every other display keeps its `{surface}`, and the panel opens there as usual.
- A game on the active display closes the panel and makes another display active: the one with the pointer if it is not the game's, otherwise the main display, otherwise the first one listed.
- An app on the "always" list that covers no display counts on the display holding its largest window.
- A hotkey, the tray, the menu-bar item or a module that would open the panel on the game's display opens it on the active display instead.
- **Forced on:** every display is in game mode and nothing opens. **Forced off:** no display is.
- When every display is in game mode, the app behaves as it does today in game mode.

## Displays coming and going

- A new display gets a satellite. A disconnected one loses it.
- When the active display disconnects, the panel closes and the main display becomes active. The panel closes first even when that leaves one display.
- After that, with one display left, the app behaves exactly as with a single choice, and All displays stays the saved choice. Displays that mirror each other count as one.
- A display that goes missing from the system's list counts as disconnected after 2 seconds without coming back, because waking can list no displays, or only some, for a moment. Until then its satellite and the active display are kept, and a panel open on it is hidden, not closed.
- A change of resolution, scale, arrangement or main display re-places every `{surface}`. Sleep and wake keep the same displays showing, and the active display stays active if it is still connected.

## Modules

- A segment factory can run more than once, at any time while its module is on, and its views can be thrown away. A module updates every live view, holds none of them strongly, and keeps no state that assumes one view. Modules on both platforms do this.
- Providers are unaffected: one session, one cadence, whatever the number of displays. The panel sets the fast cadence wherever it is open.
- Cards and tabs are still built once. Only the shell knows about displays.

## Resources

- A satellite exists only while All displays is on and more than one display is connected. Its window is only as large as its collapsed content needs; Windows may round that up to steps of 64 DIPs. Windows may also keep a hidden satellite on the active display, so a move can swap the two without a gap. A hidden satellite takes no input and is not in the accessibility tree.
- No polling. Satellites come and go on display events, and measure and redraw only when their content changes.
- With three displays connected, All displays adds at most 0.05 points of idle CPU (percent of one core), compared with off on the same machine in the same session. With three displays connected, All displays adds at most 10 MB of memory, compared with off on the same machine in the same session. Record both measurements with the PR. Each platform's documented idle CPU limits still stand.

## Accessibility and diagnostics

- The active display's surface keeps the identifier `pill`. A satellite is `pill-<n>`, where n is its 1-based place among the connected displays in the pop-up. Its accessible name is "QNotch" on Windows, where the pill has no name of its own, and the one the collapsed notch has today on macOS.
- The debug channel's `windows` lists each satellite under the same id.
- Smoke check `all-displays`: every display has one surface at its own top edge; opening from a satellite moves the panel there and leaves a surface behind; turning the choice off removes the satellites. With one display it reports `skip: one display`.

## Allowed differences

Platform look, and the position rules above. Everything else matches.

## Delivery

1. A pair of PRs with everything except per-display game mode. Until step 2, a detected game hides the `{surface}` on its display and shows no game bar or wings there, unless it is the only display. Forced on hides the satellites.
2. A pair of PRs with [Game mode](#game-mode) as written.
