# Picture themes

A picture theme is a [style](themes.md) that brings pictures as well as colors, for cards, buttons and bars in place of flat fills. It is data only. The file holds colors, numbers and PNG pictures, and QNotch decides everything else. A file cannot run anything, reach anything or make text unreadable.

A picture theme is a version 3 or 4 entry. It comes only inside a version 2 [theme collection](themes.md#theme-collection), because a theme file is too small for pictures. Everything in [Themes](themes.md) applies unless this page says otherwise.

A picture theme never has a figure of its own on the `{surface}`. That is a [pet](pets.md), which the user chooses apart from the style.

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
      "pictures": { "card": "iVBORw0KGgo…" },
      "pill": { "content": "line" },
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
| `frames` | No | An object with 1 or more [frames](#frames) |
| `appearance`, `typeface`, `level` | No | Version 4 only: [The whole theme](#the-whole-theme) |
| `record` | No | Version 4 only: [Record](#record) |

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

QNotch knows these states. The first one in this order that is true is the state now, for [the line](#the-pill) and for the [pet](pets.md). Both apps use the same names, order and limits.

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

`pill` says what the collapsed `{surface}` shows. Without it, the pill is as always. It is an object with one key, `content`: `segments` (as always, the default) or `line`. Version 4 adds `agents` and `keys` ([Pill content](#pill-content)).

`line` shows one thing at a time in place of the segments: the clock, then the icon and the text of the [state](#states) now. The text is at most 150 wide and then cut with an ellipsis. The icon is in the accent; for `agent-waiting` the icon and the text are in the warning color. The clock comes from System, so there is none while that or its segment is off. The icons for the microphone, the camera and a waiting update stay behind it, because they must not go unseen. Weather, processor, memory and unread messages are in the panel only. The strip under the pill leaves out the song, which the line shows already.

The pill keeps its height, its corners, its way of growing and everything a click, a hover or a drag does. Room for a pet is the [pet's](pets.md#on-the-closed-surface), not the theme's.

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
- Text on a `control` or `accent` frame is centred vertically on the whole face, with the same space above and below its line.
- A row is as tall as the framed buttons in it, so none of them is cut or stands off the middle of the row.
- Preset chips in a row that is too short for them all get narrower together and stay equally wide. Every number shows in full.
- An icon button without a fill hangs over the edge of a card's content, so that its glyph lines up with the text there (mute, the weather link, GitHub's refresh). With a `control` frame it does not hang: the frame ends at that edge.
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

What stands in a cell or on a key sits a little above the middle of its frame, so that it clears a lower bevel.

### Record

`record` puts something that plays the song, such as a record player, in place of the cover in Now playing. It is an object with exactly these keys: `picture`, a picture name; `width` and `height`, 1 to 160, the box the picture fills; and `arm`, `cover`, `pivot` and `angles`, which work as for a [media pet](pets.md#media).

It is scaled to the cover's room in its own proportions. What a click there does stays. The pet does not matter: a theme can have a record with any pet or none.

## Everywhere else

- **Thin line, game bar or wings, drop screen**: the colors stay.
- **Increased contrast** (macOS: Increase contrast; Windows: a contrast theme on): no frames, opacity 100, the outline of the `{surface}` in the strong border.
- **Reduced transparency**: as for every style.
- **Settings tile**: the [preview](themes.md#tiles) in the file's colors. Its name and everything else are as for any collection theme.
- **Export** is hidden while a picture theme is selected. A theme file cannot hold it.

## Reading and storing

[Reading a collection](themes.md#reading-a-collection) says which error comes when. On import everything on this page is checked, every picture is decoded, and nothing is installed unless all of it passes. Pixel data that is incomplete or damaged, so that it does not unpack with its checksum to exactly the size the header says, makes a file invalid even where the system's decoder would still draw something.

The installed copy is the picked file, byte for byte. At launch a collection is read only when one of its themes or [pets](pets.md#storage) is selected, and otherwise when Settings shows the tiles. It is checked again except for the pixels; those are decoded and checked when the theme is shown. If that fails, Default shows and nothing is deleted.

Only the pictures of the theme and the pet that show are kept decoded.

## Cost

- Idle stays within the [hard limits](../ARCHITECTURE.md#performance-rules-hard) and the advertised figures ([Measure](diagnostics.md#measure)): no polling and no drawing while nothing changes. Where there is no clock, one timer a day changes the date of `rest`.
- A frame is drawn again only when its size or state changes.
- The arm of a [record](#record) costs what a [media pet's](pets.md#cost) does.
- A [level](#level) keeps moving slowly while its surface shows: at most 12 frames a second on the resting pill, and at most 30 in the panel and while a new reading or a wave settles. With reduced motion, the energy saver (Windows) or Low Power Mode (macOS) it is still and nothing runs. Hiding the surface or changing the style stops it. This movement is a cost the user chooses with the style, like [Liquid Glass](themes.md#liquid-glass-windows); every other style keeps the idle limits.

## Making one

`scripts/theme-pack.mjs` turns folders into a collection. A folder has a `theme.json`, which is the theme with file names in `pictures` (`"block": "block.png"`), and the PNG files:

```
node scripts/theme-pack.mjs --name "Examples" --out Examples.qnotchpack path/to/blocks
```

A folder with a `pet.json` instead is a [pet](pets.md#the-file), in the same form. With one such folder and no `--name`, the script writes only that pet, which is what a built-in pet's file is: `node scripts/theme-pack.mjs --out pets/notch-cat.json path/to/notch-cat`.

The app never says what is wrong with a collection. On Windows, run the test executable with `--check-theme Examples.qnotchpack` to print the first problem and its location, such as `themes[0].frames.card.slice` or `pets[0].feet`. On macOS, run `QNOTCH_CHECK_THEME=/path/to/Examples.qnotchpack swift test --filter PictureThemeTests/testCheckAFile` from the Mac package directory.

## Platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Display with a camera housing | None | The clock and state sit on black wings beside the camera. Without a physical camera the content can use the whole width | Look |
| Frames | All listed slots | Some native fields, menus, toggles, badges and focus outlines keep their system appearance | Known gap |
| Status colors on dark themes | Contrast adjusted for the surface | Outside the state line some modules keep system colors | Known gap |
| [Level](#level) readings | One setting for the pill's battery, memory and processor | A setting for each | Capability |
| Width of the state's text | At most 150 | At most 150, or 100 with `agents`, and less where the wing or the floating pill has less room | Look |

## Checks

The same collection may mix versions. Both readers must preserve the order, selection and original file bytes, reject extensions in version 3, and refuse the entire collection for a bad reference, invalid geometry or unreadable colors in any entry. Version 4 uses the same controls, strings, visibility and export rules as version 3. No entry starts a capture or loads external resources.

Shared files: `tests/fixtures/themes/pictures/cases.json` lists version 2 collections the same way as the [other lists](themes.md#checks). `valid` gives each theme's name, version and how many pictures and frames it has. `invalid` gives the `error` and, for authors' tools, the `at` of the first problem. A platform reads this list once it implements this page. `pictures/blocks/` is the theme from [The file](#the-file) as a folder and `pictures/block/` the [pet](pets.md#the-file), with plain shapes drawn for the checks; no picture theme ships with QNotch.

| Check | What it proves |
| --- | --- |
| Fixtures | Every case with its result. Every file in the folders is listed |
| Import | A picture collection installs byte for byte, selects `pack-1` and shows. A damaged picture, an unreadable frame and every other invalid file change nothing |
| Load | Nothing is read at launch while another style is selected. A damaged picture in the installed copy starts as Default |
| Readable | Text, status colors and accent on the fixture's surfaces; a frame with one bright pixel where text stands is refused, and with one at its edge it is not |
| States | The order with several true at once, the limits for battery and processor, a module that is off and a hidden segment |
| Line | Clock, icon and text per state, the cut text, what stays and what goes, and the segments back with another style |
| Frames | The nine pieces at several sizes and scales, whole repeats, small elements, under the pointer and pressed, no lines on a tilted card, and the plain look back with another style and with increased contrast. Usage bars below 75%, from 75% and from 90% |
| Native controls | At 1× and 2× the complete outline and glyph fit inside the card. Text clears the bevel. A row fits its framed buttons, and a framed icon button ends at the content's edge. Preset chips in a short row are equally wide, with no number cut. The framed tab strip is drawn apart from the framed edit button ([Room in the header](panel-tabs.md#room-in-the-header)). The cards of the AI tab wear the `card` frame, clear its sides and let a level through as Home cards do, and a short one keeps its own height beside a taller one. Framed segments keep their live content, native actions and order within the available width |
| Changing readings | Initial, intermediate, interrupted and final positions, unchanged readings, movement and release, reduced motion and cleanup when hidden |
| Idle | No timer or movement is left after the record's arm turned |
