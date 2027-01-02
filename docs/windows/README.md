# QNotch for Windows

A notch for Windows 11. A slim pill at the top of your screen shows what is playing, system stats and the time. Hover it and it opens into a panel with everything else. If it pops open while you reach for browser tabs, set Settings, General, **Open on** to **Click**: then only a click on the pill opens it, and a click outside, Esc or the hotkey closes it.

![The QNotch panel](../images/home.png)

![The collapsed pill](../images/pill.png)

## What it does

- **System stats:** CPU, GPU, RAM, network and battery. On a laptop the pill shows the battery for a moment when you plug in or unplug, and warns at 20% and 10% ([Battery peeks](../../spec/battery-peeks.md)).
- **Now playing:** track, artwork and controls for anything that plays media.
- **Clipboard history:** text, code, links and images you copied, with pins.
- **Weather:** the [yr.no](https://www.yr.no/en) forecast for a place you pick: now and the next days on a Home card, and the temperature in the pill and the game bar.
- **Mic and camera:** a glyph in the pill and the game bar while an app uses your microphone or camera.
- **Notifications:** any app or script can post one, with buttons. See [docs/notifications.md](../notifications.md).
- **Search** across clipboard, files, notes, notifications and settings. Type a calculation such as `250 km in miles` and the Calculator answers there too.
- **Calculator:** a notepad calculator tab with the answer beside each line: variables, units, dates and currencies (exchange rates from the European Central Bank), in sheets you can switch between. Click an answer to copy it. It loads on first use.
- **Agents:** every Claude Code and Codex session in the pill and the Agents tab (by the title Claude Code, the Codex app or T3 Code gives it): working, needs you or done, with the tokens each Claude Code session used today and what that would cost at API list prices, plus the dev servers and test runners it started (memory, CPU, ports) and any it left running after its session ended, each with a Stop button. While a session works, its row also says what it is doing ("Editing Parser.cs"), and which step of its to-do list it is on when it has one ("Step 2 of 5"). Its Show button brings up the terminal or app it runs in, and in the Claude app or the Codex app opens that session. When one needs you or finishes, the pill widens for a moment with its name and plays a soft sound (never in Game mode or during a call). One click in Settings, Agents (or the welcome tour) connects Claude Code or Codex. Claude Code's hooks start `QNotch.exe` directly (its exec form, so Git Bash is not needed; a connection made by an older build is rewritten the next time QNotch starts). Adding the hooks is not enough: each row stays orange ("Hooks added") until the first event of that agent arrives, then says "Connected. Receiving events." Claude Code needs a new session, and Codex runs the hooks only once you trust them (`/hooks` in the CLI, or Settings, Hooks in the Codex app). Until then the Agents tab says "Waiting for the first event". That is saved per agent in `agents.json` and is not part of a setup code.
- **AI apps:** launch them with Alt+1 to Alt+6 and see your Claude Code and Codex usage limits, and whether they last until the reset at your current pace. A dot after the name says that one is working right now (needs Agents).
- **Note, GitHub contribution graph, file tray, volume, headphones battery, timer, color picker** and your **scheduled tasks**.
- **Taildrop** (off by default; turn it on in Settings, Features): your devices on [Tailscale](https://tailscale.com) in the Taildrop tab and on a Home card. Drag files onto the notch and drop them on a device, or click a device to choose files, to send them, with progress and Cancel. Files waiting in the Tailscale inbox can be saved to Downloads. It talks to the local Tailscale service only while the panel is open or a transfer runs; without Tailscale installed, running or signed in, it says so.
- **Devices** (off by default; turn it on in Settings, Features): sends files and text straight to your other computers, Windows or Mac, and can keep notes and copied text in sync. Choose Add a computer on both, compare the number and you're paired. See [sharing with devices](../devices.md).
- **Drop screen:** drag files onto the notch and it opens on a screen listing every place they can go: the file tray, each paired computer and each Taildrop device. Drop them on the one you want.
- **Make it yours:** the pencil in the header turns on Edit mode: drag the Home cards and the tabs into the order you like.
- **Swipe between tabs:** swipe sideways with two fingers on a touchpad, or tilt the mouse wheel, anywhere over the open panel to go to the next or previous tab.
- **Move it aside:** drag the pill (or the open panel's header) sideways and fling it out of the way of your tabs, or carry it onto another display. It springs into place, snaps to the center or an edge, and remembers the spot for each app. Double-click it to center it again.
- **Every display:** pick All displays in Settings, General, Monitor to show the pill on each of them. The panel opens on the display where you use it.
- **Game mode:** when a game or fullscreen video is running, the notch shrinks to a one-line status bar.
- **Language:** English, Spanish or Italian, in Settings, General, Language ([Interface language](../../spec/localization.md)).

Turn off anything you don't use in Settings, Features. A feature that is off is never loaded and costs nothing.

| | |
| --- | --- |
| ![Notifications](../images/notifications.png) | ![Clipboard history](../images/clipboard.png) |

![Agents tab](../images/agents.png)

![Game mode status bar](../images/gamebar.png)

## Install

Windows 10 2004 or newer, x64. Download from [Releases](https://github.com/Somafet/qnotch/releases):

- `QNotch-self-contained.zip` (80 MB): unzip and run. Nothing else to install.
- `QNotch.exe` (27 MB): needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

The exe is not code-signed yet, so Windows may say "Windows protected your PC" on first run. Click **More info**, then **Run anyway**.

Quit from the tray icon. With Share usage data on, QNotch asks once in the first week why you're quitting. You can skip the question or pick one of six reasons. If something is missing, something didn't work or QNotch gets in your way, you can send an optional note of up to 200 characters. Closing the window discards the note. If QNotch gets in your way, you can also try suggested settings and keep using it.

## First start

The first time QNotch starts on a PC, a short welcome tour opens before anything else loads. It shows how to open the notch (hover it, or press your shortcut, which you can try and change right there), lets you pick your features, connects GitHub, Weather and your coding agents if you use them, and asks about update checks and Start with Windows. Every step is optional: **Skip setup**, Esc or closing the window keeps what you chose so far and turns everything else on. Features you switch off are never loaded. Updating from an older version never shows the tour; open it any time from Settings, About, **Show welcome tour**.

## Updates

Automatic update checks are enabled by default. A new install asks in the welcome tour. When you update from a version without the switch, Settings, About asks whether to **Keep enabled** or **Turn off** and remembers your answer. Closing the window leaves checks on and keeps the choice pending for the next start. You can change the **Check for updates automatically** switch at any time. QNotch checks GitHub for a newer stable release shortly after startup and every six hours. **Check now** works with the switch off, too.

When an update is available, QNotch sends a Windows notification, an arrow appears in the pill, and the tray menu shows the new version. Click the notification to open Settings, About. QNotch remembers notified versions across restarts and defers notifications during games and Windows quiet time. Click **Update and restart** to download it, verify its SHA-256 checksum, and replace the executable. QNotch restarts through Explorer, keeps your settings and saved history, and retains the previous executable as `.QNotch.previous.exe` beside the app. Both the standalone exe and the self-contained download keep their existing runtime variant.

The install folder must be writable by your account. If downloading or verification fails, QNotch keeps running; if replacement fails, the helper starts the old version again and shows the error in Settings, About.

### Microsoft Store copy

The [Microsoft Store](https://apps.microsoft.com/detail/9MTFK5R4799F) sells the same app, packaged as MSIX, to support the project. Inside the package, QNotch notices its package identity and adapts:

- **Updates:** the Store installs them. Settings, About shows **Open the Microsoft Store** instead of the GitHub checks, and the welcome tour leaves out the update switch.
- **Start with Windows:** uses the package's startup task instead of the Run registry key. If you turn QNotch off in Settings, Apps, Startup or Task Manager, only you can turn it back on there.
- **Command line:** `qnotch` is on the PATH through an app execution alias. Agent hooks point at that alias, which survives Store updates.
- **Settings:** Windows keeps the package's `%APPDATA%\QNotch` in the package's own storage, apart from a downloaded copy's settings. Uninstalling removes it.

## Hotkeys

| Keys | Action |
| --- | --- |
| Ctrl+Alt+N | Open or close the panel |
| Ctrl+Alt+F | Search |
| Ctrl+Alt+G | Cycle Game mode: Auto, On, Off |
| Alt+1 to Alt+6 | Launch the AI app in that slot |
| Esc | Close the panel |

Change them in Settings, Hotkeys. Each tab can also get a shortcut of its own there, off until you set one (Search starts with Ctrl+Alt+F): it opens the panel on that tab, or closes it when that tab is already showing.

## Sounds

Agent alerts, the timer and (when you turn it on in Settings, Notifications) new notifications play one of your Windows sounds. To use your own, pick an audio file (WAV, MP3, WMA, M4A, AAC or FLAC) for each in Settings, Sounds, or drop one on its row.

## Privacy and data

Settings, notes and logs live in `%APPDATA%\QNotch\`. Tokens (GitHub, notifications) are kept in Windows Credential Manager, never in a file. Clipboard history stays in memory unless you choose to keep it.

Settings, General, Share your setup copies your look, features, card layout, hotkeys and Game mode as one line of text, to paste on another PC. The code leaves out your name and picture, monitor, the Game mode app lists, history, app paths and tokens. Before a code is applied you see what it changes, including any feature it turns back on.

Settings, General, **Hide from screen sharing** leaves the pill, the panel and the menus and tooltips opened from them out of screen sharing, recordings and screenshots, so a call or a recording doesn't show your agents, clipboard or notifications. You still see QNotch on your own display. Settings and the welcome tour stay visible to captures. It is off by default; see [Hide from screen sharing](../../spec/screen-capture.md).

Settings, Appearance, Style has **Liquid Glass** on Windows 11: the whole notch is one piece of clear glass. What is really behind the pill and the panel shows through it, bent at the edges and softly blurred. Over a bright background the glass is light with dark text, and over a dark one it is dark with white text. It changes by itself. Windows offers no safe way to do that without a picture of the screen, so while you use this style and the pill is visible, QNotch captures the display the pill is on. The picture stays in graphics memory on this PC. It is never saved, logged or sent, and no other part of QNotch gets it. The pill and panel are left out of screen sharing, recordings and screenshots meanwhile. A video or game behind the glass costs some graphics time. The tile's tooltip says what is captured, and no setup code or theme file can turn it on. Where it cannot run, you get Frost. See [Liquid Glass](../../spec/themes.md#liquid-glass-windows).

QNotch only goes online for these features, all visible in Settings:

- **GitHub:** your contribution graph, once you sign in or add a token. **Sign in with GitHub** (in the welcome tour and Settings, GitHub) uses GitHub's device flow: it asks `github.com/login/device/code` for a code, opens GitHub in your browser where you approve QNotch, and polls `github.com/login/oauth/access_token` until you do. Only then, and only the `read:user` scope; the token goes to Windows Credential Manager. Paste a classic token with `repo` instead if you want private activity counted.
- **Claude Code usage:** it sends your local Claude Code sign-in to Anthropic's usage endpoint. That endpoint is undocumented, so it may break. Turn it off in Settings, AI.
- **Weather:** once you pick a place, it fetches that place's forecast from MET Norway (the source behind yr.no) about every 30 minutes. Searching for a place sends what you type to yr.no.
- **Usage data** is on by default. It includes actions, app activity and any note you choose to send when quitting. Turn off Share usage data in Settings, General. See [Windows analytics](analytics.md) and the [privacy policy](https://qnot.ch/privacy).
- **Updates:** automatic checks are on by default, with a first-run choice to keep them enabled or turn them off. Checks the public QNotch releases on GitHub without a token. The update download starts only when you click Update and restart.

Codex usage is read from Codex's local files. Agents changes only Claude Code's `settings.json` or Codex's `hooks.json` (with a backup) when you click Connect, plus QNotch's own older Claude Code hooks, which it rewrites in place at start, and its hook talks to QNotch over a local pipe. Token counts come from the transcripts Claude Code already keeps on your PC.

## Performance

QNotch is built to stay out of the way. Measured on Windows 11, collapsed and idle:

| | Measured | Target |
| --- | --- | --- |
| Idle CPU | 0.065% of one core | 0.1% |
| Memory | about 34 MB | under 80 MB |
| Start to visible pill | about 500 ms | 300 ms |

Idle CPU is the mean of nine `--measure` runs (0.056% to 0.072%) on 2026-12-10: Windows 11, Ryzen 9 5900X, published build, every module on with demo data, the window off screen. The build before it took 0.080% in nine runs alternated with these. About two thirds of it is the pill drawing its new CPU, GPU and RAM figures every 5 seconds, the rest the stats sample. Five-minute runs took 0.047% to 0.070%. Memory is the working set at the end of a five-minute run (about 25 MB after the usual 30 seconds); Task Manager shows less, since it counts only private pages. A normal run also follows what the PC does. Over nine 100-second intervals on 2026-11-30, collapsed and with other apps running, it took 0.07% to 0.24% of one core: more while the mouse moves over the app in front, and while T3 Code agents run. Their session reads and the pill moving aside for tabs grow the .NET heap up to its first-generation budget, which .NET sizes from the processor cache (16 MB on this Ryzen), so the working set is emptied again after every 10 minutes the panel stays closed.

Startup still misses its target, and copying a 4K screenshot briefly pushes memory to about 185 MB.

## Build

Requires the .NET 10 SDK.

```powershell
dotnet build -c Release
dotnet publish src/QNotch/QNotch.csproj -p:PublishProfile=win-x64                  # into dist\
dotnet publish src/QNotch/QNotch.csproj -p:PublishProfile=win-x64-self-contained   # into dist\self-contained\
```

`QNotch.exe --snapshot <dir>` renders the pill in each state, every tab, Home card, settings page and welcome tour step to PNG with demo data, which is how the screenshots above were made. See [Windows development](development.md#snapshots) for the options and file names.

Run the welcome tour checks (when it shows, feature choices, the GitHub device flow against canned responses) and the updater checks (release selection, package validation, cancellation, replacement and recovery) on Windows:

```powershell
dotnet run --project tests/QNotch.OnboardingTests -c Release
dotnet run --project tests/QNotch.UpdateTests -c Release
```

## Contributing

Bug reports, fixes and new extensions are welcome. Each feature is a self-contained folder in `src/QNotch/Modules/`. Start with [CONTRIBUTING.md](../../CONTRIBUTING.md) and [ARCHITECTURE.md](../../ARCHITECTURE.md). [SPEC.md](../../SPEC.md) has the full specification.

## License

[MIT](../../LICENSE)
