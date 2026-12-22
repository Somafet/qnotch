# Manual Devices test

The automated suite covers Windows transport peers, native Mac peers, and native Swift/.NET
interoperability in both directions. This checklist covers actual computer-to-computer reachability.
Record the two OS versions, network type and results separately from loopback tests.

## Run the current build

Windows: quit the old QNotch copy, then launch `dist/QNotch.exe` through Explorer. Build it first using the [Windows guide](windows/development.md).

Mac: build the matching revision in your QNotch checkout and launch it.

```sh
bash scripts/macos/build.sh
open dist/macos/QNotch.app
```

Quit the previously running Mac copy first. These are development builds, not a public Mac
release; the [Mac guide](macos/README.md) explains Xcode requirements and signing status.

## Pair and share

1. Turn on Devices in Settings, Features on both computers. Open Settings, Devices on one and check that it does not
   listen yet (port 45874 by default). Choose Add a computer on both. Each should list the other by name within a
   few seconds. Close the page on one: it should leave the other's list.
2. Choose Pair on one computer. Both show the same six digits. Choose They match on one: it waits, and neither lists
   the other as paired. Choose Cancel on the other: neither is paired, and the first says who cancelled.
3. Pair again and confirm on both. Repeat from the other computer, and once by choosing Pair on both at the same time.
   Let one attempt run out after two minutes.
4. Across networks, use Enter an address with the other computer's `100.x.x.x` Tailscale address. Try a wrong address
   and an address whose computer is not on the Add a computer page.
5. Both computers should show Reachable. Quit QNotch on one and use Check connection on the other.
6. Drop two files on the computer on the drop screen, then use Send to in a tray tile's menu. The Files tab shows
   progress and Cancel. On the other computer the files appear at the front of the tray with "From" and the name, and
   the closed notch shows a peek. Try a folder: its tile is disabled.
7. Send text with an emoji, non-ASCII characters and a newline from a Clipboard entry's menu, in each direction. It
   arrives as a Clipboard entry with the exact content, and pasting still gives what was copied last. Turn the
   Clipboard feature off on the receiver and send again: it arrives as a .txt file.
8. Turn the File tray off and send and receive a file. Progress shows in Settings, Devices.
9. Transfer an empty file and a file larger than 64 KiB in both directions. Compare SHA-256
   checksums. Send the same name twice and verify neither received copy replaces the other.
10. Cancel a large transfer and disconnect during another. Partial `.part` files should disappear,
    the original file should remain unchanged, and another transfer should work after reconnecting.
11. Turn off receiving for the computer. Incoming sends and sync should be refused.
    Restore the permission, restart both apps, and verify the saved pairing works again.
12. Remove the pairing on one computer only. New requests must fail. Choose Pair again on the other and verify that
    it works. Turning Local sharing off must close its listener and active transfers.

## Sync

1. Turn on Sync notes on both computers. If existing notes differ,
   verify that Devices preserves both versions and shows resolution controls. Choose a version.
2. Edit the note on one computer, then the other. Each edit should arrive automatically.
3. Take one device offline, edit both notes independently, then reconnect. Both versions must
   remain available for resolution; neither should silently overwrite the other.
4. Resolve the conflict and clear the note. Restart both apps and reconnect. An older copy must
   not restore the cleared text.
5. Turn on Sync clipboard text on both computers. Copy text on each
   and paste it on the other. Receiving a copy must not repeatedly bounce it between devices.
6. Turn clipboard sync off on either computer and verify new copies stop arriving there.
   Turning note sync off must not stop explicit file or text sends.

Run the pair/share/sync checks for Windows → Mac, Mac → Windows, Windows → Windows and
Mac → Mac when those pairs of computers are available. Record the build commit, OS, connection
type, direction and any failure. Never include pair keys or personal note/
clipboard content in a public report.
