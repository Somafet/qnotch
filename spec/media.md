# Media

The Media module (`media`) shows what is playing, with its artwork, and offers play/pause, previous, next and seeking. It contributes a Home card (`media`, "Now playing"), a tab (`media`, "Media") and the title beside the `{surface}`. This contract covers both platforms; each reads the operating system's media sessions with its own APIs.

## Source

| | Windows | macOS |
| --- | --- | --- |
| Where it comes from | Every app's media session (WinRT `GlobalSystemMediaTransportControlsSessionManager`) | The app macOS shows as now playing, read through the bundled [MediaRemote adapter](#macos-mediaremote-adapter) (*adapter path*). When the adapter cannot be used, Music and Spotify through their notifications and Apple Events (*fallback path*) |
| Apps | Any app that registers a session: browsers, Spotify, players, Podcasts | Adapter path: any app that registers with macOS as now playing (Safari, Chrome and other browsers, Podcasts, Music, Spotify, players), including a player without a bundle (shown without an app name). Fallback path: Music and Spotify only |
| Which one is shown | The session Windows calls current, unless the user picked another | Adapter path: the app macOS elects. Fallback path: the player that last started playing, unless the user picked the other |
| Artwork | From the session, decoded at 128 px, filling its square tile | Adapter path: from the session's own image data, filling the square tile (a 16:9 video thumbnail is cropped at the centre, not squashed). Fallback path: Music's artwork through Apple Events; Spotify shows its app icon (its artwork is only a web address) |
| Permission | None | Adapter path: none. Fallback path: macOS asks once per player before QNotch controls it (Privacy & Security, Automation) |

No network request is made for media, on either platform. Track data (title, artist, album, artwork, app) stays in the app: it is never sent in analytics or written to logs. Analytics events are the ones in [Analytics](analytics.md): play/pause, next, previous, session choice and seek (one per drag), and no playback observations.

## Controls

The card and the tab show the artwork, the title, the artist (or the app name when there is no artist), the album, a seek bar with the elapsed and total time, and previous, play/pause and next, in that order.

