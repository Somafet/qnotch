# Notch position

This file defines how the user moves the `{surface}` sideways and where it stays afterwards. Platform terms (`{surface}`, `{escape}`) are in [UI conventions](ui-conventions.md#platform-terms).

## Which displays

- **Windows:** every display. QNotch always draws its own `{surface}`.
- **macOS:** only displays without a camera housing. On a display where the notch wraps the camera housing, it never moves. No drag starts there, a double-click does nothing, and the press goes to whatever is under it as usual.

## Moving it

- **Handles.** There are two:
  - the collapsed `{surface}`;
  - the empty part of the open panel's header: the strip across the top of the panel above the content, including the space between and around the header's controls. Tabs, buttons, cards and other controls in the panel keep their own clicks and drags.
- **Start.** A drag starts when a press on a handle moves sideways by more than 5 points (DIPs on Windows). A press that ends without moving that far is a plain click. On the collapsed `{surface}`, that opens the panel the way a click does. In the header it does nothing.
- **Dragging the open panel.** The panel folds back into the `{surface}` the user is carrying. When the drag ends, the panel opens again only if Keep panel open is on. Otherwise it stays closed.
- **Release.** The `{surface}` keeps its momentum and springs into place. If it would land within 56 points of the center or of a display edge, it snaps to the center or flush with that edge. With reduce motion on, it jumps straight to its final spot. [landing-v1.json](../tests/fixtures/placement/landing-v1.json) holds the cases for a release without momentum; both platforms' tests run every one.
- **Double-click** on either handle centers it and saves that spot.
- **Game mode.** Nothing moves while the game bar shows.
- **Analytics.** Each drop and each centering double-click records `shell`/`move_notch` with surface `ui`. A press that does not become a drag records nothing.

## Where it stays

- **macOS:** one spot per display, whatever app is in front. Stored as `pillOffsets` in `general.json`, keyed by display ID. A centered display has no entry.
- **Windows:** the Notch position setting below chooses between one spot for every app and a separate spot for each app.

## Settings: Notch position (Windows)

This row is on the General page, after Monitor. The Mac has no Notch position row; see [Deliberate platform differences](ui-conventions.md#deliberate-platform-differences).

| Row | Control | Shown | Description |
| --- | --- | --- | --- |
| Notch position | Pop-up with "Same for every app" and "Each app has its own"; identifier `notch-position`. A Reset button follows it. | Always | Same for every app: "Drag the pill sideways to move it out of the way, or onto another display. It stays there whatever app is in front. Double-click it to center it again."<br>Each app has its own: "Drag the pill sideways to move it out of the way, or onto another display. Each app keeps its own spot, and the pill moves there when that app comes to the front. Double-click it to center it again." |

Behavior:

- **Default.** A new install uses Same for every app. An install that already has saved app spots when it first meets this setting uses Each app has its own, so nobody's layout changes on update.
- **Changing the choice** applies at once, and the description swaps.
  - Switching to Same for every app keeps the pill where it is now. If it is still sliding, it finishes the slide, and the spot it lands on becomes the one spot.
  - Switching to Each app has its own moves the pill to the saved spot of the app in front, or the center if that app has none. Saved app spots are kept while the other choice is active.
- **Reset** centers the pill. With Each app has its own, it also forgets every app's spot. Analytics: `settings`/`reset_positions`. Changing the choice records `settings`/`change` with target `notch_position`.
- **Storage.** `general.json` holds:
  - `NotchPosition`: `"Everywhere"` or `"PerApp"`. Missing means it was never decided; the app decides it at startup as described under Default.
  - `NotchX`: the one spot, in DIPs from the display's center, where ±10000 means flush with that edge. Missing means centered.
  - `NotchSpots`: the per-app spots, keyed by process name and stored the same way as `NotchX`.

  All three are local. Setup codes do not carry them.

## The per-app hint (Windows)

The first time the pill moves on its own because a different app came to the front while Each app has its own is active, the collapsed pill briefly shows a peek:

- Text: "Each app keeps its own pill spot · Settings". The glyph is the Settings glyph in the accent color, and it shows for 6 seconds.
- It shows only when the pill is collapsed and not in game mode. If it can't show, it waits for the next such move.
- It shows once per install. Changing the Notch position choice also counts as seeing it.
- Storage: `NotchSpotHintShown` in `general.json`. It is local and setup codes do not carry it.

[All displays](all-displays.md#position) changes dragging and spots while it is on.

## Making room for tabs (Windows)

On Windows the pill sits on top of other apps. Many apps keep controls in that same strip: a maximized browser its tabs, others their tabs, buttons or a search box in the title bar. The pill used to hide them and catch the clicks meant for them. While Stay out of the way is on, the pill steps aside for the windows under it, whatever the app.

The Mac has no such row: its notch sits in the menu bar, above every app's tabs. See [Deliberate platform differences](ui-conventions.md#deliberate-platform-differences).

### What it does

The line through the middle of the collapsed pill is checked across the whole display. Each point asks the window under the pill there (see Which window), and is either:

- **empty**: the window reports the point as its title bar (the part it is dragged by) or a border, or no window counts there;
- **taken**: anything else, such as a tab, a window button, a menu or the app's content.

Then, in this order:

1. **Its own spot is empty.** The pill stays at its own spot, the one Notch position keeps.
2. **An empty stretch is wide enough for the pill**, with 8 DIPs to spare on each side. The pill slides into the stretch nearest its own spot, and inside that stretch to the point nearest its own spot.
3. **No stretch is wide enough.** The pill tucks: it shrinks into a line 5 DIPs tall and as wide as the pill, at the top edge of its spot. The segments and the glance strip are hidden while it is tucked.

The pill goes back to its own spot, untucked, as soon as its own spot is empty again. Making room never changes a saved spot (`NotchX`, `NotchSpots`).

### Which window

At each point, the top window there on the pill's display, whether it is in front or not. A small window in front of a maximized browser leaves the browser's tabs to count where the small window does not reach.

- **Skipped:** QNotch's own windows, windows that let clicks through, floating tool windows that never take focus (overlays), and minimized or hidden windows, including those on other virtual desktops. The window below counts instead.
- **Empty:** a point over the desktop, the taskbar, Start or search, or over a window QNotch may not ask (an app running as administrator while QNotch does not).

### When it checks

It never polls. It checks again when:

- another window comes to the front, and once more a second later. QNotch's own windows, such as the panel taking the keyboard or Settings, do not count;
- the window in front moves, changes size or changes its title. When the window in front is on another display and does not reach onto the pill's, this watches the window that was last in front on the pill's display instead. Opening, closing and switching tabs changes a browser's title. The check waits until 250 ms pass without another change. A tab strip keeps animating after that, so it checks once more a second after the change.
- the pointer comes onto the collapsed pill. This catches a tab opened in the background, which does not change the title.
- the pill changes width, or moves to another display, or its display changes size or scale;
- the pill is dropped after a drag, or Notch position changes;
- the panel closes;
- the setting is turned on;
- game mode ends.

Only the collapsed pill moves or tucks. While the panel is open it stays where it is, and the check when it closes catches up.

One check runs at a time. A check that would move the pill, tuck it or bring it back is confirmed by another check at least 150 ms later, and the pill moves only when both agree. An app redrawing its title bar as it gains or loses focus can for a moment report all of it as taken. A window that keeps answering differently gets at most three such extra checks per change, and the pill stays where it is. The first check after the pill moves to another display needs no confirmation. A window that does not answer within 100 ms, or a check that takes longer than 250 ms in all, leaves the pill as it is. It is asked again up to twice, 750 ms apart. One exception: when Each app has its own gives the app now in front a different spot, the pill still goes to that spot, whatever the window under it.

### The tucked line

- **Hover.** With Open on set to Hover, the panel opens after the hover delay or 400 ms, whichever is longer. A quick click on a tab under the line never opens it.
- **Click.** A click on the line opens the panel, as a click on the pill does.
- **Drag.** Dragging the line moves the pill, as described under Moving it.
- **Peek.** A peek shows at full height for its time, then the pill tucks again.
- **Panel.** The panel opens from the line and closes back into it, unless the check on closing finds room by then.

### Motion

- **Sliding** to a stretch or back to its own spot uses the app-switch glide.
- **Tucking and untucking** animate the height over 180 ms.
- **Reduce motion.** The pill jumps straight to its place and height.

### Game mode and dragging

- **Game mode.** Nothing is checked while the game bar shows. The game bar keeps its own offsets.
- **Dragging.** While the pill is pressed or dragged, it does not make room. After the drop it checks again from the new spot. A drop over tabs therefore lands in the nearest empty stretch, or tucks there.

### Setting: Stay out of the way (Windows)

| Row | Control | Shown | Description |
| --- | --- | --- | --- |
| Stay out of the way | Switch, default on; identifier `make-room-for-tabs` (the identifier, storage and analytics names keep the feature's first name) | After Shrink to a thin line, while that is off | "When tabs, buttons or other controls are under the pill, it slides to an empty part of the title bar, or tucks into a thin line until you point at it." |

- A change applies at once. Turning it off brings the pill back to its own spot, untucked.
- [Shrink to a thin line](#the-thin-line-windows) leaves it nothing to do, so the row is hidden while that is on. Its saved value is kept and applies again as soon as that is off.
- Storage: `MakeRoomForTabs` in `general.json`, default `true`. Setup codes carry it.
- The welcome tour shows the same switch in its own step, with an animation of the pill making room ([Onboarding, `tabs`](onboarding.md#3-tabs-windows)).
- Analytics: `settings`/`change` with target `make_room_for_tabs` and `enabled`.

## The thin line (Windows)

For someone who finds the pill in the way even where no controls are under it. With **Shrink to a thin line** on, the collapsed pill always rests as [the tucked line](#the-tucked-line), not only when it has no room. It is the same line: 5 DIPs tall, as wide as the pill, at the top edge, without segments or glance strip. Hover, click, drag, peek, panel and [motion](#motion) are the ones defined there.

- **Spot.** The line stays at the spot Notch position keeps. It never slides aside for tabs: whatever is under the pill shows below the line and takes its own clicks.
- **Nothing is checked.** The windows under the pill are not asked or watched while it is on.
- **All displays.** The pill on every display is the line.
- **Game mode.** The game bar looks and works as it does with the setting off. The pill is the line again when the game ends.

The Mac has no such setting: its notch sits in the menu bar, or around the camera housing.

### Setting: Shrink to a thin line (Windows)

| Row | Control | Shown | Description |
| --- | --- | --- | --- |
| Shrink to a thin line | Switch, default off; identifier `thin-line` | Always, after Notch position | "The pill rests as a thin line at the top edge of the screen. It opens the same way, and grows back for a moment to show an alert." |

- A change applies at once, with the tuck's motion. Turning it off brings the pill back, and Stay out of the way, if that is on, checks at once.
- Storage: `ThinLine` in `general.json`, default `false`. Setup codes carry it.
- The welcome tour offers the same switch in its `tabs` step ([Onboarding, `tabs`](onboarding.md#3-tabs-windows)).
- Analytics: `settings`/`change` with target `thin_line` and `enabled`.
- Smoke check `thin-line`: turned on, the pill is 5 DIPs tall at its own spot, a peek shows at full height and tucks again, and the panel opens from it; turned off, the pill is back at full height.

## Known gaps

- Carrying the `{surface}` onto another display: Windows does this. On macOS the dragged notch stays on its own display and settles flush with the edge.
- Making room for tabs, Windows, with [All displays](all-displays.md) on: only the notch window's pill makes room, on the display where it is. The pills on the other displays stay at their spots.
- Making room for tabs, Windows: an app that is not DPI aware reports its title bar in scaled coordinates. QNotch converts the points for it, but an app that answers wrongly can still tuck the pill over its own title bar.
