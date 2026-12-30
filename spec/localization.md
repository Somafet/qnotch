# Interface language

Status: both apps implement this. What is still open is under [Known gaps](#known-gaps).

QNotch shows its interface in the language the user chooses. This file defines the Language setting, the shared catalogs, the string identifiers, plurals and the checks. Both apps implement the same contract; anything a platform does differently is listed under [Platform differences](#platform-differences).

## Languages

| Code | Name shown | Plural categories |
| --- | --- | --- |
| `en` | English | `one` (exactly 1), `other` |
| `es` | Español | `one` (exactly 1), `other` |
| `it` | Italiano | `one` (exactly 1), `other` |
| `zh-Hans` | 简体中文 | `other` (all counts) |

- English is the reference: every string has English text.
- A language's name is always shown in that language, whatever the interface language is.
- Codes are the ones the Calculator already uses (`zh-Hans`, not `zh-CN`).
- The apps offer every language that has a catalog in `locales/shared/`. Adding a language means adding its catalogs and its row here. Code changes only when the language needs a plural rule the apps do not have yet.

## Settings: Language

On Windows this is the first row of the General page. On macOS it is the first row of the first group of General.

| Row | Control | Shown | Description |
| --- | --- | --- | --- |
| Language | Pop-up with "System default", then every language by its own name, English first and the rest by code; default System default; identifier `language` | Always | "The language of QNotch's menus and text. Applies after a restart." |

Behavior:

- System default takes the first supported language from the system's preferred interface languages, in order (Windows: the display language; macOS: the preferred languages list). A regional form matches its base language (`it-IT` → `it`). With no match the interface is English.
- Simplified Chinese matches `zh-Hans` (including regional forms), `zh-CN` and `zh-SG`. Traditional Chinese (`zh-Hant`, `zh-TW`, `zh-HK`, `zh-MO`) does not select Simplified Chinese.
- The choice is saved at once and applies after a restart. While the saved choice differs from the one the app started with, a "Restart now" link button (identifier `language-restart`) shows at the trailing end of the row, after the pop-up. Choosing the starting choice again hides it.
- Storage: Windows saves `Language` in `general.json`, macOS saves `language` there. The value is `""` for System default, otherwise the code. A missing key or an unknown code counts as System default, and the rest of the file loads as before. It is a local preference and is never in setup codes.
- Day and month names follow the interface language, including the panel header date. Number formats do not change with this setting.
- The Calculator keeps its own Language preference and its own catalog. Its System language choice follows this setting when the user picked a language here. With System default here, it resolves the system language against the Calculator's own list, as it does today. The Calculator reads this setting at startup, so a change reaches it after the same restart.

## Catalogs

```
locales/
  shared/<code>.json     text both apps show
  windows/<code>.json    text only Windows shows, or Windows wording
  macos/<code>.json      text only macOS shows, or macOS wording
```

Each file has the same shape:

```json
{
  "code": "it",
  "name": "Italiano",
  "status": "Agent translation; not reviewed by a native speaker.",
  "strings": {
    "settings.general.language": "Lingua",
    "settings.general.language.hint": "La lingua dei menu e dei testi di QNotch. Si applica dopo un riavvio."
  }
}
```

- `name` is read from the `shared` file. `status` is for people; the apps ignore it.
- Keys in `strings` are sorted, so two changes to the same file merge cleanly.
- An app looks an identifier up in this order: its platform file in the active language, the shared file in the active language, its platform file in English, the shared file in English. An empty text counts as missing.
- So a platform file can add a string or override the shared one, per language. For the setup code button, macOS overrides the English "Apply and restart" with "Apply and Restart" and still uses the shared Italian.
- A plural family is in one file as a whole: when one member differs between the platforms, every member is in both platform files.

Where a string goes:

- **Shared:** the text is the same on both platforms. Wording that a contract in `spec/` quotes as exact belongs here.
- **Platform:** only that platform shows it, or its wording differs: a [platform term](ui-conventions.md#platform-terms) such as pill and notch, or button capitalization in English. A date pattern is platform text too, because each platform has its own pattern syntax. The same identifier in both platform files means the same message in each platform's wording.
- An override says the same thing as the shared text and differs in one language only, as with English button capitalization. Text with a platform term is in both platform files and never in the shared file: the English always, and each translation that exists. Text that says something else gets its own identifier.
- A string moves between files without a code change, because the identifier stays the same.

Each app carries the shared catalogs and its own: Windows embeds them in the executable, macOS bundles them in the app. An app loads English and the active language once, at startup.

## Identifiers

- Lowercase ASCII, dot-separated, each part made of `a-z`, `0-9` and `-`: `clipboard.empty.title`.
- The first part is the area: the module id for a module's text (`clipboard`, `weather`), `settings` followed by the page id for the shell's settings pages (`settings.general.language`), or `shell`, `tour`, `tray`, `updates` for the rest of the shell.
- A row's description is the row's identifier plus `.hint`. A tooltip ends in `.tip`.
- One identifier is one message in one role. Two places share an identifier only when they mean the same thing in the same grammatical role. "Off" as a choice in a list and "Off" as a status get their own identifiers.
- An identifier never changes meaning. Rewording keeps it. When the message says something else, it gets a new identifier and the old one is removed.
- Code names each identifier as a whole string literal, so the check finds it. An identifier is never built from parts at run time; a table of them lists each one in full.

## Placeholders and plurals

- A value goes in as `{0}`, `{1}` and so on. A translation uses the same placeholders as the English text and may reorder them. A plural member may leave out a placeholder its `other` has ("1 file"). Text has no other braces.
- A placeholder carries no format. Code formats a number or a date first and passes the result.
- A message with a count is a family: `files.count.one`, `files.count.other`. The parts are the CLDR category names (`zero`, `one`, `two`, `few`, `many`, `other`). English has `other` and may have `one`; a language has the categories its row in [Languages](#languages) lists. A missing category uses `other`.
- Code asks for the family by its base identifier with the count. The count is `{0}`.
- Lookup: take the count's category in the active language and look that member up there, then `other` there. If the active language has neither, do the same in English with English's category.
- A message is never assembled from translated pieces. A sentence with a variable part is one identifier with a placeholder, and each variant of a sentence is its own identifier.

## What is translated

Translated: everything a person reads or hears from assistive tech. That covers labels, descriptions, tooltips, accessibility names, empty and unavailable states, the tray or menu-bar menu, the welcome tour and the notifications QNotch raises itself.

Not translated:

- identifiers, saved values, analytics names and targets;
- logs, command line output, consumer JSON and diagnostics reports;
- product and brand names;
- what the user typed or copied, and text from other apps and services;
- demo data in snapshots;
- the Calculator's own text, which has its catalog;
- the phone-share web page, for now.

Status text that the command line or a consumer also reads stays English where it is stored. The interface translates it when it shows it.

## Translations

- Whoever adds a string writes the English text.
- A translation may be written by an agent in the same change. The catalog's `status` says so until a native speaker has reviewed that language.
- A change that adds or rewords English text updates every language in the same change. Where it cannot, it empties that language's entry, so the app shows English and the coverage report lists it. Nothing detects a translation that went stale, so this step is on the author.
- Corrections from native speakers are welcome as changes to `locales/` alone.

## Checks

`node scripts/ui-strings.mjs` reads both apps' sources and every catalog. `npm test` runs it.

It fails when:

- code uses an identifier that has no English text for that platform;
- an English identifier is used by no code on the platform, or platforms, its file serves;
- a translation's placeholders differ from the English text's;
- a plural family has no `other` in English, a language has part of a family without its `other`, or a family has a category its language does not list;
- an identifier breaks the rules in [Identifiers](#identifiers), or a file's keys are not sorted;
- a platform file repeats the shared text for the same identifier and language.

It reports, without failing, the identifiers each language has no translation for, per platform. A missing translation shows English and never blocks a change. A plural member that a language leaves out, while it has the family's `other`, shows that `other`: it is not missing and is not reported.

The check finds identifiers by these forms:

| | Text | Counted text | In a table, used later |
| --- | --- | --- | --- |
| Windows, C# | `L.T("id", args…)`, and `L.En("id", args…)` for output that stays English | `L.P("id", count, args…)` | `L.Id("id")` |
| Windows, XAML | `{core:T id}` | | |
| macOS, Swift | `L.t("id", args…)`, and `L.en("id", args…)` for output that stays English | `L.p("id", count, args…)` | `L.id("id")` |

## Diagnostics

`--snapshot`, `--smoke-test` and `--measure` render in English whatever the saved or system language is, so their checks see fixed text. That includes the Calculator's text.

`--language <code>` (snapshot and smoke-test) renders one of the [languages](#languages) instead, the Calculator included; an unknown code is an error (both apps: a message on standard error and exit code 2, as for their other bad diagnostic options). `--measure` always renders English; macOS refuses `--language` with it, exit code 2. When it is given, `snapshot.txt` and `smoke.txt` have a `language: <code>` line.

## Platform differences

| Area | Windows | macOS |
| --- | --- | --- |
| "Restart now" link | "Restart now" | "Restart Now", following the platform's button capitalization |
| Where the row sits | First row of General | First row of the first group of General |
| Day and month names | The interface language's culture | The interface language with the system's region, so the region's date order and clock stay. When the system already speaks the interface language, the system locale as it is |
| Number formats | English in every language | The system locale, as before. The Language setting does not change them |
| Where the catalogs are | Embedded in the executable | `Contents/Resources/locales` in the app. A development binary or a test run with no bundle reads the repository's `locales/` |
| Stored status of a notification (Expired, Answered…) | Saved in the interface language | Saved in English and translated when shown |
| Wording of the same id | | Where each app says the same thing in its own words (a platform term, or a row that describes platform behavior), the id is in both platform files. The [known gap](#known-gaps) on wording lists what still differs for no platform reason |

## Known gaps

- macOS: the Calculator's Mac-only texts, which its own catalog does not have (for example "New sheet (⌘T)" and "Return copies the result. F1 opens its explanation."), stay English in every language. They belong to the Calculator's catalog, not to these.
- macOS: Sparkle's update windows and the system's own panels (open and save panels, the color sampler) follow the system language, not this setting.
- macOS: the words Settings search matches besides page titles ("display monitor motion…") are English only.
- macOS: computed usage window names ("2-day", "45-min") and the permission line a Codex hook sends ("Codex needs your permission to use …") show in English, as on Windows.
- The AI usage lines "Resets {0}" and "Expires {0}" take a time phrase that is translated on its own ("in 2h 5m", "in under a minute"). When one of the two has no translation, the line mixes languages. Both apps.
- Windows: the Taildrop lines "Sent {0} to {1}" and "Saved {0} to Downloads" take a translated count phrase ("3 files") as `{0}`. macOS has whole sentences for these (`taildrop.sent-files-to`, `taildrop.saved-files-to-downloads`).
- The test notification sent from Settings keeps the language it was sent in when history shows it later. Both apps.
- Wording: about ninety ids have different English on the two platforms beyond a platform term or capitalization (for example `shell.your-home-is-empty`: "Your Home is empty" on Windows, "No cards on Home" on macOS, and most module descriptions). Each app kept its text when the Mac strings moved into the catalogs. Aligning one lets that id move to `locales/shared/`.
- Windows: the message of an error that the interface shows is also written to the log in the interface language.
- The Calculator has nine languages and the rest of the interface has four. The Calculator's catalog stays separate.
