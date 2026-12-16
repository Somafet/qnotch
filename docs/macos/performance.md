# Mac milestone measurements

**CPU figures recorded before 2026-11-30 were withdrawn.** `proc_pid_rusage` reports CPU time in Mach ticks, and `--measure` read them as nanoseconds. One tick is 125/3 ns on Apple silicon, so `cpu_percent_one_core` came out 41.7 times too low and the 0.1% limit was not enforced. The old raw samples keep the value their run wrote, with a `cpu_note`; do not compare it with newer ones. Draw callbacks, wakeups, memory and launch times were not affected.

## Idle memory and CPU against the website

Measured 2026-12-10 on Mac14,2, 8 GiB, macOS 26.3 (25D125), release/arm64, branch `mac-idle-performance` against `1eacb6d` (main). Memory is the physical footprint, the value Activity Monitor shows as Memory (`footprint`, `vmmap --summary`). The website says about 20 MB while idle with every feature on.

| State | Before (`1eacb6d`) | After |
| --- | --- | --- |
| Every feature on, 30 s after launch | 27.8 to 30.0 MiB | 20.2 to 21.0 MiB |
| Default features, user's real home folder, settled (about 2 minutes) | 22.5 MiB | 19.6 MiB |
| Every feature on, user's real home folder, settled | 22.5 MiB | 19.5 to 19.8 MiB |
| CPU, default features and stats wings, separate home folder, 180 s | 0.108% to 0.117% | 0.067% |
| CPU, default features and stats wings, real home folder, 240 s | 0.120% | 0.080% |
| `--measure`, nothing active (three alternating pairs) | 0.025% to 0.026% | 0.017% to 0.020% |
| `--measure`, default stats wings (same pairs) | 0.072% to 0.105% | 0.028% to 0.051% |

With no features on, the footprint is about 14.6 MiB; that is AppKit, the notch window and the status item. `--measure` opens the panel at launch, so its 22.3 MiB footprint is not an idle figure. With every feature on, Headphones adds about 0.4% CPU for its Bluetooth scan, as [the spec](../../spec/headphones.md) records.

What changed:

- **Wings.** Stats segments draw with a lightweight text view that redraws in place when the width is unchanged; numbers made of the same number of digits keep their measured width. A value that changes a segment's width (a network rate past its minimum width, a clock reaching 10:00) has the wings measured again, so the cluster is never placed in a wing too narrow for it. Hidden segments are not updated, and several segment changes in one turn of the run loop apply once. The network rate is sampled only while it is in the wings or the stats card is open.
- **Clipboard.** The once-a-second `changeCount` check runs on a utility queue and wakes the main thread only after a change.
- **Deferred work.** The AI module scans installed apps the first time its panel, search, settings or a slot shortcut needs them; slot shortcuts are registered from the saved slots. The main menu is built when a QNotch window first becomes key. The Media pill looks up the app icon only while something plays.
- **Less held memory.** The Settings window is released when it closes. Media artwork is decoded once per track into a 256-pixel tile, and the base64 data is not kept. The banked AI usage request uses an ephemeral URL session. Rounded fonts are cached.
- **Less churn.** Dates in AI usage and T3 Code records are parsed by a small RFC 3339 parser instead of `ISO8601DateFormatter`. Codex usage reads only the newest matching record from the end of the session file, and Claude usage reads its marked lines. The language list reads names without decoding every catalog. T3 Code's database connection uses memory mapping and a small page cache.

## CPU against the current limits

Measured 2026-11-30 with `--measure` on Mac14,2, 8 GiB, macOS 26.3 (25D125), release/arm64, source `b70cb180116ef11321326f5079d01811d8c05e6d`, clean when built. All 17 modules, built-in display, screen locked, installed QNotch and T3 Code running. Eight consecutive runs, % of one core:

| Run | Nothing active (limit 0.1) | Default stats wings (limit 0.15) | Resident at end, MiB | Result |
| --- | --- | --- | --- | --- |
| 1 | 0.034 | 0.087 | 71.6, 73.2 | Pass |
| 2 | 0.031 | 0.085 | 76.4, 75.9 | Pass |
| 3 | 0.030 | 0.054 | 76.4, 76.6 | Pass |
| 4 | 0.031 | 0.085 | 76.5, 77.1 | Pass |
| 5 | 0.031 | 0.075 | 76.3, 77.0 | Pass |
| 6 | 0.029 | 0.087 | 76.3, 70.9 | Pass |
| 7 | 0.030 | 0.072 | 76.3, 77.0 | Pass |
| 8 | 0.029 | 0.092 | 76.4, 77.1 | Pass |

