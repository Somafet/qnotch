# Themes

A style recolors the `{surface}`, its panel and the Home cards as one picture: a background gradient, a card color, a border and an accent. A glass style adds light: a still reflection across the tint and light on its edges ([Glass](#glass)). QNotch has six built-in styles, one more on [Windows 11](#liquid-glass-windows) and [macOS 26](#liquid-glass-macos) (Liquid Glass), up to eight from an installed [theme collection](#theme-collection), and one slot for a style the user imports from a file. Default is no style: QNotch looks exactly as it did before this setting existed.

A style in a collection can also bring pictures for cards and buttons. [Picture themes](picture-themes.md) defines those. A collection can bring [pets](pets.md) too: the user chooses a pet apart from the style, and any pet goes with any style.

Both apps read the same built-in files ([`themes/`](../themes/midnight.json)), follow the same file rules and pass the same [fixtures](../tests/fixtures/themes/cases.json).

## Settings: Style

Style is the first row of the Appearance page on both platforms. Its tiles sit under the label and use the full width of the row.

| Part | Content | Shown | Identifier |
| --- | --- | --- | --- |
| Label | "Style" | Always | |
| Export | Button "Export…", at the trailing end of the label's line, before Import | Any style except Default, Liquid Glass and a [picture theme](picture-themes.md) is selected | `style-export` |
| Import | Button "Import…", last on the label's line | Always | `style-import` |
| Tiles | One tile per style, in the order below | Always; collection tiles while a collection is installed, Custom only after an import | `style-default` and the others below |
| Error | One line under the tiles ([Errors](#errors)) | After a failed import or export | `style-error` |
| Liquid Glass | One line saying why it cannot show ([Windows](#when-it-cannot-show), [macOS](#when-it-cannot-show-macos)) | While it is selected and cannot show. Otherwise nothing, and no space | `liquid-glass-reason` |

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
| After Frost | `liquid-glass` | `style-liquid-glass` | "Liquid Glass" | [Windows 11](#liquid-glass-windows) and [macOS 26](#liquid-glass-macos) only |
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

Styles use the dark palette unless a picture entry specifies a light appearance or Liquid Glass selects a light background. The Settings window keeps following Theme.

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

Flat styles keep the default primary text `#F4F4F7`, secondary `#A1A1AD`, tertiary `#6F6F7B`, danger, success, warning and white control overlays. Glass lightens secondary and tertiary text ([Glass](#glass)). [Picture themes](picture-themes.md#readable) supply their own text colors and adjust status colors for contrast.

Where one flat color is needed (a mask or a cut-out ring), use the gradient's color at that position.

A [picture theme](picture-themes.md) can also draw frames, simplify the collapsed `{surface}` and select a local face for ordinary UI text. Spacing, sounds, keyboard controls and [motion preferences](ui-conventions.md#motion) stay the same.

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
- **No screen capture.** With the one exception of the style [Liquid Glass (Windows)](#liquid-glass-windows), which says so in its tile's tooltip, the backdrop is only the platform's own compositor material. QNotch never captures, copies or reads the pixels behind its windows to fake glass. [Hide from screen sharing](screen-capture.md) works as with any style.
- **Camera housing** (macOS): the strip level with the housing stays opaque black with no backdrop, reflection, rim, catchlight, bevel, glow or pointer light, collapsed and open. Below it, the open panel's tint blends from that black as in [Platform differences](#platform-differences), and the rim, the reflection and the top-left catchlight start at the strip's lower edge. The game wings beside the housing stay black.
- **Elsewhere.** The drop screen gets the tint, with the rim where it has an outline, and no backdrop, reflection, glow or pointer light. The game bar or wings get the tint and the rim, with no reflection.

### Liquid Glass (Windows)

A style of its own, `liquid-glass`: the `{surface}` and the open panel **are** one thick piece of clear glass. It ends exactly where the notch ends, and what is really behind it shows bent and softly blurred through its whole body. Cards are faint fills on it, not glass of their own. The glass is light with dark text over a bright background, and dark with white text over a dark one. It is not a frame, an edge or an overlay on another theme: no theme's background, card or outline is painted under, over or beside it. The only color in it is the color behind it. Default stays the default, and there is no switch, editor or colored variant. Frost and every other style are exactly what they are without it.

Windows' own backdrop materials cannot be bent: the compositor refuses a transform on a backdrop brush, and the ways around that are not safe. So this one style captures the display. That is the only exception to [No screen capture](#fallbacks-and-limits), and it holds only under the [capture rules](#capture-rules) below.

#### Choosing it

The tile comes right after Frost, on Windows 11 (build 22000 or later). Its name, "Liquid Glass", is always shown whole: where it is wider than the preview, it uses the free space on both sides. The preview is light glass over a drawn blue and violet background with a coral disc, bent with the formula in [Lens](#lens) and lit like the [real edge](#edge). It shows nothing of the screen: no capture runs for a preview.

One click applies it, like every other tile. There is no question, text or button under the tiles.

What it does with the screen is the tile's tooltip and its help text for a screen reader:

> Captures the notch's display to draw the glass. Nothing is saved or sent. The notch stays out of screenshots, recordings and screen sharing.

The tooltip states only what is captured, where it goes and what others see. It does not describe or praise the style. QNotch never selects the style by itself: not at startup, not in the tour, not from a file or a setup code.

#### When it cannot show

Frost shows instead, everywhere, and the style stays selected. The reason is in Settings only, as one line right under the tiles (`liquid-glass-reason`), by itself. It is announced when it appears, and goes with its space when it no longer applies:

| State | Line |
| --- | --- |
| `transparency` | "Windows transparency effects are off, so Frost shows instead." |
| `contrast` | "A Windows contrast theme is on, so Frost shows instead." |
| `border` | "Windows does not allow capture without a border, so Frost shows instead." |
| `failed`, `exclusion`, `os` | "Liquid Glass could not start, so Frost shows instead." |

It comes back by itself when the transparency or contrast setting changes back. After the other reasons it is tried again when the style is chosen again or at the next start, and after `failed` also when the displays change.

#### Colors

The style has three looks, each a complete set of every theme color on its own. The notch window wears exactly one of them at a time, in place of whatever it wore before. None is laid over another theme, the app's appearance or another look.

| Look | Where | What |
| --- | --- | --- |
| On dark glass | The `{surface}`, glance strip, panel, its cards and controls, while dark glass shows | White text, with the colors in [Readable](#readable). The background and the outline paint nothing |
| On light glass | The same while light glass shows, and the menus and tooltips opened from it | Near-black text, with the colors in [Readable](#readable). The background and the outline paint nothing. Menus and tooltips are an opaque `#F1F2F4` |
| Opaque | The notch while there is no picture yet, menus and tooltips opened from dark glass, and always the satellites, the game bar and the drop screen | A neutral, dark glass drawn like any [glass style](#glass): top `#292A2C`, bottom `#121314`, card `#1B1C1E`, border `#5C5E60`, opacity 96, rim `#FFFFFF` to `#83868B`, sheen 45 |

The accent is `#F1F3F5`, close to white, with `#0B0B0D` on it. On light glass it is `#1B1C1F` with white on it. The style looks the same whichever style, Theme or Accent color was there before.

#### Light or dark

- **What decides** is the average brightness behind the place where the notch is or is going to rest: the pill while it is closed, the whole panel from the moment it starts to open. Brightness is the luminance to the power of 1 / 2.2, 0 to 1. From 0.48 on, the glass is light. Within 0.05 of that it stays as it is, so a background near the limit does not make it flip.
- **How it is measured.** The graphics card averages 48 × 20 points of the copy it already has and answers only yes or no. No color, brightness or picture comes back to the processor.
- **When.** With the first picture, at once when the notch opens or closes, and otherwise only after something behind the glass changed, at most every 400 ms. Nothing is asked at rest.
- **The turn** takes 180 ms. The glass goes from one tone to the other and the text changes color at the middle. The first picture has nothing to turn from. The app's Theme, Windows' dark mode and the notch's own content do not matter.

#### Storage and sharing

- Windows saves `"Style": "liquid-glass"` in `general.json`, and no other value about it. A version or platform that does not know the value shows Default.
- It is not a theme file. There is no file for it in `themes/`, Export is hidden while it is selected, no theme or collection file can be or select it, and a setup code never carries it: consent to a screen capture is given on the PC it happens on.
- A build before this contract had a switch on top of Frost, saved as `LiquidGlass`. At startup, `"Style": "frost"` with `"LiquidGlass": true` becomes `liquid-glass`, once. With any other style or value nothing is turned on. Either way `LiquidGlass` is not written again.
- While the glass is on or starting, [Hide from screen sharing](screen-capture.md) has no effect of its own: its switch is disabled, keeps its value, and its description is "Liquid Glass leaves the pill and its panel out of screen sharing, recordings and screenshots while it is on."

#### Capture rules

- **When.** Only while the style is selected, no fallback applies and the notch window is visible. Hidden, cloaked, in the game bar or with another style, the capture ends at once, not only its drawing. One that still waits for Windows' permission is given up, and never starts later.
- **What.** The one display the notch is on, through Windows.Graphics.Capture, without the pointer. Without Windows' permission to leave out the yellow capture border, it does not start (`border`).
- **Where the picture goes.** It stays in graphics memory: one copy of the display's latest picture, replaced by the next. It is never read back by the processor, saved, logged, sent, put on the clipboard or given to another part of QNotch. All the processor learns is two answers of yes or no: whether anything behind the glass changed, and whether it is [bright there](#light-or-dark). Logs hold codes only.
- **Without QNotch in it.** The notch window, the glass's own window, satellites and their pop-ups are left out of capture (`WDA_EXCLUDEFROMCAPTURE`) before it starts. If Windows does not confirm that for the first two, it does not start (`exclusion`). Otherwise the glass would show itself.
- **Never in checks.** `--snapshot`, `--smoke-test` and `--measure` cannot start it, whatever is saved. With `--style liquid-glass` they show its neutral, opaque colors. No automatic check captures the screen.

#### Window

The picture is shown in a native window of its own, straight under the notch window and exactly on its rectangle. It owns the notch window, so Windows keeps that order. Clicks pass through it, it is never activated, and it is in no taskbar or task switcher. It shows only once it has a picture of the running capture. When the notch hides or is cloaked, moves to another display, or the capture ends, the picture is taken away at once and never comes back: the notch shows the style's own dark glass until the next capture's first picture is drawn. Frost shows only [when it cannot run](#when-it-cannot-show). A failed start leaves the notch in captures or out of them as [Hide from screen sharing](screen-capture.md) says. Settings and the tour keep their usual look.

#### Lens

All lengths are in device-independent units and are scaled to the display, so the glass bends the same at 100% and 200%.

- **The outline is the notch's own.** The glass has the rectangle and the corner radius of the `{surface}`, collapsed, open, tucked to the thin line and at each moment between, and the same for the glance strip. Nothing of it reaches past them. The pill and the strip are two pieces with the usual gap between them. A square top at the display's edge is not an edge of the glass.
- Outside the outline there is only a soft shadow: at most 0.18 black, 0.24 around light glass, where it is the outline on a white page. It is gone within 10.
- **The bend is inside.** From the outline to 34 inside, with `x` from 1 at the outline to 0, what is behind is displaced inward by `70.7 × tan(asin(x²) - asin(x² / 1.35))`. Shapes too low for that get a smaller depth, at most 62% of their visible height, and a weaker bend. Past it the body shows what is straight behind it.
- Red, green and blue are bent a little differently at the edge (0.06), which gives it a thin line of color.
- Sharpness passes from the outline to the body without a step: the outline is sharp, and over 18 (the panel) or at most 5 (the pill) it becomes the body's light blur. The tone is the same from the outline to the middle, so there is no border between a clear frame and a darker middle.
- The blur has a deviation of 2.4, the same under cards and beside them, so shapes and colors behind stay recognizable everywhere.
- The tone below is applied before the blur. Where two colors meet, the one then passes into the other with no darker line between them.

#### Edge

- A crisp line of light on the outline, about 1.5 wide: strongest toward the lower right and the upper left, and fainter in between. On dark glass a faint glow follows it and is gone within 3.5. On light glass a thin shade inside the line (at most 0.10) gives it something to stand out from.
- There is no wide glow, no second line and no frame. The reflection, rim, catchlights, bevel, glow and pointer light of a [glass style](#glass) are off.
- There is one piece of glass, so nothing inside the panel has such an edge. Cards, the tab capsule, fields and chips are faint fills with a hairline at most as faint. They bend, blur and shade nothing.

#### Readable

Text can stand anywhere, so the glass bounds the brightness of everything that comes through it. Only what is past the bound changes much. With brightness `v` (as in [Light or dark](#light-or-dark)), a point ends at `v / (1 + v⁴ × (1 / m⁴ - 1))^¼`, which is close to `v` where `v` is small and `m` where `v` is 1.

| | Dark glass | Light glass |
| --- | --- | --- |
| Bound | `m` is 0.365: white becomes `#5D5D5D` | The same for `1 - v`, with `m` at 0.39: black becomes `#9C9C9C` |
| Color | Keeps its hue | First made brighter in its own hue, as far as that goes, then with white light. A deep blue becomes a clear light blue, not gray. White stays white |
| Light from above | Brightness × 1 at the top to 0.88 at the bottom | × 0.99 to 0.955 |
| Own light | 0.10 at the top to 0.05 at the bottom where little comes through, so the shape is there over black. It never lifts anything over the bound | None |
| Text | `#FFFFFF`, `#F1F2F4`, `#EBECEE` | `#0A0A0C`, `#1E1F23`, `#292B30` |
| Card, and under the pointer | White 0.05, 0.07 | White 0.30, 0.42 |
| Control, under the pointer, pressed | White 0.05, 0.08, 0.11 | Black 0.05, 0.08, 0.12 |
| Hairline | White 0.06 | Black 0.05 |
| State colors | Lifted toward white | Darkened toward black |

- All text reaches 4.5:1 over anything behind, on the body, cards and controls, with either glass. That is also why a white area turns gray in dark glass, and a black one gray in light glass.
- What has to be opaque stays so: the Terminal, whose programs choose their own text colors, keeps an opaque card, dark on dark glass and light on light glass, and so do drop-downs and notices.

#### Idle and changes

- No timer and no render loop. The glass's thread sleeps until Windows has a new picture of the display or the notch changes its shape or place. A new picture is first compared, on the graphics card, with what the glass was last drawn from. When nothing there changed, nothing is drawn.
- Windows 11 24H2 also says which areas of the display changed. A picture whose areas all lie outside what the glass can show, the blur's reach included, is kept as the newest one but not compared. A missing, empty or impossible report counts as a change everywhere. Windows does not document how it reports pictures it left out, so a picture that comes more than a second after the last comparison is always compared.
- On 24H2, after 60 pictures in a row without a change behind the glass, Windows is asked for at most 20 a second. The first change after that can show up to 50 ms late. That change, or any move or change of the notch's shape, brings the full rate back.
- At most about 60 pictures a second behind a busy display. Opening and closing are followed in their own frames: the glass takes each shape only once the notch's own content with that shape is on the display, and never one from between two layouts. While shapes keep coming, pictures are not compared.
- At rest nothing is called per frame, with the panel open or closed. Scrolling, tabs and edit mode change only what WPF draws on the glass, not the glass.
- A video or a game behind the glass costs graphics time for as long as it moves. That is the price of the feature, and a reason it is never on by itself.
- A display change, a new scale or a lost graphics device starts it over by itself. A capture that gives no first picture within 5 seconds counts as a failure. After three failures in a row it gives up (`failed`) until it is chosen again or the displays change.
- On an HDR display the picture is taken in floating point and divided by Windows' SDR white, so it has the brightness the rest of the desktop has.

The falloff of the lens and the glints are adapted from [LiquidGlassWinUI](https://github.com/luckyelysia/LiquidGlassWinUI) and [liquid-glass-studio](https://github.com/iyinchao/liquid-glass-studio), both MIT. Their notices are in the source and in the notices the app carries. No package, hook or runtime of either is used.

### Liquid Glass (macOS)

The `style-liquid-glass` tile follows Frost on macOS 26 and later. The style uses the system glass material across the notch and panel. It requests no capture permission. A file or setup code cannot select it. Export stays hidden while it is selected.

#### Readable (macOS)

The glass starts in the menu bar's tone, or dark when the menu bar item is hidden. macOS chooses when to change tone. Text follows the material's appearance. A 12% black or white fill under the content reinforces the chosen tone. The wings beside the camera stay black.

#### When it cannot show (macOS)

Keep the selection and show Frost. Show the first applicable reason in `liquid-glass-reason` and remove it when the material becomes available again.

| Condition in priority order | Text |
| --- | --- |
| Unsupported system | Liquid Glass could not start, so Frost shows instead. |
| Reduce transparency | Reduce transparency is on, so Frost shows instead. |
| Increase contrast | Increase contrast is on, so Frost shows instead. |
| Material failed | Liquid Glass could not start, so Frost shows instead. |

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

A theme collection has the extension `.qnotchpack`. It holds one to eight styles that install together as the collection tiles. There is one installed collection at a time.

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

Version 2 is for [picture themes](picture-themes.md). It differs in this:

- It has the keys `version`, equal to 2, `name`, with the rule of a theme's `name`, `themes`, and optionally `pets`, an array of 1 to 8 [pets](pets.md#the-file). No two pets have the same `name`, ignoring ASCII case. A pet and a theme may. The name says which collection this is, so that a later QNotch can keep more than one and replace the right one. It does not show anywhere yet.
- Each entry is a valid version 2 glass theme or a version 3 or 4 picture theme.
- The file is at most 8388608 bytes (8 MiB).

### Reading a collection

1. Read at most 8388609 bytes. The file cannot be read: `read`. More than 8388608 bytes: `too-large`.
2. The encoding and JSON rules of a theme file, and a whole `version` of 1 or more. Otherwise: `collection`.
3. `version` more than 2: `newer-version`, whatever else the file has.
4. Version 1 with more than 65536 bytes: `too-large`.
5. Version 2 with an entry in `themes` whose `version` is a whole number more than 4, or one in `pets` with more than 1: `newer-version`.
6. Every other problem, in any order: `collection`. That covers the keys, the name, the number of entries, any entry that fails a theme or [pet](pets.md#the-file) check, a repeated name, and a picture that is damaged or makes text unreadable.

Both readers use the same limits and error codes. See [platform differences](picture-themes.md#platform-differences) for rendering.

The whole file passes or nothing is installed. The error never says which entry or check failed.

### Writing a collection

The installed copy of a version 2 collection is the picked file, byte for byte. That of a version 1 collection is canonical: `{`, `  "version": 1,`, `  "themes": [`, then each entry in the [theme canonical form](#writing-a-file) without its final line end, every line indented by four more spaces, entries joined by `,` and a line end, then `  ]`, `}` and a final `\n`. UTF-8 without a byte order mark, `\n` line ends.

## Import and export

**Import…** opens the system's open dialog for one `.qnotchtheme` or `.qnotchpack` file, titled "Choose a QNotch theme". A file whose extension is `.qnotchpack`, ignoring ASCII case, is read as a collection; any other file as a theme file.

A theme file that passes every check replaces the Custom style and is selected at once. A collection that passes every check replaces the installed collection, its first theme (`pack-1`) is selected at once, and the Custom style stays. It never turns a pet on ([Pets, Storage](pets.md#storage)). There is no question before an earlier Custom style or collection is replaced.

- Cancel changes nothing.
- A failure shows its error and changes nothing: the selected style, the Custom style and the installed collection stay as they were.
- The order is: check, write the file (`custom.qnotchtheme` or `collection.qnotchpack`, to a temporary file that then replaces the old one), save the selection, apply. When the write fails, the error is `save` and the old file is still there.
- Only a file the user picks in this dialog is imported. There is no file association, drag and drop, link, command or folder watch.

**Export…** opens the system's save dialog with the suggested name `QNotch {name}.qnotchtheme` (for example `QNotch Lagoon.qnotchtheme`) and writes the selected style as an ordinary theme file in the canonical form, version 2 when it is glass. A glass theme of a collection exports the same way, on its own: there is no collection export, and no protection or marking in any file. The suggested name starts with "QNotch" so that no theme name becomes a name Windows reserves, such as `CON`. A [picture theme](picture-themes.md) cannot be exported, because a theme file has no room for pictures. Cancel changes nothing.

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

A collection can show only `read`, `too-large`, `newer-version`, `collection` and `save`. The text never repeats a value, a name or a path from the file.

## Texts

English, Spanish and Italian strings are in `locales/shared/`. The `settings.appearance.style.liquid-glass` strings are in `locales/windows/` and `locales/macos/` so each platform can name its own settings.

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
- The installed collection is the file `collection.qnotchpack` in the app's data directory, as [written](#writing-a-collection). It is read and checked the same way, but only when it is needed: at launch when one of its themes or pets is selected, otherwise when Settings shows the tiles. When it is missing or fails, there are no collection tiles. A saved `pack-N` shows Default when there is no collection or it has fewer than N themes.
- The Custom style and the collection stay when another style is selected. Importing again is the only way to change either, and there is no Remove in this version.

## Distribution

Only the built-in styles, Frost included, ship with QNotch and live in this repository. Other glass finishes are sold separately as `.qnotchpack` files. Their files, names and colors are never committed here, and no fixture or example uses them. The app shows no locked or preview tiles for them, and no store, price or checkout link. No picture theme ships with QNotch either; the one in the fixtures is only for the checks. A purchase link needs a contract change with a real address first. An installed collection works offline and checks nothing beyond the file rules.

## Privacy

- Setup codes never carry the selection, the Custom style or the collection. A setup code that has a Theme or an Accent color changes those settings while a style is selected, and they show when Default is selected again.
- Nothing about a theme goes to the network, except the fixed `style` value below.
- Analytics: `settings`/`change` with target `style`, once when the selection changes, by a tile or by an import. An import over a selected Custom style, or of a collection while a collection theme is selected, counts as a change. An import that succeeds also records `settings`/`import_style` just before its change, with target `theme_file` for a theme file and `theme_collection` for a collection. These events carry no style, name, color, error or `enabled` value. The dialogs, a cancel, a failure and an export record nothing. The Windows Theme row keeps its own target, `theme`, so a style and the Theme row are counted apart. The action and targets are in the [catalog](../tests/fixtures/analytics/catalog-v1.json) and in each app's own list. There is no other event for glass, collections or pictures.
- The daily [`qnotch_active`](analytics.md#lifecycle-event) event says which style shows, in its `style` property: a built-in style by its saved value, `custom` for any imported theme file and `collection` for any collection theme. The name and content of an imported theme, and which theme of a collection it is, are never sent.
- Logs: at most the error code, never a name, a value or a path.

## Platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Rows hidden while a style is selected | Theme and Accent color | Accent color; there is no Theme row | Capability |
| What Default is | The Theme setting (System, Dark, Light) and Accent color | The dark notch with Accent color, which can follow the macOS accent | Capability |
| Display with a camera housing | None | The strip level with the housing stays the housing's black, collapsed and open, and is opaque. Below it, the open panel goes from that black to `top` within 24 points, then follows the gradient to `bottom`. The game wings beside the housing stay black. Cards, borders and accents are the style's | Look |
| Outline of the `{surface}` and panel | Drawn in `border`, or the rim for glass | Drawn in `border`, or the rim for glass, only where the app draws an outline today | Look |
| Glass backdrop | A system backdrop only if it clips to the morphing pill within the limits; otherwise none | A visual effect material, clipped to the notch shape, only if it stays within the limits; otherwise none | Capability |
| Liquid Glass | [Windows 11](#liquid-glass-windows) uses display capture and explains this in the tile tooltip | [macOS 26](#liquid-glass-macos) uses the system material and follows its tone | Capability |
| [Picture themes](picture-themes.md) and version 2 collections | Yes | Yes, with [rendering differences](picture-themes.md#platform-differences) | Known gap |
| Alpha of the soft accent | 22% | 24% | Look |
| Settings window | Follows Theme and Accent color | Follows the macOS appearance and accent | Look |

## Checks

Shared files:

- `themes/midnight.json`, `lagoon.json`, `ember.json`, `orchid.json`, `graphite.json`, `frost.json`: the built-in styles, named after their saved value. Both apps bundle these files and read them with the same code as an import. Neither app repeats a color in source.
- `tests/fixtures/themes/cases.json` lists every theme file fixture. `valid` gives the `theme` each file has to read as, colors in uppercase. `invalid` gives the `error` code and, for `color`, the `field`. The files are in `valid/` and `invalid/` next to it. Read them as bytes: some are not valid text.
- `tests/fixtures/themes/packs/cases.json` lists every collection fixture the same way: `valid` gives the `themes` in order, `invalid` the `error`. The files are in `packs/valid/` and `packs/invalid/`. `packs/valid/one.qnotchpack` is in the canonical form.
- `tests/fixtures/themes/pictures/cases.json` lists the version 2 collections for both readers ([Picture themes](picture-themes.md#checks)).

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
| Analytics | One `settings`/`change` with target `style` per change, one `settings`/`import_style` with `theme_file` or `theme_collection` just before an import's change, and nothing else. `qnotch_active` has the fixed `style` of every saved value, `collection` for each `pack-N`, and none for an unknown one |
| Settings page | The identifiers, their order, which rows hide, and the selected state in the outline |
| Diagnostics | With a Custom file and a collection in the data directory, a diagnostics run has no Custom or collection tile and none of their names; on Windows `--style custom` shows Custom, `--style pack-N` shows the collection |
| Surfaces | With a style on, the `{surface}`, an open panel, a Home card and an All displays satellite use its colors; with Frost, the reflection, rim, catchlights, lower bevel, inset cards, glass secondary text and raised menus too, and the glass fallbacks with reduced motion, reduced transparency and increased contrast |
| Readable light | `E` of the built-in and fixture rim colors stays within 68, 68, 106; the glass accent of every valid fixture reaches 4.5:1 on `#44446A`, with `t` at most 0.25; the composed tint at sheen 100, opacity 85 and white behind stays within 68, 68, 106 at sampled points |

Windows only, for [Liquid Glass](#liquid-glass-windows). None of these captures the screen:

| Check | What it proves |
| --- | --- |
| In the default run | Which pictures are compared, drawn or only kept, with true, wrong and missing reports of what changed, and when they come less often. The lens formula, the same bend at every scale, the glass's shapes, 4.5:1 for every text color over a color grid, never on by default, in an import, an export or a setup code, the old switch's one-way move, the tile with its one click, tooltip, keyboard and names, switching to and from it, the wording per state, and that the code has no way to read back or save a picture. Each fallback, and a start that fails at any step, gives Frost back whole, leaves no window behind and leaves captures to the user's setting. With a made-up picture in place of the capture: no old picture after a pause, a display change or an ended capture, no late report or late start, and an end to waiting for a first picture. From a bright Default, Frost and Midnight through the real selection to glass, and back: the notch wears one look that merges nothing and has every theme color, satellites and menus the opaque one. The shader's pixels: the bend inside the panel and the pill against the formula, a blur-only control that bends nothing, and both glasses' bounds. Which glass a background gives, with the limit, the steady range and an HDR source, when it is asked, and the turn with its text color and menus. At every moment of opening and tucking, and with the glance strip, nothing but the shadow lies outside the outline the window itself has, and a wrapper 8 or 12 wide around it fails the same check. |
| `--liquid-evidence <folder>` | Pictures and measurements of the shipped shader with a real Home, AI and Calculator tab and pill over made-up backgrounds, at 100, 150 and 200%: near black, white, colors, a page and code, the contrast of every text color on both glasses, the colors of the glass itself at fixed places, and what a picture costs the graphics card. With `--looks` only Home and the pill, on both glasses, and which one the app shows over each background |
| `--liquid-window` | The running glass with its thread, swap chain and window, outside every display, with a made-up picture in place of the capture: nothing is drawn while idle, it follows the notch, ends when the notch hides, comes back only with a new picture, and starts over after a lost device. While it opens, turns around and closes: no shape the panel was not laid out in, none ahead of WPF's frame, and no jump after a slow first layout. Nothing is drawn or called per frame once it rests |
| `--liquid-motion` | Timings of opening, closing and turning around in the whole app with a loaded Home, outside every display, over a generated picture, or with `--style <id>` in a bundled style without it. A measurement, not a check: no limits. Only `--live`, on a real display with a data folder of its own, captures; a run on a real display without it is refused before the app starts, which the default run checks ([development](../docs/windows/development.md#liquid-glass)) |

`--snapshot`, `--smoke-test` and `--measure` start with Default whatever is saved, so their pictures and numbers stay comparable. They do not read the Custom file or the collection, so an imported name never gets into a picture that is shared. On Windows [`--style <id>`](diagnostics.md#modes) picks another style for the run: only `--style custom` reads the Custom file, and only `--style pack-1` to `pack-8` read the collection. The gradient, the reflection and the glass edges are built once per change and not per frame; compare idle runs with the advertised figures as for any background change, with Frost as well as a flat style ([Measure](diagnostics.md#measure)).
