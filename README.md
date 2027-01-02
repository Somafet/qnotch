# QNotch

**A free, open source Dynamic Island-style notch for Windows and Mac.** Your music, system stats, clipboard, files, calculator, headphones, and coding agents, one hover away.

**[Download for Windows](https://github.com/Somafet/qnotch/releases/latest/download/QNotch-self-contained.zip)** · **[Download for Mac](https://qnot.ch/mac/)** · [Try the live demo](https://qnot.ch)

Free and MIT licensed. No account required. On Windows it idles at about 0.08% of one core and 42 MB of memory ([measurements](docs/windows/README.md#performance)).

![The QNotch pill opening into a panel with system stats, weather, now playing, and volume](docs/images/features/overview.gif)

<sub>Recorded from the Windows app with demo data.</sub>

## Know when an agent needs you

Running several Claude Code or Codex sessions? QNotch shows each one by title and status. When one needs you or finishes, the notch tells you and plays a sound. One click takes you back to that session.

It also lists the dev servers and test runners your agents started, including any left running after a session ended, each with a Stop button.

![The pill goes from "2 working" to "api needs you", then the Agents tab opens with every session and its status](docs/images/features/agents.gif)

## Get notified by your scripts

Post to the notch from the command line or local HTTP, add buttons, and wait for the answer. [Notification reference](docs/notifications.md).

![The pill shows a Claude Code permission request, then the Notifications tab lists it with Approve and Deny buttons, above a build and a deploy notification](docs/images/features/notifications.gif)

## Watch your AI limits

See Claude Code and Codex usage before you hit a limit, and open your AI apps with a hotkey.

![The AI tab with Claude Code and Codex usage bars and app shortcuts](docs/images/features/ai.gif)

## Never lose what you copied

Clipboard history keeps text, code, links, and images, with pins for what matters. It stays in memory unless you choose to save it.

![The Clipboard tab with a link, a code snippet, an image, and a note](docs/images/features/clipboard.gif)

## Drop files on the notch

Drag files onto the notch, or paste files you copied, and choose where they go: the tray, or one of your devices with Taildrop if you use Tailscale. On Windows, connect your phone to the same Wi-Fi and scan a QR code to move files in its browser, with no app. On the Mac, share from the tray over AirDrop.

![Dragged files open a drop screen, then the Files tab shows a phone transfer with a QR code](docs/images/features/files.gif)

## Do the math in a notepad

The Calculator tab answers each line as you type: name values and reuse them, convert units and currencies, count days between dates, and keep separate sheets. Click an answer to copy it.

```
rent = 1450 EUR              1,450 EUR
rent / 3                     483.33 EUR
250 km in miles              ≈ 155.3428 mi
15 min * 5 * 3 in hours      3.75 h
```

![The Calculator tab opens on a trip budget sheet, with the answer beside each line](docs/images/features/calculator.gif)

## Check your headphones

See when Bluetooth headphones connect and how much battery they have left, with a warning at 20% and 10%. AirPods add left, right, and case levels, and a peek when you open the case near your computer (on Windows, turn on Show when the AirPods case opens). On the Mac the feature is off until you turn it on, because it asks for Bluetooth access.

![The pill shows AirPods Pro with a battery ring at 70, then the left, right and case levels](docs/images/features/headphones.gif)

## Find anything

One search box covers clipboard history, files, notes, notifications, tasks, tabs, and settings. Type a calculation like `250 km in miles` and the answer shows there too.

![Typing "build" in Search narrows the results to a clipboard entry and a notification](docs/images/features/search.gif)

## Control your music

See the track and control playback without switching apps. Works with any app that shows up in the system's media controls: browsers, Spotify, Music, Podcasts and other players. On the Mac it follows the app macOS shows as now playing.

![The Media tab with the current track, a progress bar, and playback controls](docs/images/features/media.gif)

## Make it yours

Drag cards and tabs into your order, and turn off what you don't use. A disabled feature is never loaded. Cards include system stats, weather, notes, volume, a timer, a color picker, GitHub contributions, and scheduled tasks.

Show the notch on every display, with one panel that opens where you are. Give any tab its own shortcut, open the panel on hover or on click, and hide the notch from screen sharing and recordings. Plugging in, unplugging, and a low battery show a short peek. The interface is in English, Spanish and Italian.

Pick a Style in Settings, Appearance, and share it as a `.qnotchtheme` file with Export and Import ([theme format](spec/themes.md)). Frost is a built-in glass style, and Import also takes a `.qnotchpack` theme collection: it replaces any collection you installed before and keeps your Custom style.

![Edit mode on the Home panel, with numbered cards ready to rearrange and resize](docs/images/features/layout.gif)

## Stay out of the way in games

When a game is in front, the notch steps aside and keeps only a slim status display.

![The pill shrinks to a one-line game bar, then returns](docs/images/features/gamemode.gif)

Press Ctrl+Alt+N to toggle the panel and Ctrl+Alt+F to search. On a Mac, that's Control+Option+N and Control+Option+F. Any tab can have a shortcut of its own in Settings, Hotkeys. Features differ by platform: see the [Windows guide](docs/windows/README.md) and the [Mac parity table](docs/macos/parity.md).

## Install

<div align="center">

| | Windows (x64) | Mac (Apple silicon) |
| :-- | :-: | :-: |
| **Download** | [QNotch-self-contained.zip](https://github.com/Somafet/qnotch/releases/latest/download/QNotch-self-contained.zip) | [QNotch-macos-arm64.dmg](https://qnot.ch/download/QNotch-macos-arm64.dmg) |
| **Package manager** | [Scoop](#windows) · [Chocolatey](#windows) | [Homebrew](#mac) |
| **Store** | [Microsoft Store](https://apps.microsoft.com/detail/9MTFK5R4799F) (paid) | — |

Not sure which one? Take the download. The package managers and the Store give you the same app.

[All releases](https://github.com/Somafet/qnotch/releases) · [Try the live demo](https://qnot.ch)

</div>

### Windows

Windows 10 version 2004 or newer, x64.

- **Free download:** [`QNotch-self-contained.zip`](https://github.com/Somafet/qnotch/releases/latest/download/QNotch-self-contained.zip) runs without installing anything. [`QNotch.exe`](https://github.com/Somafet/qnotch/releases/latest/download/QNotch.exe) is smaller and needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
- **Scoop:** `scoop bucket add qnotch https://github.com/Somafet/scoop-bucket`, then `scoop install qnotch/qnotch`.
- **Chocolatey:** `choco install qnotch`, from an administrator terminal. Update it with `choco upgrade qnotch`.
- **[Microsoft Store](https://apps.microsoft.com/detail/9MTFK5R4799F):** an optional, paid way to support development. It's the same app, installs without a SmartScreen warning, and updates through the Store.

The free downloads are not code-signed yet, so Windows may say "Windows protected your PC" on first run. Click **More info**, then **Run anyway**. [First-run and update details](docs/windows/README.md#install).

### Mac

Apple silicon (M1 or newer), macOS 13 or newer. There is no Intel build.

- **Free download:** [the disk image](https://qnot.ch/mac/). It is signed with a Developer ID, notarized by Apple, and has built-in updates.
- **Homebrew:** `brew install --cask somafet/tap/qnotch`.

[Mac guide](docs/macos/README.md).

## Privacy

Settings, notes, and logs stay on your computer, and secrets go in Windows Credential Manager or the macOS Keychain. Clipboard history stays in memory unless you choose to save it. Optional integrations and update checks make network requests.

Both apps send usage events about the features you use unless you turn off Share usage data in Settings, General. The only text you type that these events can include is an optional note you choose to send when quitting on Windows. Read the [privacy policy](https://qnot.ch/privacy) or the data details for [Windows](docs/windows/README.md#privacy-and-data) and [Mac](docs/macos/README.md#data-permissions-and-diagnostics).

## Contributing

If QNotch is useful to you, a star helps other people find it. Bug reports and ideas are welcome in [issues](https://github.com/Somafet/qnotch/issues).

To work on the code, start with [CONTRIBUTING.md](CONTRIBUTING.md), then pick an area:

- [Windows](docs/windows/development.md): C#/.NET 10 and WPF.
- [macOS](docs/macos/README.md): native Swift and AppKit.
- [Website](website/README.md): Astro.
- [Repository tooling and CI](docs/releases.md#required-checks): Node.js 24+, `npm ci`, then `npm test`.

[ARCHITECTURE.md](ARCHITECTURE.md) covers shared principles and the Windows implementation, [spec/README.md](spec/README.md) holds common behavior, and the [documentation index](docs/README.md) lists the rest.

## License

[MIT](LICENSE)