App draw callbacks were 0 in all sixteen intervals. T3 Code changed its database in 3 seconds of run 1 and in none of the others. [Raw samples](performance-2026-11-30-limits.json).

- **Independent of T3 Code:** in a separate home folder with the T3 Code write load below, two runs measured 0.029% and 0.030% (nothing active), 0.090% and 0.112% (stats wings). The version before, `4ec8c58`, measured 1.186% and 1.256% with the same load.
- **Nothing else hidden:** in a separate home folder without a T3 Code database, three alternating runs each measured 0.030% to 0.031% (`4ec8c58`) and 0.029% to 0.031% (nothing active), with 32 to 34 interrupt wakeups in both, and 0.078% to 0.091% against 0.065% to 0.101% (stats wings).
- **T3 Code writing** (limit 1.5, by hand): four 30-second samples of a running app with the write load measured 1.354%, 0.973%, 1.029% and 1.290%.

## Where idle CPU goes

Measured 2026-11-30 on the same Mac14,2, 8 GiB, macOS 26.3, screen locked, release/arm64, main at `5935af4`, with `--measure` and a separate home folder so the user's T3 Code database was not read. % of one core:

| Modules on | Runs | Nothing active | Default stats wings |
| --- | --- | --- | --- |
| None | 3 | 0.009 to 0.011 | |
| Clipboard only | 3 | 0.027 to 0.031 | |
| System stats only | 3 | 0.008 to 0.010 | 0.046 to 0.103 |
| All but Clipboard | 3 | 0.008 to 0.010 | 0.045 to 0.094 |
| All | 4 | 0.031 to 0.037 | 0.050 to 0.107 |
| All, display awake | 3 | 0.031 to 0.034 | 0.084 to 0.089 |

- With nothing active, the clipboard check is the largest part and no other module adds a measurable cost.
- The stats wings cost is QNotch drawing a changed number (about 4 ms per 5-second sample in a profile: layout, text, the Core Animation commit). It varies with how often the numbers change and with the processor's clock speed: with other processes keeping the machine busy, the same app measured 0.027% to 0.042%. On an idle machine it passed the 0.1% limit of that time; the wings now have their own limit (see [Targets and limits](#targets-and-limits)).
- **T3 Code database reads** are work another app triggers, at most one read a second. With a copy of a 314 MB database (113 conversations) written four times a second, all modules on, two runs each: before, 4.42% to 4.67% of one core; with parsed dates kept and one connection per read, 1.09% to 1.33%. Without T3 Code writes the same change measured 0.029% and 0.031% (nothing active), 0.090% and 0.095% (stats wings). What is left is SQLite opening the database, reading its schema and running the two queries.

## CPU after the unit fix

Measured 2026-11-30 with `measure.sh` on Mac14,2, 8 GiB, macOS 26.3 (25D125), release/arm64, source `4ce6eac1c2cc80bb42f9799800720af6d57655e9` (main at `b1c1dc9` plus the unit fix), clean when built. All 17 modules, built-in display only, on power, screen locked, with the installed QNotch and T3 Code running. Six consecutive runs. The T3 Code conversation that ran them was waiting on one command during runs 1 to 3 and 6, and was active during runs 4 and 5.

| Run | Nothing active, % of one core | Default stats wings, % of one core | Resident at end, MiB (nothing active, wings) | Result |
| --- | --- | --- | --- | --- |
| 1 | 0.058 | **0.121** | 73.1, 70.8 | Wings CPU over the limit |
| 2 | 0.053 | 0.083 | 72.0, 74.4 | Pass |
| 3 | 0.049 | 0.087 | 78.4, 78.9 | Pass |
| 4 | **2.603** | **0.707** | 78.7, 73.8 | Both CPU limits exceeded |
| 5 | **0.710** | **0.111** | 78.6, 79.1 | Both CPU limits exceeded |
| 6 | 0.049 | 0.084 | 78.3, 78.8 | Pass |

App draw callbacks were 0 in all twelve intervals, and interrupt wakeups 33 to 34 (nothing active) and 40 to 51 (wings). **The 0.1% CPU limit of that time was not reliably met:** the default stats wings use 0.08% to 0.12% while T3 Code is mostly idle, which leaves little or no room. `ps` and scaled `proc_pid_rusage` reads from outside the process, over about 25 seconds of each interval, agree with these values and not with the old ones.

