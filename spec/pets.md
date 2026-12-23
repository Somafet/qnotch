# Pets

A pet sits on the closed `{surface}` and in the open panel, and reacts to what happens. It is chosen on its own: any pet goes with any [style](themes.md), Default and the glass styles included. A pet can be an animal or a thing, such as something that shows the time of day.

A pet always sits in the same place. It leaves that place only to [follow](#following) what the user is moving, and then goes back.

A pet is data only: numbers and PNG pictures. QNotch decides where it sits, what the states are, when something changes and how it moves. A file cannot run anything, reach anything or cover text.

Status: Windows implements this page, macOS does not yet. See [Known gaps](#known-gaps).

## Settings: Pet

The Pet row is on the Appearance page on both platforms, after Style and the rows that [only Default uses](themes.md#rows-that-only-default-uses).

| Part | Content | Shown | Identifier |
| --- | --- | --- | --- |
| Label | "Pet" | Always | |
| Description | "Sits on the `{surface}` and in the open panel, where it takes the place of your name and the date." | Always | |
| Tiles | One tile per pet, in the order below | Always; collection tiles while the installed [collection](themes.md#theme-collection) has pets | `pet-none` and the others below |

| Order | Saved value | Identifier | Name |
| --- | --- | --- | --- |
| 1 | `none` (default) | `pet-none` | "None" |
| 2 | `notch-cat` | `pet-notch-cat` | "Notch Cat" |
| 3 to 10 | `pack-1` to `pack-8` | `pet-pack-1` to `pet-pack-8` | The pet's `name`, in file order |

- One pet ships with QNotch: Notch Cat, a grey tabby. The others come in a collection, through the Import button of the Style row. The Pet row has no buttons, and shows no locked or preview tiles.
- The tiles look and work like the [Style tiles](themes.md#tiles): same size, spacing, ring, check mark, wrapping, names and keyboard. They are one radio group named "Pet". The accessibility name of a collection pet is "{name}, custom".
- A preview has the background and border of the style that shows. A pet's `rest` picture (its first picture without one) stands on the preview's lower edge, scaled down to fit 56 × 34. None shows what the pet would replace: a circle 14 wide with two bars beside it, 22 × 4 and 16 × 4, in the primary text color at 70%.
- One click applies the pet at once, on every display and in an open panel. Choosing the selected tile again does nothing.
- Changing the style never changes the pet, and the other way round.

## Where it sits

QNotch decides the place, so that every pet sits in the same one. Left and right are screen directions. Lengths are device-independent units.

### On the closed {surface}

- At the left end: the left side of its box is 8 from the end, its top at the top edge of the display. A pet may hang below the `{surface}`.
- The content of the `{surface}` begins where the pet's box ends, and the `{surface}` gets wider for it. Content wider than the widest `{surface}` is drawn smaller, all of it by the same factor, so that nothing is cut; the pet keeps its size. A [peek](battery-peeks.md) keeps the same room.
- A hover, a click or a drag on the pet does what it does on the `{surface}`, also on the part that hangs out. Transparent pixels let everything through.
- It is drawn over the background of the `{surface}`, and under the strip below it.

### In the panel

- It takes the place of the profile picture, the name and the date in the header. The left side of its box is where the picture's left side was. With None, those three are back.
- Its [feet](#the-file) stand on one line: the top edge of Home's first row of cards while Home is at its top. So on Home the pet sits on the first card.
- It is there on every tab, in edit mode and while a tab is scrolled, always in the same place.
- Where no card is under it (every other tab, or Home when it is scrolled or its first place is empty), QNotch draws a ledge under its feet: a line 1 wide in the card border color, from 6 left of its box to 6 right of it, fading out over the last 12 at both ends.
- What hangs below the feet covers no text. A tab whose own text begins less than 14 below that line, at the left, begins its content 10 lower while a pet shows.
- It never touches the tab strip. The tabs get narrower for a pet as they do for the date ([Room in the header](panel-tabs.md#room-in-the-header)). The largest pet fits beside 13 tabs.
- **Hovering never hides or replaces it**, and it has no tooltip.

It moves between the two places with the panel's own movement when the panel opens and closes, and grows to its [size in the panel](#the-file) on the way.

### Everywhere else

- **Thin line, game bar or wings, drop screen**: no pet.
- **[All displays](all-displays.md)**: a pet on each closed `{surface}`, all in the same state and with the same sequences. The pointer's pictures and following are only in the panel.
- **[Hide from screen sharing](screen-capture.md)** covers the pet with the `{surface}`.
- **Increased contrast** and **reduced transparency** change nothing about a pet.
- It is decoration and not in the accessibility tree. What it says is in the `{surface}` as text.

### Outline

A pet has to be visible on every style, light and dark. QNotch draws a line 1 wide around its visible pixels, in the style's primary text color at 25%. It is made once, when the picture is decoded or the style changes.

## The file

Pets come in the optional `pets` list of a version 2 [theme collection](themes.md#theme-collection), 1 to 8 of them. The rules for JSON, names, colors and errors are the collection's. A pet's name is unique among the pets; a theme may have the same one.

```json
{
  "version": 2,
  "name": "Examples",
  "themes": [ … ],
  "pets": [
    {
      "version": 1,
      "name": "Block",
      "width": 44,
      "height": 44,
      "feet": 40,
      "pictures": {
        "block": "iVBORw0KGgo…",
        "block-up": "iVBORw0KGgo…"
      },
      "states": { "rest": "block", "timer-ended": "block-up" },
      "moves": { "song": [["block-up", 120], ["block", 90]] },
      "pointer": { "over": "block-up" },
      "follow": { "slider": "block-up" }
    }
  ]
}
```

| Key | Needed | Rule |
| --- | --- | --- |
| `version` | Yes | 1. A higher one gives `newer-version` |
| `name` | Yes | As in a [theme file](themes.md#theme-file) |
| `width` | Yes | 1 to 112. The box every picture of the pet fills; nothing is cut or kept in proportion |
| `height` | Yes | 1 to 62 |
| `feet` | Yes | 1 to 56, at most `height`. How far below the top of the box it stands. At most 12 of the box are below it |
| `panelSize` | No | 100 to 200, in percent. Its size in the panel. Default 100. The box, its feet and what is below them keep the limits above at that size |
| `pictures` | Yes | 1 to 32 pictures, with the [rules for pictures](picture-themes.md#pictures) |
| `states` | Yes | [State](picture-themes.md#states) to picture name, at least one. A state that is not listed shows `rest`; without `rest` it shows nothing |
| `moves` | No | [Moves](#moves) |
| `pointer` | No | [Pointer](#pointer) |
| `follow` | No | [Following](#following) |
| `hours` | No | A list of exactly 24 picture names, for the local hours 0 to 23. The pet shows the one of this hour in place of `rest`. Not with `media` |
| `media` | No | [Media](#media). Needs `rest` in `states`. Not with `hours` or `pointer` |

- A key outside this table, at any level, or a missing required key makes the whole file invalid.
- Every number is a whole number. A name that points to a picture has to be a key in `pictures`.
- A pet needs no colors and is not checked for contrast, because no text stands on it.

### Which picture

A pet shows the first of these that it has:

1. the step of the sequence that plays;
2. while it [follows](#following), the picture for that;
3. while the panel is open, the [`pointer`](#pointer) picture for where the pointer is;
4. the picture of the [state](picture-themes.md#states) now, or `rest` (with `hours`, the picture of the hour in place of `rest`).

## Moves

`moves` lists short picture sequences: an object whose keys are [states](picture-themes.md#states), played when that state begins, and [events](#events), played when that happens. When the state `playing` begins with another song than before, `song` is played if it is listed, and otherwise `playing`.

The value is a list of 1 to 16 steps, each `[picture, time]`, with a time of 30 to 1000 and at most 3000 together, in milliseconds. After the last step the pet shows [what it would without the sequence](#which-picture). A new state, and a sequence that starts, end the one that plays at once. `pointer-move` starts only while none plays.

That is all that ever moves, besides [following](#following) and the arm of a [media](#media) pet. Nothing loops, and nothing moves while nothing happens. With reduced motion there are no sequences: a state's picture and the pointer's pictures still change, and events show nothing.

### Events

| Event | When | Comes from |
| --- | --- | --- |
| `song` | Another song starts while the state is `playing` | Media |
| `panel-opened`, `panel-closed` | The panel begins to open, to close | |
| `edit-started`, `edit-ended` | Edit mode of Home turns on, off | |
| `pointer-in`, `pointer-out` | The pointer comes onto the pet, leaves it | |
| `pointer-move` | The pointer moves on the pet | |
| `click` | A click on the pet: a press and a release on it | |
| `click-2` to `click-5` | The 2nd to the 5th click in a row, each within 500 ms of the one before. Later clicks in the row are `click-5` too | |
| `charger-in`, `charger-out` | The computer is plugged in, unplugged, when the [battery peeks](battery-peeks.md#when-peeks-fire) would show it (also while those peeks are off). Not without a battery | System |
| `agent-done` | An agent finishes its turn, when Agents would show its "Done" peek (also while that peek is off) | Agents |
| `muted`, `unmuted` | The default output device is muted, unmuted, by QNotch or anything else | Volume |
| `headphones-in`, `headphones-out` | Headphones connect, disconnect, as [Headphones](headphones.md) sees them. Not those connected when QNotch starts | Headphones |

- An event whose module is off never comes. Its segment being hidden does not matter.
- The pointer events and the clicks come only in the open panel.
- A click in a row without a sequence of its own plays the one of the most clicks below it that is listed, down to `click`.
- Events come from what QNotch already notices. A pet never makes QNotch read anything more often.

## Pointer

`pointer` is an object with 1 or more of these keys, each a picture name. Its pictures show only while the panel is open and the pet sits in its place.

| Key | Shows while the pointer is |
| --- | --- |
| `pressed` | On the pet, with the left button held down since it was pressed there |
| `over` | On the pet |
| `left`, `right`, `above`, `below`, `above-left`, `above-right`, `below-left`, `below-right` | On the panel but not on the pet, in that direction from the pet's middle |

- In the panel a pet takes the pointer only when it has a use for it: `over` or `pressed`, or a pointer event in `moves`. Then it takes it on the visible pixels of its pictures (all of them together, so the shape does not change with the pose), and a click there does nothing else. It never takes the pointer while it [follows](#following) or in edit mode.
- Of the directions it lists, the pet shows the one nearest to the pointer's direction by angle. On a tie it takes the one closer to horizontal, and then the one higher in this table. So with only `left` and `right` it shows the side the pointer is on, and with all eight each covers 45°.
- When the pointer leaves the panel, the pet shows its picture as if `pointer` were not there.

## Following

`follow` is an object with one or both of these keys, each a picture name. It is the only time a pet leaves its place.

| Key | While you | The pet |
| --- | --- | --- |
| `slider` | Move a slider or the song's position on Home or the Media tab, with the pointer, the keyboard or the wheel | Stands on it: its middle over the grip, its feet on the top of the track. It goes there in 150 ms, stays over the grip while it moves, and goes back to its place in 250 ms, 800 ms after the last change |
| `card` | Drag a card in edit mode | Jumps onto that card, its middle over the card's middle and its feet on the card's top edge, and is moved, lifted and tilted with it |

- While it follows, the pet shows the picture of that key, unless a [sequence](#moves) plays. It may cover anything in the panel then, stays within the panel's width and never takes the pointer. Its place in the header stays empty.
- **Slider**: only while the grip is in view. A change counts while the pointer is on the slider or the slider has the keyboard, and when the wheel turns anywhere on a card that moves its slider for it, as Volume does. Other changes, such as the song's position moving while it plays, are not followed.
- **Card**: until the first drag the pet stays in its place. When you drag another card it jumps onto that one; after the drop it stays there. It hides while the top edge of its card is not in view. When edit mode ends it goes back to its place in 250 ms.
- A tab switch or the closing panel ends following at once: the pet is in its place.
- With reduced motion nothing is followed (and there is no edit mode).

## Media

`media` turns the pet into something that plays the song, such as a record player. It is an object with exactly these keys. Lengths count from the top left corner of the box.

| Key | Rule |
| --- | --- |
| `arm` | A picture name. It fills the box like the others and is turned about `pivot` |
| `cover` | `[center x, center y, radius]`. The radius is 1 or more, and the circle lies within the box |
| `pivot` | `[x, y]`, within the box |
| `angles` | `[parked, start, end]`, each -180 to 180 degrees, clockwise |

- The pet draws its own picture, then the song's cover filling the circle, then the arm. Without a cover its own picture shows there.
- The arm is parked while nothing plays and while the timer has ended. Otherwise it stands between `start` and `end` by how much of the song has played, and at `start` when the length is unknown. A pause keeps the song's position.
- It turns to a new angle in 240 ms from where it is, and at once with reduced motion. Nothing else turns.

A theme can draw the same thing in Now playing, whatever the pet is ([Record](picture-themes.md#record)).

## Storage

- The choice is saved at once in `general.json`: `Pet` on Windows, `pet` on macOS. An unknown value, a missing collection or a `pack-N` beyond its pets shows None and keeps the saved value.
- Importing a collection never turns a pet on. If a collection pet was selected and the new collection has a pet with the same name, that one is selected; otherwise None.
- At launch a collection is read only when one of its themes or pets is selected, and otherwise when Settings shows the tiles. Only the pictures of the pet that shows are kept decoded.
- The built-in pet is `pets/notch-cat.json`, in the form of one entry of `pets`. Both apps read the same file. Other pets come in collections, under the rules of [Distribution](themes.md#distribution).
- Setup codes never carry the pet.
- Analytics: `settings`/`change` with target `pet`, once when the selection changes, and `pet` in the [daily event](analytics.md#lifecycle-event): `none`, `notch-cat` or `collection`. Never a name or a place in a collection.

## Cost

A pet stays within the [hard limits](../ARCHITECTURE.md#performance-rules-hard) and the advertised idle figures with every style ([Measure](diagnostics.md#measure)).

- No polling and no drawing while nothing changes. A sequence has one timer that ends with it. Following has one movement and one timer that end with it. `hours` has one timer to the next hour. The arm of a media pet wakes at most once for each degree it turns, and each turn ends after 240 ms.
- The pointer is read only from the panel's own pointer messages, while the panel is open and the pet has `pointer` or pointer events.
- The pet is drawn again only when its picture or the shape of the `{surface}` changes.
- Events use what the modules already watch. One difference: Volume listens for the device's own change messages, no polling, from when a pet with `muted` or `unmuted` shows, rather than from the first time the panel opens.
- With None, no pet code runs and nothing is decoded.

## Texts

| Id | Text |
| --- | --- |
| `settings.appearance.pet.label` | Pet |
| `settings.appearance.pet.description` | Sits on the `{surface}` and in the open panel, where it takes the place of your name and the date. |
| `settings.appearance.pet.none` | None |

The radio group uses the label's text. The accessibility name of a collection pet uses the Style row's string for a custom tile.

## Platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Display with a camera housing | None | The pet sits at the left end of the left wing, and both wings get wider by the same amount | Look |
| Thin line | No pet | No thin line | Capability |

## Known gaps

- macOS has no Pet row and does not read `pets` or a theme's [`record`](picture-themes.md#record). It still reads `parts` and the pill's `start` and `end` in a theme, which this page replaces. No release has them, so nothing has to keep reading them.
- macOS has no pointer actions, following or events other than `song` for the parts it draws today. A pet needs all three on both platforms.

## Checks

Shared files: `tests/fixtures/themes/pictures/cases.json` lists the collections with pets too. `valid` gives each pet's name and how many pictures it has.

| Check | What it proves |
| --- | --- |
| Fixtures | Every limit of [The file](#the-file) at its last valid and first invalid value, a collection without `pets`, and a pet and a theme with the same name |
| Any style | Each style, Default and glass included, with and without a pet: the style's colors, frames and content are the same, and the pet's picture is |
| Settings | The tiles in order, None by default, one click, the keyboard, the style and the pet changing independently, the preview after a style change, collection tiles coming and going with the import, and the same-name rule |
| Place on the `{surface}` | The same left side for every pet, content beginning after it, a peek with the same room, a hover and a click on what hangs out |
| Place in the panel | The same place on every tab, scrolled, in edit mode and with 1 to 13 tabs; profile and date gone with a pet and back with None; the ledge only where no card is; no text under what hangs below the feet; a hover that leaves the pet there |
| States | The picture per state and the fallback to `rest`, moves and their end, `hours` over midnight, reduced motion, the thin line, the game bar, the drop screen and a satellite |
| Pointer | It takes the pointer on its visible pixels only, and one without a use lets it through; `over`, `pressed` and the directions with their ties; the pointer events; clicks in a row and the fallback to fewer clicks |
| Events | Each event plays its sequence; the charger's come through the module's own path in the `battery-peeks` [smoke check](diagnostics.md#smoke-checks), also with the power peek off; a pet wants only its own; reduced motion plays nothing |
| Following | A slider on Home and on the Media tab followed while you move it and not while it moves by itself, the way back after 800 ms, a card dragged in edit mode and the pet staying on it, the way back when edit mode ends, a tab switch in between, reduced motion |
| Media | Initial, intermediate, interrupted and final angles, no cover, an unknown length, reduced motion |
| Idle | No timer, movement or frame hook is left after a sequence, after following, or after the panel opened and closed. None costs the same as before pets |
