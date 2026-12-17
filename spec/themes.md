# Themes

A style recolors the `{surface}`, its panel and the Home cards as one picture: a background gradient, a card color, a border and an accent. QNotch has five built-in styles and one slot for a style the user imports from a file. Default is no style: QNotch looks exactly as it did before this setting existed.

Both apps read the same built-in files ([`themes/`](../themes/midnight.json)), follow the same file rules and pass the same [fixtures](../tests/fixtures/themes/cases.json).

## Settings: Style

Style is the first row of the Appearance page on both platforms. Its tiles sit under the label and use the full width of the row.

| Part | Content | Shown | Identifier |
| --- | --- | --- | --- |
| Label | "Style" | Always | |
| Export | Button "Export…", at the trailing end of the label's line, before Import | Any style except Default is selected | `style-export` |
| Import | Button "Import…", last on the label's line | Always | `style-import` |
| Tiles | One tile per style, in the order below | Always; Custom only after an import | `style-default` and the others below |
| Error | One line under the tiles ([Errors](#errors)) | After a failed import or export | `style-error` |

Export sits before Import, so Import stays where it is when Export appears. Both are the platform's ordinary Settings buttons, like the ones in the profile picture row.

### Tiles

| Order | Saved value | Identifier | Name | Direction |
| --- | --- | --- | --- | --- |
| 1 | `default` | `style-default` | "Default" | The platform's own look |
| 2 | `midnight` | `style-midnight` | "Midnight" | Indigo night with periwinkle |
| 3 | `lagoon` | `style-lagoon` | "Lagoon" | Deep teal with mint, slightly see-through |
| 4 | `ember` | `style-ember` | "Ember" | Espresso down to coal, with apricot |
| 5 | `orchid` | `style-orchid` | "Orchid" | Plum with pink |
| 6 | `graphite` | `style-graphite` | "Graphite" | Neutral graphite with silver and a fine border |
| 7 | `custom` | `style-custom` | The imported file's `name` | Whatever the file says |

Each tile is a preview with the name under it. The preview is 72 × 44 with corner radius 8, and tiles are 8 apart. They wrap to a second line when the page is too narrow; they never scroll sideways. The name is one line and ends in an ellipsis when it does not fit; the full name is then its tooltip.

The preview draws the style's own values, not a stored picture:

- the background gradient at the style's opacity, with the style's border, 1 wide;
- a card inset 8 from the leading, trailing and bottom edges and 18 from the top, radius 5, in the card color with the border color;
- in the card, a bar 22 × 4 in the accent color, and above the card a bar 26 × 4 in the primary text color at 70%.

Default's preview draws what Default looks like right now: on Windows with the current Theme and Accent color, on macOS with the current accent.

The selected tile has a 2-wide ring in the Settings window's primary text color, 2 outside the preview, **and** a filled check mark badge in the preview's bottom trailing corner, 14 wide, light on dark or dark on light so it reads on any style. Its name is semibold. The check mark carries the state without color.

### Choosing a style

- One click on a tile applies the style. Nothing needs confirming or restarting.
- The tiles are one radio group with one tab stop, named "Style". The arrow keys move the focus between tiles without selecting. Space or Return selects the focused tile. Each tile is a radio button with the style's name and its selected state. Custom's accessibility name is "{name}, custom", because an imported file can have the same name as a built-in style.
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

Everything else comes from the app's dark palette, unchanged: primary text `#F4F4F7`, secondary `#A1A1AD`, tertiary `#6F6F7B`, danger, success, warning, and the white control overlays. A style cannot change them.

Where one flat color is needed (a mask or a cut-out ring), use the gradient's color at that position.

A style changes colors only. Sizes, corner radii, spacing, shadows, fonts, sounds and [motion](ui-conventions.md#motion) stay as they are.

When the system asks for less transparency (Windows: Transparency effects off; macOS: Reduce transparency), the background is drawn at 100. There is no blur behind it.

## Theme file

A theme file has the extension `.qnotchtheme`. It is one JSON object with exactly these eight keys:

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

| Key | Type | Rule |
| --- | --- | --- |
| `version` | Number | 1 |
| `name` | Text | 1 to 24 characters: ASCII letters, digits, spaces and hyphens. The first and the last are a letter or a digit |
| `top`, `bottom` | Color | Dark enough for the opacity ([Color bounds](#color-bounds)) |
| `card` | Color | Red and green at most 44, blue at most 72 |
| `border` | Color | Red and green at most 96, blue at most 128 |
| `accent` | Color | `21 × red + 72 × green + 7 × blue` is at least 16100 |
| `opacity` | Number | A whole number from 85 to 100 |

- A color is text: `#` and six hexadecimal digits, either case. No alpha, no short form, no color names.
- A number is a JSON number with a whole value: `94`, `94.0` and `9.4e1` are the same. `true`, `"94"` and `null` are not numbers.
- A key is compared exactly, case included. The order of keys does not matter.
- The file is at most 8192 bytes. It is data only: no paths, links, markup, fonts or code. A key that is not in the table makes the whole file invalid.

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

With every bound at its limit and white behind the panel, contrast is at least 10:1 for primary text and 4.5:1 for secondary text on the background, on cards and on a card under the pointer. The accent reaches 4.5:1 on all three, and `#0B0B0D` on the accent reaches 7:1. Tertiary text is used for incidental hints; the built-in styles keep it at 3:1 or more on their cards. The border only decorates, so it has no minimum.

### Reading a file

Both apps check in this order and report the first problem. Nothing is applied or saved until every check passes.

1. Read at most 8193 bytes. The file cannot be read: `read`. More than 8192 bytes: `too-large`.
2. Skip one UTF-8 byte order mark if there is one. Decode strictly as UTF-8. Invalid UTF-8, a NUL character, text that is not JSON, or JSON that is not an object: `not-a-theme`.
3. `version`. Missing, not a whole number, or less than 1: `not-a-theme`. More than 1: `newer-version`, whatever else the file has.
4. The keys are exactly the eight above. Otherwise: `fields`.
5. `name`: `name`.
6. `opacity`: `opacity`. It comes before the colors because they depend on it.
7. `top`, `bottom`, `card`, `border`, `accent`, in this order: `color`, with the key as its value.

A value of the wrong type is that key's error. The app never repairs a file: no trimming, clamping or defaults.

Two things are deliberately **not** part of the contract, because the platforms' JSON parsers differ: a key that appears twice, and syntax some parsers tolerate, such as a trailing comma. Either app may refuse such a file. If it accepts it, the values it read went through every check above. No fixture covers them, and QNotch never writes such a file.

### Writing a file

Export and the saved Custom style use one canonical form, so both apps write the same bytes: the eight keys in the order of the table, two spaces of indentation, `"key": value`, uppercase hexadecimal digits, whole numbers without a fraction, `\n` line ends, a final `\n`, UTF-8 without a byte order mark. The files in `themes/` are in this form; a Windows checkout may give them `\r\n`.

## Import and export

**Import…** opens the system's open dialog for one `.qnotchtheme` file, titled "Choose a QNotch theme". When the file passes every check, it replaces the Custom style and is selected at once. There is no question before an earlier Custom style is replaced.

- Cancel changes nothing.
- A failure shows its error and changes nothing: the selected style and the Custom style stay as they were.
- The order is: check, write the Custom file (to a temporary file that then replaces the old one), save the selection, apply. When the write fails, the error is `save` and the old file is still there.
- Only a file the user picks in this dialog is imported. There is no file association, drag and drop, link, command or folder watch.

**Export…** opens the system's save dialog with the suggested name `QNotch {name}.qnotchtheme` (for example `QNotch Lagoon.qnotchtheme`) and writes the selected style. The suggested name starts with "QNotch" so that no theme name becomes a name Windows reserves, such as `CON`. Cancel changes nothing.

An exported built-in style can be imported again, changed or not. It becomes the Custom style and keeps the name in the file. The name in a built-in file is always the English one; the tile of the built-in style itself shows the translated name.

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
| `color` | "This theme has a color QNotch cannot use ({0})." `{0}` is the key: `top`, `bottom`, `card`, `border` or `accent`. It is not translated |
| `save` | "Could not save this theme." |
| `export` | "Could not export this theme." |

The text never repeats a value, a name or a path from the file.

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
| `settings.appearance.style.error.save` | Could not save this theme. |
| `settings.appearance.style.error.export` | Could not export this theme. |

An error's identifier ends in its code. Code still names each identifier in full, in a table ([Identifiers](localization.md#identifiers)). The Windows dialogs' file type entry is the untranslated `QNotch (*.qnotchtheme)`.

## Storage

- The selection is a local preference: Windows saves `Style` in `general.json`, macOS saves `style` in its general settings. The value is one of the saved values in [Tiles](#tiles), lowercase on both. A missing or unknown value counts as `default`, and the rest of the file loads as before.
- A built-in style is saved by its value only. Its colors come from the app, so a later version can refine them.
- The Custom style is the file `custom.qnotchtheme` in the app's data directory, in the canonical form. The app reads it at launch and checks it like an import. When it is missing or fails, there is no Custom tile, and a saved `custom` shows Default. No error is shown and the file is not deleted.
- The Custom style stays when another style is selected. Importing again is the only way to change it, and there is no Remove in this version.

## Privacy

- Setup codes never carry the selection or the Custom style. A setup code that has a Theme or an Accent color changes those settings while a style is selected, and they show when Default is selected again.
- Nothing about a theme goes to the network.
- Analytics: `settings`/`change` with target `theme`, once when the selection changes, by a tile or by an import. An import over a selected Custom style counts as a change. No style, name, color, error or `enabled` value is sent. The dialogs, a cancel, a failure and an export record nothing. The target is already in the [catalog](../tests/fixtures/analytics/catalog-v1.json); macOS adds it to its own list.
- Logs: at most the error code, never a name, a value or a path.

## Platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Rows hidden while a style is selected | Theme and Accent color | Accent color; there is no Theme row | Capability |
| What Default is | The Theme setting (System, Dark, Light) and Accent color | The dark notch with Accent color, which can follow the macOS accent | Capability |
| Display with a camera housing | None | The strip level with the housing stays the housing's black, collapsed and open, and is opaque. Below it, the open panel goes from that black to `top` within 24 points, then follows the gradient to `bottom`. The game wings beside the housing stay black. Cards, borders and accents are the style's | Look |
| Outline of the `{surface}` and panel | Drawn in `border` | Drawn in `border` only where the app draws an outline today | Look |
| Alpha of the soft accent | 22% | 24% | Look |
| Settings window | Follows Theme and Accent color | Follows the macOS appearance and accent | Look |

## Checks

Shared files:

- `themes/midnight.json`, `lagoon.json`, `ember.json`, `orchid.json`, `graphite.json`: the built-in styles, named after their saved value. Both apps bundle these files and read them with the same code as an import. Neither app repeats a color in source.
- `tests/fixtures/themes/cases.json` lists every fixture. `valid` gives the `theme` each file has to read as, colors in uppercase. `invalid` gives the `error` code and, for `color`, the `field`. The files are in `valid/` and `invalid/` next to it. Read them as bytes: some are not valid text.

Each app's own tests cover:

| Check | What it proves |
| --- | --- |
| Built-ins | All five files read without an error, their `name` is the English name above, and writing one gives the file's own text (after `\r\n` becomes `\n`) |
| Fixtures | Every case in `cases.json`, with the exact values or the exact error and field. Every file in the two folders is listed |
| Round trip | Each valid theme, written and read again, is the same |
| Import | Success replaces Custom and selects it. Cancel, an invalid file and a failed write leave the selection, the Custom file's bytes and the running look as they were |
| Selection | Each tile applies and saves. Default afterwards gives the same colors as before and Theme and Accent color are unchanged. Choosing the selected tile saves and records nothing |
| Load | An unknown value, a missing Custom file and a damaged Custom file all start as Default |
| Setup codes | An exported code has no style, and applying a code leaves the selection and the Custom file alone |
| Analytics | One `settings`/`change` with target `theme` and nothing else |
| Settings page | The identifiers, their order, which rows hide, and the selected state in the outline |
| Diagnostics | With a Custom file in the data directory, a diagnostics run has no Custom tile and not its name; on Windows `--style custom` shows both |
| Surfaces | With a style on, the `{surface}`, an open panel, a Home card and an All displays satellite use its colors |

`--snapshot`, `--smoke-test` and `--measure` start with Default whatever is saved, so their pictures and numbers stay comparable. They do not read the Custom file, so an imported name never gets into a picture that is shared. On Windows [`--style <id>`](diagnostics.md#modes) picks another style for the run, and only `--style custom` reads the Custom file. The gradient is built once per change and not per frame; compare idle runs with the advertised figures as for any background change ([Measure](diagnostics.md#measure)).
