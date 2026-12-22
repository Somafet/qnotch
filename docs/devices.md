# Sharing with devices

**Devices** sends files and text directly between your computers and can keep notes and copied text in
sync. Native Windows and macOS implementations use a common [versioned protocol](../spec/devices.md).
Nothing goes through a cloud service.

## Pair two computers

1. Turn on **Devices** in Settings, Features on both computers.
2. On both, open Settings, **Devices** and choose **Add a computer**. They find each other on the same network.
3. Choose **Pair** next to the other computer's name. Both screens show a six-digit number.
4. If the numbers are the same, choose **They match** on both computers. If they differ, choose **Cancel**:
   something else on the network answered.

A computer can only be found, and can only be paired, while its **Add a computer** page is open.

If the other computer isn't listed, for example over Tailscale or on a network that blocks discovery, choose
**Enter an address…** and type the address the other computer shows on that page. The number check is the same.

Pair keys live in Windows Credential Manager or macOS Keychain. Settings store names, addresses and
preferences, not keys. Pairings are excluded from setup codes.

## Send and receive

- **Files:** drag them onto the notch and drop them on the computer, or right-click a file in the File tray and
  choose **Send to**. The Files tab shows progress and **Cancel**.
- **Text:** copy it, then right-click it in the Clipboard tab and choose **Send to**.

Received files are saved in `Downloads/QNotch/Devices` under their own name, with a number added when that name is
taken, and appear in the File tray. Received text appears in Clipboard history; it does not replace what you last
copied. With the Clipboard feature off, it is saved as a `.txt` file. Nothing is opened or run automatically.

**Receive text and files** refuses new transfers from one computer. **Remove**, in the computer's menu, revokes trust
and ends active connections; remove it on both computers. Turning **Local sharing** off closes the listener and stops
active transfers.

Files are limited to 2 GiB. A transfer can take as long as it needs, but stops when no data has moved for two minutes. Text can be up to 16,000 characters. Interrupted
partial files are removed. A completed receipt followed by a lost acknowledgement can produce a duplicate when
retried; this version does not promise exactly-once delivery.

## Reachability

Computers must reach each other over the local network or Tailscale. Ethernet and Wi-Fi can be mixed. Allow QNotch
on private networks if your firewall asks (port 45874 by default). macOS asks for local network permission. Guest
Wi-Fi often isolates devices. QNotch supports private and link-local IPv4 addresses and Tailscale IPv4 addresses, not
IPv6-only networks. If another app uses the port, turn Local sharing off and change it under **Advanced**.

Each computer's status is checked when you open Settings, Devices, and with **Check connection** in its menu. If a
computer's address changed, it shows as not reachable: open **Add a computer** on both and choose **Pair again**.
Pairing again turns that computer's sync switches off.

## Optional synchronization

Turn on **Sync notes** or **Sync clipboard text** for a computer, on both computers. These switches start off.
Clipboard sync shares future copied text and can include sensitive content. It skips copies made while sharing is off.
The sync service keeps clipboard text in memory, and the disk journal stores only its replay-prevention stamp. Images
are not synchronized.

Notes keep local edits while the other computer is offline and retry when it reconnects.
Concurrent edits preserve both versions: inspect them in Settings, Devices and choose **Use version**
to resolve the conflict. Clearing a note is synchronized as an edit, so replaying an older note
does not restore its text. A mismatch between the note file and sync journal after restart is
also preserved for resolution. Corrupt journals pause sync without replacing the files.

Sync supports notes up to 100000 UTF-16 code units, eight concurrent versions and 64 causal
authors. Resolve current conflicts before adding more versions. Turning off receiving from a computer also stops
synchronization with it. Turning local sharing off keeps pending note edits locally until sharing is on again.

## Checks

For running the builds and checking real LAN/Tailscale connections, see the
[manual test checklist](devices-testing.md).

Run `dotnet run --project tests/QNotch.DeviceTests -c Release` on Windows or macOS to test
the exact transport compiled into Windows. Native Mac tests cover the shared cryptographic fixtures
and actual Mac-to-Mac sockets. For native Swift/.NET interoperability, build that .NET project
and set `QNOTCH_DEVICE_TEST_DLL` to its absolute `bin/Release/net10.0/QNotch.DeviceTests.dll`
path before `bash scripts/macos/test.sh`. CI sets this automatically. Loopback compatibility
does not establish firewall permissions, discovery or physical Windows/Mac LAN reachability.