At that time `--measure` used fresh settings but still watched the T3 Code database. A 25-second `sample` of another measured run, taken while a T3 Code conversation was active, showed those reads running. This is consistent with runs 4 and 5 but does not prove their whole cause. [Raw samples](performance-2026-11-30.json).

## All parity modules enabled

Measured 2026-10-16 on the same Mac14,2, 8 GiB, macOS 26.3 configuration with all 15 modules enabled (media, stats, timer, volume, note, colorpicker, capture, filetray, clipboard, notifications, agents, weather, github, ai, scheduled).

- **Enabled, nothing active** (no stats in the wings): **0 app draw callbacks**, **33 interrupt wakeups** in 30.3 seconds, resident **70.4 MiB**, footprint **10.9 MiB**. The remaining wakes are the agreed 1-second clipboard check; T3 Code database reads also count when a T3 conversation is active during the run, as it was here.
- **Default stats wings**: **0 app draw callbacks**, **42 interrupt wakeups**, resident **71.0 MiB**, footprint **11.1 MiB**.

Both stay within the draw and memory targets (0 draws, under 80 MiB resident). Repeating work while collapsed is limited to the clipboard check (while Clipboard history is on) and the 5-second stats sample (while a sampled stat is in the wings). Everything else is event driven or runs only while its view is on screen: weather, GitHub and AI usage use one-shot timers of 10 minutes or more. [Raw sample](performance-2026-10-16-all-modules.json).

## Parity modules: Timer, Volume, Note, Color picker, Mic and camera, System stats

Measured 2026-10-16 on the same Mac14,2, 8 GiB, macOS 26.3 configuration (release/arm64, built from the working tree that this commit records). `measure.sh` now records two 30-second collapsed intervals with every module enabled:

- **Enabled but quiet** (no stats in the wings, timer stopped, no capture in use): **0 app draw callbacks**, **7 interrupt wakeups**, resident **73.3 MiB**, physical footprint **9.7 MiB**. Volume, Mic and camera, and battery use event listeners only. Note and Color picker do nothing until used.
- **Default System stats wings** (CPU and memory, sampled every 5 seconds while collapsed): **0 app draw callbacks**, **18 interrupt wakeups**, resident **74.3 MiB**, footprint **10.0 MiB**. This is the one repeating collapsed wake so far. It runs only while a sampled stat is shown in the wings; with none shown, nothing is sampled.

Resident size counts clean pages of shared system frameworks. It rises with every framework a module loads (CoreMediaIO and IOKit added about 2 MiB), while the app's own physical footprint (what Activity Monitor shows as Memory) stays near 10 MiB. Both are recorded from now on. The 80 MiB resident target still holds, but it has less headroom than the footprint suggests.

[Raw sample](performance-2026-10-16-modules.json).

### Clipboard history

macOS has no pasteboard change notification. With Clipboard history on (the default), a 1-second timer with 0.5-second tolerance compares `NSPasteboard.changeCount` and reads contents only after a change. Since 2026-12-10 the timer runs on a utility queue and wakes the main thread only after a change. This is the agreed exception to "no repeating idle timers". Measured with every module enabled and nothing active: **0 app draw callbacks**, **31 interrupt wakeups** in 30 seconds (up from about 7), footprint **9.8 MiB**, resident **62.4 MiB**. Turning Clipboard history off removes the timer. Agents adds no idle wake: hooks arrive on a socket, and the T3 Code watcher reads its database only after FSEvents reports a write (at most once a second) while T3 Code runs. Measurements taken while a T3 conversation is active include those reads. [Raw sample](performance-2026-10-16-clipboard.json).

## Integrated-notch correction

Measured 2026-10-16 on the same Mac14,2, 8 GiB, macOS 26.3 configuration, release/arm64 source `f1726270f109988e099535c7933c5dfa808c7e09`, clean when built. The surface now wraps the camera housing at the bezel. Native smoke checked actual window/view bounds: screen and surface top at 956 points, panel controls ending below the camera boundary at 924 points, and status views entirely in the side wings.

One isolated **31.495-second** collapsed-idle interval after the same three-second warmup recorded **0 app draw callbacks**, **0 surface rebuilds**, **6 interrupt wakeups**, and **70.1 MiB start / 65.3 MiB end resident memory**. Process start to panel ordering was **442.5 ms** in this run. This is another single sample, not evidence of a general memory improvement or a consistently met cold-launch target. The method and measurement limitations below still apply.

