# Picture themes

A picture theme is a [style](themes.md) that brings pictures as well as colors: something that sits on the `{surface}` and changes with what happens, and pictures for cards, buttons and bars in place of flat fills. It is data only. The file holds colors, numbers and PNG pictures, and QNotch decides everything else: what the states are, when something changes, how it moves and where it never goes. A file cannot run anything, reach anything or make text unreadable.

A picture theme is a version 3 or 4 entry. It comes only inside a version 2 [theme collection](themes.md#theme-collection), because a theme file is too small for pictures. Everything in [Themes](themes.md) applies unless this page says otherwise.

Windows and macOS read the same collections. See [Platform differences](#platform-differences) for differences in how they draw them.

## The file

Version 4 is version 3 with the additional keys and values under [Version 4](#version-4). The other sections describe both. Both readers check the same [mixed entries and rejection cases](../tests/fixtures/themes/pictures/cases.json). The entry's own version determines which keys it accepts, even in a mixed collection.

```json
{
  "version": 2,
  "name": "Examples",
  "themes": [
    {
      "version": 3,
      "name": "Blocks",
      "top": "#262A33",
      "bottom": "#171A20",
      "card": "#2F3440",
      "border": "#525A6B",
      "accent": "#9AD8FF",
      "opacity": 100,
      "text": "#F6F7FA",
      "textSecondary": "#C9CED9",
      "textTertiary": "#AEB5C4",
      "pictures": {
        "block": "iVBORw0KGgo…",
        "block-up": "iVBORw0KGgo…",
        "card": "iVBORw0KGgo…"
      },
      "pill": { "content": "line", "end": 48 },
      "parts": [
        {
          "from": "end", "x": -60, "y": 6, "width": 44, "height": 44,
          "pictures": { "rest": "block", "timer-ended": "block-up" },
          "moves": {
            "song": [["block-up", 120], ["block", 60], ["block-up", 120]],
            "click": [["block-up", 150], ["block", 150]]
          },
          "panel": { "x": -180, "y": -34 },
          "pointer": { "over": "block-up" },
          "follow": { "slider": "block-up" }
        }
      ],
      "frames": {
        "card": { "picture": "card", "scale": 2, "slice": [16, 16, 16, 16], "across": "repeat" }
      }
    }
  ]
}
```

| Key | Needed | Rule |
| --- | --- | --- |
| `version` | Yes | 3 for the base format, 4 for extended entries |
| `name`, `accent`, `border`, `opacity` | Yes | As in a [theme file](themes.md#theme-file) |
| `top`, `bottom`, `card` | Yes | Colors, dark enough for the file's own text ([Readable](#readable)), in place of the limits in [Color bounds](themes.md#color-bounds) |
| `text`, `textSecondary`, `textTertiary` | Yes | The three text colors, in place of the app's ([Readable](#readable)) |
| `pictures` | No | An object with 1 to 32 [pictures](#pictures) |
| `pill` | No | [The pill](#the-pill) |
| `parts` | No | A list of 1 to 4 [parts](#parts) |
| `frames` | No | An object with 1 or more [frames](#frames) |
| `appearance`, `typeface`, `level` | No | Version 4 only: [The whole theme](#the-whole-theme) |

- A key outside the allowed set for that version, at any level, or a missing required key invalidates the entire file.
- Every number is a whole number, as in [Theme file](themes.md#theme-file). Lengths are device-independent units (DIPs on Windows, points on macOS), which are the same size on every display. Times are milliseconds.
- Left and right are screen directions. They are not mirrored for right-to-left languages.
- A name that points to a picture has to be a key in `pictures`.
- The file contains no links, paths, font files, scripts, sounds or other file types.

A later version can add keys. A file that uses them has a higher `version`, and an older QNotch says that it needs a newer one.

### Pictures

`pictures` gives each picture a name: 1 to 24 characters, small ASCII letters, digits and hyphens, starting with a letter. The value is the PNG file in standard base64 with padding and nothing else in it, no line breaks or spaces.

- PNG only. Each side is 1 to 2048 pixels. All pictures of one theme together have at most 4,194,304 pixels (16 MB when decoded).
- They are read as sRGB with straight alpha. A color profile or gamma in the file is ignored. An animated PNG shows its still picture. A second header chunk makes the picture invalid.
- The places below say how large a picture is drawn. It may have any number of pixels: twice the drawn size looks sharp at 200%, and QNotch scales it down smoothly for other displays. There is one picture for all displays.

### Readable

These rules are for dark themes. A light theme reverses them ([The whole theme](#the-whole-theme)).

- `text`, `textSecondary` and `textTertiary` each reach 4.5:1 ([WCAG](https://www.w3.org/TR/WCAG22/#contrast-minimum) contrast) and are lighter than what is behind them, on each of these: `top` and `bottom` after blending over a white window at the file's `opacity`, `card`, and a card under the pointer (`mix(card, #FFFFFF, 0.04)`).
- `accent` keeps its rule from the theme file and also reaches 4.5:1 on all four.
- Danger, success and warning stay the app's colors. On a brighter card QNotch mixes each toward `#FFFFFF` in steps of 0.05 until it reaches 4.5:1 on all four.
- Text also stands on [frames](#frames). Their middle is checked pixel by pixel. The edges may be as bright as you like, because no text is there.

## States

QNotch knows these states. The first one in this order that is true is the state now, for [the line](#the-pill) and for every [part](#parts). Both apps use the same names, order and limits.

| Order | State | True while | Icon and text in the line |
| --- | --- | --- | --- |
| 1 | `agent-waiting` | An agent needs you | Agents, "api needs you" |
| 2 | `timer-ended` | The timer ended and was not reset or started again | Timer, "Time is up" |
| 3 | `battery-low` | 20% or less and not charging | Battery, "18%" |
| 4 | `timer` | A timer runs or is paused | Timer, "18m" |
| 5 | `cpu-high` | From 85% processor use in two readings in a row until it is under 70% | Processor, "CPU 92%" |
| 6 | `agent-working` | An agent works | Agents, "2 working" |
| 7 | `playing` | A song or video plays | Music note, its title |
| 8 | `paused` | It is paused | Pause, its title |
| 9 | `rest` | Nothing above | Calendar, the date as in the panel's header |

- The texts are the ones the modules already show, translated as they are there. The theme never brings text.
- A state whose module is off, or whose segment the user hid, is never true.
- States come from what the modules already know. A theme never makes QNotch read anything more often.

## The pill

`pill` says what the collapsed `{surface}` shows and where it keeps room for parts. Without it, the pill is as always.

| Key | Needed | Rule |
| --- | --- | --- |
| `content` | No | `segments` (as always) or `line`. Default `segments`. Version 4 adds `agents` and `keys` ([Pill content](#pill-content)) |
| `start`, `end` | No | 0 to 120. Room left free at the left and at the right end, besides the usual margin. Default 0 |

`line` shows one thing at a time in place of the segments: the clock, then the icon and the text of the [state](#states) now. The text is at most 150 wide and then cut with an ellipsis. The icon is in the accent; for `agent-waiting` the icon and the text are in the warning color. The clock comes from System, so there is none while that or its segment is off. The icons for the microphone, the camera and a waiting update stay behind it, because they must not go unseen. Weather, processor, memory and unread messages are in the panel only. The strip under the pill leaves out the song, which the line shows already.

The pill keeps its height, its corners, its way of growing and everything a click, a hover or a drag does. A [peek](battery-peeks.md) has the same room at the ends.

## Parts

A part is one picture on the `{surface}`. Which picture depends on the state. It lies in the room that [the pill](#the-pill) keeps free and may hang out of it a little.

| Key | Needed | Rule |
| --- | --- | --- |
| `from` | Yes | `start` or `end`: the end of the pill that `x` counts from |
| `x` | Yes | From that end to the part's left side. From `end` it is negative inside the pill |
| `y` | Yes | From the top edge of the display to the part's top. 0 or more |
| `width`, `height` | Yes | 1 to 160. The picture fills this box; nothing is cut or kept in proportion |
| `pictures` | Yes | State to picture name, at least one. A state that is not listed shows `rest`; without `rest` it shows nothing |
| `moves` | No | [Moves](#moves) |
| `panel` | No | Its place in the open panel ([In the panel](#in-the-panel)) |
| `pointer` | No | Pictures for where the pointer is in the open panel ([Pointer](#pointer)) |
| `follow` | No | Pictures for following a slider or a card in the open panel ([Following](#following)). Only with `panel` |
| `hours`, `media`, `pill` | No | Version 4 only: [Extended parts](#extended-parts) |

- **It never covers the pill's content.** From `start`, `x + width` is at most `start + 16`; from `end`, `x` is at least `-(end + 18)`. 16 and 18 are the pill's own margins.
- **It hangs out at most 24**: past the end it belongs to and below the pill (`y + height` is at most 62). Nothing can be above, because the display ends there.
- A part that hangs out still belongs to the pill: over it, a hover and a click do what they do on the pill. Its transparent pixels let everything through.
- Parts are drawn over the pill's background in the order of the list, and under the strip below the pill.
- It is decoration. It is not in the accessibility tree; what it says is in the line or the segments, as text.

### In the panel

While the panel opens, a part with a `panel` moves from its place on the pill to its place in the panel with the panel's own movement, and back when it closes. A part without one fades with the pill's content.

In the panel a part stands on the top edge of a Home card. `x` counts from the panel's side (`from` says which) to the part's left side, and `y` from the card's top edge to the part's top: `y` is 0 or less, and the part reaches at most 24 below the edge. `x` stays within the panel. `inside`, 0 to 48 and optional, lets it stand [inside a card](#inside-a-card) when the edge has no room.

It shows only while Home is the tab, at its top and not in edit mode (a part that follows a card also shows in edit mode, [Following](#following)). `x` is a wish, because the tabs, the buttons and the cards are the user's. The part stands there if it fits, and otherwise at the nearest place to the left or right where it does (to the left when both are as near). It fits where all of this is true, and if no place does, it is hidden:

- it is within the panel's width;
- a card of the first row is under the middle of the part;
- it covers no tab, no button or text of the header, not the card's title and none of the card's controls (buttons, sliders, the song's position, text boxes and drop-downs). Only the visible pixels of its pictures count, so a thin piece may hang next to a title. All its pictures count together, so the part never steps aside for a state;
- it does not reach above the panel's top edge.

#### Inside a card

A part with `inside` that finds no place on the edge stands inside a card of the first row instead, its top `inside` below the card's top edge. It looks for that place the same way, from `x` to the nearest place to the left or right, and it fits inside where all of this is true:

- all that shows of it is within one card, at least 8 from the card's sides and bottom;
- it covers nothing the card shows: its title, text, pictures, controls and whatever else is drawn in it, but not the card's own background and frame. Only the visible pixels of its pictures count, all of them together.

Once it stands inside a card it keeps that place while it fits, also the next times the panel opens. It moves at once when something the card shows would be covered, and goes back to the edge when a place there fits when the panel opens. With no place inside either, it is hidden.

In the panel a part takes the pointer only when it has a use for it: `over` or `pressed` in [`pointer`](#pointer), or a [pointer event](#events) in `moves`. Then it takes it on the visible pixels of its pictures (all of them together, as above), and a click there does nothing else. It never takes the pointer while it [follows](#following) or in edit mode. A part with no use for it lets the pointer through, as before.

### Pointer

`pointer` is an object with 1 or more of these keys, each a picture name. Its pictures show only while the panel is open and the part stands in it.

| Key | Shows while the pointer is |
| --- | --- |
| `pressed` | On the part, with the left button held down since it was pressed there |
| `over` | On the part |
| `left`, `right`, `above`, `below`, `above-left`, `above-right`, `below-left`, `below-right` | On the panel but not on the part, in that direction from the part's middle |

- Of the directions it lists, the part shows the one nearest to the pointer's direction by angle. On a tie it takes the one closer to horizontal, and then the one higher in this table. So with only `left` and `right` it shows the side the pointer is on, and with all eight each covers 45°.
- "On the part" means on the visible pixels where it [takes the pointer](#in-the-panel). A part with only directions never takes the pointer, so for it the pointer is never on it.
- When the pointer leaves the panel, the part shows its picture as if `pointer` were not there.

### Following

`follow` is an object with one or both of these keys, each a picture name. A part with `follow` needs `panel`.

| Key | While you | The part |
| --- | --- | --- |
| `slider` | Move a slider or the song's position on Home, with the pointer, the keyboard or the wheel | Stands on it with its middle over the grip, `panel.y` from the middle of the track to its top. It goes there in 150, stays over the grip while it moves and goes back to its place in 250, 800 after the last change. Without a place of its own it appears there and is gone again 800 after the last change |
| `card` | Drag a card in edit mode | Jumps onto that card, its middle over the card's middle and `panel.y` from its top edge, and is moved, lifted and tilted with it |

- While it follows, the part shows the picture of that key, unless a [sequence](#moves) plays. It may cover anything in the panel then, stays within the panel's width and never takes the pointer.
- **Slider**: only while Home shows and the grip is in view, also when the part has no place of its own there (Home is scrolled, or no place fits). A change counts while the pointer is on the slider or the slider has the keyboard, and when the wheel turns anywhere on a card that moves its slider for it, as Volume does. Other changes, such as the song's position moving while it plays, are not followed.
- **Card**: in edit mode a part with `card` does not hide. If it showed, it stays on the card it stood on and is moved, lifted and tilted with it. When you drag another card it jumps onto that one; after the drop it stays there. When edit mode ends it goes back to its place in 250, or is gone without one. It hides while the top edge of its card is not in view.
- With reduced motion nothing is followed (and there is no edit mode).

### Moves

`moves` lists short picture sequences: an object whose keys are [states](#states), played when that state begins, and [events](#events), played when that happens. When the state `playing` begins with another song than before, `song` is played if it is listed, and otherwise `playing`.

The value is a list of 1 to 16 steps, each `[picture, time]`, with a time of 30 to 1000 and at most 3000 together. After the last step the part shows [what it would without the sequence](#which-picture). A new state, and a sequence that starts, end the one that plays at once. `pointer-move` starts only while none plays.

That is all that ever moves, besides [following](#following) and what [version 4](#version-4) adds. Nothing loops, and nothing moves while nothing happens. With reduced motion there are no sequences: a state's picture and the pointer's pictures still change, and events show nothing.

### Events

| Event | When | Comes from |
| --- | --- | --- |
| `song` | Another song starts while the state is `playing` | Media |
| `panel-opened`, `panel-closed` | The panel begins to open, to close | |
| `edit-started`, `edit-ended` | Edit mode of Home turns on, off | |
| `pointer-in`, `pointer-out` | The pointer comes onto the part, leaves it | |
| `pointer-move` | The pointer moves on the part | |
| `click` | A click on the part: a press and a release on it | |
| `click-2` to `click-5` | The 2nd to the 5th click in a row, each within 500 of the one before. Later clicks in the row are `click-5` too | |
| `charger-in`, `charger-out` | The computer is plugged in, unplugged, when the [battery peeks](battery-peeks.md#when-peeks-fire) would show it (also while those peeks are off). Not without a battery | System |
| `agent-done` | An agent finishes its turn, when Agents would show its "Done" peek (also while that peek is off) | Agents |
| `muted`, `unmuted` | The default output device is muted, unmuted, by QNotch or anything else | Volume |
| `headphones-in`, `headphones-out` | Headphones connect, disconnect, as [Headphones](headphones.md) sees them. Not those connected when QNotch starts | Headphones |

- An event whose module is off never comes. Its segment being hidden does not matter.
- The pointer events and the clicks come only where the part [takes the pointer](#in-the-panel). On the pill a hover and a click do what they do on the pill.
- A click in a row without a sequence of its own plays the one of the most clicks below it that is listed, down to `click`.
- Events come from what QNotch already notices. A theme never makes QNotch read anything more often.

### Which picture

A part shows the first of these that it has:

1. the step of the sequence that plays;
2. while it [follows](#following), the picture for that;
3. while the panel is open, the [`pointer`](#pointer) picture for where the pointer is;
4. the picture of the state now, or `rest` (with [`hours`](#extended-parts), the picture of the hour in place of `rest`).

## Frames

A frame is a picture for something the app draws, in place of its fill and outline. The app still sizes it, lays it out and keeps its behavior.

| Frame | What it is | Text stands this far from an edge | And this far from a corner |
| --- | --- | --- | --- |
| `card` | Home cards and the cards of the AI tab. Cards whose text scrolls up to their edge, as in the Calculator and the Terminal, stay plain | 12 | 24 |
| `control` | Buttons, icon buttons and icon toggles, also at rest | 4 | 18 |
| `accent` | What is filled with the accent: main buttons, the play button, the selected tab, the chosen item of a row of choices, a switched-on icon toggle and the number badge of a card | 4 | 18 |
| `field` | Text boxes and closed drop-downs | 6 | 14 |
| `tabs` | The strip behind the tabs | 4 | 18 |
| `track` | The whole length of a slider, a progress bar and the song's position | No text | |
| `fill` | The part of it that is done | No text | |
| `thumb` | The grip of a slider | No text | |

Each frame is an object:

| Key | Needed | Rule |
| --- | --- | --- |
| `picture` | Yes | A picture name |
| `scale` | No | 1 to 4. How many pixels of the picture are 1 unit. Default 2 |
| `slice` | No | `[left, top, right, bottom]`, each 0 to 64: the edges that keep their size. Default `[0, 0, 0, 0]`. At least 1 pixel is left between them, across and down |
| `across`, `down` | No | `stretch` or `repeat`: what happens to the rest from left to right and from top to bottom. Default `stretch` |

- The picture is cut into nine pieces at the slices. The corners keep their size. The top and bottom edges and the middle fill the width, the sides and the middle the height. `repeat` puts whole copies side by side and stretches them a little so that they fit exactly: as many as `max(1, round(length / own length))`.
- Where the element is smaller than its slices together, across or down, all four shrink by the same factor, so a corner keeps its shape. So one round picture with slices of 28 is a circle on every button up to 56 and a pill on a wide one.
- The picture has exactly the element's size. Draw a shadow inside it.
- `thumb` is drawn at its own size, at most 24 wide and high, centered on the app's grip and not in place of its size. It has no `slice`, `across` or `down`.
- Under the pointer the picture is mixed toward `#FFFFFF` by 0.08, a card by 0.04. While pressed it is mixed toward `#000000` by 0.10. Transparency stays.
- Text and icons on an `accent` frame are `#0B0B0D`, as on the accent.
- The words and icons on a `control` or `accent` frame are centred vertically on its face: the middle of the capitals, and of the icon's square, is halfway between the upper and the lower slice ([Alignment](ui-conventions.md#alignment)). With equal slices that is the middle of the picture. With slices of 6 and 9 it is 1.5 above it, on the top of a raised key. Where the slices shrink to fit, so does this distance.
- A row is as tall as the framed buttons in it, so none of them is cut or stands off the middle of the row.
- Preset chips in a row that is too short for them all get narrower together and stay equally wide. Every number shows in full.
- An icon button without a fill hangs over the edge of a card's content, so that its icon ends where the text there does (mute, the weather link, GitHub's refresh, the timer's reset). With a `control` frame it does not hang: the frame ends at that edge.
- The usage bars on the AI tab and the AI usage card are progress bars too. From 75% used the done part is in the warning color and from 90% in the danger color. It keeps that color, with round ends, over the `track` frame, and does not use the `fill` frame there.
- In a version 4 entry, a card's content (title and body) stands at least the `card` frame's left and right slices from the card's sides when that is more than the usual inset. The space above and below it stays.
- No line shows between the pieces, also on cards and tabs that wobble in edit mode.
- A text box that has the keyboard and a card that is being moved get a 1-wide outline in the accent over their frame.
- A frame that is missing is drawn as always, in the file's colors. Menus, pop-ups and tooltips have no frames of their own.

The two distances are the least for text and icons. The one from a corner is counted to the side and down added up, so a round button with a radius of 28 fits, which is the largest play button.

**Readable.** Every pixel where text can stand is checked: all of them but those in a slice that are closer to its edge than the distance in the table, and those in a corner piece (in two slices) that are closer to the corner than the other distance. For `card`, `control`, `field` and `tabs`, each is blended over what can be behind it and still gives 4.5:1 for `text`, `textSecondary` and `textTertiary`, also with the pointer over it and, for `control` and `tabs`, while pressed. For `accent` the same holds for `#0B0B0D`, also while pressed. Behind a card is `top` or `bottom`; behind the others also `card`.

## Version 4

Everything here is optional, and a version 3 entry with any of it is invalid. The strings, the order of the states, the actions, what the user hid and the accessible names stay as they are, and no key makes QNotch read anything more often.

### The whole theme

| Key | Rule |
| --- | --- |
| `appearance` | `light`. Without it the theme is dark |
| `typeface` | `rounded`: ordinary text in the system's rounded or friendly face (macOS: the rounded system font; Windows: Calibri, then Segoe UI). Symbols and fixed-width text keep theirs. The file never brings a font |
| `level` | An object with exactly `fill` and `edge`, both `#RRGGBB`: [Level](#level) |

With `appearance` or `level`, `opacity` has to be 100. They do not go together.

A light theme reverses [Readable](#readable): the three text colors and the accent are darker than what is behind them and reach 4.5:1 on all of it, the border may be any color, and white on the accent reaches 4.5:1. Text and icons on the accent and on an `accent` frame are white, and the frames are checked with that ink. Danger, success and warning are mixed toward `#000000`.

### Level

A pool stands in the `{surface}`, from its lower edge up, behind the content and inside its shape. It is filled with `fill`, and `edge` draws its surface. Both colors count as surfaces in [Readable](#readable).

- Its height is the battery's charge. A machine without a battery shows the used memory, a whole percent rounded down as in System. 0 is empty and 100% is full.
- Only a reading the user shows on the pill counts. Without one there is no pool, and memory never stands in for a battery that is hidden.
- When the reading changes, the pool moves there from where it is now. Dragging the `{surface}`, opening it and closing it send a wave over the pool that settles again. The pool keeps its volume meanwhile, and near empty or full the wave gets smaller instead of being cut.
- While the surface shows, one slow wave travels over it every 5.6 s, 1.2 high on the pill and 3.5 in the open panel.
- A theme without a `card` frame draws its cards at 60% over the pool. They are solid with increased contrast or reduced transparency.

One to four bubbles rise through it, one for each quarter of processor use: 1 below 25%, 2 from 25%, 3 from 50%, 4 from 75%. It is 1 while the processor reading is hidden, and at most 2 on the pill. Each has its own period, starts below the bottom edge, rises once, fades under the surface and rests until its next period.

| Bubble | 0 | 1 | 2 | 3 |
| --- | --- | --- | --- | --- |
| Period in seconds | 15 | 19 | 17 | 21 |
| Radius in the panel | 4 | 3 | 3.6 | 2.6 |
| Radius on the pill | 2.4 | 1.8 | | |
| Height when still, of the pool's depth | 25% | 55% | 40% | 70% |

- Period `n` of bubble `i` is `floor(t / period + 0.37 × i)`.
- It rises at 6 a second on the pill and 16 in the panel, faster only when it has to so that at least 3 s of its period are left at the surface.
- Its column is number `(n + 2 × i) mod 5` of 0.16, 0.64, 0.32, 0.80 and 0.48 of the width, plus `0.04 × i`. So no bubble follows another up the same column.

The pool is still, with its bubbles at the heights in the table, with reduced motion and with the system's energy saver (Windows) or Low Power Mode (macOS). Nothing runs while the surface is hidden, the session is locked or the display sleeps. Increased contrast removes the pool. [Cost](#cost) has the limits.

### Pill content

`agents` follows the rules of `line`, with compact cells in place of its icon and text:

- While Agents lists any session, the first three stand in a cell each, with their name (cut with an ellipsis). The order is the board's: waiting, working, done, ready. A waiting one is on the accent, a done one has a check mark. They replace the state, and the clock stays.
- With no session, the clock and the state stand in the cells.
- The cells use the `control` frame, and the waiting one the `accent` frame, where the theme has them.

`keys` shows the usual segments with everything they show and do, each on a `control` frame of its own. The Agents segment is on the `accent` frame while an agent waits. Where the pill has too little room, the frames give way before the content does.

What stands in a cell or on a key is centred on the face of its [frame](#frames), like a button's label. A picture with a lower bevel says so with a larger lower slice.

### Extended parts

| Key | Rule |
| --- | --- |
| `hours` | A list of exactly 24 picture names, for the local hours 0 to 23. The part shows the one of this hour in place of `rest`. A sequence, the pointer and the picture of any other listed state still come first |
| `media` | [A record player](#media-parts). Needs `rest` in `pictures`. Not with `hours`, `panel` or `pointer` |
| `pill` | `true` or `false`. With `false` the part is only in the open panel, so it needs `panel`. Default `true` |

A part with `"pill": false` never shows on the pill, a satellite or the game bar and adds nothing to the pill's hover area. The rule that [it never covers the pill's content](#parts) is not checked for it; every other limit is. It does not travel with the panel: it stays invisible until the panel is 70% open and is fully there when the panel is, and the reverse on the way back.

#### Media parts

`media` is an object with exactly these keys. Its lengths count from the part's top left corner.

| Key | Rule |
| --- | --- |
| `arm` | A picture name. It fills the part like the others and is turned about `pivot` |
| `cover` | `[center x, center y, radius]`. The radius is 1 or more, and the circle lies within the part |
| `pivot` | `[x, y]`, within the part |
| `angles` | `[parked, start, end]`, each -180 to 180 degrees, clockwise |

- The part draws its own picture, then the song's cover filling the circle, then the arm. Without a cover its own picture shows there.
- The arm is parked while nothing plays and while the timer has ended. Otherwise it stands between `start` and `end` by how much of the song has played, and at `start` when the length is unknown. A pause keeps the song's position.
- It turns to a new angle in 240 from where it is, and at once with reduced motion. Nothing else turns.
- The same composition stands in place of the cover in Now playing, in its proportions. What a click there does stays.

## Everywhere else

- **Thin line, game bar or wings, drop screen**: no parts. The colors stay.
- **[All displays](all-displays.md)**: each pill has the same parts in the same state and plays the same sequences. The pointer's pictures and following are only in the panel.
- **Reduced motion**: no sequences and no following. A part changes its place with the panel at once.
- **Increased contrast** (macOS: Increase contrast; Windows: a contrast theme on): no frames, opacity 100, the outline of the `{surface}` in the strong border. Parts stay.
- **Reduced transparency**: as for every style.
- **Settings tile**: the [preview](themes.md#tiles) in the file's colors, with the `rest` picture of the first part (or its first picture) standing on the card's top edge, at the trailing side, scaled to fit 30 × 16, its lower end 2 below that edge. Its name and everything else are as for any collection theme.
- **Export** is hidden while a picture theme is selected. A theme file cannot hold it.
- **[Hide from screen sharing](screen-capture.md)** covers the parts with the pill.

## Reading and storing

[Reading a collection](themes.md#reading-a-collection) says which error comes when. On import everything on this page is checked, every picture is decoded, and nothing is installed unless all of it passes. Pixel data that is incomplete or damaged, so that it does not unpack with its checksum to exactly the size the header says, makes a file invalid even where the system's decoder would still draw something.

The installed copy is the picked file, byte for byte. At launch a collection is read only when one of its themes is selected, and otherwise when Settings shows the tiles. It is checked again except for the pixels; those are decoded and checked when the theme is shown. If that fails, Default shows and nothing is deleted.

Only the pictures of the theme that shows are kept decoded.

## Cost

- Idle stays within the [hard limits](../ARCHITECTURE.md#performance-rules-hard) and the advertised figures ([Measure](diagnostics.md#measure)): no polling and no drawing while nothing changes. A sequence has one timer that ends with it. Following has one movement and one timer that end with it. Where there is no clock, one timer a day changes the date of `rest`.
- The pointer is read only from the panel's own pointer messages while the panel is open and the theme has `pointer` or pointer events. A part is drawn again only when its picture or the shape of the `{surface}` changes, a frame only when its size or state does.
- A part that stands inside a card looks at what that card shows after each layout of the panel, only while the panel is open.
- Events use what the modules already watch. One difference: Volume listens for the device's own change messages, no polling, from when such a theme shows, rather than from the first time the panel opens.
- [Extended parts](#extended-parts) stay within the same limits. `hours` has one timer to the next hour. The arm of a media part wakes at most once for each degree it turns, and each turn ends after 240.
- A [level](#level) keeps moving slowly while its surface shows: at most 12 frames a second on the resting pill, and at most 30 in the panel and while a new reading or a wave settles. With reduced motion, the energy saver (Windows) or Low Power Mode (macOS) it is still and nothing runs. Hiding the surface or changing the style stops it. This movement is a cost the user chooses with the style, like [Liquid Glass](themes.md#liquid-glass-windows); every other style keeps the idle limits.

## Making one

`scripts/theme-pack.mjs` turns folders into a collection. A folder has a `theme.json`, which is the theme with file names in `pictures` (`"block": "block.png"`), and the PNG files:

```
node scripts/theme-pack.mjs --name "Examples" --out Examples.qnotchpack path/to/blocks
```

The app never says what is wrong with a collection. On Windows, run the test executable with `--check-theme Examples.qnotchpack` to print the first problem and its location, such as `themes[0].parts[0].x`. On macOS, run `QNOTCH_CHECK_THEME=/path/to/Examples.qnotchpack swift test --filter PictureThemeTests/testCheckAFile` from the Mac package directory.

## Platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Display with a camera housing | None | The clock and state sit on black wings beside the camera. Room for parts widens both wings symmetrically. Parts count from the outer ends. Without a physical camera the content can use the whole width | Look |
| Open panel width | 720 | 700. Parts count from the specified edge and may step aside for content sooner | Look |
| Thin line | No parts | No thin line | Capability |
| Frames | All listed slots | Some native fields, menus, toggles, badges and focus outlines keep their system appearance | Known gap |
| [Alignment](ui-conventions.md#alignment) on a frame, on one line and at the side of a column | As written | Not checked against these rules yet | Known gap |
| Status colors on dark themes | Contrast adjusted for the surface | Outside the state line some modules keep system colors | Known gap |
| Satellites | No parts on the game bar | Parts can remain on game wings. Hanging parts on satellites do not open the panel | Known gap |
| [Pointer](#pointer), [Following](#following) and [Events](#events) other than `song` | As described | Validated on import. Parts respond to states and song changes, with no pointer actions, following or other event moves | Known gap |
| [Level](#level) readings | One setting for the pill's battery, memory and processor | A setting for each | Capability |
| Width of the state's text | At most 150 | At most 150, or 100 with `agents`, and less where the wing or the floating pill has less room | Look |
| Placement [inside a card](#inside-a-card) | Checked after panel layout | Checked on the main run loop while the panel is open and the part stands inside the card | Capability |

## Checks

The same collection may mix versions. Both readers must preserve the order, selection and original file bytes, reject extensions in version 3, and refuse the entire collection for a bad reference, invalid geometry or unreadable colors in any entry. Version 4 uses the same controls, strings, visibility and export rules as version 3. No entry starts a capture or loads external resources.

Shared files: `tests/fixtures/themes/pictures/cases.json` lists version 2 collections the same way as the [other lists](themes.md#checks). `valid` gives each theme's name, version and how many pictures, parts and frames it has. `invalid` gives the `error` and, for authors' tools, the `at` of the first problem. A platform reads this list once it implements this page. `pictures/blocks/` is the theme from [The file](#the-file) as a folder, with plain shapes drawn for the checks; no picture theme ships with QNotch.

| Check | What it proves |
| --- | --- |
| Fixtures | Every case with its result. Every file in the folders is listed |
| Import | A picture collection installs byte for byte, selects `pack-1` and shows. A damaged picture, an unreadable frame and every other invalid file change nothing |
| Load | Nothing is read at launch while another style is selected. A damaged picture in the installed copy starts as Default |
| Readable | Text, status colors and accent on the fixture's surfaces; a frame with one bright pixel where text stands is refused, and with one at its edge it is not |
| States | The order with several true at once, the limits for battery and processor, a module that is off and a hidden segment |
| Line | Clock, icon and text per state, the cut text, what stays and what goes, and the segments back with another style |
| Parts | The picture per state, the fallback to `rest`, the place on the pill, while opening and on the card, stepping aside for tabs, buttons and a title, a card's body (with its controls) beginning below what a part reaches, standing inside a card when the edge has no room, keeping that place and moving when something there would be covered, each reason to hide, moves and their end, reduced motion, the thin line, the game bar, the drop screen and a satellite |
| Pointer | A hover and a click on a hanging part open the panel. In the panel a part with a use for the pointer takes it on its visible pixels only, and one without lets it through; `over`, `pressed` and the directions with their ties; the pointer events; clicks in a row and the fallback to fewer clicks |
| Events | Each event plays its sequence; the charger's come through the module's own path in the `battery-peeks` [smoke check](diagnostics.md#smoke-checks), also with the power peek off; a theme wants only its own; reduced motion plays nothing |
| Following | A slider followed while you move it and not while it moves by itself, the way back after 800, a part without a place of its own appearing on the grip and gone after, a card dragged in edit mode and the part staying on it, the way back when edit mode ends, reduced motion |
| Frames | The nine pieces at several sizes and scales, whole repeats, small elements, under the pointer and pressed, no lines on a tilted card, and the plain look back with another style and with increased contrast. Usage bars below 75%, from 75% and from 90% |
| Native controls | At 1× and 2× the complete outline and glyph fit inside the card. Text clears the bevel. A row fits its framed buttons, and a framed icon button ends at the content's edge. Preset chips in a short row are equally wide, with no number cut. The framed tab strip is drawn apart from the framed edit button ([Room in the header](panel-tabs.md#room-in-the-header)). The cards of the AI tab wear the `card` frame, clear its sides and let a level through as Home cards do, and a short one keeps its own height beside a taller one. Framed segments keep their live content, native actions and order within the available width |
| Alignment | The drawn glyphs, at 1×, 1.5× and 2×: every icon and the words on icon buttons, toggles, buttons, the media buttons and preset chips are within half a pixel of the middle of the face, with equal slices and with a taller lower one. The words in the pill, the timer and the GitHub card stand on one line, with frames and without. A hanging button's icon, and its frame, end at the content's edge |
| Changing readings | Initial, intermediate, interrupted and final positions, unchanged readings, movement and release, reduced motion and cleanup when hidden |
| Idle | No timer, movement or frame hook is left after a sequence, after following, or after the panel opened and closed |
