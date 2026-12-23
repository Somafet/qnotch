# Panel tabs

This file defines the room the tab strip takes in the open panel's header, and switching tabs with a sideways swipe, requested in [#202](https://github.com/Somafet/qnotch/issues/202). The rest of the tab strip (its order, hidden tabs, edit mode) is not written down here yet. Until it is, each app's source is the reference. Both platforms implement the swipe. macOS implements the room in the header; Windows has not been checked against it yet ([Known gaps](#known-gaps)).

## Room in the header

The header has the profile name over the [date](ui-conventions.md#shared-patterns) on the left, the tab strip in the middle, and the edit, pin and settings buttons on the right. These rules hold in every [style](themes.md), with any number of tabs and with any name.

- **Place:** the strip is centered in the panel. It has the same place and width on every tab and in edit mode, also where the edit button is hidden.
- **Edit button:** the strip never touches that button or runs under it. The space between them is at least the space between the edit, pin and settings buttons.
- **Tabs:** a tab is 40 wide where there is room. Where there isn't, all tabs get narrower together and stay equally wide, but at least 28, so that the icons stay readable. No tab is cut off or leaves the strip.
- **Date:** the whole date shows, also in a language with longer dates. It ends with an ellipsis only if it doesn't fit beside tabs of 28.
- **Pet:** a [pet](pets.md#in-the-panel) stands in place of the name and the date. The strip keeps at least 10 from the pet's box, and tabs get narrower for it as they do for the date.
- **Name:** a name that is too long ends with an ellipsis. No tab gets narrower for it.
- **Changes:** when a tab comes or goes (a feature turned on or off, a tab hidden or shown, a hidden tab that a shortcut opened), the strip takes its new place and width in one step, without sliding.
- **Pointer:** clicks, hover, the indicator behind the selected tab and a drag in edit mode follow the tabs at the width they have.

**Check:** with 1 to 13 tabs, in Default, a color style, a glass style and picture themes with and without frames, with a short, a 9-letter and a long name, and with the longest date of each language, and with the widest pet: all of the above, the same on Home, on another tab and in edit mode, and right after a tab comes or goes.

## Swipe between tabs

With the pointer over the open panel, a sideways two-finger swipe on a touchpad moves to the neighbouring tab. Apart from keyboard focus ([Result](#result)), it does what a click on that tab's button does.

### Input

- **What counts:** anything the OS delivers as horizontal scrolling, from any device: a two-finger touchpad swipe, a Magic Mouse swipe, a tilt or horizontal wheel.
- **Axis:** the start of a gesture decides its axis for the whole gesture, once it has travelled far enough to tell ([Platform notes](#platform-notes)). It is sideways when its horizontal travel is at least twice its vertical travel, and vertical otherwise. A vertical gesture scrolls as it does today, its first bit of travel included, and never switches tabs. No part of a sideways gesture reaches the content, so its vertical drift does not change the volume or the timer's minutes.
- **Direction:** follows the system's scroll direction. Input that would scroll a wide page toward its right end selects the next tab, the one to its right in the strip. Input toward the left end selects the previous tab. With a touchpad's default (natural) scrolling, fingers moving left show the next tab, as when turning a page.
- **One tab per swipe:** a gesture switches once, when its horizontal travel passes the threshold. The rest of that gesture is ignored, including any momentum after the fingers lift. Momentum counts toward the threshold, so a short flick can switch. Moving two tabs takes two swipes.
- **End of a gesture:** on macOS, a gesture with scroll phases runs from `began` to `ended` or `cancelled`, and the momentum events after it belong to it. Input without phases (a wheel), and all input on Windows, ends a gesture with a pause of about 200 ms. Only horizontal input keeps a sideways gesture going, so a held tilt wheel switches once and vertical scrolling soon works again after a swipe. Any input keeps a vertical gesture going, so sideways drift in a long scroll never switches tabs.
- **Threshold:** platform tuning. Set it on real hardware and record it here once it is settled. Starting values: 120 wheel units on Windows (one notch, so one tilt-wheel click switches), and on macOS 50 points of precise horizontal delta or one line from a wheel.

### Where it works

- Anywhere over the open panel, including the header, the tab strip and the tab's content. It works the same whether the panel opened by hover, a click or the keyboard.
- Not on the collapsed `{surface}`. Sideways scrolling there does nothing.
- **Content that scrolls sideways keeps the gesture.** A gesture that starts over a view whose content is wider than the view scrolls that view for the whole gesture. It does not switch tabs, even when the view reaches its end. Built in, that applies only to the Calculator's sheet tab strip while its sheets don't fit. Windows' strip takes horizontal scrolling for this, as the Mac's already does. When the sheets fit, the strip does not scroll and the swipe switches tabs.
- **Ignored** while Home is in edit mode, while a mouse button is held (a card, tab, file or text drag), while a menu opened from the panel is open, while the [drop screen](drop-screen.md) shows, and in game mode. A gesture that is ignored at any point stays ignored until it ends. So does one that starts over the collapsed `{surface}`, if the panel opens meanwhile.

### Result

- **Order:** the tab strip as shown, left to right. Hidden tabs are skipped. Empty tabs are not: a swipe selects one as a click does. On macOS, a hidden tab that a shortcut opened stays in the strip while it is selected. A swipe moves from it to its neighbour, and it leaves the strip as it does after a click.
- **Ends:** no wrap-around. A swipe past the first or last tab does nothing, with no bounce.
- **Motion:** a swipe is a pointer action, so the tab switch animates as it does after a click ([Motion](ui-conventions.md#motion)), and uses the reduced-motion crossfade when that is on. A switch that starts while the previous one is still animating takes over from it.
- **Focus:** a swipe never gives the panel the keyboard. A panel opened by hover stays without it, even when the swipe lands on Terminal or Calculator. On Windows a click on those two tabs does take the keyboard, so the swipe is stricter than a click there. When the panel already has the keyboard, the new tab takes focus as it does after a click.
- **Closing:** the swipe does not change when the panel closes. The usual hover and close delay rules apply.

### Platform notes

- **Windows:** WPF has no horizontal wheel event, so the panel window's message hook handles `WM_MOUSEHWHEEL`. A positive delta points toward the right end. Windows sends wheel input to the window under the pointer only while *Scroll inactive windows when I hover over them* is on, which is the default. When it is off, a panel opened by hover gets no swipes.
  - **Two messages:** Windows reports the two axes as separate messages and gives no phases. The axis is decided after 12 wheel units of travel on both axes together, once both axes' queued messages are counted. Vertical input that arrives before that is kept back, then sent on unchanged in a vertical gesture and dropped in a sideways one. If the gesture ends sooner, the travel so far decides.
  - **Second swipe:** without phases, a swipe made while the first one's momentum still arrives belongs to the first, and switches nothing until there is a pause.
- **macOS:** follows Trackpad › More Gestures › **Swipe between pages** (`NSEvent.isSwipeTrackingFromScrollEventsEnabled`). When it is off, or allows only three-finger swipes, sideways scrolling over the panel does nothing, the debug command `swipe` included. Content that scrolls sideways itself still scrolls. A negative `scrollingDeltaX` points toward the right end.
  - **Axis:** it is decided after 4 points of travel, or at the end of a shorter gesture.
  - **Second swipe:** a new gesture has its own phases, so a second swipe switches again even while the first one's momentum is running.
  - **Wheel clicks:** macOS reports a slow click as a fraction of a line, so each horizontal click counts as at least one line.
  - **Also ignored** while a share picker is open, or a sheet such as the Calculator's Export.
  - **Scroll views:** AppKit's responsive scrolling reads a gesture's later events, and the start of the next gesture, straight from the queue, which loses a swipe made right after scrolling a list. Every scroll view in the panel is a `PanelScrollView`, which opts out. `tab-swipe` fails on one that isn't.

### Identifiers and checks

- There are no new controls and no new text, so no identifiers or translation strings.
- **Analytics:** a swipe records `shell`/`select_tab` with the new tab as `target` and the surface `gesture` from the [catalog](../tests/fixtures/analytics/catalog-v1.json). A swipe at either end or an ignored gesture records nothing.
- **Smoke check `tab-swipe`** ([Diagnostics](diagnostics.md#smoke-checks)) sends synthetic horizontal scrolling to the open panel with at least three tabs showing. It checks that:
  - from the first tab, one gesture toward the right end selects the next tab, and a gesture with several thresholds' worth of travel still moves only one tab;
  - a gesture the other way comes back, and one more past the first tab changes nothing;
  - a mostly vertical gesture switches nothing, and neither does a sideways one in edit mode;
  - on a panel opened by hover, swiping onto Terminal or Calculator leaves the panel without the keyboard;
  - over the Calculator's overflowing sheet strip, the strip scrolls and the tab stays.
- **Debug channel:** `swipe` with `direction` (`next` or `previous`) sends one whole gesture over the tab's content through the same path as real input, then answers.

## Known gaps

- Windows hasn't been checked against [Room in the header](#room-in-the-header) yet.
- Both thresholds are still the starting values. No check uses a real touchpad.
