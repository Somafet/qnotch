# Action analytics, schema 1

QNotch Windows and Mac use explicit `qnotch_action` events. The versioned [catalog](../tests/fixtures/analytics/catalog-v1.json) defines fixed module/action pairs, targets, surfaces and outcomes. Native module ids `timer`, `note`, `filetray`, `colorpicker` map to `pomodoro`, `notes`, `files`, `color_picker` in analytics. The catalog is a union, not a claim of platform feature parity. Every module id (after that mapping) is a catalog target, so the lifecycle `modules` list and tab, card and feature events can name it; each platform's checks fail when a module is missing. A new module adds its id to the catalog and to both platforms' target lists.

Every event has a generated UUID, capture timestamp and top-level `distinct_id`. Properties are `schema_version`, `platform` (`windows`/`macos`), `app_version`, `module`, `action`, `surface` (`ui`, `hotkey`, `cli`, `tray`, `onboarding`, and `gesture` for a [swipe between tabs](panel-tabs.md#identifiers-and-checks)), `outcome` (`requested`), `install_id`, `identity_source` (`codex`, `claude`, `anonymous`) and `$process_person_profile: false`. Optional `target` must be in the fixed catalog; optional `enabled` is boolean. There is no arbitrary property bag or text/value field.

`requested` means an action was invoked. Dialog cancellation, remote rejection or OS failure may follow; this event never claims completion. A debounced note save records the save attempt, without text. Periodic refresh, provider observations, property bindings, rendered views and timer ticks are not user actions. Passive modules can have feature/presentation settings without their own action events.

Continuous controls record one action per gesture, not per step: volume changes, timer duration changes (a wheel spin through the minutes), Mac media seeking and the settings sliders (hover delay, close delay and game mode opacity, plus the game bar's height and position on Windows). Calls for the same action and target less than 1.5 seconds apart belong to the same gesture. Windows `agents/cli_hook` records the first hook of each agent session since the app started, not every hook call. `agents/connect`, `agents/disconnect` and `agents/cli_hook` carry the agent as `target`: `agents_claude` or `agents_codex`. The welcome tour's Connect step uses the `onboarding` surface on both platforms: an agent's Connect, and the Weather row's `search` and `select_place`. Setting a place there is setup, not use of the Weather module. When the Weather module is already running (the tour reopened from Settings), the module records `select_place` itself, with `ui`, and the tour adds nothing. Known gap: the tour's feature switches (`onboarding`/`change_feature`) use `onboarding` on Mac and `ui` on Windows, and only Mac records `change_login`. A Mac GitHub sign-in records `cancel_connect` only when a sign-in in progress is cancelled, not when its view closes.

The Windows Theme row (`theme`), the Accent color swatches (`accent`) and the Style tiles ([Themes](themes.md#choosing-a-style)) record `settings`/`change` only when the value changes: clicking the option that is already selected records nothing.

## Lifecycle event

`qnotch_active` says that QNotch is running, whether or not anyone touches it. It is sent once per launch, after the modules start (after the first-run tour, if one runs), and once per new UTC day while the app keeps running. Its fixed values are in the catalog's `lifecycle` section. Properties are the shared `schema_version`, `platform`, `app_version`, `install_id`, `identity_source` and `$process_person_profile: false`, plus:

| Property | Values |
| --- | --- |
| `reason` | `launch`, or `day` for a new UTC day while running |
| `channel` | Windows: `store` (MSIX), `winget`, `scoop`, `chocolatey`, `zip` (self-contained download), `exe` (framework-dependent download), `source` (not a tagged release build). Mac: `direct` (release build), `source` |
| `modules` | Enabled modules as sorted catalog targets. Windows reports the modules this start runs; Mac reads them at each event, because Mac module changes apply live |
| `style` | The [style](themes.md#tiles) that shows, read at each event: `default`, a built-in style's saved value, `liquid-glass` (also while Frost stands in for it), `custom` for an imported theme file or `collection` for any theme of an installed collection. Never a name, a color or a collection theme's place |
| `previous_exit` | `launch` only: `clean` (the last run quit normally), `unclean` (it ended without its normal exit: a crash, a forced stop or power loss), `none` (no record) |

Package-manager channels are recognized locally from the executable's install folder; the path itself is never sent. Release builds are marked at build time: Windows tag builds on GitHub Actions, Mac builds given `QNOTCH_VERSION`. `previous_exit` comes from a one-word local file, `analytics-run-state` in the data directory, written `running` at launch and `exited` at a normal exit. Signing out, restarting or shutting down Windows or the Mac is a normal exit: Windows writes `exited` when the session ends, because the process can be stopped before its exit cleanup runs. It is written only while analytics is enabled. Both arm one one-shot timer for just after the next UTC midnight; Windows re-arms it at least once an hour, since its timers do not count time asleep, and runs it every 10 seconds only while events wait to be delivered.

## Quit question (Windows)

A new Windows install is asked once, when the user quits, for the main reason. The question appears only when the install's first run was less than 7 days ago, it was never asked before, analytics is enabled (the local preference and the environment override, with delivery configured), the run is a normal one (not `--snapshot`, `--smoke-test`, `--measure`, `--debug-control` or read-only) and the shell is not in game mode. It never follows another exit: sign-out or shutdown, Restart now, an update install, the debug channel's `quit`, a second instance leaving or a crash. Only the two quit commands a user chooses ask: the tray menu and Settings, About. An install from before the question has no recorded first-run date and is never asked.

Choosing an answer, Skip, Esc or closing the dialog records `shell`/`quit_reason` with the same surface as the `quit` that triggered it (`tray` for the tray menu, `ui` for Settings), then quits. The one exception is a fix picked in [Fixes](#fixes-second-step), which keeps QNotch running. `quit` is unchanged: it counts the command, also when a fix then keeps QNotch running. The `target` is one of seven fixed ids and nothing else: `quit_in_the_way` (It gets in my way), `quit_not_useful` (Nothing in it I'd use), `quit_missing_feature` (It's missing something I need), `quit_not_working` (Something didn't work), `quit_just_trying` (Just having a look), `quit_back_later` (Closing it for now, I'll be back) and `quit_skipped`. The first step has no text field. Every way out of the dialog quits, except a picked fix. The first-run date and the asked flag are local `GeneralSettings` values, excluded from setup codes. The Mac has no such question.

### Optional feedback (second step)

Three answers allow an optional note. The same window shows the following heading and prompt. When there are settings to offer for **It gets in my way**, the box appears with the [fixes](#fixes-second-step) instead.

| Answer | Heading | Prompt | Control prefix | Event property |
| --- | --- | --- | --- | --- |
| It's missing something I need | What's missing? | What did you need QNotch to do? | `quit-reason-missing` | `missing_feature` |
| Something didn't work | What went wrong? | What were you trying to do, and what happened instead? | `quit-reason-not-working` | `quit_feedback` |
| It gets in my way | When did QNotch get in your way? | What were you trying to do? | `quit-reason-in-the-way` | `quit_feedback` |

For the standalone question, append the following suffixes to the control prefix:

| Part | Wording or behaviour | Automation id |
| --- | --- | --- |
| Text box | One box, wraps to three lines, at most 200 characters. Enter sends. Focused when the step opens | `-text` |
| Fine print | Sends what you type with your answer. Leave out anything personal. | |
| Skip | Link button, left of Send | `-skip` |
| Send | Accent button, last in the footer. Disabled while the cleaned note is empty | `-send` |
| Close | The same top-right close button as the first step | `quit-reason-close` |

The step has no Back button. The first step says "Sends your answer or that you skipped. Notes are optional."

Send records the chosen `quit_reason` once with its original target and the one property in the table. Trim the note, collapse each run of whitespace or control characters to one space and cut to 200 UTF-16 units without splitting a surrogate pair. Skip, Esc and all other ways of closing keep the chosen reason and discard any draft. Every way out of the standalone step quits. No other events or targets accept free text. Never log the note locally.

### Fixes (second step)

Choosing **It gets in my way** does not quit at once. The same window widens and switches to a second step with the settings that get the pill out of the way, as a row of cards. Each card is a toggle button with a small animated picture of what it does. **Keep using QNotch** applies every card that is on, closes the window and keeps QNotch running.

| Part | Wording or behaviour | Automation id |
| --- | --- | --- |
| Heading | Keep it out of your way | |
| Prompt | Turn on what helps. You can change it back in Settings, General. | |
| Shrink to a thin line | "The pill rests as a thin line at the top edge of the screen." Turns on [Shrink to a thin line](notch-position.md#the-thin-line-windows). Shown while that is off | `quit-fix-thin-line` |
| Stay out of the way | "The pill moves aside for tabs and buttons under it." Turns on [Stay out of the way](notch-position.md#setting-stay-out-of-the-way-windows). Shown while that and the thin line are off | `quit-fix-make-room` |
| Open only on click | "Moving the pointer over the pill no longer opens the panel." Sets [Open on](settings.md#general-opening-and-closing-the-panel) to Click. Shown while it is Hover | `quit-fix-open-on-click` |
| Tip | You can also drag the pill sideways, out of the way. | |
| Optional note | When did QNotch get in your way? (optional) | `quit-reason-in-the-way-text` |
| Fine print | Sends your answer, changes you apply and any note you send. Leave out personal details. | |
| Quit anyway | Link button in the footer, before the accent button | `quit-fix-quit` |
| Keep using QNotch | Accent button, last in the footer. Disabled until a card is on | `quit-fix-keep` |
| Close | The same top-right close button as the first step | `quit-reason-close` |

- The cards sit side by side in the order above, equally wide and tall: the picture on top, then the name with a check mark circle, then the description. A card that is on has an accent outline and a filled check mark. A setting that is already in effect has no card. With no cards left, show the standalone question and omit `fix`.
- All cards start off. Any number can be on, except that **Shrink to a thin line** and **Stay out of the way** turn each other off: the line already stays clear of what is under it.
- Turning a card on changes nothing yet. Keep using QNotch changes the settings, as their Settings rows do, and they apply at once. It records no `settings`/`change`.
- Quit anyway, Esc, the close button and any other close quit and apply nothing, whatever is on.
- The optional note uses the same limit and cleaning as the standalone question. With a nonempty note the two actions read **Send and quit** and **Send and stay**. They also include the note as `quit_feedback` on the same event. Clearing the box restores the usual actions. Esc and all other ways of closing discard the note and apply nothing. The step has no Back button.

Each picture is the top of a screen with browser tabs and the pill, without words. It loops while the step is open:

| Card | Loop | Still picture |
| --- | --- | --- |
| Shrink to a thin line | The pill covers a tab, shrinks to the line, and the pointer clicks the tab that was under it | The line, and the pointer on the selected tab |
| Stay out of the way | A tab opens under the pill, the pill glides aside, and the pointer clicks the tab | The pill beside the tabs, and the pointer on the selected tab |
| Open only on click | The pointer rests on the pill and leaves, and nothing opens; it comes back and clicks, and the panel opens; a click outside closes it | The open panel with the click on the pill |

With [reduced motion](ui-conventions.md#motion) the still pictures show instead. Only opacity and transforms animate, and everything stops when the window closes.

Closing this step records one `quit_reason` event with `target` `quit_in_the_way`, `fix` and, when the user sends a note, `quit_feedback`. The value of `fix` is `none` (quit anyway) or the cards that were on, in the order above and joined by `+`: `thin_line`, `make_room_for_tabs`, `open_on_click`, `thin_line+open_on_click` or `make_room_for_tabs+open_on_click`. Only this target allows `fix`. Omit it when no cards were offered. A later quit does not ask again.

## Privacy and identity

Apart from the [optional feedback](#optional-feedback-second-step) a user chooses to send when quitting (`missing_feature` or `quit_feedback`), no paths, names, titles, clipboard, notes, searches, terminal input/output, file metadata, account names, raw account ids, credentials, JWTs, notification text, token material or arbitrary errors enter payloads. Token reveal/copy events contain only the fixed action. No identify/person updates, autocapture, pageviews, exception capture, session recording or replay are enabled.

Identity adapts T3 Code commit `32ecd71726fee16f335484c1f95cbce126d461f6`: SHA-256 of Codex `tokens.account_id`, otherwise Claude `userID`, otherwise the persistent random install UUID. `install_id` is always SHA-256 of that UUID. Codex Team accounts can share a distinct id; the install hash distinguishes installations. Missing, malformed or API-key-only provider files fall through. Only the selected identifiers are read locally and hashed; tokens are never sent. [Synthetic hash vectors](../tests/fixtures/analytics/identity-v1.json) are consumed by platform tests. These are pseudonymous identifiers, not a claim of anonymous people.

Analytics is enabled by default through a local preference. `QNOTCH_TELEMETRY_ENABLED=false` overrides that preference; UI cannot override the environment. The **Share usage data** control is last in General. Disabling clears queued events and cancels active delivery; previously delivered events cannot be withdrawn. Re-enabling starts a fresh queue. The preference is excluded from setup codes.

Identity is read when the first event of a run is recorded, which is now the launch event. Diagnostics, snapshot, smoke, measurement and debug-control runs never initialize analytics transport, read provider identity, create the install id or write the run-state file. CLI invocations are recorded by the running app's receiving boundary, so diagnostic CLI children cannot independently initialize telemetry.

## Configuration and delivery

Each platform embeds `analytics-config.json` with public project-token `key` and `host`. The supplied QNotch public ingestion token is configured on both platforms with EU host `https://eu.i.posthog.com`. Normal users need no environment variables. Releases must embed the config inside the existing executable/app bundle; do not add ZIP entries or change Windows release names.

`QNOTCH_POSTHOG_KEY` and `QNOTCH_POSTHOG_HOST` override bundled values. Configure only public project tokens (`phc_`), never a personal API key. Windows enforces the token prefix; Mac requires a nonempty token and leaves authentication validation to ingestion. Both require HTTPS destinations without credentials, query or fragment. Missing configuration or a rejected destination disables delivery and identity work. Never borrow T3's destination/key or invent a project. Do not test real ingestion without an authorized QNotch project destination.

Native HTTP POST to `/batch/`, at most 20 events per request, 10-second partial-batch delivery interval, 10-second request timeout, bounded in-memory queue of 1000 (Mac may also have up to 20 in flight), UUIDs/timestamps retained across retries. Windows checks periodically; Mac schedules only while work is pending and immediately drains full successful backlogs. No queue is persisted to disk. Retry delay is half-to-full jitter over exponential 2 seconds to 5 minutes. A failed batch is retained at most 30 minutes. HTTP 400/401/413 drop that batch; other failures retry. Sends are serialized, redirects are disabled and exit attempts a best-effort flush. This follows T3's explicit transport approach without a new runtime SDK.

## Windows action inventory

The [source-site inventory](../tests/fixtures/analytics/windows-sites.json) records literal capture locations; the runtime allowlist is independently tested against the shared catalog. Capture is at explicit action callbacks or module command boundaries, not a generic click listener.

| Area | Action boundaries |
| --- | --- |
| Shell | User summon/hover, tab choice, settings navigation, pin/edit controls, card visibility/size/order, tab order, notch positioning, tray actions, game-mode overrides, manual update checks/install/release notes, quit, and the first-week quit reason (`quit_reason`, see [Quit question](#quit-question-windows)) |
| Onboarding | Next/back/skip/finish, feature choices, account setup callbacks |
| General/settings | Display, timing, pin/login/telemetry preferences, setup copy/check/apply, theme/accent/profile, style choice and import (theme file or collection, see [Themes](themes.md#privacy)), sound choice/preview/reset, shortcut change/reset, feature enablement/presentation |
| Media | Play/pause, next/previous, session choice, seek; no playback or timeline observations |
| Clipboard | Copy, pin, remove, clear, persistence setting; no captured clipboard observation |
| AI | Launch/slots, custom apps, provider choices, account selection/rename, explicit usage refresh/scan; background usage polling silent |
| Agents | Show, dismiss, stop process, hook connect/disconnect and first received CLI hook per agent session, each with the agent (`agents_claude`, `agents_codex`) as target; no transcript/tool contents |
| Notes | Debounced save attempt; single note on Windows, no fabricated multi-note actions |
| Files/phone share | Add/drop/paste/open/reveal/remove/clear/export, copy path action, share open/back/start/stop/extend/link copy/select all/none/reveal received; no paths or names |
| Devices | Add a computer, pair, confirm or cancel the number, send files or text, cancel a send, remove, and the sharing/receive/notes/clipboard switches ([list](devices.md#analytics)); nothing for discovery, incoming content, sync or results |
| Notifications | Invoke/dismiss/clear/mute, test/token renewal/copy, settings, external command receipt; no automatic alerts/read tracking |
| Timer | Start/pause, user duration/reset through duration command, one per wheel gesture; no ticks/completion events |
| Color picker | Pick and copy result/recent color; no color value |
| Weather | Explicit search/place selection/forecast opening/refresh, units/pill settings; no periodic forecast traffic |
| Scheduled | Enable/pause and remove; no periodic Task Scheduler enumeration |
| Volume | Volume change, one per drag/wheel/key gesture, and mute invocation; OS volume observation silent |
| Terminal | New session, submit/copy/paste invocation; no keystrokes/commands/output |
| Stats/capture | Passive OS observations only; module and presentation choices are captured by shell settings |

Mac-only actions in the union include Quick Look, multiple-note management where available, login-items UI and native updater choices. Windows does not fabricate them. File tile selection and token reveal are cataloged for Mac; Windows phone sharing uses its explicit all/none selection controls and has no reveal-token control.

Coverage inventory is source-level evidence, not proof every OS integration succeeded. Platform tests validate delivery/identity/consent/privacy. A single synthetic batch using app version `validation` was accepted by the configured EU endpoint with HTTP 200 and `{"status":"Ok"}` on 2026-10-30. This verifies endpoint acceptance, not downstream dashboard visibility; no analytics query credential was provided. See [Windows verification notes](../docs/windows/analytics.md).
