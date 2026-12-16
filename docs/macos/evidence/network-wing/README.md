# macOS network rate in the left wing

Captured on 2026-12-16 on Mac14,2 (built-in display with a camera housing), macOS 26.3, release/arm64, for issue #199. Network is on the left and RAM on the right; every other wing stat and the weather pill are off.

The run used `--snapshot` (render only, fresh data) with a temporary scenario that is not in the repository. Live sampling was paused, and the same readings were given to both builds:

1. `↓96K ↑88K`: the rate fits the network text's 78-point minimum.
2. The panel opens, `↓100K ↑48K` arrives (85 points), and the panel closes.
3. The next reading, `↓101K ↑47K`, has the same width.

| Step | Before | After |
| --- | --- | --- |
| 1 | ![](before-1-narrow.png) | ![](after-1-narrow.png) |
| 2 | ![](before-2-wider-after-close.png) | ![](after-2-wider-after-close.png) |
| 3 | ![](before-3-next-sample.png) | ![](after-3-next-sample.png) |

Before is the fixed build with only the old check put back: the wings were measured again when a stat showed or hid, not when its width changed. Closing the panel placed the wider rate in the old wing, where it did not fit beside the camera, so the left cluster was dropped, and the next reading of the same width did not bring it back. After, the wing grows by one 8-point step and both rates stay visible.