- **Play/pause** toggles at once on screen and is corrected by the next event from the session.
- **Seek** jumps to the dragged position. The elapsed time advances at the session's playback rate (a podcast at 2× advances two seconds a second). It shows only when the item has a length; a live stream or an item without a duration has no seek bar and no times.
- **A control the session does not support is disabled**, not hidden (the item has the control, but cannot use it right now; [UI conventions](ui-conventions.md#shared-patterns)). Windows reads `IsPlayPauseToggleEnabled`, `IsNextEnabled`, `IsPreviousEnabled` and `IsPlaybackPositionEnabled`. The macOS adapter path reads the session's supported commands: play/pause needs `TogglePlayPause` (or `Play` while paused, `Pause` while playing), previous needs `PreviousTrack`, next needs `NextTrack`, and seeking needs `ChangePlaybackPosition` (command 24). When the session lists no commands at all, every control stays enabled and its command is sent with `--force`. The fallback path supports every control.
- **Session switcher.** Windows shows a switcher when more than one session exists. The macOS fallback path shows a chip per player when both Music and Spotify have a track. The macOS adapter path has none; see [Known gaps](#known-gaps).

## Wording

| State | Windows | macOS adapter path | macOS fallback path |
| --- | --- | --- | --- |
| Feature description (Settings, Features; the tour) | "Track, artwork and controls for anything that plays media." | same | same |
| Nothing playing, title | "Nothing playing" | same | same |
| Nothing playing, tab | "Start music or a video in any app and it shows up here." | same | "Play something in Music or Spotify and it shows up here." |
| Nothing playing, card | "Play something and it shows up here." | same | "Play something in Music or Spotify." |
| A player refused Apple Events | — | — | "QNotch may not control {0}. Allow it in System Settings, Privacy & Security, Automation." |
| No media sessions | "Media controls unavailable" with "Windows did not provide media sessions." | — (falls back instead) | — |

The shared text is in `locales/shared`: `media.module.description`, `media.start-music-or-a-video-in`, `media.play-something-and-it-shows-up` and the titles and control names. The fallback wording and the Automation message are in `locales/macos`. The feature description is the same on both paths because the Mac falls back only when the adapter fails, which it does not know before Media starts.

## Resources

- **Windows:** the provider is event driven on the thread pool. The progress is interpolated once a second only while the panel shows Home or Media.
- **macOS adapter path:** one long-lived `stream` child process, started when Media starts and stopped when Media is turned off or QNotch quits. It reports changes as JSON lines; QNotch never polls it and runs no timer while nothing plays. The progress is interpolated once a second only while the card or tab is on screen. The child also stops when QNotch crashes or is killed, through a pipe it watches, so no `perl` process is left behind.
- **macOS fallback path:** the players' distributed notifications; Apple Events for controls, the position when the panel first opens, and Music's artwork. A player that is not running is never launched.

## macOS: MediaRemote adapter

Since macOS 15.4 MediaRemote, the private framework behind the system's Now Playing, answers only processes whose bundle identifier starts with `com.apple.`. QNotch bundles [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) (BSD-3-Clause, pinned to a release): Apple's `/usr/bin/perl` loads its small framework and streams now playing. The framework, its test client and the script are built from the vendored source and ship inside `QNotch.app`, signed with it. Nothing is downloaded.

- **Start:** `/usr/bin/perl <script> <framework> <test client> stream --micros --debounce=100`, with absolute paths inside the bundle. `--micros` gives times as `durationMicros`, `elapsedTimeMicros` and `timestampEpochMicros`.
- **Commands:** `send 2` (toggle play/pause; `send 1` or `send 0` when the app accepts only pause or play), `send 4` (next), `send 5` (previous) and `seek <microseconds>`, each a short `perl` run, in the order they were asked for; the steps of a drag collapse into the latest position, and while the knob is held the stream's positions do not move it. They go to the app macOS elects. A command listed without `enabled: true` counts as unsupported, as the adapter's `send` treats it.
- **Falling back:** QNotch uses the fallback path for the rest of the run when the script, framework or `/usr/bin/perl` is missing, when `stream` exits with an error, or when `test` fails. A `stream` that ends any other way (a crash, a signal) is restarted at most twice, 5 and then 30 seconds later, and shows nothing while it waits; after that QNotch falls back until the system wakes from sleep, which tries the adapter again. A stream that ran for over a minute gets its two restarts again. The next launch always tries the adapter again.
- **Diagnosis:** `test` briefly creates a fake now playing item, so it never runs on launch. It runs at most once per launch, and only to diagnose a suspected failure: when Music or Spotify announces that it plays while the stream has reported nothing for 3 seconds. If `test` fails, QNotch falls back. Without the test client there is no diagnosis; the stream itself does not need it.
- **stderr:** lines on standard error do not stop the stream; QNotch discards them.
- **Diagnostic runs** (`--snapshot`, `--smoke-test`, `--measure`) never start the adapter or send Apple Events. They show a demo track.

## Diagnostics

- Snapshot and smoke runs show a demo track (macOS: "Teardrop" by Massive Attack; Windows: "Midnight City" by M83) and the extras `media-empty` and `media-empty-card` with the adapter path's empty text.
- Identifiers (macOS): the title beside the `{surface}` is `media-segment`; the controls are `media-previous`, `media-play`, `media-next` and `media-seek`. Snapshot outlines list them, and the debug channel's `press --id` presses them. No automated check presses them yet.

## Known gaps

- **macOS has no session switcher on the adapter path.** macOS exposes only the app it elects as now playing, and commands go to that app ([adapter issues #41 and #48](https://github.com/ungive/mediaremote-adapter/issues/41)). Windows lists every session.
- **macOS relies on a private framework** through the adapter. A macOS update can break it; QNotch then falls back to Music and Spotify.