[Raw integrated-notch sample](performance-2026-10-16-notch.json). Local validation also passed 14 regressions and the native placement/focus/timer smoke test.

## Initial milestone baseline

Measured 2026-10-16 on Mac14,2 (Apple silicon, 8 GiB RAM), macOS 26.3 build 25D125. QNotch 0.1.0, release/arm64, source commit `87403d570ab4e0ad6880a18e544dc0f17ec5673e`, clean source when built. Toolchain: Swift 6.2.3, Xcode macOS SDK 26.2. These are Mac observations, not Windows benchmarks.

### Measured sample

`bash scripts/macos/measure.sh` launched a separate process with fresh temporary settings. After a three-second warmup, it measured one requested 30-second collapsed-idle interval. The actual interval was **31.471 seconds**, reflecting timer scheduling/coalescing. No timer was running, the pointer stayed away, and no UI smoke test ran concurrently.

- CPU: withdrawn (see the note at the top).
- Resident memory: **70.8 MiB at start, 70.6 MiB at end**. This is resident size, not private memory, peak footprint, or a long-duration leak test.
- Interrupt wakeups: **8** over the interval. This counter is not total thread wakeups.
- App view draw callbacks: **0**; surface rebuilds: **0**; panel remained collapsed. This does not measure WindowServer/compositor/GPU redraws.
- Process start to panel ordered front: **99.7 ms**, using the kernel process-start timestamp and the Mach clock. A preceding UI smoke launch of the same source recorded **398.8 ms**. Neither value includes first compositor presentation or Launch Services waiting.

[Raw machine-readable sample](performance-2026-10-16.json). The build's embedded source revision and dirty flag identify the measured source independently of subsequent documentation commits.

## Targets and limits

Idle CPU limits while collapsed, in % of one core:

| State | Limit | Checked by |
| --- | --- | --- |
| All modules on, nothing active (no stats in the wings, stopped timer) | 0.1 | `--measure` |
| The same with the default stats wings (CPU, memory) | 0.15 | `--measure` |
| T3 Code writing to its database | 1.5 | By hand |

The last one is work T3 Code triggers, so `--measure` does not read its database, and its result does not depend on what T3 Code does. The load for it: a copy of a 314 MB database (113 conversations), written four times a second so that QNotch reads it about once a second (each write also changes the file's permissions, because FSEvents does not report a write-ahead log that stays open), and all modules on except GitHub, AI apps and Weather, which use the network and the Keychain. Check it after a change to the T3 Code reader (`T3Watch`, `T3Session`): start the app with its own data directory and home folder (`CFFIXED_USER_HOME`) holding the copy, wait 10 seconds, and take its CPU time over 30 seconds. Results are under [CPU against the current limits](#cpu-against-the-current-limits).

The other development targets are no repeating idle work, zero settled app draw callbacks, resident memory below 80 MiB, and process-start-to-panel-ordering below 500 ms. The sample meets the draw, memory and launch targets under the measured conditions.

`--measure` treats three of them as hard limits, checked for both collapsed intervals and listed in `performance.json` under `limits` (spec/diagnostics.md, Measure): `cpu_percent_one_core` at most 0.1 (`stats_wings_interval.cpu_percent_one_core` at most 0.15), `app_draw_callbacks_delta` at most 0, and `resident_bytes_end` at most 80 MiB. Exceeding one fails the run (exit 1). Launch time is recorded as `startup_seconds` but is not a limit, for the reason below; "no repeating idle work" is a design rule the interrupt wakeups only hint at, not a measured value. Earlier uncontrolled launches during rebuild/validation exceeded one second, so a consistent cold-launch target has **not** been established. This is one machine and one quiet interval, not a distribution or a guarantee across displays, OS versions, or workloads.

The native smoke test separately verifies that a hidden running timer finishes with one scheduled completion wake and that disabling it cancels scheduled work. An expanded running timer intentionally refreshes at most once per second. Those checks are behavior tests, not active-timer CPU benchmarks.

AppKit can redraw on desktop, display, focus, or appearance events; zero idle draw callbacks does not forbid event-driven repainting. Instruments/Energy Log, a longer idle run, cold-start sampling, physical multi-display reconnect, and macOS 13 installation checks remain useful follow-up validation before public distribution. See the [measurement procedure and platform limits](README.md#performance-targets-and-evidence).
