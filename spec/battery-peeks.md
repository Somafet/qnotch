# Battery peeks

Status: Windows implements it. macOS follows on its own branch.

On a laptop, the `{surface}` shows a peek for a moment when the power cable is plugged in or pulled out, and warns when the battery runs low. The idea comes from boring.notch's charging indicator. QNotch already reads the battery for System stats, so these peeks belong to that feature: with System stats turned off there are none.

## Peeks

All peeks use the shell's peek (`Peek` on Windows, `peek` on macOS), with its default length. As with every peek, nothing shows while the panel is open or in game mode, and a newer peek replaces the one on screen.

| Peek | When | Glyph, tint | Leading | Trailing |
| --- | --- | --- | --- | --- |
| Charging | The power source changes from battery to external power, and the battery charges | Charging battery, success | "Charging" | "80%" |
| Plugged in | The power source changes from battery to external power, and the battery does not charge (it is full, or the OS holds the charge) | Charging battery, primary text colour | "Plugged in" | "100%" |
| On battery | The power source changes from external power to battery | Battery at its level, primary text colour | "On battery" | "80%" |
| Battery low | On battery, the level drops to 20% or below, and again to 10% or below | Low battery, warning at 20%, danger at 10% | "Battery low" | "20%" |

- macOS shows leading and trailing in its two wings. Windows shows one line, joined by " · ": "Charging · 80%".
- The level is the battery's percentage as the OS reports it, without decimals.
- Each platform uses its own battery glyphs (Windows: Segoe Fluent battery icons; macOS: the `battery…` SF Symbols).

## When peeks fire

- Only a computer with a battery gets them. A computer without one never shows them, and its settings rows are hidden. A desktop on a UPS that the OS reports as a battery counts as having one.
- The first reading after QNotch starts, after the computer wakes, and after either switch is turned on only sets the starting point. It shows nothing. A cable plugged in while the computer slept does not peek on wake.
- A change in charging alone (the battery becomes full, or the OS pauses charging) shows nothing. Only a change of power source does.
- The OS can report external power a moment before the battery starts charging. When the power source becomes external below 95% and the battery is not charging yet, the next reading decides between **Charging** and **Plugged in**. If that reading is on battery again (a brief contact), neither peek shows.
- Readings in the first 10 seconds after a wake are all starting points: the OS can report a stale level or power source then.
- **Battery low** fires once per threshold. It does not fire on external power. When the computer goes on battery, and at a starting point, a threshold the level is already at or below counts as shown: unplugging at 15% warns at 10%, not at 20%. Plugging in arms both thresholds again for the next time on battery.
- A warning that comes while the panel is open or in game mode is not shown later. Windows and macOS show their own low-battery warnings as well.

## Reading the battery

No new timers. Both platforms use the battery reading System stats already has, and react to the OS's power events:

- **Windows:** `GetSystemPowerStatus` in the stats sample. `WM_POWERBROADCAST` with `PBT_APMPOWERSTATUSCHANGE` takes a sample at once, so a cable change shows without waiting for the next sample. The power source is `ACLineStatus`; charging is `BatteryFlag` bit 8.
- **macOS:** the IOKit power-source notification (`IOPSNotificationCreateRunLoopSource`). It runs while either switch is on or the battery shows beside the notch, and stops otherwise. The power source is `kIOPSPowerSourceStateKey`; charging is `kIOPSIsChargingKey`.

## Settings

The rows are in the System stats settings section (id `stats`, titled with the module title, "System stats"), in a group with the header "Battery". On macOS the group comes after "Beside the notch". On Windows the section is new and holds only this group.

| Row | Control | Shown | Description |
| --- | --- | --- | --- |
| Show when plugged in or unplugged | Switch, default on; identifier `stats-power-peek` | With a battery | "Shows the battery level for a moment when the power connects or disconnects." |
| Warn when the battery is low | Switch, default on; identifier `stats-low-battery` | With a battery | "Shows a warning at 20% and 10%." |

- Without a battery the group is hidden. On Windows, where the section would then be empty, the section is not listed at all. Windows decides this at start, and lists the section when the OS cannot yet say whether there is a battery.
- Storage: Windows saves `PowerPeek` and `LowBattery` in `stats.json`; macOS saves `powerPeek` and `lowBattery` in its stats settings. Both travel in setup codes under module `stats`, with the Windows names `PowerPeek` and `LowBattery` on both platforms.
- Analytics: `settings`/`change` with targets `stats_power_peek` and `stats_low_battery`; `enabled` carries the new value. Peeks and battery readings record nothing.

## Checks

- **Demo data** (snapshot, smoke test): a stand-in battery at 80%, on battery, not charging. Diagnostics never read the real battery for this feature, so the results are the same on a desktop.
- **Snapshot:** `settings-stats.png` by registry, and `peek-battery.png`, the collapsed surface showing the Charging peek at 80%.
- **Smoke check** `battery-peeks` ([Diagnostics](diagnostics.md#smoke-checks)), on the stand-in battery:
  1. The starting reading (80%, on battery) shows no peek.
  2. External power while charging shows "Charging" with 80%. Full on external power shows nothing new.
  3. Back on battery shows "On battery".
  4. 21% shows nothing; 20% shows "Battery low" with 20%; 15% shows nothing; 10% shows "Battery low" with 10%.
  5. With **Show when plugged in or unplugged** off, a power change shows nothing. With **Warn when the battery is low** off, crossing 20% shows nothing.
  6. With no battery, the Battery group is hidden.

## Wording

| Id | English |
| --- | --- |
| `stats.module.title` | System stats (exists; the Windows section title) |
| `stats.battery` | Battery (exists) |
| `stats.show-when-plugged-in-or-unplugged` | Show when plugged in or unplugged |
| `stats.show-when-plugged-in-or-unplugged.hint` | Shows the battery level for a moment when the power connects or disconnects. |
| `stats.warn-when-the-battery-is-low` | Warn when the battery is low |
| `stats.warn-when-the-battery-is-low.hint` | Shows a warning at 20% and 10%. |
| `stats.charging` | Charging |
| `stats.plugged-in` | Plugged in |
| `stats.on-battery` | On battery |
| `stats.battery-low` | Battery low |

All are shared text. The shared catalogs already have the new strings in English and Italian.

## Later

[Headphones](headphones.md#battery-ring) added a battery ring to the shell's peek. The Charging, Plugged in and On battery peeks could show it in place of the percentage. That is a separate change to this contract.
