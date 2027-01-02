# Windows development

Run all commands below from the repository root on Windows x64 with the .NET 10 SDK. The solution still contains the Windows app only; Mac and website work do not require .NET.

## Build and regression checks

```powershell
dotnet build src/QNotch/QNotch.csproj -c Release -warnaserror
dotnet run --project tests/QNotch.UpdateTests -c Release
dotnet run --project tests/QNotch.PhoneShareTests -c Release
dotnet run --project tests/QNotch.DeviceTests -c Release
dotnet run --project tests/QNotch.OnboardingTests -c Release
dotnet run --project tests/QNotch.WindowsTests -c Release
dotnet run --project tests/QNotch.WindowsTests -c Release -- --conpty
```

The updater suite covers release selection, variant selection, checksums, executable validation, cancellation, replacement/recovery, and update settings. It consumes the shared release-tag fixtures to confirm Mac tags are ignored. The phone-sharing suite covers the existing transfer protocol. The onboarding suite covers when the welcome tour shows, what its choices write to `general.json`, and the GitHub device flow against canned responses, with no network.

The Windows suite covers Home size persistence and unsupported-size fallback, plus WPF layout bounds for Small and Medium Weather, Media and GitHub cards in live, empty, loading and error states in both themes. In Home, choose **Edit layout**, then drag a card's visible left or right edge anchor. Widths snap to supported sizes. Focus an anchor and use Left/Right or Home/End to resize with the keyboard. All cards offer Small (one column); Weather, Now playing and GitHub also offer Medium (two columns). Editing remains available with Reduce motion enabled.

The Windows suite also checks the [consumer CLI](cli.md), synthetic quota/transcript fixtures, pipe limits and WPF-free clients. CI runs the isolated normal-app lifecycle script too:

```powershell
./tests/QNotch.WindowsTests/Test-ConsumerCli.ps1 -Executable ./src/QNotch/bin/Release/net10.0-windows10.0.22621.0/win-x64/QNotch.exe
```

