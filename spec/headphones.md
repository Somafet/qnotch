# Headphones

Status: in progress on both platforms. The [prototype questions](#prototype-first) are answered with the first builds on real hardware, and the contract is adjusted to the results.

The Headphones feature shows the connection and battery of the user's Bluetooth headphones. It works with any Bluetooth headset the OS reports. AirPods add detail on top: left, right and case battery, charging and in-ear state, and a peek when the case opens near the computer. Both platforms follow this contract with their own Bluetooth APIs.

Background research, sources and the reasons for this scope: [boring.notch#1735](https://github.com/TheBoredTeam/boring.notch/issues/1735) asked for it. The findings are summarised under [Platform notes](#platform-notes).

## Scope

In:

- Any Bluetooth headset paired with this computer: connect and disconnect, and one battery level when the OS reports one.
- AirPods (every model that sends Apple's proximity-pairing broadcast): left, right and case battery, charging for each, in-ear for each, and the case lid opening.
- A peek on connect, on case open and on low battery. A Home card. A settings section.

Out, for now:

- Noise control (read or set), conversation awareness, head gestures. On Windows they need a kernel-mode driver. On macOS they rely on private APIs that are reported broken on recent versions. They may come back as a Mac-only capability after research.
- Other brands' own protocols (Sony, Bose, Galaxy Buds left/right). The data model below has room for them. There is no plugin system for them.
- Switching the audio output. That belongs to Volume.
- A level in the pill, glance strip or game bar. The peeks and the card cover it for now.
- Apple product art. QNotch draws no AirPods renders and no copy of Apple's case-open card. See [Look](#look).

## Module

| Field | Value |
| --- | --- |
| Id | `headphones` (also the analytics catalog target) |
| Title | "Headphones" |
| Description | "Battery and connection for Bluetooth headphones, with more detail for AirPods." |
| Tour group | **At a glance**, after `volume` |
| Default | Windows: on, since it asks for nothing. macOS: off, because turning it on asks for Bluetooth access |

A turned-off module starts no watcher, scan or timer.

### Welcome tour and Bluetooth access

The feature has a tile in the tour's **At a glance** group on both platforms ([Onboarding, features](onboarding.md#3-features)). Its switch starts at the platform default: on for Windows, off for macOS.

On macOS, Bluetooth access is asked for only when the user turns the feature on, so the prompt follows a choice they just made:

- In the tour, ticking the tile asks at once. The OS prompt shows over the tour. The answer does not change the switch: denied access leaves the feature on and the card says what is missing.
- **Turn all on** in the tile's group turns it on and asks the same way.
- In Settings, Features, turning it on asks the same way.
- It is never asked at launch, at the end of the tour, or for a feature turned on by a setup code. In those cases the card shows the **Allow** action, below.
- A skipped tour leaves the feature off.

The Mac tile's description adds a second line: "Asks for Bluetooth access." Windows shows only the module description.

## Devices

A *headset* is a Bluetooth device paired with this computer whose Class of Device has major class Audio/Video (`0x04`) and one of these minor classes: wearable headset (`1`), hands-free (`2`) or headphones (`6`). Loudspeakers, portable and car audio, HiFi and every other class are not headsets, and neither are mice, keyboards, controllers or phones. An AirPods (see `kind`) is a headset whatever its class.

Each headset has:

| Field | Meaning |
| --- | --- |
| `name` | The name the OS shows for it, as the user renamed it |
| `connected` | Connected now |
| `battery` | 0–100, or unknown |
| `kind` | `generic` or `airpods`. A headset is `airpods` when its Bluetooth vendor id is Apple's (`0x004C`) and its product id is a known model id from the [broadcast layout](#broadcast-layout). Beats models that send the same broadcast count too |
| `productId` | The Bluetooth product id the OS reports (Windows: `PID` in the device's hardware id, `BTHENUM\{…}_VID&0001004c_PID&2014`; macOS: the device's product id). Matches the broadcast's model id |
| `left`, `right`, `case` | AirPods only. Each is 0–100 or unknown, plus `charging` |
| `inEar` | AirPods only. Left and right, each true, false or unknown |
| `lidOpen` | AirPods only. True, false or unknown |
| `updated` | When any level last changed |

Rules:

- **Unknown is a state, not zero.** Many headsets report no battery at all. Text shows `--` for an unknown level and never `0%`.
- **No stale levels.** An OS-reported level counts only while the headset is connected, and is read fresh on each connect: a level cached from before the connect (Windows' last known value, a `system_profiler` result from earlier) is never used. Everything that comes from a broadcast (`left`, `right`, `case`, `inEar`, `lidOpen`) expires 2 minutes after the last broadcast that counted, connected or not, and becomes unknown. A connected AirPods then falls back to its OS level. A disconnected headset with nothing left shows "Not connected". Expiry runs on a timer, not only on the next redraw.
- **AirPods `battery`** is the lower of `left` and `right` that are known. `case` never counts towards it.
- **Precision.** A level is shown as the platform gets it. AirPods levels from the broadcast come in steps of 10. See [Platform differences](#platform-differences).

## When it watches

Generic headsets are event-driven on both platforms:

- Connect and disconnect come from OS notifications. No polling.
- Battery is read on connect and whenever the OS reports a change. When the platform has no change event for battery, it is read again at most once a minute while a headset is connected, and never while none is.

The AirPods broadcast needs an active Bluetooth LE scan. It runs only while all of these hold:

1. The module is on.
2. At least one AirPods is paired with this computer, and either **Show when the AirPods case opens** is on or an AirPods is connected.
3. Bluetooth is on and QNotch has access to it.
4. QNotch is not in game mode, and the session is not locked and the system not asleep. A display that is only off or asleep does not stop it: people listen with the screen off.

The scan filters for Apple's company id (`0x004C`) and message type `0x07` as early as the platform allows (Windows: the watcher's advertisement filter; macOS: the first bytes in the delegate, before any allocation). Bursts are coalesced, and unchanged state is not published.

### Which broadcast is yours

Without Apple's key a broadcast cannot prove whose AirPods sent it. A broadcast can update a paired AirPods only when both of these hold:

- Its model id equals a paired AirPods' `productId`.
- Its signal is at least the threshold. The starting value is -70 dBm; the prototype sets the final one. Windows' "no reading" value (-127) never passes.

Among the broadcasts of that model that passed in the last 10 seconds, the one with the strongest signal wins. Levels, in-ear and lid come from it; the others are ignored. A stranger's pair only wins when it is closer than yours and above the threshold.

- One pair sends many broadcasts a second, from both pods and from addresses that rotate. A sender (the platform's address or identifier for it) counts with the strongest signal it had in the window, and the winning sender's latest broadcast is the one used, so a pod's signal dipping for a moment does not hold back its newer state, such as the lid closing.
- A sender that sent nothing for 10 seconds drops out.
- When two senders have the same strongest signal, the one that sent most recently wins.
- When more than one paired AirPods has that model id, the winning broadcast updates the connected one; with none or several connected, the most recently connected one.

While the AirPods are connected, levels the OS gives directly (macOS: see [Platform differences](#platform-differences)) win over the broadcast.

The broadcast says which pod sent it. `left` and `right` are mapped from that flag, never from byte position alone.

### Broadcast layout

The payload is the Apple manufacturer data after the two-byte company id: Windows' `ManufacturerData.Data` as given, macOS' `kCBAdvDataManufacturerData` with its first two bytes (`4C 00`) removed. It is valid only when it is exactly 27 bytes long, byte 0 is `0x07` and byte 1 is `0x19` (25, the bytes that follow). Anything else is ignored.

| Byte | Bits | Meaning |
| --- | --- | --- |
| 0 | | Message type, `0x07` |
| 1 | | Remaining length, `0x19` |
| 2 | | Unknown |
| 3–4 | | Model id, little-endian: bytes `14 20` are `0x2014` |
| 5 | bit 1 | The sending pod is in an ear |
| 5 | bit 2 | Both pods are in the case |
| 5 | bit 3 | The other pod is in an ear |
| 5 | bit 5 | Sent by the left pod when set, the right pod when clear |
| 6 | bits 0–3 | Sending pod's battery |
| 6 | bits 4–7 | Other pod's battery |
| 7 | bits 0–3 | Case battery |
| 7 | bit 4 | Sending pod is charging |
| 7 | bit 5 | Other pod is charging |
| 7 | bit 6 | Case is charging |
| 8 | bits 0–2 | Lid open and close counter |
| 8 | bit 3 | Lid closed when set |
| 9 | | Colour |
| 10 | | Unknown |
| 11–26 | | Encrypted. Not used |

- A battery value from 0 to 10 is that many tens of percent. 11 to 15 mean unknown.
- A pod that is charging is not in an ear, whatever its in-ear bit says.
- `lidOpen` is the inverse of the closed bit. The bit means something only while a pod is in the case: both-in-case is set, or a pod is charging. Out of the case it reads open (a capture of a pod in an ear shows it), so a case-open peek needs a pod in the case.
- Model ids: `0x2002` AirPods, `0x200F` AirPods (2nd generation), `0x2013` AirPods (3rd generation), `0x2019` AirPods 4, `0x201B` AirPods 4 with ANC, `0x2030` and `0x2036` AirPods (5th generation), `0x200E` AirPods Pro, `0x2014` AirPods Pro 2, `0x2024` AirPods Pro 2 (USB-C), `0x2027` AirPods Pro 3, `0x200A` AirPods Max, `0x201F` and `0x202D` AirPods Max (USB-C), `0x2003` Powerbeats3, `0x2005` BeatsX, `0x2006` Beats Solo3, `0x2012` Beats Fit Pro. The name shown is always the OS device name; this list only decides `kind`.

This layout is reverse-engineered by the community and was cross-checked against two independent open-source decoders. The fixtures below pin it down; our own captures replace the synthetic cases as soon as we have them.

## Peeks

All peeks use the shell's peek (`Peek` on Windows, `peek` on macOS). As with every peek, nothing shows while the panel is open or in game mode.

| Peek | When | Glyph, tint | Leading | Trailing |
| --- | --- | --- | --- | --- |
| Connected | A headset connects. A headset already connected when the module starts, or when Bluetooth access is granted, has not just connected and shows nothing | The headset's [icon](#icons), primary text colour | "WH-1000XM5" | A [battery ring](#battery-ring) showing 80 |
| Connected, battery unknown | A headset connects and reports no battery | The headset's icon, primary text colour | "WH-1000XM5" | "Connected" |
| Case open | An AirPods case lid opens (`lidOpen` goes from false or unknown to true while a pod is in the case) | AirPods, accent | "AirPods Pro" | "L 80% · R 70% · Case 40%" |
| Low battery | A connected headset's `battery` falls below 20%, and again below 10% | Headphones or AirPods, warning | "AirPods Pro" | "Battery low · 10%" |

- The leading text is always the headset's `name`. macOS shows leading and trailing in its two wings. Windows shows one line, leading and trailing text joined by " · ": "AirPods Pro · L 80% · R 70% · Case 40%". A ring takes the trailing place with no " · " before it: "WH-1000XM5" then the ring.
- A charging level reads with the charging mark before it: "Case ⚡40%" (each platform uses its own charging glyph in place of ⚡).
- An unknown AirPods part is left out of the line: "AirPods Pro · L 80% · Case 40%". When every part is unknown, the line is just the name.
- A connected AirPods gets the connected peek too: its icon, its name and one ring with `battery` (the lower pod), charging when that pod is charging. Until its first broadcast arrives the ring shows the OS level, or "Connected" without one. The full L/R/Case line belongs to the case-open peek.
- One peek per headset within 10 seconds: when the case opens and the AirPods then connect, only the case-open peek shows. When a level arrives during that time, the shown peek updates its text instead of starting again.
- When the case opens within those 10 seconds while a connected peek is shown, that peek becomes the case-open peek: its text changes, it lasts until 6 seconds after the lid opened, and closing the lid ends it.
- The case-open peek lasts 6 seconds and ends early when the lid closes. The others last the shell's default.
- Low battery fires once per threshold per connection. It does not fire while that part is charging. A warning that comes up within another peek's 10 seconds waits and shows when they end, so it is never lost; it does not change the shown peek.
- Disconnecting shows nothing.

### Battery ring

The connected peek shows the level as a ring, drawn by QNotch on both platforms. The case-open and low-battery peeks stay text.

- **Shape:** a circular track with an arc over it. The arc starts at the top and runs clockwise, its length proportional to the level (0 draws no arc, 100 a full circle). The level's number sits in the centre, without "%", in tabular digits, sized so "100" fits.
- **Size:** the ring is as tall as the peek's text line allows on each platform (look). It never makes the peek taller.
- **Colour:** the arc is the success colour at 20% and above, the warning colour from 10% to 19%, and the danger colour below 10%. The track is the same colour at low opacity. While charging, the arc is the success colour whatever the level, and the platform's charging glyph sits just before the ring.
- **Motion:** when the peek appears the arc sweeps from empty to the level in about 400 ms, easing out. When the level changes while the peek shows, the arc moves from the old level to the new one in about 250 ms. With reduced motion there is no sweep: the ring arrives drawn, with the peek's 120 ms fade.
- **Accessibility:** the ring's accessible name is "Battery 80%" (`headphones.battery-level`), or "Battery 80%, charging" (`headphones.battery-level-charging`) while charging.
- **Shell:** the ring is part of the shell's peek, not the module's drawing, so other features can use it. A peek takes an optional gauge (a level from 0 to 100, and whether it is charging) in place of its trailing text, and updating a shown peek can change the gauge. Each platform documents the call in its architecture notes.

### Icons

| Headset | Windows | macOS |
| --- | --- | --- |
| Generic | The Segoe Fluent headphone glyph | SF Symbols `headphones` |
| AirPods, AirPods Pro, AirPods Max | QNotch's own earbud glyph: a rounded bud with a short straight stem, drawn as a line icon in the Segoe Fluent style at 16 px. It is our drawing, not a trace of Apple's product | SF Symbols `airpods`, `airpodspro` or `airpodsmax` by model, falling back to `headphones` when the symbol is missing |

The same icon is used in the peeks and on the Home card rows.

## Home card

Card id `headphones`, title "Headphones", default size small.

Rows, at most three, connected headsets first and then the most recently connected ones:

- Generic: glyph, `name`, and on the trailing end the level ("80%", `--`) or "Not connected".
- AirPods: glyph and `name` on the first line, nothing at its trailing end. The second line is one of:
  - "L 80% · R 70% · Case 40%" with charging marks, when at least one part is known. Unknown parts show `--` here (peeks leave them out).
  - The OS level ("80%") when it is connected and no part is known yet.
  - "Connected" when it is connected and nothing is known.
  - "Not connected".
  
  When a pod is in the ear and its level is known, the level is followed by a small in-ear dot, with the accessible name "in ear". An unknown level gets no dot.

States that replace the rows, with the action at the trailing end of the caption, as in [Shared patterns](ui-conventions.md#shared-patterns):

| State | Text | Action |
| --- | --- | --- |
| No headset paired | "No Bluetooth headphones paired" | "Bluetooth settings" link button, identifier `headphones-bluetooth-settings` |
| Paired, none connected | The rows, each "Not connected" | none |
| Bluetooth off | "Bluetooth is off" | "Bluetooth settings" |
| macOS: access not asked yet | "QNotch needs Bluetooth access to see your headphones" | "Allow" link button, identifier `headphones-allow` |
| macOS: access denied | The same text | "Open System Settings", identifier `headphones-allow` |

"Bluetooth settings" opens the platform's own Bluetooth page (Windows: Settings, Bluetooth & devices; macOS: System Settings, Bluetooth).

## Settings section

Section id `headphones`, title "Headphones". Rows, in order:

| Row | Control | Shown | Description |
| --- | --- | --- | --- |
| Show when connected | Switch, default on; identifier `headphones-show-connected` | Always | "Shows the battery for a moment when headphones connect." |
| Show when the AirPods case opens | Switch, default on (Windows: off, see [Platform differences](#platform-differences)); identifier `headphones-show-case` | While an AirPods is paired | "Shows your AirPods' battery when you open the case near this computer." |
| Warn when the battery is low | Switch, default on; identifier `headphones-low-battery` | Always | "Shows a warning at 20% and 10%." |

- The case row is hidden, not disabled, when no AirPods is paired, and comes back as soon as one is. Its value is kept.
- With **Show when the AirPods case opens** off, the scan still runs while an AirPods is connected, so the card and the low-battery peek keep left, right and case. It stops while none is connected. On Windows it then runs for up to 10 seconds once a minute, ending at the first broadcast that counts, and continuously while the panel is open (see [Platform differences](#platform-differences)).
- macOS adds the access state as the section's first line when access is not granted, with the same action as the card.
- Storage: `headphones.json` with `ShowConnected`, `ShowCase` and `LowBattery` on Windows, the camelCase forms on macOS. All three travel in setup codes. Device names, addresses and levels are never saved.

## Look

- Icons are listed under [Icons](#icons). The SF Symbols AirPods symbols may be used on macOS only, since Apple's licence limits them to Apple platforms and to referring to the product. This is a look difference.
- No renders, photos or 3D models of Apple products, and no copy of Apple's case-open card. The case-open peek is an ordinary QNotch peek.
- AirPods is named only to describe compatibility ("Works with AirPods", "AirPods Pro" from the OS device name). The feature is called Headphones on both platforms and in store listings.

## Platform notes

| | Windows | macOS |
| --- | --- | --- |
| Headsets, connect and disconnect | A `DeviceWatcher` over Bluetooth association endpoints with `System.Devices.Aep.IsConnected` | IOBluetooth connect and disconnect notifications |
| Generic battery | The Bluetooth battery device property (`{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2`). Undocumented; the prototype must check that the watcher reports its changes | The private `IOBluetoothDevice` battery properties, with `system_profiler SPBluetoothDataType -json` as a fallback read off the UI thread |
| AirPods broadcast | `BluetoothLEAdvertisementWatcher` with a manufacturer-data filter | A CoreBluetooth scan; macOS delivers Apple's manufacturer data to apps |
| AirPods exact levels | Not available: that part of the broadcast is encrypted with a key only Apple's accessory protocol gives, and Windows lets only kernel drivers open its channel | The private `batteryPercentLeft`, `Right` and `Case` while connected. The case can read 0 when unknown; treat 0 as unknown |
| Permission | None for the exe. The MSIX manifest adds the `bluetooth` device capability | `NSBluetoothAlwaysUsageDescription`: "QNotch uses Bluetooth to show your headphones' battery." The OS prompt shows once |

The parser is written from the published byte layout, not copied: the open-source references (AirPodsDesktop, LibrePods) are GPL-3.0, and QNotch is MIT.

## Platform differences

| Area | Windows | macOS | Kind |
| --- | --- | --- | --- |
| Default | On | Off; the tour tile and Settings, Features ask for Bluetooth access when it is turned on | Capability |
| AirPods levels while connected | Steps of 10, from the broadcast | Exact, from the OS | Capability |
| Bluetooth access row and states | None | Shown until access is granted | Capability |
| AirPods glyph | Headphone glyph | May use the SF Symbols AirPods symbols | Look |
| **Show when the AirPods case opens** default | Off: the case-open peek needs a continuous LE scan, which measured over the idle CPU limit ([Prototype results](#prototype-results)) | On | Capability |
| Scan while an AirPods is connected and the case peek is off | Up to 10 seconds once a minute, ending at the first broadcast that counts; continuous while the panel is open | Continuous | Capability |

## Analytics and privacy

- `headphones` joins the [analytics catalog](../tests/fixtures/analytics/catalog-v1.json) and both platforms' target lists, with targets `headphones_show_connected`, `headphones_show_case` and `headphones_low_battery` for `settings`/`change` (`enabled` carries the new value).
- Module `headphones` has two actions: `open_bluetooth_settings` (the card's **Bluetooth settings**) and `allow_bluetooth` (macOS: **Allow** or **Open System Settings**).
- Peeks, connects, levels and broadcasts record nothing.
- Device names, models, addresses, signal strengths and levels never enter analytics or logs. A log may count headsets and say whether the scan is running.

## Diagnostics

- **Demo data** (snapshot, smoke test): two headsets. "AirPods Pro" connected: left 80% in ear, right 70% in ear, case 40% charging. "WH-1000XM5" not connected. No scan and no Bluetooth access in diagnostics runs.
- **Snapshot:** `card-headphones.png` and `settings-headphones.png` by registry, plus `peek-headphones.png`, the collapsed surface showing the case-open peek with the demo AirPods, and `peek-headphones-connected.png`, the connected peek of the demo AirPods with its ring at 70 (the lower pod). It is not a `pill-<state>` name, because `scripts/check-snapshots.mjs` allows only the listed states there.
- **Fixtures:** [`tests/fixtures/headphones/proximity-pairing.json`](../tests/fixtures/headphones/proximity-pairing.json) holds broadcast payloads (hex, in the [layout](#broadcast-layout)'s form) with the expected parse. Both platforms' parser tests consume every case, valid and invalid. Each case has a `source`: `synthetic` cases are built by hand from the layout; `capture` cases are recorded from our own AirPods and replace synthetic ones over time.
- **Debug channel:** `headphones-event`, the same arguments and answer on both platforms.
  - `fixture` (a fixture case name), optional `rssi` (default -50) and optional `address` (any string naming the sender, so two calls can be two senders) feed one broadcast through the same path as the scan.
  - `connected` with `name`, optional `battery` and optional `product` (hex, `0x2014`) simulates a connect; with `product` the headset is an AirPods of that model.
  - The answer is `{ "counted": <bool>, "peek": { "leading": <text>, "trailing": <text>, "gauge": { "level": <0–100>, "charging": <bool> } } }`, with `peek` null when no peek is shown, `gauge` null when the peek has no ring, and `trailing` empty when it has one. `counted` says whether the broadcast passed the checks; it is absent for `connected`.
- **Smoke check** `headphones-peek`: a simulated connect with a battery shows the connected peek with the name and a gauge at that level, and one without a battery shows "Connected" and no gauge; a fixture with the lid open shows the case-open peek; two same-model fixtures above the threshold from two senders: only the stronger one's state shows.
- **Identifiers:** `headphones-bluetooth-settings`, `headphones-allow`, `headphones-show-connected`, `headphones-show-case`, `headphones-low-battery`. Card rows are `headphones-device-<index>`, from 0.

## Strings

The shared identifiers are in `locales/shared/` (English and Italian). Both platforms use them unchanged:

| Identifier | English |
| --- | --- |
| `headphones.module.title`, `headphones.module.description`, `headphones.name` | The module title and description; the card and section title |
| `headphones.level` | "{0}%" |
| `headphones.part.left`, `headphones.part.right`, `headphones.part.case` | "L {0}", "R {0}", "Case {0}", where `{0}` is a level (with its charging mark) or "--". Parts are joined with " · " |
| `headphones.connected` | "Connected": the trailing text when the battery is unknown |
| `headphones.peek.low-battery` | "Battery low · {0}" |
| `headphones.battery-level` | "Battery {0}": the battery ring's accessible name, `{0}` being a level such as "80%" |
| `headphones.battery-level-charging` | "Battery {0}, charging": the same while charging |
| `headphones.not-connected`, `headphones.in-ear` | Card row text; the in-ear dot's accessible name |
| `headphones.none-paired`, `headphones.bluetooth-off`, `headphones.bluetooth-settings` | Card states and their action |
| `headphones.show-connected`, `headphones.show-case`, `headphones.low-battery`, each with `.hint` | Settings rows |

The macOS access texts ("QNotch needs Bluetooth access to see your headphones", "Allow", "Open System Settings", "Asks for Bluetooth access.") go in `locales/macos/` under `headphones.`, added with the Mac code. "--" for an unknown level is not translated.

## Prototype first

Before the contract is final, a throwaway prototype on each platform answers:

1. **Idle CPU** with the module on and an AirPods paired, collapsed, for 10 minutes in a room with at least one iPhone and one other Mac. It must stay within the platform's documented idle CPU limit ([Diagnostics, Measure](diagnostics.md#measure)). If it doesn't, the case-open peek becomes opt-in.
2. **Signal threshold.** The weakest signal of a case opened at arm's length, and the strongest from AirPods across a room. Sets the -70 dBm starting value.
3. **Windows battery changes.** Whether the device watcher reports changes of the battery property, or the one-minute re-read is needed.
4. **Coverage.** Which of the headsets at hand report a generic battery at all, on each platform.

## Prototype results

### Windows

Measured 2026-12-03 on a Windows 11 desktop (build 26200, Intel Bluetooth adapter) with an AirPods Pro (`0x200E`) and two other headsets paired, none of them connected, in a home with phones and other Apple devices nearby. No AirPods case could be opened for the run.

1. **Idle CPU.** A process that does nothing but the filtered scan (Apple, `0x07`, passive) used 470 to 640 ms of CPU per minute, 0.8 to 1.1% of one core. Filtering on the whole `4C 00 07 19` prefix, or adding the watcher's signal filter at -70 dBm, did not lower it: the cost is the OS delivering every advertisement to the process before the filter, not the app's work. In the full app the scan added 50 to 125 ms per minute (0.08 to 0.2%) in a quieter period; the machine was busy with other work during that run, so treat that range as rough. Either way it does not stay within the 0.1% limit, so **Show when the AirPods case opens** is opt-in on Windows (default off), and a connected AirPods without it is scanned in short bursts.
2. **Signal threshold.** Not settled. The scan heard another AirPods (2nd generation, `0x200F`, not paired here) at -73 to -80 dBm, below the -70 dBm start value, so none of them counted. Arm's length with an opened case is still to be measured.
3. **Windows battery changes.** Not answered yet: no headset was connected during the run. The module watches the headset's device nodes for battery changes while it is connected, logs once when such a change event arrives, and re-reads once a minute either way.
4. **Coverage.** Not answered yet for the same reason. Every paired headset above lists the device nodes the battery property lives on; none had a value while disconnected, as expected.

The same scan also showed that the lid bit reads open while the pods are in ears (see [Broadcast layout](#broadcast-layout)).
