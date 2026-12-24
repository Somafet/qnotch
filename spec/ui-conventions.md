# Cross-platform UI conventions

Both apps build the same product with native controls. When a feature exists on both platforms, every difference between the two belongs to one of three kinds:

| Kind | Rule | Examples |
| --- | --- | --- |
| **Product contract** | Must match | Which controls exist, when they show, hide or are disabled, what they do, the order and placement of actions, and the wording (with the platform terms below swapped in) |
| **Platform look** | Follow the platform | Control types, fonts, sizes, spacing, grouping and dividers, button capitalization |
| **Platform capability** | Record it | A feature or concept that exists on one platform only |

A difference that is not a platform term or listed under [Deliberate platform differences](#deliberate-platform-differences) counts as a contract difference. Fix it, or add it to that table with the reason. Contracts for specific surfaces live next to this file, for example [Settings](settings.md) and [Drop screen](drop-screen.md).

## Platform terms

Shared wording uses these placeholders. Everything else in a contract's quoted text is the same on both platforms.

| Placeholder | Windows | macOS |
| --- | --- | --- |
| `{surface}`, the collapsed QNotch at the top of the display | pill | notch |
| `{escape}` | Esc | Escape |

Button labels follow each platform's capitalization: sentence case on Windows ("Apply and restart"), title case on macOS ("Apply and Restart").

## Shared patterns

- **Caption strip.** A tab can start with one muted line. State or hints go on the left ("4 devices · Updates automatically"), and the strip's actions go on the right. When a notice or empty state takes the place of the tab's content, the text goes empty and the actions stay. Terminal and Taildrop use it. On macOS their captions share a 20 pt row with an 8 pt gap before the body, even when only Refresh remains.
- **Link buttons.** These are small text actions with no fill at rest, in the accent color, with a lighter accent on hover. They are implemented as `LinkButton` on Windows and `HoverButton` with style `.link` on macOS. Do not make a grey link.
- **Settings follow the system's light or dark look on macOS.** The panel is always dark, so its accent and text colors can be unreadable on a light Settings window. In Settings, use system colors: link buttons take the system link color, and a primary button the system accent. Text needs a contrast of at least 4.5:1 in both looks. Where a system link color misses that on the window background, as on macOS 15 in the light look (4.45:1), mix in just enough of the label color.
- **Disclosure rows (macOS; Windows uses `Expander`).** The whole row, triangle and title, is one button with one accessibility element that reports expanded or collapsed. Opening and closing changes only that section: the triangle turns and the section grows or shrinks together in about 180 ms, and a click midway reverses from where it is. With reduced motion the section fades in 120 ms and the triangle changes at once.
- **Action placement.** Actions sit at the trailing (right) end of their row, strip or banner.
- **Hide, don't disable, options that don't apply.** An option that does nothing in the current mode is hidden. It comes back as soon as the mode changes, and its saved value is kept. Disable only an option that applies but cannot be used right now, such as Share usage data when the environment turns telemetry off.
- **Descriptions match the current mode.** A description says what the option does now. When a mode change changes that, swap the text; don't add "Not used with …".
- **Panel header date.** The line under the profile name shows the short date ("Wed, Nov 25"), so it fits beside a full tab strip ([Room in the header](panel-tabs.md#room-in-the-header)). Both apps format it in the [interface language](localization.md). On Windows, a date that still runs out of room ends with an ellipsis.
- **Concentric corners.** A rounded card that sits in a corner of a rounded container keeps the same gap to both edges of that corner, and its radius is the container's radius minus the gap. Its content clip is the card's radius minus its border. In the open panel, a surface that fills a tab (the Home card grid, the Calculator sheet, the Files tray, its drop zones and phone-sharing list, the Terminal) sits 12 from the panel's sides and bottom, Home cards are 12 apart, the panel's bottom corners have radius 26, and those cards have radius 14. Captions and headers above such a surface keep the tab's text inset. List rows and tiles that scroll or sit away from the bottom corners keep the text inset too. Windows defines these numbers once in `PanelMetrics`.
- **Colors from elsewhere.** Some colors on a card are not the app's: a program's text in the Terminal, another app's icon. They must be readable on a light card too, in every light [style](themes.md). Nothing here is a setting.
  - **Terminal text.** Programs pick colors for a dark screen, and on a dark card they keep them. On a light card, a program's text color on the card, and the app's own text on a background the program set, is mixed toward black or white (whichever stands out more from what is behind it) in steps of 0.05 until it reaches 4.5:1. A color that does already is not changed. Backgrounds are never changed. Where a program set both the text and the background, both stay: that is a picture made of blocks, or hidden text, as often as words.
  - **App icons.** An icon that is only a white or only a black shape, with no plate behind it, is drawn in the primary text color where it would be as light or as dark as what it stands on. Every other icon is drawn as it is.
- **Identifiers.** When both platforms give a control an accessibility identifier that checks or the debug channel use, it is the same string on both (for example `open-on`). [Diagnostics](diagnostics.md) lists the identifiers that checks rely on.

## Alignment

What the user sees is aligned: the drawn icon and the drawn capitals, not the box of a font or a control. These rules hold in every [style](themes.md), and "aligned" means the nearest whole pixel of the display, so at most half a pixel off. No style, theme or control has a correction of its own.

- **What counts.** For words it is the capitals: the middle between the baseline and the top of the capitals, or the baseline. A font's line box keeps room for descenders, so the capitals of a line that is centred by its box sit up to 1.5 low. For an icon it is the square it is drawn in, not the ink of that one glyph, so an icon that changes (play and pause) does not jump.
- **On a picture** (a [frame](picture-themes.md#frames) under a button, a key or a badge). Every icon and the words are centred between the picture's upper and lower slice, which is the face the user sees. Words in one frame all move by the same distance, so they keep their common line. Sides are not corrected.
- **In a row where only the selected item has a picture** (the tabs, the timer's presets), all items stand where the selected one does. Selecting one moves nothing.
- **On one line.** Words beside each other stand on one baseline whatever their sizes: "18:42" and "Paused", the contributions and the streak, a provider and "Updated 17:15", a count and the words on the button beside it, and everything in the collapsed `{surface}`. An icon beside words is centred on their line's height. A larger or taller thing in the row does not move the rest.
- **At the side of a column.** A frame, a fill or an outline that shows ends at the column's edge. A button that shows nothing but its icon ends with the icon there: it hangs over by the space beside the icon, which is half of the button's width less the icon's. That holds for mute, the weather link, GitHub's refresh and the timer's reset. Room kept for something that does not show now, such as a drop outline or a scroll bar, is outside the column.

Without a frame, the words on a button, in a tab or in a Settings row are still centred by their line box on both platforms.

## Motion

The shell's motion follows these rules on both platforms, each with its own animation system. The welcome tour has its own, richer contract in [Onboarding, Motion](onboarding.md#motion).

- **The keyboard is instant.** A keyboard shortcut (the toggle, a tab's shortcut, a feature's shortcut such as Search) and `{escape}` open, close and switch tabs with no animation. The pointer (hover, a click, a [swipe between tabs](panel-tabs.md), the tray or menu-bar item), an automatic open and the welcome tour's hand-off still animate, because the motion shows where the panel comes from.
- **Open and close.** The `{surface}` morphs into the panel and back: Windows opens in 240 ms with a slight overshoot and closes in 180 ms, macOS uses springs. A reversal midway continues from where the surface is. The surface changes its real size instead of scaling, so its corners keep their radius; this is the one shell animation that is not opacity or a transform. It is the same for every [style](themes.md). On Windows it follows the display's own refresh rate and does not jump when the first frame is late.
- **Tab switch.** The new tab fades in with a small move in about 150 ms, with no delay: up 6 on Windows, 14 toward the chosen side on macOS, where the previous body leaves immediately so the two never overlap. The Mac tab indicator follows the opening spring (0.38 s response, 0.8 damping ratio) and carries its motion through rapid selections. With reduced motion it lands immediately.
- **Press feedback.** Buttons scale to 0.97 while pressed: plain, accent and icon buttons, icon toggles and tab buttons. Text links, switches and full-width rows stay still.
- **Easing.** Entrances ease out. Exits that leave the screen may ease in, as on macOS; nothing the user waits for does.
- **Reduced motion** (the system setting, or QNotch's **Reduce motion**). No slides, scales, overshoots, loops or press scale. Changes are 120 ms crossfades: on open and close the shape changes at once and the arriving content fades in, and a new tab fades in without moving. Keyboard actions stay instant. The setting's description is "Replaces movement with quick fades. Always on when Windows animation effects are off." on Windows and "Replaces movement with quick fades. Always on when the macOS Reduce Motion setting is on." on macOS.

The website follows the same reduced-motion rule (colour and opacity changes stay as 120 ms fades) and applies hover styles only where a fine pointer can hover, so a tap never leaves one stuck.

## Deliberate platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Settings layout | Flat rows, no dividers | Grouped rounded boxes with dividers and [toolbar navigation](settings.md#section-navigation-on-macos), like System Settings | Look |
| Settings, General | Notch position (one spot or one per app, and Reset) | Show menu-bar icon | Capability |
| Where a moved notch stays ([Notch position](notch-position.md)) | One spot, or a spot per app | One spot per display | Capability |
| Moving the notch | Every display | Only displays without a camera housing | Capability |
| [Stay out of the way](notch-position.md#making-room-for-tabs-windows) | The pill slides off or tucks away from the tabs, buttons and other title bar controls of the windows under it; the welcome tour has a `tabs` step that shows it | No row and no tour step: the notch sits in the menu bar, above every app's tabs | Capability |
| [Shrink to a thin line](notch-position.md#the-thin-line-windows) | The pill can rest as a 5 DIP line all the time, not only when it has no room | No row: the notch sits in the menu bar or around the camera housing | Capability |
| [Liquid Glass](themes.md#liquid-glass-windows) | A style of its own after Frost, on Windows 11. It captures the display to bend what is behind the notch, and its tile's tooltip says so | No tile. Nothing on macOS captures the display for glass | Capability |
| Open hovered feature | Not yet | Available | Capability |
| [Swipe between tabs](panel-tabs.md#platform-notes) | Always on; a hovered panel gets swipes only while Windows scrolls inactive windows | Follows the system's Swipe between pages setting | Capability |
| What [Hide from screen sharing](screen-capture.md#platform-notes) leaves out | The pill and panel windows, the menus and tooltips opened from them, and the colour picker magnifier | The notch and panel windows. Menus, tooltips, the colour sampler loupe, the File tray share picker and drag images are system windows QNotch cannot set | Capability |
| Terminal text on a light card ([Colors from elsewhere](#shared-patterns)) | Mixed until it reaches 4.5:1 | Not yet. Default text is always near white and programs' colors stay as they are, so text is hard to read under a light [picture theme](picture-themes.md) | Known gap |
| App icons without a plate ([Colors from elsewhere](#shared-patterns)) | Windows gives some icons as a plain white or black shape, which is drawn in the text color where it would not show | Nothing to do: icons come with a plate of their own | Capability |
| Surfaces in the panel's bottom corners ([Concentric corners](#shared-patterns)) | Home grid, Calculator sheet, Files tray, its drop zones and phone-sharing list, Terminal card | Home grid, Calculator sheet and the full-tab placeholder card. The Terminal card ends above its status line, so its corners sit away from the panel's, and there is no rounded Files tray surface | Look |
