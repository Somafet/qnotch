# Shared product principles

QNotch puts a small status surface at the top of a display and opens a panel on demand. This document applies to both platform designs. [ARCHITECTURE.md](../ARCHITECTURE.md) contains the current Windows implementation contract; [SPEC.md](../SPEC.md) retains the original Windows design.

## Modules and behavior

- The shell owns window behavior, focus, layout, and navigation. Modules own their state, providers, views, and settings.
- The common extension concepts are cards, tabs, status segments, search sources, and settings sections. Keep identifiers stable when interoperability requires it; controls and OS APIs can differ.
- Disabled modules do not start providers or background work. A feature's presence on one platform does not imply availability on the other.
- Missing data has an explicit unavailable state. Do not render unavailable values as zero or imply access the OS does not provide.
- Preserve user focus unless they explicitly summon input. Honor reduced motion and support keyboard navigation and accessible control names.

## Resource use and data

- Prefer OS events, coalesce bursts, and avoid publishing unchanged state. Sampling exceptions must be justified by the platform API.
- Hidden content does not keep unnecessary animations, layout, or provider work alive. Background work must not block input.
- Bound caches and histories, decode images at useful sizes, and stream large transfers.
- Keep data local by default. Explain outbound requests, make optional network features switchable, and store secrets in the platform credential store.
- Document per-platform targets and measured results separately. Include the version, hardware, configuration, interval, and measurement method. Do not copy Windows renderer, JIT, or working-set techniques into the Mac contract.

## Compatibility fixtures

[UI conventions](ui-conventions.md) sorts differences between the two apps into contract, look and capability, and lists the platform terms, shared patterns and deliberate differences. [Settings](settings.md) defines the shared settings rows and their wording. [Interface language](localization.md) defines the Language setting, the shared translation catalogs in `locales/` and the string ids; both platforms implement it, except the Mac Calculator's own texts (see its known gaps). [Drop screen](drop-screen.md) defines the screen for files dragged onto the notch. [File tray](file-tray.md) defines pasting copied files into the tray. [Notch position](notch-position.md) defines moving the notch sideways and where it stays. [All displays](all-displays.md) defines showing the notch on every display with one panel; both platforms implement it, without per-display game mode yet. [Hide from screen sharing](screen-capture.md) defines the setting that leaves the notch out of screen sharing, recordings and screenshots; both platforms implement it. [Battery peeks](battery-peeks.md) defines the peeks for plugging in, unplugging and a low battery; Windows and macOS implement them. [Onboarding](onboarding.md) defines the first-run tour both platforms implement. [Media](media.md) defines now playing: Windows follows every app's media session, macOS the app macOS elects through a bundled adapter, with Music and Spotify as its fallback. [Diagnostics](diagnostics.md) defines the snapshot, smoke-test, measure and debug-channel tooling both platforms provide; `scripts/check-snapshots.mjs` validates either platform's snapshot output. [Headphones](headphones.md) defines Bluetooth headphone battery and connection, with more detail for AirPods; both platforms implement it. [Panel tabs](panel-tabs.md) defines switching tabs with a sideways swipe; both platforms implement it. [Themes](themes.md) defines the Style setting, the built-in styles in `themes/`, glass styles, the theme file users can import and export and the theme collection they can install. [Picture themes](picture-themes.md) defines styles with pictures, which come in a collection; Windows implements them, macOS not yet. [AI usage](ai-usage.md) defines the pace line and the in-use dot of the usage views, and [Agents](agents.md) what a working session's row says it is doing; both are contracts for both platforms. [Extensions](extensions.md) is a draft contract for user-installed providers: protocol 1 adds views, and pixel surfaces follow in the next revision; neither platform implements it yet.

[release-tags.json](../tests/fixtures/release-tags.json) defines the reserved publishing channels. Repository tests consume every case; Windows updater tests consume valid Mac cases to prove those tags do not become Windows updates. Publishing accepts a narrower stable Windows tag format than the existing updater's historical parser, which remains unchanged.

[The notification reference](../docs/notifications.md) documents the released Windows protocol. A Mac implementation can reuse portable payload semantics, but must document its own CLI and local transport before claiming compatibility. Setup-code portability and cross-platform feature parity are not established by this preparation.
