# Themes

A style recolors the `{surface}`, its panel and the Home cards as one picture: a background gradient, a card color, a border and an accent. A glass style adds light: a still reflection across the tint and light on its edges ([Glass](#glass)). QNotch has six built-in styles, up to eight from an installed [theme collection](#theme-collection), and one slot for a style the user imports from a file. Default is no style: QNotch looks exactly as it did before this setting existed.

Both apps read the same built-in files ([`themes/`](../themes/midnight.json)), follow the same file rules and pass the same [fixtures](../tests/fixtures/themes/cases.json).

## Settings: Style

Style is the first row of the Appearance page on both platforms. Its tiles sit under the label and use the full width of the row.

| Part | Content | Shown | Identifier |
| --- | --- | --- | --- |
| Label | "Style" | Always | |
| Export | Button "Export…", at the trailing end of the label's line, before Import | Any style except Default is selected | `style-export` |
| Import | Button "Import…", last on the label's line | Always | `style-import` |
| Tiles | One tile per style, in the order below | Always; collection tiles while a collection is installed, Custom only after an import | `style-default` and the others below |
| Error | One line under the tiles ([Errors](#errors)) | After a failed import or export | `style-error` |

Export sits before Import, so Import stays where it is when Export appears. Both are the platform's ordinary Settings buttons, like the ones in the profile picture row. The row has no other buttons, labels, hints, badges or links.

### Tiles

| Order | Saved value | Identifier | Name | Direction |
| --- | --- | --- | --- | --- |
| 1 | `default` | `style-default` | "Default" | The platform's own look |
| 2 | `midnight` | `style-midnight` | "Midnight" | Indigo night with periwinkle |
| 3 | `lagoon` | `style-lagoon` | "Lagoon" | Deep teal with mint, slightly see-through |
| 4 | `ember` | `style-ember` | "Ember" | Espresso down to coal, with apricot |
| 5 | `orchid` | `style-orchid` | "Orchid" | Plum with pink |
| 6 | `graphite` | `style-graphite` | "Graphite" | Neutral graphite with silver and a fine border |
| 7 | `frost` | `style-frost` | "Frost" | Glass: cool silver ice with an icy rim, brighter than the other styles |
| 8 to 15 | `pack-1` to `pack-8` | `style-pack-1` to `style-pack-8` | The collection theme's `name` | The installed collection's themes, in file order |
| Last | `custom` | `style-custom` | The imported file's `name` | Whatever the file says |

Each tile is a preview with the name under it. The preview is 72 × 44 with corner radius 8, and tiles are 8 apart. They wrap to a second line when the page is too narrow; they never scroll sideways. The name is one line and ends in an ellipsis when it does not fit; the full name is then its tooltip.

The preview draws the style's own values, not a stored picture:

- the background gradient at the style's opacity, with the style's border, 1 wide;
- a card inset 8 from the leading, trailing and bottom edges and 18 from the top, radius 5, in the card color with the border color;
- in the card, a bar 22 × 4 in the accent color, and above the card a bar 26 × 4 in the primary text color at 70%.

A glass preview draws the [reflection](#reflection), the rim with its catchlights and the lower bevel at the preview's size, and its card's outline as an inset card, with no blur, glow or pointer light.

Default's preview draws what Default looks like right now: on Windows with the current Theme and Accent color, on macOS with the current accent.

The selected tile has a 2-wide ring in the Settings window's primary text color, 2 outside the preview, **and** a filled check mark badge in the preview's bottom trailing corner, 14 wide, light on dark or dark on light so it reads on any style. Its name is semibold. The check mark carries the state without color.

### Choosing a style

- One click on a tile applies the style. Nothing needs confirming or restarting.
- The tiles are one radio group with one tab stop, named "Style". The arrow keys move the focus between tiles without selecting. Space or Return selects the focused tile. Each tile is a radio button with the style's name and its selected state. The accessibility name of Custom and of each collection tile is "{name}, custom", because an imported name can be the same as a built-in style's.
- The new look appears at once everywhere listed in [What a style colors](#what-a-style-colors), on every display, in the collapsed `{surface}` and in an open panel. Colors swap without an animation.
- The choice is saved at once. Choosing the selected tile again does nothing: no save, no analytics.
- Choosing a style never writes the Theme or Accent color setting. Choosing Default again brings back exactly what those settings say.

### Rows that only Default uses

| Row | Platform | Shown |
| --- | --- | --- |
| Theme (System, Dark, Light) | Windows | Default only |
| Accent color | Both | Default only |

They hide and come back at once and keep their saved values ([Hide, don't disable](ui-conventions.md#shared-patterns)). They follow the Style row. The other Appearance rows do not change.

## What a style colors

Covered, on every display:

- the `{surface}`: the collapsed shape, its segments, peek, glance and thin line, and the [All displays](all-displays.md) satellites;
- the game bar or game wings;
- the panel: header, tabs and every tab's content, with the menus and pop-ups the app draws itself;
- the Home cards and every other card in the panel;
- the [drop screen](drop-screen.md);
- every accent in these: buttons, links, progress, switches, selection and focus.

Not covered; they look the same whatever the style is: the Settings window (except the tiles), the welcome tour, the quit question, alerts, file dialogs, system menus, the tray or menu-bar icon, the phone-share web page and pictures QNotch exports.

A style is always dark. On Windows this holds with the Theme setting on Light too: the covered surfaces use the dark text palette, and the Settings window keeps following Theme.

### How the values are used

| Value | Use |
| --- | --- |
| `top`, `bottom` | The background: a straight vertical gradient, interpolated in sRGB, over the current height of the surface. It follows the surface while it opens and closes |
| `opacity` | The background fill only. Text, icons, cards, borders and accents stay opaque. Game mode's Opacity setting still applies to the whole bar, on top of this |
| `card` | Cards, and the raised surfaces the app draws itself (drop-downs, result cards, notices) |
| `border` | The outline of cards, and the 1-wide outline of the `{surface}` and panel where the platform draws one |
| `accent` | Wherever the accent color is used |

Derived, with the same formula in both apps. `mix(a, b, t)` is `a + (b - a) × t` per sRGB channel, rounded to the nearest integer:

| Derived color | Value |
| --- | --- |
| Card under the pointer | `mix(card, #FFFFFF, 0.04)` |
| Strong border (edit mode, focus, pop-ups) | `mix(border, #FFFFFF, 0.12)` |
| Accent under the pointer | `mix(accent, #FFFFFF, 0.18)` |
| Text and knobs on the accent | `#0B0B0D` |
| Soft accent | `accent` at the platform's existing alpha |

Everything else comes from the app's dark palette, unchanged: primary text `#F4F4F7`, secondary `#A1A1AD`, tertiary `#6F6F7B`, danger, success, warning, and the white control overlays. A style cannot change them, except that glass lightens secondary and tertiary text ([Glass](#glass)).

Where one flat color is needed (a mask or a cut-out ring), use the gradient's color at that position.

A style changes colors only. Sizes, corner radii, spacing, shadows, fonts, sounds and [motion](ui-conventions.md#motion) stay as they are.

When the system asks for less transparency (Windows: Transparency effects off; macOS: Reduce transparency), the background is drawn at 100. There is no blur behind it.

### Glass

A version 2 file has `"material": "glass"`. Glass is dark, readable glass: the [v1 values](#how-the-values-are-used) stay the safe base, a still reflection lights the tint within fixed bounds, and brighter light sits on the edges, where no text is. Everything above applies, with these additions.

| Part | Where | How |
| --- | --- | --- |
| Tint | The `{surface}`, panel, satellites, game bar or wings and drop screen | The background gradient at `opacity`, exactly as version 1. It is always drawn, so text keeps the contrast of [Color bounds](#color-bounds) whatever is behind |
| Backdrop | The `{surface}` and the open panel only | Optional. The platform's native backdrop blur under the tint, radius 20 or more, never lightening or saturating what is behind. Only where it clips exactly to the surface's current shape, also while it opens and closes, and the run stays within the hard limits and the advertised idle figures ([Measure](diagnostics.md#measure)). Otherwise there is none |
| Reflection | The `{surface}` collapsed and open (not the thin line), the panel, the satellites and the tile previews | Over the tint, under all content ([Reflection](#reflection)) |
| Rim | The 1-wide outline of the `{surface}`, the panel, the satellites and the game bar or wings, in place of `border` | A vertical gradient from `rimStart` at the top of the surface's current height to `rimEnd` at its bottom, at alpha `0.35 + 0.65 × sheen / 100`, with two [catchlights](#edges) |
| Lower bevel | Inside the bottom of the same outlines, also collapsed | [Edges](#edges) |
| Glow | Inside the open panel's outline only | 6 wide, from the rim's color at alpha `0.25 × sheen / 100` at the outline to nothing. The collapsed `{surface}` has none, because its content comes close to the edge |
| Pointer light | The open panel's rim only | Each point of the rim mixes toward `#FFFFFF` by `0.5 × sheen / 100 × max(0, 1 - d / 96)`, `d` being its distance to the pointer, after the catchlights. It follows pointer moves, at most once per frame, and is gone at once when the pointer leaves the panel. Nothing else follows the pointer |
| Inset cards | Cards in the panel and on the `{surface}` | The fill is `card`, opaque, with nothing of the glass over it. The 1-wide outline is a vertical gradient from `mix(border, #000000, 0.4)` at the top to `mix(border, rimEnd, 0.2)` at the bottom, so cards read as set into the glass without a bright lower edge |
| Menus, pop-ups and tooltips | Those the app draws itself | The raised fill: `card`, opaque, with a 1-wide outline in the strong border. No tint, reflection, rim, catchlight, bevel or glow, on both platforms, as Windows draws them today |
| Secondary text | Every covered surface | `#BFC1D0` in place of `#A1A1AD` |
| Tertiary text | Every covered surface | `#9B9BAD` in place of `#6F6F7B` |
| Accent | Every covered surface | The glass accent ([Readable light](#readable-light)) in place of `accent`, also in the derived accent colors |

`s` below is `sheen / 100`. Left and right are screen directions; they are not mirrored for right-to-left languages, because the light is not text. `w` and `h` are the surface's current width and height. On a display with a camera housing, `h` and the top are measured from the strip's lower edge.

#### Reflection

Three soft shapes of light, drawn in this order with ordinary source-over over the tint, clipped to the surface's shape. Each fades from its alpha at its center to 0 at its edge along `1 - smoothstep(0, 1, r)`, `r` being the normalized distance (1 at the edge):

| Light | Color | Center and size | Alpha at the center |
| --- | --- | --- | --- |
| Wash | `E(rimStart)` | An ellipse centered at (`0.15 w`, `0`), radii `0.60 w` and `1.10 h` | `0.20 + 0.40 × s` |
| Highlight | `E(rimEnd)` | An ellipse centered at (`0.86 w`, `0.30 h`), radii `0.32 w` and `0.90 h` | `0.14 + 0.30 × s` |
| Satin | `E(rimStart)` | A straight band through (`0.40 w`, `0.50 h`), rising to the right at 60° to the horizontal, `0.12 w` wide; `r` is the distance from its center line over half its width | `0.08 + 0.20 × s` |

On the collapsed `{surface}` and the satellites, Wash and Highlight have 1.25 times these alphas, so the small pill reads lighter. The center stays nearly plain: at (`0.62 w`, `0.60 h`) the three together are below alpha 0.10. The result is a bright upper left, a quiet middle, a second, `rimEnd`-colored pool toward the right and a faint diagonal sheen between them.

#### Readable light

`E(c)` is the bounded end of a light color: `c` scaled toward black, keeping its hue, until it fits the cap 68 for red and green and 106 for blue: `E(c) = c × min(1, 68 / red, 68 / green, 106 / blue)` per channel, rounded, a channel of 0 setting no limit. Source-over only mixes, so with any opacity, any wallpaper and every bound at its limit, each point of the tint under text stays at or below `#44446A` (68, 68, 106) as rendered. No additive, screen, overlay or other blend mode, and no light above content.

On `#44446A`, primary text reaches 8.3:1, `#BFC1D0` secondary text 5.1:1 and `#9B9BAD` tertiary text 3.3:1. The glass accent is `accent` when it reaches 4.5:1 on `#44446A`; otherwise it is `mix(accent, #FFFFFF, t)` with the smallest `t` of 0.05, 0.10, 0.15 … that does. Every accent that passes the file rules needs at most 0.25 (the darkest is a grey near `#A2A19E`), and `#0B0B0D` on the glass accent stays above 7:1. Frost's accent is unchanged. Cards keep the full bounds of [Color bounds](#color-bounds), since nothing of the glass is drawn over them; tertiary text keeps its rule on cards.

#### Edges

These sit within 3 of the outline, where no text or icon is placed, so they may be brighter than the cap.

- **Catchlights.** Two on the rim: one at the outline point nearest the top-left corner of the surface's bounds, one nearest the bottom-right. With `d` the distance to that point and `R = min(32, 0.5 × h)`, `f = (0.40 + 0.60 × s) × max(0, 1 - d / R)²`. At the top left the rim's color mixes toward `#FFFFFF` by `f` and its alpha rises to `a + (1 - a) × f`. At the bottom right the same with `0.6 × f`, toward `mix(rimEnd, #FFFFFF, 0.6)`.
- **Lower bevel.** A 3-wide band just inside the outline along the bottom edge, in `mix(rimEnd, #FFFFFF, 0.35)`, from alpha `0.10 + 0.25 × s` at the outline to 0 at 3 inside. It fades out along the bottom corners and is gone where the outline turns vertical. It is drawn on the collapsed `{surface}` and the satellites too.

Nothing else: no shadow, blur, noise, grain, texture, extra outline or change of size, radius or spacing. The geometry and the absence of shadows stay as they are.

#### Building it

- Build the reflection, catchlights and bevel once per change of style, size or display scale, like the gradient, as gradient layers or one cached picture in the same clip as the tint, between the tint and the content. While the surface opens and closes they follow its size the way the gradient does.
- Windows: radial and linear gradient brushes in relative units, the satin as a rotated linear gradient, inside the tint's clip. macOS: radial and axial `CAGradientLayer`s, or one cached image, in the tint's masked container. Approximate each smoothstep with at least five stops so that there is no visible banding.
- Colors are sRGB and straight alpha, as everywhere in this file.

#### Fallbacks and limits

- **Idle.** Glass adds no timer, animation, polling or per-frame work. Tint, reflection, rim, catchlights, bevel, glow and inset outlines are built once per change of style or size, like the gradient. Only pointer moves over the open panel redraw the pointer light.
- **Reduced motion** (system or QNotch's Reduce motion): no pointer light. The reflection is still, so it stays, with everything else.
- **Reduced transparency**: no backdrop, and the tint at 100, as for every style. Reflection, rim, catchlights, bevel, glow and inset cards stay.
- **Increased contrast** (macOS: Increase contrast; Windows: a contrast theme on): glass draws as its version 1 values at opacity 100, with the outline in the strong border, secondary text `#A1A1AD`, tertiary text `#6F6F7B` and `accent` as it is. No backdrop, reflection, rim gradient, catchlight, bevel, glow or pointer light.
- **No screen capture.** The backdrop is only the platform's own compositor material. QNotch never captures, copies or reads the pixels behind its windows to fake glass. [Hide from screen sharing](screen-capture.md) works as with any style.
- **Camera housing** (macOS): the strip level with the housing stays opaque black with no backdrop, reflection, rim, catchlight, bevel, glow or pointer light, collapsed and open. Below it, the open panel's tint blends from that black as in [Platform differences](#platform-differences), and the rim, the reflection and the top-left catchlight start at the strip's lower edge. The game wings beside the housing stay black.
- **Elsewhere.** The drop screen gets the tint, with the rim where it has an outline, and no backdrop, reflection, glow or pointer light. The game bar or wings get the tint and the rim, with no reflection.

## Theme file

A theme file has the extension `.qnotchtheme`. It is one JSON object. Version 1 has exactly these eight keys:

```json
{
  "version": 1,
  "name": "Lagoon",
  "top": "#0A272B",
  "bottom": "#031215",
  "card": "#0C2A30",
  "border": "#1D5556",
  "accent": "#7FEBC9",
  "opacity": 94
}
```

Version 2 is a glass style. It has the same eight keys, with `version` 2, and exactly four more:

```json
{
  "version": 2,
  "name": "Frost",
  "top": "#262B3C",
  "bottom": "#10141C",
  "card": "#161A24",
  "border": "#5A6074",
  "accent": "#CFE4FF",
  "opacity": 96,
  "material": "glass",
  "rimStart": "#F4F9FF",
  "rimEnd": "#5D6B82",
  "sheen": 60
}
```

| Key | Type | Rule |
| --- | --- | --- |
| `version` | Number | 1 or 2 |
| `name` | Text | 1 to 24 characters: ASCII letters, digits, spaces and hyphens. The first and the last are a letter or a digit |
| `top`, `bottom` | Color | Dark enough for the opacity ([Color bounds](#color-bounds)) |
| `card` | Color | Red and green at most 44, blue at most 72 |
| `border` | Color | Red and green at most 96, blue at most 128 |
| `accent` | Color | `21 × red + 72 × green + 7 × blue` is at least 16100 |
| `opacity` | Number | A whole number from 85 to 100 |
| `material` | Text | Version 2 only. Exactly `glass` |
| `rimStart`, `rimEnd` | Color | Version 2 only. Any color |
| `sheen` | Number | Version 2 only. A whole number from 0 to 100 |

- A color is text: `#` and six hexadecimal digits, either case. No alpha, no short form, no color names.
- A number is a JSON number with a whole value: `94`, `94.0` and `9.4e1` are the same. `true`, `"94"` and `null` are not numbers.
- A key is compared exactly, case included. The order of keys does not matter.
- The file is at most 8192 bytes. It is data only: no paths, links, markup, fonts or code. A key that is not in the table for its version makes the whole file invalid.

The name's character set is narrow on purpose: it is shown as text, read aloud and used in a file name, and none of its characters means anything to a path, markup, an access key or a `{0}` placeholder.

### Color bounds

The bounds keep the app's fixed text readable on any style, so a file cannot make QNotch unreadable. Blue may go higher than red and green because it adds much less brightness.

For `top` and `bottom`, each channel `c` and the file's `opacity` satisfy:

```
c × opacity + 255 × (100 - opacity) ≤ 100 × limit        limit = 52 for red and green, 80 for blue
```

That is the channel after blending over a white window, so the more see-through a style is, the darker it has to be:

| Opacity | Red and green at most | Blue at most |
| --- | --- | --- |
| 100 | 52 | 80 |
| 94 | 39 | 68 |
| 90 | 29 | 60 |
| 85 | 16 | 49 |

With every bound at its limit and white behind the panel, contrast is at least 10:1 for primary text and 4.5:1 for secondary text on the background, on cards and on a card under the pointer. The accent reaches 4.5:1 on all three, and `#0B0B0D` on the accent reaches 7:1. Tertiary text is used for incidental hints; the built-in styles keep it at 3:1 or more on their cards. The border only decorates, so it has no minimum. A blurred backdrop is no brighter than what is behind it, so these bounds hold under it. The glass reflection lifts the tint within its own cap, with lighter secondary and tertiary text and accent to match ([Readable light](#readable-light)).

### Reading a file

Both apps check in this order and report the first problem. Nothing is applied or saved until every check passes.

1. Read at most 8193 bytes. The file cannot be read: `read`. More than 8192 bytes: `too-large`.
2. Skip one UTF-8 byte order mark if there is one. Decode strictly as UTF-8. Invalid UTF-8, a NUL character, text that is not JSON, or JSON that is not an object: `not-a-theme`.
3. `version`. Missing, not a whole number, or less than 1: `not-a-theme`. More than 2: `newer-version`, whatever else the file has.
4. The keys are exactly the ones for that version. Otherwise: `fields`.
5. `name`: `name`.
6. `opacity`: `opacity`. It comes before the colors because they depend on it.
7. `top`, `bottom`, `card`, `border`, `accent`, in this order: `color`, with the key as its value.
8. Version 2: `material`: `material`.
9. Version 2: `rimStart`, `rimEnd`, in this order: `color`, with the key as its value.
10. Version 2: `sheen`: `sheen`.

A value of the wrong type is that key's error. The app never repairs a file: no trimming, clamping or defaults. A version 1 file reads exactly as before and is never glass.

Two things are deliberately **not** part of the contract, because the platforms' JSON parsers differ: a key that appears twice, and syntax some parsers tolerate, such as a trailing comma. Either app may refuse such a file. If it accepts it, the values it read went through every check above. No fixture covers them, and QNotch never writes such a file.

### Writing a file

Export and the saved Custom style use one canonical form, so both apps write the same bytes: the file's version, its keys in the order of the table, two spaces of indentation, `"key": value`, uppercase hexadecimal digits, whole numbers without a fraction, `\n` line ends, a final `\n`, UTF-8 without a byte order mark. A version 1 style is written as version 1, a glass style as version 2. The files in `themes/` are in this form; a Windows checkout may give them `\r\n`.

## Theme collection

A theme collection has the extension `.qnotchpack`. It holds one to eight glass styles that install together as the collection tiles. There is one installed collection at a time.

```json
{
  "version": 1,
  "themes": [
    {
      "version": 2,
      "name": "Ice",
      ...
    }
  ]
}
```

- One JSON object with exactly two keys: `version`, a whole number equal to 1, and `themes`, an array of 1 to 8 entries.
- Each entry is an object that is a valid version 2 theme ([Theme file](#theme-file), steps 3 to 10). A version 1 entry is not allowed.
- No two entries have the same `name`, ignoring ASCII case.
- The file is at most 65536 bytes (64 KiB), UTF-8, data only, with the same encoding rules as a theme file.

### Reading a collection

1. Read at most 65537 bytes. The file cannot be read: `read`. More than 65536 bytes: `too-large`.
2. Every other problem, in any order: `collection`. That covers the encoding and JSON rules of a theme file, the two keys, a `version` other than 1 (later versions included), the number of entries, any entry that fails a theme check, and a repeated name.

The whole file passes or nothing is installed. The error never says which entry or check failed.

### Writing a collection

The installed copy is canonical: `{`, `  "version": 1,`, `  "themes": [`, then each entry in the [theme canonical form](#writing-a-file) without its final line end, every line indented by four more spaces, entries joined by `,` and a line end, then `  ]`, `}` and a final `\n`. UTF-8 without a byte order mark, `\n` line ends.

## Import and export

**Import…** opens the system's open dialog for one `.qnotchtheme` or `.qnotchpack` file, titled "Choose a QNotch theme". A file whose extension is `.qnotchpack`, ignoring ASCII case, is read as a collection; any other file as a theme file.

A theme file that passes every check replaces the Custom style and is selected at once. A collection that passes every check replaces the installed collection, its first theme (`pack-1`) is selected at once, and the Custom style stays. There is no question before an earlier Custom style or collection is replaced.

- Cancel changes nothing.
- A failure shows its error and changes nothing: the selected style, the Custom style and the installed collection stay as they were.
- The order is: check, write the file (`custom.qnotchtheme` or `collection.qnotchpack`, to a temporary file that then replaces the old one), save the selection, apply. When the write fails, the error is `save` and the old file is still there.
- Only a file the user picks in this dialog is imported. There is no file association, drag and drop, link, command or folder watch.

**Export…** opens the system's save dialog with the suggested name `QNotch {name}.qnotchtheme` (for example `QNotch Lagoon.qnotchtheme`) and writes the selected style as an ordinary theme file in the canonical form, version 2 when it is glass. A collection theme exports the same way, on its own: there is no collection export, and no protection or marking in any file. The suggested name starts with "QNotch" so that no theme name becomes a name Windows reserves, such as `CON`. Cancel changes nothing.

An exported built-in or collection style can be imported again, changed or not. It becomes the Custom style and keeps the name in the file. The name in a built-in file is always the English one; the tile of the built-in style itself shows the translated name.

Importing the Custom style's own file again is an import like any other.

## Errors

The error is one line of text in the Settings window, identifier `style-error`, with the platform's error look and not only color. It is announced to assistive tech. It goes away with the next choice of a tile, the next Import or Export, and when the page is left.

| Code | Text |
| --- | --- |
| `read` | "Could not read this file." |
| `too-large` | "This file is too large for a theme." |
| `not-a-theme` | "This is not a QNotch theme." |
| `newer-version` | "This theme needs a newer version of QNotch." |
| `fields` | "This theme has missing or unknown fields." |
| `name` | "This theme's name has characters QNotch cannot use, or is too long." |
| `opacity` | "This theme's opacity must be a whole number from 85 to 100." |
| `color` | "This theme has a color QNotch cannot use ({0})." `{0}` is the key: `top`, `bottom`, `card`, `border`, `accent`, `rimStart` or `rimEnd`. It is not translated |
| `material` | "This theme's material is not one QNotch can use." |
| `sheen` | "This theme's sheen must be a whole number from 0 to 100." |
| `collection` | "QNotch cannot use this theme collection." |
| `save` | "Could not save this theme." |
| `export` | "Could not export this theme." |

A collection can show only `read`, `too-large`, `collection` and `save`. The text never repeats a value, a name or a path from the file.

## Texts

Every text is in `locales/shared/`, in English, Spanish and Italian. Both apps use these identifiers and add none of their own for this feature.

| Identifier | English |
| --- | --- |
| `settings.appearance.style` | Style |
| `settings.appearance.style.default` | Default |
| `settings.appearance.style.midnight` | Midnight |
| `settings.appearance.style.lagoon` | Lagoon |
| `settings.appearance.style.ember` | Ember |
| `settings.appearance.style.orchid` | Orchid |
| `settings.appearance.style.graphite` | Graphite |
| `settings.appearance.style.frost` | Frost |
| `settings.appearance.style.custom` | {0}, custom |
| `settings.appearance.style.import` | Import… |
| `settings.appearance.style.export` | Export… |
| `settings.appearance.style.choose` | Choose a QNotch theme |
| `settings.appearance.style.error.read` | Could not read this file. |
| `settings.appearance.style.error.too-large` | This file is too large for a theme. |
| `settings.appearance.style.error.not-a-theme` | This is not a QNotch theme. |
| `settings.appearance.style.error.newer-version` | This theme needs a newer version of QNotch. |
| `settings.appearance.style.error.fields` | This theme has missing or unknown fields. |
| `settings.appearance.style.error.name` | This theme's name has characters QNotch cannot use, or is too long. |
| `settings.appearance.style.error.opacity` | This theme's opacity must be a whole number from 85 to 100. |
| `settings.appearance.style.error.color` | This theme has a color QNotch cannot use ({0}). |
| `settings.appearance.style.error.material` | This theme's material is not one QNotch can use. |
| `settings.appearance.style.error.sheen` | This theme's sheen must be a whole number from 0 to 100. |
| `settings.appearance.style.error.collection` | QNotch cannot use this theme collection. |
| `settings.appearance.style.error.save` | Could not save this theme. |
| `settings.appearance.style.error.export` | Could not export this theme. |

An error's identifier ends in its code. Code still names each identifier in full, in a table ([Identifiers](localization.md#identifiers)). The Windows dialogs' file type entry is the untranslated `QNotch (*.qnotchtheme;*.qnotchpack)` for Import and `QNotch (*.qnotchtheme)` for Export.

## Storage

- The selection is a local preference: Windows saves `Style` in `general.json`, macOS saves `style` in its general settings. The value is one of the saved values in [Tiles](#tiles), lowercase on both. A missing or unknown value counts as `default`, and the rest of the file loads as before.
- A built-in style is saved by its value only. Its colors come from the app, so a later version can refine them.
- The Custom style is the file `custom.qnotchtheme` in the app's data directory, in the canonical form. The app reads it at launch and checks it like an import. When it is missing or fails, there is no Custom tile, and a saved `custom` shows Default. No error is shown and the file is not deleted.
- The installed collection is the file `collection.qnotchpack` in the app's data directory, in its canonical form, read and checked at launch the same way. When it is missing or fails, there are no collection tiles. A saved `pack-N` shows Default when there is no collection or it has fewer than N themes.
- The Custom style and the collection stay when another style is selected. Importing again is the only way to change either, and there is no Remove in this version.

## Distribution

Only the built-in styles, Frost included, ship with QNotch and live in this repository. Other glass finishes are sold separately as `.qnotchpack` files. Their files, names and colors are never committed here, and no fixture or example uses them. The app shows no locked or preview tiles for them, and no store, price or checkout link. A purchase link needs a contract change with a real address first. An installed collection works offline and checks nothing beyond the file rules.

## Privacy

- Setup codes never carry the selection, the Custom style or the collection. A setup code that has a Theme or an Accent color changes those settings while a style is selected, and they show when Default is selected again.
- Nothing about a theme goes to the network.
- Analytics: `settings`/`change` with target `theme`, once when the selection changes, by a tile or by an import. An import over a selected Custom style, or of a collection while a collection theme is selected, counts as a change. No style, name, color, error or `enabled` value is sent. The dialogs, a cancel, a failure and an export record nothing. The target is already in the [catalog](../tests/fixtures/analytics/catalog-v1.json); macOS adds it to its own list. There is no other event for glass or collections.
- Logs: at most the error code, never a name, a value or a path.

## Platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Rows hidden while a style is selected | Theme and Accent color | Accent color; there is no Theme row | Capability |
| What Default is | The Theme setting (System, Dark, Light) and Accent color | The dark notch with Accent color, which can follow the macOS accent | Capability |
| Display with a camera housing | None | The strip level with the housing stays the housing's black, collapsed and open, and is opaque. Below it, the open panel goes from that black to `top` within 24 points, then follows the gradient to `bottom`. The game wings beside the housing stay black. Cards, borders and accents are the style's | Look |
| Outline of the `{surface}` and panel | Drawn in `border`, or the rim for glass | Drawn in `border`, or the rim for glass, only where the app draws an outline today | Look |
| Glass backdrop | A system backdrop only if it clips to the morphing pill within the limits; otherwise none | A visual effect material, clipped to the notch shape, only if it stays within the limits; otherwise none | Capability |
| Alpha of the soft accent | 22% | 24% | Look |
| Settings window | Follows Theme and Accent color | Follows the macOS appearance and accent | Look |

## Checks

Shared files:

- `themes/midnight.json`, `lagoon.json`, `ember.json`, `orchid.json`, `graphite.json`, `frost.json`: the built-in styles, named after their saved value. Both apps bundle these files and read them with the same code as an import. Neither app repeats a color in source.
- `tests/fixtures/themes/cases.json` lists every theme file fixture. `valid` gives the `theme` each file has to read as, colors in uppercase. `invalid` gives the `error` code and, for `color`, the `field`. The files are in `valid/` and `invalid/` next to it. Read them as bytes: some are not valid text.
- `tests/fixtures/themes/packs/cases.json` lists every collection fixture the same way: `valid` gives the `themes` in order, `invalid` the `error`. The files are in `packs/valid/` and `packs/invalid/`. `packs/valid/one.qnotchpack` is in the canonical form.

Each app's own tests cover:

| Check | What it proves |
| --- | --- |
| Built-ins | All six files read without an error, their `name` is the English name above, Frost is glass, and writing one gives the file's own text (after `\r\n` becomes `\n`) |
| Fixtures | Every case in both `cases.json` files, with the exact values or the exact error and field. Every file in the four folders is listed |
| Round trip | Each valid theme and each valid collection, written and read again, is the same. Writing `packs/valid/one.qnotchpack` gives its own bytes |
| Import | A theme file replaces Custom and selects it. A collection replaces the collection, selects `pack-1` and leaves Custom. Cancel, an invalid file and a failed write leave the selection, the Custom and collection files' bytes and the running look as they were |
| Selection | Each tile applies and saves. Default afterwards gives the same colors as before and Theme and Accent color are unchanged. Choosing the selected tile saves and records nothing |
| Load | An unknown value, a missing or damaged Custom file, a missing or damaged collection and a `pack-N` beyond the collection all start as Default |
| Export | A collection theme exports as a canonical version 2 theme file that imports again as Custom |
| Setup codes | An exported code has no style, and applying a code leaves the selection, the Custom file and the collection alone |
| Analytics | One `settings`/`change` with target `theme` and nothing else |
| Settings page | The identifiers, their order, which rows hide, and the selected state in the outline |
| Diagnostics | With a Custom file and a collection in the data directory, a diagnostics run has no Custom or collection tile and none of their names; on Windows `--style custom` shows Custom, `--style pack-N` shows the collection |
| Surfaces | With a style on, the `{surface}`, an open panel, a Home card and an All displays satellite use its colors; with Frost, the reflection, rim, catchlights, lower bevel, inset cards, glass secondary text and raised menus too, and the glass fallbacks with reduced motion, reduced transparency and increased contrast |
| Readable light | `E` of the built-in and fixture rim colors stays within 68, 68, 106; the glass accent of every valid fixture reaches 4.5:1 on `#44446A`, with `t` at most 0.25; the composed tint at sheen 100, opacity 85 and white behind stays within 68, 68, 106 at sampled points |

`--snapshot`, `--smoke-test` and `--measure` start with Default whatever is saved, so their pictures and numbers stay comparable. They do not read the Custom file or the collection, so an imported name never gets into a picture that is shared. On Windows [`--style <id>`](diagnostics.md#modes) picks another style for the run: only `--style custom` reads the Custom file, and only `--style pack-1` to `pack-8` read the collection. The gradient, the reflection and the glass edges are built once per change and not per frame; compare idle runs with the advertised figures as for any background change, with Frost as well as a flat style ([Measure](diagnostics.md#measure)).