The [in-use dot](../../spec/ai-usage.md#in-use) of the AI usage views is part of the default suite. To check it alone, in a few seconds: `dotnet run --project tests/QNotch.WindowsTests -c Release -- --in-use`.

### Notch motion

Every style moves the notch through the same code and is drawn by the graphics card where there is one ([Performance rules](../../ARCHITECTURE.md#performance-rules-hard)). `--notch-motion` checks that alone (it is part of the default suite): the frame clock at 30 to 240 Hz, and a real notch window far outside every display in each bundled style, an imported one and Frost's fallbacks, opening, turning around, closing and tucking, with nothing left running and no capture. To measure it, see [`--liquid-motion --style`](#measure-motion).

### Picture themes

The default Windows suite checks [picture themes](../../spec/picture-themes.md) against the shared files in `tests/fixtures/themes/pictures/`. Two commands run on their own:

```powershell
$tests = "tests/QNotch.WindowsTests/bin/Release/net10.0-windows10.0.22621.0/win-x64/QNotch.WindowsTests.exe"
& $tests --picture-themes                # this part of the default suite, in a few seconds
& $tests --check-theme My.qnotchpack     # OK, or the first problem of a file and its place
```

`node scripts/theme-pack.mjs` makes a collection from folders ([Making one](../../spec/picture-themes.md#making-one)). To see it in every view, put it as `collection.qnotchpack` in an empty folder and take snapshots with `--style pack-1 --data-dir` and that folder.

### Liquid Glass

The default Windows suite checks [Liquid Glass](../../spec/themes.md#liquid-glass-windows) without any capture. These run on their own. None captures the screen, opens anything on a display or takes the focus:

```powershell
dotnet build tests/QNotch.WindowsTests -c Release
$tests = "tests/QNotch.WindowsTests/bin/Release/net10.0-windows10.0.22621.0/win-x64/QNotch.WindowsTests.exe"
& $tests --liquid-checks                    # the Liquid Glass part of the default suite; --software uses the software renderer
& $tests --liquid-evidence $env:TEMP/liquid # pictures and measurement.json: the shipped shader over made-up backgrounds, with Home, AI and Calculator; add --looks for only Home and the pill, in a few seconds
& $tests --liquid-window                    # the running glass with a made-up display, far outside every display
```

The checks also keep the glass inside the notch: at every moment of opening and tucking, nothing but a soft shadow may be drawn outside the outline WPF gives the notch, and a wrapper around it has to fail. Look at the pictures after a change to the shader; `material-*.png` are the glass alone, without text.

`--liquid-window` uses Windows' compositor, and so does `--liquid-motion` below. Both stop when `dwm.exe` restarts; do not repeat them then.

#### Measure motion

`--liquid-motion` measures how fluid opening and closing is, with Liquid Glass or in a normal style. It starts the whole app in its own process with every module and demo data, opens and closes the panel through the shell without keyboard, focus or pointer, and prints when each frame of WPF's content and of the glass reached Windows:

```powershell
& $tests --liquid-motion --times 10 --out $env:TEMP/motion.json  # a made-up display at 200%, one clear row of pixels on the real one
& $tests --liquid-motion --times 10 --video                      # with a moving picture behind the glass
& $tests --liquid-motion --times 10 --style default              # a style without it: default, midnight, lagoon, ember, orchid, graphite or frost
& $tests --liquid-motion --times 10 --style frost --scale 1      # at 100%; --plain is short for --style frost
& $tests --liquid-motion --times 10 --style default --software   # WPF's software renderer, as on a computer without a graphics card
```

With `--style` or `--plain` there is no glass, no capture and nothing left out of captures, and the run fails if any of it starts. Imported styles are refused: they are drawn by the same code, and a run reads no file of the user's. The first line and the JSON (`style`, `liquid`, `drawn_by`) say what was measured. Run one at a time.

It takes the clock of the first display at 200%, else the main one; `--display <n>` and `--scale <x>` choose another, `--trace` lists every frame. The columns: WPF's frames per action, the time between them, display refreshes that repeated a frame (`held`), layout to display (`raster`, `late`), glass frames, shapes no layout had (`stale`), the first frame after the request, how far the glass's lower edge was from the content's at each refresh (`apart`), and when it settled.

To see it on the real display, give it a data folder of its own and `--live`. It is a normal app then, with the real capture from the moment it starts, and seeds that folder with the Liquid Glass style when it has no `general.json`. Keep the pointer away from the notch:

```powershell
& $tests --liquid-motion --times 10 --debug-control --data-dir $env:TEMP/qnotch-motion --live   # the real capture, in memory only as always
```

`--debug-control` without `--live`, without a data folder or with `--plain`, `--style` or `--software` is refused before the app starts. Every run without `--live` has no capture to open at all.

`--liquid-capture-setup` makes the real capture's objects for the main display, prints its size and HDR white, and throws them away without starting a capture, so no picture is ever taken. The real capture itself has no automatic check. To look at it, publish, start QNotch through Explorer, and choose Liquid Glass in Settings, Appearance.

Never build this effect on the host backdrop (`CreateHostBackdropBrush`, `DWMWA_USE_HOSTBACKDROPBRUSH`) with a transform, and never patch the compositor: both crashed `dwm.exe` here.

## Snapshots

`--snapshot` follows [the shared diagnostics contract](../../spec/diagnostics.md). It does not open the interactive app or take the single-instance lock, so it runs next to a normal instance:

```powershell
src\QNotch\bin\Release\net10.0-windows10.0.22621.0\win-x64\QNotch.exe --snapshot snapshots
node scripts/check-snapshots.mjs snapshots
```

Without `--data-dir` (or `QNOTCH_DATA_DIR`) it uses a fresh temporary data folder and deletes it on exit. It loads every module with demo data: no network requests, no Credential Manager reads or writes, no autostart or update changes, a demo profile name.

- `--data-dir <path>`: the data folder to read (settings, logs); nothing is saved to it.
- `--only <patterns>`: only the views whose file name without `.png` matches, `*` for any run of characters, commas between patterns (`--only "tab-*,settings-general"`).
- `--appearance light|dark`: forces the theme (the positional `light` still works). Default: the system's.
- `--style <id>` (also for `--smoke-test` and `--measure`): the [style](../../spec/themes.md) of the notch, for example `lagoon`, and a `style: <id>` line in the report. `custom` reads `custom.qnotchtheme` from the data folder (pass `--data-dir`); without it the imported style is never read or shown. `pack-1` to `pack-8` read the installed collection, `collection.qnotchpack`, the same way, and `frost` shows the built-in glass style. A fullscreen app in front can turn on Game mode during a run; for stable pictures, put a `gamemode.json` with `{"AutoDetect":false}` in the test data folder. Default: Default, whatever is saved. An unknown id exits with 2.
- `--language <code>` (also for `--smoke-test`): renders in that interface language, for example `it` ([Interface language](../../spec/localization.md)), and adds a `language: <code>` line to the report. Default: English, whatever the saved or system language is. An unknown code exits with 2.

Every PNG is rendered at 2x and has a text outline with the same name (`.txt`):

| File | View |
| --- | --- |
| `pill.png` | The collapsed pill, idle, with the glance strip |
| `pill-peek.png`, `pill-running.png`, `pill-capture.png`, `pill-waiting.png`, `pill-agent.png` | The pill with a peek, a running timer, the mic and camera in use, an agent that needs you, agents working |
| `pill-game.png`, `gamebar-corner.png` | The game bar, and the bar clamped into the corner |
| `tab-<id>.png`, `tab-home-edit.png` | The panel on every tab, and Home in edit mode |
| `card-<id>.png` | Every registered Home card on its own |
| `settings-<id>.png`, `settings-<id>-end.png` | Every settings section, and the bottom of a page taller than the window |
| `onboarding-<step>.png`, `onboarding-features-ondemand.png` | Every welcome tour step, and the read-only Features step opened from Settings |
| `peek-headphones.png` | The pill with the Headphones case-open peek and the demo AirPods (a module's own `DemoState` view) |
| `peek-headphones-connected.png` | The pill with the Headphones connected peek of the demo AirPods: the earbud icon, the name and a battery ring at 70 |
| `quit-question.png` | The first-week quit question (Windows only) |
| `quit-question-missing.png` | Its what's-missing step, with the text box (Windows only) |
| `quit-question-not-working.png` | Optional note about what went wrong (Windows only) |
| `quit-question-in-the-way.png` | Optional note when all suggested settings are already in effect (Windows only) |
| `quit-question-fixes.png` | The same note with all three suggested settings, the first one on, and still pictures (Windows only) |
| `quit-question-fixes-note.png` | One suggested setting and an example note, with both Send actions at the narrowest width (Windows only) |

`snapshot.txt` starts with `version:`, `self-contained:` and, with `--only`, `only:` lines, then lists `<view>: ok` or `FAILED: <view>: <reason>` for each view; a failed view does not stop the others. The last line is `done` only when every view passed; the exit code is then 0, otherwise 1. Other output, such as the hotkey parse checks, goes to `snapshot.log`. `node scripts/check-snapshots.mjs <dir>` checks the report, that every PNG has an outline and every outline a PNG, the file names, the required views and the outline format. Inspect changed PNGs and attach them to UI pull requests. CI disables native runtime error dialogs, checks the exit code, applies a 120-second timeout, runs the checker and uploads `snapshots` even on failure.

If an old local build directory contains self-contained runtime files, a later framework-dependent build can pick up a stale local `hostfxr.dll`. Verify with a fresh output directory before diagnosing an app regression; CI starts from a clean checkout. Do not copy self-contained runtime files into the framework-dependent output.

For other parallel test runs, also set a unique `QNOTCH_INSTANCE` value. Only stop test processes you started, by PID.

## Smoke test

`--smoke-test <dir>` writes everything `--snapshot` writes (`--only`, `--appearance` and `--data-dir` work the same), then brings the real shell on screen at the top of its monitor for about 15 seconds and runs the contract's [smoke checks](../../spec/diagnostics.md#smoke-checks). It takes no single-instance lock, uses demo data and a temporary data folder like `--snapshot`, and without `QNOTCH_INSTANCE` names its own instance (`smoke-<pid>`), so its pipes and child processes never reach your normal QNotch:

```powershell
$env:QNOTCH_INSTANCE = 'smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$p = Start-Process src\QNotch\bin\Release\net10.0-windows10.0.22621.0\win-x64\QNotch.exe -ArgumentList '--smoke-test', "$PWD\smoke" -PassThru
$p.WaitForExit(); $p.ExitCode
node scripts/check-snapshots.mjs smoke
```

The report is `smoke.txt`: the snapshot lines, then `check <name>: ok`, `check <name>: skip: <reason>` or `FAILED: check <name>: <reason>`, and `done` last only when every view and check passed (exit 0, otherwise 1). Details per check go to `smoke.log`, the app log is copied as `qnotch.log`. The checks drive the shell through its own methods and key handling (the hover dwell, the `toggle` and `search` shortcut actions, Escape and Return routed to QNotch's own windows, `CardLayout.Move`, the `panel-pin` toggle) and never move the pointer or send keystrokes to the desktop; they assert on what Windows reports: the window rectangle against the monitor, the foreground window, keyboard focus.

| Check | On Windows |
| --- | --- |
| `placement` | Window and pill top center of the chosen monitor (DIPs), 760 x 430 window, 38 DIP pill |
| `all-displays` | Turns All displays on with the connected displays: one surface at the top edge of each, a satellite press moves the panel to its display, turning it off removes the satellites. With one display: `skip: one display` |
| `thin-line` | Turns Shrink to a thin line on (with All displays, when two are connected): every pill is 5 DIPs tall at its own spot, a peek shows at full height, resting on the line opens the panel only after 400 ms, the panel closes back into it, and it is still the line after the game bar. Turned off, the pills are back |
| `hover-keeps-focus` | The hover path opens the panel; the foreground window stays the other app's |
| `hotkey-toggle`, `hotkey-search` | The shortcut actions open the panel with the keyboard (Search with focus in `search-field`) and toggle closes it again, handing the foreground back. Windows lets a process take the foreground only in some cases (the real hotkey qualifies); when it refuses, the check reports a skip saying so |
| `escape-collapses` | Escape through the window's key handling closes the panel and releases the keyboard |
| `module-disabled` | A child process (`--smoke-test <dir> --smoke-probe notifications`) boots with Notifications off and lists the modules it created, every registry id and every AutomationId it built: nothing of the module may appear |
| `module-toggle` | Skip: modules apply on restart on Windows |
| `open-on-click` | With Open on Click, the hover path opens nothing; a press and release on the pill (raised through its mouse handlers) opens the panel with the keyboard, and the pointer leaving does not close it |
| `edit-mode`, `pin` | The pointer leaving does not close the panel; a card move is saved (`general.json` as the read-only store would write it) |
| `card-sizes` | Every card supports Small; edge drags snap in both directions, cancel restores the original size, UI Automation reports supported sizes, the same body is retained, saved sizes reload, and cards do not overlap. Resize anchors appear only in edit mode |
| `notify-cli`, `notify-transport` | The real `QNotch.exe notify --action ... --wait` answered through the module; a raw pipe request and dismiss. Only the pipe starts, never the HTTP endpoint or its token |
| `agents-hook` | The real `QNotch.exe agent` hook sends a prompt event; the board shows the session working |
| `headphones-peek` | A simulated connect with a battery peeks "Smoke headset" with a ring at 80, and one without peeks "Connected" and no ring; the shared `case-open-left-sends` fixture opens the demo AirPods' case and peeks its line; with two same-model senders only the stronger one's state counts and the weaker one's open case peeks nothing. Read-only: no device watcher or scan |
| `game-mode` | Forced on: the bar shows, `TryOpenPanel`, `OpenPanelWithKeyboard`, the toggle and hover do nothing; back to Auto |
| `tab-swipe` | Posts wheel messages to QNotch's own window (the pointer does not move): one tab per sideways gesture whatever its travel, nothing past the ends, with a button held or in edit mode; vertical drift never reaches the content and a vertical gesture reaches it whole; a swipe through every tab of a hovered panel takes no keyboard; over an overflowing Calculator sheet strip the strip scrolls |
| `accessible-names` | Every interactive control line in every outline written has a name |
| `onboarding` | No tour opened by itself; one opened on demand (off screen, settings copied) steps through every step with Return and finishes; another skips with Esc |
| `quit-fixes` | Off-screen quit dialogs check that Send keeps the note, Skip and close discard drafts, and the original reason survives. With fixes, check which cards appear, their exclusion rules, button states, loop cleanup, quitting or staying with a note, the standalone question when no fixes apply, and an open General page following the changes |
| `debug-channel` | No debug pipe in the run; a private one opened in process answers `ping`, `state`, `select-tab`, `outline`, an unknown command and `close` as documented |

When game mode detection sees a fullscreen app in front at the start, the checks that take the foreground (`hotkey-toggle`, `hotkey-search`, `escape-collapses`, `open-on-click`, `debug-channel`) skip rather than interrupt it. CI runs the smoke test after the snapshot (240-second timeout, the checker, `smoke` uploaded even on failure).

## Measure

`--measure <dir>` writes `performance.json` ([contract keys](../../spec/diagnostics.md#measure) plus `cpu_model`, `logical_processors`, `cpu_seconds`, `cpu_percent_one_core_ticks`, `private_bytes_start`/`_end`, `gc_heap_bytes_end`, `busiest_threads`, `warmup_seconds` and `modules`) and exits 1 when a limit fails. It boots like a normal start (early modules before the first frame, the rest and Game mode at startup idle, the post-startup `MemoryTrim`) with every module on, demo data, read-only settings, no tray icon, hotkeys or network, the window off screen and the panel collapsed. It waits 15 s after startup idle, then measures 30 s (`QNOTCH_MEASURE_SECONDS`, 10 to 600, measures longer; the first minute after startup still includes cold caches and the startup trim faulting pages back in, so a 300 s run gives a steadier figure than one 30 s run):

```powershell
$p = Start-Process src\QNotch\bin\Release\net10.0-windows10.0.22621.0\win-x64\QNotch.exe -ArgumentList '--measure', "$PWD\perf" -PassThru
$p.WaitForExit(); Get-Content perf\performance.json
node scripts/idle-targets.mjs perf   # against the advertised 0.08% and 42 MB; a miss does not fail
```

CPU comes from `QueryProcessCycleTime` (exact cycles) over a calibrated cycle rate; `Process.TotalProcessorTime` is kept as `cpu_percent_one_core_ticks` (sampled on the 15.6 ms clock tick, so noisy at idle). `busiest_threads` lists the threads that used the most CPU over the interval, in exact cycles: `ui` is the dispatcher thread, and others go by their thread description where they have one, such as `.NET TP Worker` or `QNotch stats`. `limits` holds the [hard rules](../../ARCHITECTURE.md#performance-rules-hard) it can measure: `idle_cpu_percent_one_core` at or under 0.1 while collapsed and `resident_bytes` (working set at both ends) under 80 MiB. Demo data means modules that honor read-only settings start no providers, so the number covers the shell, the stats sampler and the clock rather than live media or clipboard work. Close other busy apps first; foreground changes and display events wake the shell. Measure is local only: a shared runner's numbers say nothing about the app.

## Debug channel

`--debug-control` starts the normal interactive app (single-instance mutex and all) plus the [debug channel](../../spec/diagnostics.md#debug-channel): the named pipe `\\.\pipe\QNotch.Debug.<QNOTCH_INSTANCE>` (`QNotch.Debug` without the variable), created for the current user only. It opens once the shell and every module are up. Without the flag there is no pipe and no thread; `--snapshot`, `--measure` and settings never open it, and `--smoke-test` opens only a private one in process for its `debug-channel` check.

Start a test instance with its own data folder and instance name. This is the one interactive instance an agent may launch directly (see [Windows agent instructions](../../src/QNotch/AGENTS.md)). A `--debug-control` run never opens the welcome tour by itself (the `onboarding` command does); otherwise it is the normal app, network and updates included. Pre-seed `general.json` so it boots straight to the pill with no Updates prompt and no update check:

```powershell
$env:QNOTCH_INSTANCE = 'test-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$data = Join-Path $env:TEMP "qnotch-$env:QNOTCH_INSTANCE"
New-Item -ItemType Directory -Force $data | Out-Null
'{ "UpdateChecksChoiceMade": true, "CheckForUpdates": false }' | Set-Content (Join-Path $data general.json)
$exe = 'src\QNotch\bin\Release\net10.0-windows10.0.22621.0\win-x64\QNotch.exe'
$app = Start-Process $exe -ArgumentList '--debug-control', '--data-dir', "`"$data`"" -PassThru
```

Then drive it with the `debug` verb from a shell with the same `QNOTCH_INSTANCE`. It sends one request and prints the result as one line of JSON on stdout, or `{"error": "…"}` on stderr (also for exit codes 3 and 4). Capture the output in PowerShell (`| Out-String`) so it waits for the GUI executable:

```powershell
& $exe debug ping | Out-String
& $exe debug state | Out-String
& $exe debug select-tab --id search | Out-String
& $exe debug type --id search-field --text wea | Out-String
& $exe debug outline | Out-String
& $exe debug key --name Escape | Out-String
& $exe debug snapshot --path "$env:TEMP\qnotch-shot\search.png" | Out-String
& $exe debug quit | Out-String
```

Every command of the contract table is there: `ping`, `state`, `open [--tab]`, `close`, `select-tab --id`, `swipe --direction next|previous`, `settings [--section] [--close]`, `onboarding [--close]`, `outline [--window panel|pill|settings|onboarding]`, `snapshot --path <absolute .png> [--window]`, `press --id [--button middle [--off]]`, `type --text [--id]`, `key --name Escape|Return|Tab|F1|F2|Space|Up|Down|Left|Right|Backspace|Delete|<char> [--modifiers ctrl,alt,shift,cmd]` (`Backspace` erases backwards, `Delete` forwards), `hotkey --action toggle|search|game-mode` and `game-mode --mode auto|on|off`. Windows has no `timer` tab (the timer is a Home card); `select-tab` lists the valid ids when it gets an unknown one.

- Modules add their own commands (`ctx.DebugCommands`). Headphones has `headphones-event`: `--fixture <case> [--rssi -50] [--address <any text>]` feeds one broadcast from the shared [fixtures](../../tests/fixtures/headphones/proximity-pairing.json) through the scan's path (each `--address` is one sender); `--connected --name <name> [--battery 0..100] [--product 0x2014]` simulates a connect (an AirPods of that model with `--product`). Both answer `{ "counted": <bool>, "peek": { "leading", "trailing", "gauge": { "level", "charging" } } }`, with `peek` null when no peek shows, `gauge` null without a battery ring (`trailing` is empty with one) and no `counted` for `--connected`. A fixture counts only for a paired AirPods of its model.
- Arguments are `--name value`; the verb sends every value as a JSON string and the channel reads `true`, `false` and numbers from strings, so `--close true` and a bare `--close` both work.
- Exit codes: 0 ok, 1 the command failed (the error is printed), 3 no instance has the channel open, 4 bad usage.
- Each answer waits until the UI has settled: the dispatcher is idle, the panel's open or close animation has ended and 300 ms have passed since the last tab or mode change (700 ms while the welcome tour shows; 150 ms with reduced motion, whose fades take 120 ms), at most 2 s. A following `outline` or `snapshot` sees the result.
- `swipe` needs the open panel. It posts a gesture's wheel messages to the notch window, over the middle of the tab, and answers once the gesture is over, so the next `swipe` is a new one.
- `press` uses the WPF automation peer's Invoke, Toggle or SelectionItem pattern of the first visible, enabled control with that AutomationId in the tour, the notch window, then Settings. It refuses pop-ups (combo boxes), whose menus would block; set them with `key`. `type` focuses the field (a panel field also takes the keyboard, as a click would) and inserts at the caret. `key` raises the key events on QNotch's own focused element (modifiers are held for the UI thread only with `SetKeyboardState`); nothing is sent to other apps, and the real cursor never moves.
- `state` frames are DIPs from the primary display's top left: the window's device-pixel position divided by the DPI scale of the monitor the window is on, plus the element's offset in the window. They are exact on the primary display and whenever every display uses the same scale; on a display with another scale the position is that display's pixels over its own scale (sizes stay exact).

The raw protocol is one JSON object per line each way; several requests can share a connection and each gets one answer, in order (`{"id":1,"cmd":"select-tab","args":{"id":"search"}}`). Requests over 64 KB get an error and the connection closes.

Security: the channel can read whatever QNotch shows (clipboard history, notifications) and press any control. It listens only to the same Windows user, never on the network, and only in a process started with `--debug-control`. Never start the user's own instance with it.

## App icon

`QNotch.exe` embeds `src/QNotch/Assets/AppIcon.ico` (`<ApplicationIcon>`), built from the brand mark in `Assets/AppIcon.svg`. Regenerate it with `pwsh src/QNotch/Assets/Build-AppIcon.ps1` (add `-PreviewDir <dir>` for PNGs). The 16 to 48 px sizes are pixel-snapped by hand in that script. The tray, About and window icons draw the same mark at runtime in `Shell/AppIcon.cs` so the tray dot can turn amber for Game mode.

## Publish and launch

```powershell
dotnet publish src/QNotch/QNotch.csproj -p:PublishProfile=win-x64
dotnet publish src/QNotch/QNotch.csproj -p:PublishProfile=win-x64-self-contained
```

The outputs remain `dist/QNotch.exe` and `dist/self-contained/QNotch.exe`. The profiles deliberately use separate intermediate and build directories. For full release-package verification, create the single-file ZIP and inspect both embedded runtime configurations:

```powershell
Compress-Archive -Path dist/self-contained/QNotch.exe -DestinationPath dist/QNotch-self-contained.zip -Force
dotnet run --project tests/QNotch.UpdateTests -c Release -- --verify-publish
```

After a Windows feature, leave a fresh `dist/QNotch.exe` for the user. Stop a normal running instance if it locks the executable, then restart through Explorer:

```powershell
explorer.exe dist\QNotch.exe
```

Do not directly launch an interactive instance from a packaged agent host: its private `%APPDATA%` can differ from the user's real profile. Tests should always specify their own data directory. See [Windows agent instructions](../../src/QNotch/AGENTS.md).

## Performance and modules

Follow the [Windows architecture contract](../../ARCHITECTURE.md), including [hard performance limits](../../ARCHITECTURE.md#performance-rules-hard), and measure idle CPU and memory for background changes. Include app version, Windows version, hardware, enabled modules, measurement interval, and panel state with new numbers. Distinguish a measured result from a target.

Windows extensions live in `src/QNotch/Modules/<Name>/`. Read [the module checklist](../../ARCHITECTURE.md#add-a-new-extension). Secrets belong in Windows Credential Manager; network access must be explained and switchable. Discuss new runtime dependencies before adding them.

Notifications has an indefinite manual mute in the panel header, tray menu and Notifications settings. It persists in `notifications.local.json`, outside setup codes. It clears current alerts and suppresses ordinary and waiting toasts, sounds and automatic error opening. History, unread tracking and waiting actions remain available; unmuting does not replay suppressed alerts. Timer and Agents alerts are independent. Timed durations are not implemented.

The default-off [Windows Terminal](terminal.md) uses ConPTY and local enablement. Its real lifecycle/I/O regressions run separately from diagnostic fixtures, which never execute a shell.
