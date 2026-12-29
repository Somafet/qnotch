# AI usage: pace and in use

Status: contract for both apps. What a platform does not do yet is under [Known gaps](#known-gaps).

The AI feature shows plan usage for Claude Code and Codex: one or more windows per provider (5-hour, Weekly and so on), each with a percentage, a bar and its reset. This file defines two additions that both apps show the same way: a line that says whether the limits last at the current pace, and a dot that says a provider is being used right now. Everything else about the usage views stays as each app has it.

Terms: the **Usage card** is the AI usage card on Home, with one row per provider. The **provider card** is a provider's card on the AI tab, with every window. Wording follows [UI conventions](ui-conventions.md) and [Interface language](localization.md).

## Pace

### The forecast

Each window is looked at alone, with what the reading already has: the percentage used, the reset time and the window's length.

A window has a forecast when all of these hold:

- its length is known and above zero;
- its reset time is known and in the future;
- it is under 100% used;
- at least a tenth of the window has passed. The time passed is the length minus the time left until the reset, and never below zero: a reset further away than the window is long counts as no time passed. Before that the average says too little.

For such a window:

- at 0% used it **lasts**;
- otherwise the time until it is full is `(100 − used) × passed ÷ used`. That is the average pace since the window began, not the pace of the last minutes;
- it **fills** when that time is shorter than the time left until the reset. Otherwise it **lasts**.

A window at 100% has no forecast: its row already says so. "Under 100%" and "at 0%" are judged on the reading itself, not on the rounded figure the row shows, so a window at 99.6% reads "100%" and can still have a forecast.

### The line

A provider with a good reading has at most one pace line.

| State | Text | Color |
| --- | --- | --- |
| At least one window fills | "{0}: full {1} at this pace" for the window that is full first, or of two that are full at the same moment the one shown first. `{0}` is the window's name as the row shows it, `{1}` the time until it is full, as the reset times are written ("in 1h 20m", "in under a minute") | Warning, as a bar from 75% |
| No window fills, and every window shown has a forecast | "Lasts until the reset at this pace" | Muted, as the reset times |
| No window fills, and only some windows have a forecast | "{0}: lasts until the reset at this pace". `{0}` is the names of the windows that have one, in the order shown, joined with ", " | Muted |
| No window has a forecast | No line, and no room kept for it | |

- **Provider card.** The line sits under the last window's bar and above the banked resets line, in the size of the banked resets line. It is one line, cut with an ellipsis when it does not fit.
- **Usage card.** A provider's row keeps its layout. Only while a window fills, the row's second line (the second window and the reset) shows "{0}: full {1}" in the warning color instead, with the same `{0}` and `{1}`. A provider whose windows last shows its usual second line.
- A provider that is unavailable or still checking has no pace line.
- The line is computed when the reset times are: on a new reading, and when the panel opens. Nothing ticks for it and no timer is added.
- The command line and consumer output (`usage --json`) do not change.

### Strings

| Identifier | English | Español | Italiano |
| --- | --- | --- | --- |
| `ai.pace.full` | {0}: full {1} at this pace | {0}: lleno {1} a este ritmo | {0}: pieno {1} a questo ritmo |
| `ai.pace.full-short` | {0}: full {1} | {0}: lleno {1} | {0}: pieno {1} |
| `ai.pace.lasts` | Lasts until the reset at this pace | A este ritmo alcanza hasta el reinicio | A questo ritmo basta fino all'azzeramento |
| `ai.pace.lasts-named` | {0}: lasts until the reset at this pace | {0}: a este ritmo alcanza hasta el reinicio | {0}: a questo ritmo basta fino all'azzeramento |

### Examples

Both apps test these. Times are relative to now; "5-hour" is 18,000 s long and "Weekly" 604,800 s.

| Windows of one provider | Line on the provider card |
| --- | --- |
| 5-hour 60% used, resets in 3h | "5-hour: full in 1h 20m at this pace" (2h passed, full in 80 min, before the reset) |
| 5-hour 30% used, resets in 1h | "Lasts until the reset at this pace" (4h passed, full in 9h 20m) |
| 5-hour 5% used, resets in 4h 45m; Weekly 20% used, resets in 3d 12h | "Weekly: lasts until the reset at this pace" (the 5-hour window is in its first tenth) |
| 5-hour 50% used, resets in 2h 30m; Weekly 90% used, resets in 1d | "Weekly: full in 16h 0m at this pace" (the 5-hour window fills exactly at its reset, so it lasts; Weekly is full in 16h, before its reset) |
| 5-hour 80% used, resets in 2h 30m; Weekly 90% used, resets in 1d | "5-hour: full in 37m at this pace" (full in 37.5 min, sooner than Weekly) |
| 5-hour 100% used, resets in 1h | no line |
| 5-hour 0% used, resets in 2h | "Lasts until the reset at this pace" |
| 5-hour 40% used, resets in 4h 40m | no line (first tenth) |
| A window with no known length, 70% used | no line |

On the Usage card the first and fifth rows read "5-hour: full in 1h 20m" and "5-hour: full in 37m", the fourth "Weekly: full in 16h 0m", and the others keep their usual second line.

## In use

A provider is **in use** while the Agents feature shows at least one session of that provider's agent as working: Claude Code sessions for the Claude Code provider, Codex sessions for the Codex provider. T3 Code sessions count by the agent they run. A session that needs you, is done or is ready does not count.

- A small round dot in the accent color follows the provider's name, on the Usage card row and on the provider card. It is the working dot of the collapsed `{surface}`, at about 6 across, centred on the name's line.
- It does not move, pulse or blink.
- Its tooltip and accessibility label are "In use". Its accessibility identifier is `ai-in-use`.
- It shows whatever the reading says, also while a provider is unavailable or checking: it says the agent is working, not what the usage is.
- With several Claude accounts, the dot is for the provider, not for the account the row shows: a session does not say which account it uses.
- With the Agents feature off, or with no working session, there is no dot and no room is kept for it.
- It follows the Agents feature's own changes. Nothing polls for it, and the collapsed `{surface}` does not change with it.

| Identifier | English | Español | Italiano |
| --- | --- | --- | --- |
| `ai.in-use.tip` | In use | En uso | In uso |

## Known gaps

None yet.
