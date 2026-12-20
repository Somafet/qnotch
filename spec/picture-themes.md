# Picture themes

A picture theme is a [style](themes.md) that brings pictures as well as colors: something that sits on the `{surface}` and changes with what happens, and pictures for cards, buttons and bars in place of flat fills. It is data only. The file holds colors, numbers and PNG pictures, and QNotch decides everything else: what the states are, when something changes, how it moves and where it never goes. A file cannot run anything, reach anything or make text unreadable.

A picture theme is a version 3 theme. It comes only inside a version 2 [theme collection](themes.md#theme-collection), because a theme file is too small for pictures. Everything in [Themes](themes.md) applies unless this page says otherwise.

Windows implements this page. macOS does not yet ([Platform differences](#platform-differences)).

## The file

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
          "moves": { "song": [["block-up", 120], ["block", 60], ["block-up", 120]] },
          "panel": { "x": -180, "y": -34 }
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
| `version` | Yes | 3 |
| `name`, `accent`, `border`, `opacity` | Yes | As in a [theme file](themes.md#theme-file) |
| `top`, `bottom`, `card` | Yes | Colors, dark enough for the file's own text ([Readable](#readable)), in place of the limits in [Color bounds](themes.md#color-bounds) |
| `text`, `textSecondary`, `textTertiary` | Yes | The three text colors, in place of the app's ([Readable](#readable)) |
| `pictures` | No | An object with 1 to 32 [pictures](#pictures) |
| `pill` | No | [The pill](#the-pill) |
| `parts` | No | A list of 1 to 4 [parts](#parts) |
| `frames` | No | An object with 1 or more [frames](#frames) |

- A key that is not in a table on this page makes the whole file invalid, at every level. So does a missing needed key.
- Every number is a whole number, as in [Theme file](themes.md#theme-file). Lengths are device-independent units (DIPs on Windows, points on macOS), which are the same size on every display. Times are milliseconds.
- Left and right are screen directions. They are not mirrored for right-to-left languages.
- A name that points to a picture has to be a key in `pictures`.
- There are no links, paths, fonts, scripts, sounds or other file types in it.

A later version can add keys. A file that uses them has a higher `version`, and an older QNotch says that it needs a newer one.

### Pictures

`pictures` gives each picture a name: 1 to 24 characters, small ASCII letters, digits and hyphens, starting with a letter. The value is the PNG file in standard base64 with padding and nothing else in it, no line breaks or spaces.

- PNG only. Each side is 1 to 2048 pixels. All pictures of one theme together have at most 4,194,304 pixels (16 MB when decoded).
- They are read as sRGB with straight alpha. A color profile or gamma in the file is ignored. An animated PNG shows its still picture.
- The places below say how large a picture is drawn. It may have any number of pixels: twice the drawn size looks sharp at 200%, and QNotch scales it down smoothly for other displays. There is one picture for all displays.

### Readable

A picture theme is dark, with light text.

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
| `content` | No | `segments` (as always) or `line`. Default `segments` |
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

- **It never covers the pill's content.** From `start`, `x + width` is at most `start + 16`; from `end`, `x` is at least `-(end + 18)`. 16 and 18 are the pill's own margins.
- **It hangs out at most 24**: past the end it belongs to and below the pill (`y + height` is at most 62). Nothing can be above, because the display ends there.
- A part that hangs out still belongs to the pill: over it, a hover and a click do what they do on the pill. Its transparent pixels let everything through.
- Parts are drawn over the pill's background in the order of the list, and under the strip below the pill.
- It is decoration. It is not in the accessibility tree; what it says is in the line or the segments, as text.

### In the panel

While the panel opens, a part with a `panel` moves from its place on the pill to its place in the panel with the panel's own movement, and back when it closes. A part without one fades with the pill's content.

In the panel a part stands on the top edge of a Home card. `x` counts from the panel's side (`from` says which) to the part's left side, and `y` from the card's top edge to the part's top: `y` is 0 or less, and the part reaches at most 24 below the edge. `x` stays within the panel.

It shows only while Home is the tab, at its top and not in edit mode. `x` is a wish, because the tabs, the buttons and the cards are the user's. The part stands there if it fits, and otherwise at the nearest place to the left or right where it does (to the left when both are as near). It fits where all of this is true, and if no place does, it is hidden:

- it is within the panel's width;
- a card of the first row is under the middle of the part;
- it covers no tab, no button or text of the header and not the card's title. Only the visible pixels of its pictures count, so a thin piece may hang next to a title. All its pictures count together, so the part never steps aside for a state;
- it does not reach above the panel's top edge.

In the panel a part never takes a click or a hover.

### Moves

`moves` lists short picture sequences: an object with a state as key, played when that state begins, or `song`, played when another song starts while the state is `playing`. When the state `playing` begins with another song than before, `song` is played if it is listed, and otherwise `playing`.

The value is a list of 1 to 8 steps, each `[picture, time]`, with a time of 30 to 300 and at most 300 together. After the last step the state's picture shows. A new state ends a sequence at once.

That is all that ever moves. Nothing loops, and nothing moves while nothing happens. With reduced motion there are no moves; the picture just changes.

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
- No line shows between the pieces, also on cards and tabs that wobble in edit mode.
- A text box that has the keyboard and a card that is being moved get a 1-wide outline in the accent over their frame.
- A frame that is missing is drawn as always, in the file's colors. Menus, pop-ups and tooltips have no frames of their own.

The two distances are the least for text and icons. The one from a corner is counted to the side and down added up, so a round button with a radius of 28 fits, which is the largest play button.

**Readable.** Every pixel where text can stand is checked: all of them but those in a slice that are closer to its edge than the distance in the table, and those in a corner piece (in two slices) that are closer to the corner than the other distance. For `card`, `control`, `field` and `tabs`, each is blended over what can be behind it and still gives 4.5:1 for `text`, `textSecondary` and `textTertiary`, also with the pointer over it and, for `control` and `tabs`, while pressed. For `accent` the same holds for `#0B0B0D`, also while pressed. Behind a card is `top` or `bottom`; behind the others also `card`.

## Everywhere else

- **Thin line, game bar or wings, drop screen**: no parts. The colors stay.
- **[All displays](all-displays.md)**: each pill has the same parts in the same state.
- **Reduced motion**: no moves. A part changes its place with the panel at once.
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

- Idle stays within the [hard limits](../ARCHITECTURE.md#performance-rules-hard) and the advertised figures ([Measure](diagnostics.md#measure)): no polling and no drawing while nothing changes. A move has one timer that ends with it. Where there is no clock, one timer a day changes the date of `rest`.
- A part is drawn again only when its picture or the shape of the `{surface}` changes, a frame only when its size or state does.

## Making one

`scripts/theme-pack.mjs` turns folders into a collection. A folder has a `theme.json`, which is the theme with file names in `pictures` (`"block": "block.png"`), and the PNG files:

```
node scripts/theme-pack.mjs --name "Examples" --out Examples.qnotchpack path/to/blocks
```

The app never says what is wrong with a collection. To find out, run the Windows tests with the file: `--check-theme Examples.qnotchpack` prints the first problem with its place, such as `themes[0].parts[0].x`.

## Platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Picture themes and version 2 collections | Yes | Not yet. A version 2 collection shows the `collection` error and changes nothing | Known gap |
| Display with a camera housing | None | To be settled with the Mac version: the housing covers the top of the pill, where parts sit | Known gap |

## Checks

Shared files: `tests/fixtures/themes/pictures/cases.json` lists version 2 collections the same way as the [other lists](themes.md#checks). `valid` gives each theme's name, version and how many pictures, parts and frames it has. `invalid` gives the `error` and, for authors' tools, the `at` of the first problem. A platform reads this list once it implements this page. `pictures/blocks/` is the theme from [The file](#the-file) as a folder, with plain shapes drawn for the checks; no picture theme ships with QNotch.

| Check | What it proves |
| --- | --- |
| Fixtures | Every case with its result. Every file in the folders is listed |
| Import | A picture collection installs byte for byte, selects `pack-1` and shows. A damaged picture, an unreadable frame and every other invalid file change nothing |
| Load | Nothing is read at launch while another style is selected. A damaged picture in the installed copy starts as Default |
| Readable | Text, status colors and accent on the fixture's surfaces; a frame with one bright pixel where text stands is refused, and with one at its edge it is not |
| States | The order with several true at once, the limits for battery and processor, a module that is off and a hidden segment |
| Line | Clock, icon and text per state, the cut text, what stays and what goes, and the segments back with another style |
| Parts | The picture per state, the fallback to `rest`, the place on the pill, while opening and on the card, stepping aside for tabs, buttons and a title, each reason to hide, moves and their end, reduced motion, the thin line, the game bar, the drop screen and a satellite |
| Pointer | A hover and a click on a hanging part open the panel; a part in the panel takes neither |
| Frames | The nine pieces at several sizes and scales, whole repeats, small elements, under the pointer and pressed, no lines on a tilted card, and the plain look back with another style and with increased contrast |
| Idle | No timer or frame hook is left after a move or after the panel opened and closed |
