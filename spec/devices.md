# Local devices protocol, version 1

Devices is an independently enabled module with its own Settings page. Networking is off until
the user enables local sharing. There is no cloud service. Version 1 uses reachable IPv4 LAN
addresses (including loopback for tests and Tailscale's 100.64.0.0/10 overlay); guest-network
isolation, overlay ACLs and firewalls can prevent access.

## Trust

Two computers trust each other after the user has compared a six-digit number on both screens and
confirmed it on both. There is no invitation, and nothing is copied or typed. The number is not a
secret: it proves that nobody sits between the two computers.

- **Add mode.** A computer can be found, and accepts pairing connections, only while its **Add a
  computer** view is open. Outside it, close a pairing connection without a reply and advertise nothing.
- **One at a time.** An instance has at most one pairing in progress, incoming or outgoing. Close others.
- **Attempts.** Accept at most five pairing connections per minute per instance, on a monotonic clock.
- **Time.** The key exchange has ten seconds. The two confirmations have two minutes from when the number shows.
- **Storage.** The permanent key goes in Credential Manager / Keychain, not JSON. Each pairing is
  independent; removing one deletes its key and ends its connections.
- **Logs.** Never log keys, nonces, codes, names, addresses or content.

The four-connection limit also bounds unauthenticated sockets and pending work. A connection without a
valid first request ends after ten seconds. An authenticated operation ends when no complete frame
has been sent or received for two minutes. There is no limit on its total time.
Open receive files are tracked and deleted during stop, including while their asynchronous I/O is
unwinding, so normal application exit leaves no parts.

## Discovery

DNS-SD over multicast DNS, only while in add mode. Register the service and browse for others when the
view opens. Unregister and stop browsing when it closes, when sharing stops and at exit.

- Service type `_qnotch._tcp`, domain `local.`, port: the listening port.
- Instance name: the device id. TXT: `v=1` and `n=` the computer's name in UTF-8, cut at a character
  boundary to at most 200 bytes.
- List an entry only when `v` is 1, its id is valid and not this computer's, and it has a usable IPv4
  address ([Reachability](#local-devices-protocol-version-1)). Group by id. Sort by name, then id. Treat
  names as untrusted text: one line, no control characters, at most 80 UTF-16 code units.
- A computer can publish several IPv4 addresses, and most of them may only work on that computer (WSL,
  Hyper-V, containers). Look at all of them, not only the first, and take the best: on a network this
  computer is on, then another private address, then Tailscale's range, then link-local (169.254), and
  last an address this computer has itself. On Windows only networks with a gateway count as "is on".
- When looking up an entry's address fails, try again while it stays listed.
- An entry that disappears leaves the list.
- Discovery is a convenience and proves nothing. Every check is in the pairing exchange.

Multicast does not cross Tailscale or most guest networks. **Enter an address…** covers those: it
connects to an IPv4 address the user types and continues with the same exchange.

## Wire encoding

One TCP connection per operation. The client sends a length-prefixed UTF-8 JSON hello:
`{"v":1,"id":"<sender UUID>","pair":false,"nonce":"<base64 of 32 fresh random bytes>"}`.
The client nonce prevents a recorded server challenge and acknowledgement from being replayed to
a new client connection. Lengths are unsigned 32-bit big-endian.
Hello is at most 1024 bytes. UUIDs use lowercase hyphenated strings.
The server sends a fresh random 32-byte challenge before authentication.

Derive the connection key as HMAC-SHA256(pair key,
`challenge || SHA256(exact hello bytes) || UTF8("qnotch-devices-v1")`).
Every subsequent frame is length-prefixed `nonce[12] || ciphertext || tag[16]`, using AES-256-GCM.
The encrypted plaintext is at most 65536 bytes. Nonces are independently random.
AAD is `challenge[32] || direction[1] || sequence[8]`, sequence unsigned big-endian,
starting at zero independently in each direction. Direction is 0 for client to server, 1 for
server to client. Wrong keys, replays on another connection, reordered frames and tampering fail
authentication. Close on malformed or unauthenticated input. Connection slots and timeouts are bounded.
The client gives up when the challenge has not arrived ten seconds after it started to connect, so a computer
that is off fails soon. Only then does the two-minute idle deadline start.

Pairing connections use their own exchange ([Pairing exchange](#pairing-exchange)). Everything after
that, and every later connection, is as above.

JSON uses camelCase keys, UTF-8, no BOM. Unknown versions and operations are rejected.
Request and reply metadata are encrypted. Replies have `ok` and optional `error`, `id`, `name`.

- `text`: `text` (up to 16000 characters). Hand it to the receiver's
  [text inbox](#where-received-content-goes); never execute it or put it on the system clipboard.
  Reply only after receipt is committed.
- `file`: `name`, `size` (0 through 2147483648). Receiver checks permission and replies `ok`.
  Client streams encrypted raw chunks of at most 65536 bytes until exactly `size` bytes have
  arrived. Receiver commits the inbox file atomically under a free name and replies `ok` again.
  Empty files still get the final acknowledgement. Failures remove partial files.
- `ping`: authenticated connection check, reply `ok`. An authenticated refusal (receiving is off) also proves the peer is reachable.
- `sync`: `size` is the byte length of a UTF-8 SyncBundle, at most 8 MiB. Receiver replies `ok`,
  then reads exactly that many bytes in encrypted chunks. It merges the bundle and sends a reply
  with `ok` and `size`, followed by the response bundle in encrypted chunks. Unknown/disabled
  sync sources are ignored. Both directions require local, per-peer consent for each source.

## Pairing exchange

The computer where the user clicked **Pair** connects and is the initiator (I). The other is the
responder (R). The first three packets are length-prefixed UTF-8 JSON in the clear, at most 1024 bytes each.

1. I → R: `{"v":1,"id","pair":true,"name","port","commit"}`. `port` is I's listening port. `commit` is
   base64 of SHA256(UTF8("qnotch-pair-commit-v1") || I's public key || I's nonce).
2. R → I: `{"v":1,"id","name","port","key","nonce"}`.
3. I → R: `{"key","nonce"}`. R closes the connection unless they match `commit`.

Keys are fresh P-256 keys for each attempt, sent as base64 of the 65-byte uncompressed point. Nonces are
32 fresh random bytes. Both sides reject a point that is not on the curve, an invalid id, their own id, an
empty name or one over 80 UTF-16 code units, and a port outside 1 to 65535. The commitment is what makes six digits
enough: I fixes its key and nonce before it sees R's, and R cannot see I's when it chooses its own, so
someone in the middle has one blind guess in a million per attempt. Never skip or reorder these steps.

Both sides then compute:

- `T` = SHA256(UTF8("qnotch-pair-v1") || each of the three packets' exact JSON bytes, in order, each
  preceded by its length as an unsigned 32-bit big-endian number).
- `Z` = the 32-byte x-coordinate of the P-256 ECDH result.
- `K` = HKDF-SHA256(input `Z`, salt `T`, info UTF8("qnotch-pair-v1"), 72 bytes).
- Channel key = `K[0..32]`. Permanent pair key = `K[32..64]`. Code = `K[64..72]` as an unsigned big-endian
  number modulo 1000000, padded with zeros to six digits.

[pair-v1.json](../tests/fixtures/devices/pair-v1.json) pins all of these. Both screens now show the code.
The connection continues with the encrypted frames above, using the channel key and `T` as the challenge;
I is the client. Messages are `{"op":…}`:

- `confirm`: this side's user chose **They match**.
- `cancel`: this side's user cancelled, or its time ran out. Allowed at any point before `saved`.
- `saved` or `failed`: sent once this side has both confirmations and has tried to store the pairing.

A side stores the pairing only after its own user confirmed **and** it received `confirm`. It uses the
pairing only after it also received `saved`. On `cancel`, `failed`, any other message, a lost connection or
a timeout before that, it undoes its own record and puts back the pairing it replaced, if there was one.

The last message must arrive. The side that ends the pairing with `cancel` or `failed` waits up to a second for the
other to close before it closes. When sending `confirm` or `saved` fails, read on: a `cancel` or `failed` that is
already there is the result. A pairing with a failed send never succeeds.

Each side stores the other's id, name, listening port and address: the address it dialled (I) or the remote
address of the connection (R). No network request accepts a filesystem path.

- **Pairing again** replaces the old pairing with that id: new key and address, switches back to their
  defaults. This also repairs a pairing whose address changed or that was removed on one side only.
- **Both click Pair.** When a pairing connection arrives from the computer this one is connecting to, and no
  code shows yet, the side with the lower id (ordinal) keeps its own attempt and closes the incoming one. The
  other side drops its own attempt and answers.

## Sync bundle

`notesEnabled` and `clipboardEnabled` declare which sources the sender enabled for this peer.
`notes` holds up to eight active revisions, each with `id` (UUID), `clock` (UUID to positive
integer counter), and `text` (at most 100000 UTF-16 code units). Vector clocks have at most
64 authors; counters are below 2^53-1. Merge by revision id, reject mutated identities, then
discard revisions causally dominated by another. Concurrent revisions stay separate. Repeated
merges are idempotent. A normal edit advances the editor's active clock and its own author
counter; it does not silently resolve other branches. Explicit user resolution joins all clocks
and advances the local counter. Empty text is a normal causal revision, so stale data cannot
revive cleared text. The bounded journal retains current branches, not an unbounded history.

`clipboard` is null or `{counter, author, text}`. Order by logical counter then ordinal author
UUID, and apply only strictly newer stamps. A local copy advances the last observed counter.
Clipboard text is kept in memory, never in the sync journal; only the last stamp is persisted
to reject replay after restart. Native clipboard writes suppress their own capture event. While local sharing is off, do not queue clipboard updates. Text received with `text` is not a local copy and is never synchronized onward.

Local sync journals store note branches and the editor's active clock. A note file that differs
from every journal branch after restart is recovered as an independent branch, preserving both
copies instead of overwriting one. Source loading is explicit: an unavailable/unloaded note
must not be interpreted as an empty edit. Corrupt journals pause sync and are left intact.

Notes remain in the journal while a peer is offline. Changes and network/wake events trigger
exchanges; failures schedule bounded exponential retries (at most once every five minutes).
No recurring heartbeat runs once all enabled peers have exchanged their current state.

File names must be a single portable component: reject empty names, `.`, `..`, path separators,
control characters, Windows reserved names and `<>:"|?*`, and trailing dots/spaces.
Limit names to 180 UTF-8 bytes. Files are received into Downloads/QNotch/Devices under their original name. When that name is taken,
add " (2)", " (3)" and so on before the extension; never overwrite a file, also when two transfers finish
at once. Partial files have a random name ending in `.part`. Never open received files automatically.

## Scope and validation

Version 1 provides explicit text/file sending and separately enabled clipboard/note synchronization.
Shared fixtures in `tests/fixtures/devices/` pin the cryptographic bytes across native implementations.
Native tests must exercise actual sockets, pairing, rejection, truncation, empty and multi-chunk files,
restarts and removed trust. A Windows loopback test cannot establish macOS execution or LAN reachability.

## Shared controls

**Devices** (id `devices`) registers a Settings page, a [drop source](drop-screen.md#built-in-sources) and a
share route. It has no tab. The feature and **Local sharing** default off. Diagnostics use only fictional
devices, no networking, credentials or clipboard. Never include peer metadata, content or paths in
analytics or setup codes. [Analytics](#analytics) lists the events.

### Settings

The page shows one of three views. Wording is the shared catalog's text for the quoted English.

**1. Devices** is the normal view.

- With no paired computer: "Send files and text between your computers, straight over your network." and
  **Add a computer** (`devices-add`, accent). Nothing listens on the network, and there is no Local sharing switch.
- With paired computers, in order:
  1. **Local sharing** switch (`devices-sharing`), "Share encrypted text and files between paired computers on your network."
  2. One group per computer, sorted by name, then id. Its heading is the name (two equal names get their
     address too) over a status, with a "More options for {0}" button (`devices-more-<index>`, from 0) at the
     trailing end. The menu has **Check connection** (`devices-check`) and **Remove** (`devices-remove`).
     Rows: **Receive text and files** (`devices-receive-<index>`), **Sync notes** (`devices-notes-<index>`),
     "Turn on for both computers.", and **Sync clipboard text** (`devices-clipboard-<index>`), "Turn on for both
     computers. Copied text may contain sensitive information." Hide the two sync rows while Receive is off,
     and each one while its feature is off. Saved values stay.
  3. Sync status when a sync switch is on, and any conflicting note versions with **Use version {0}**.
  4. **Received files**, "Downloads/QNotch/Devices", with **Open folder** (`devices-folder`).
  5. **Add a computer** (`devices-add`), trailing.
- **Status** is "Checking…", "Reachable", "Not reachable", "Pair again to reconnect" or "Local sharing is off". Send one `ping` to each
  computer when the page opens, after pairing, when sharing turns on and on **Check connection**. Nothing polls.
- **"Pair again to reconnect"** means the network works but the pairing does not: this computer has no key for the
  other one, or the other one closed the connection after the hello without sending its challenge, as it does for a
  computer it does not know (the pairing was removed there, or its key is gone). No connection, a timeout and a
  failure after the challenge are "Not reachable".
- **Check connection** reads a missing key again before the `ping`. Opening the page does not, so macOS never asks for
  Keychain access without a click. On macOS, a key that exists but that the user or Keychain refused shows "Allow
  Keychain access, then check the connection." instead.
- **Remove** acts at once and says "Removed {0}. Remove this computer there too." Removing the last computer
  turns Local sharing off.
- **Advanced** (`devices-advanced`), collapsed, is always last. The whole row, triangle and word, is one button that
  opens and closes it in place, without rebuilding the page ([Disclosure rows](ui-conventions.md#shared-patterns)). It
  holds **Listening port** (`devices-port`), "Change this only if another app uses the same port."
  While sharing is on it is disabled and says "Turn off local sharing to change the port."

**2. Add a computer** opens with `devices-add`. It starts local sharing if it is off, turns on add mode and
lists nearby computers. A start error shows here with the port row, and **Add a computer** tries again.

- Title "Add a computer". Under it: "On the other computer, open Settings, Devices and choose Add a computer too."
- One row per found computer: its name over "On this network" or "Already paired", with **Pair** or **Pair again**
  (`devices-pair-<index>`). While there is none: "Looking for computers…".
- **Enter an address…** (`devices-address-show`, link) reveals a field "Address of the other computer"
  (`devices-address`) and **Pair** (`devices-address-pair`). Its hint is "For a computer that isn't listed, for
  example over Tailscale. This computer: {0}", with this computer's addresses: those with a gateway (Windows)
  or not link-local (macOS), then Tailscale's, or all of them when there are none of these. The field takes a local or
  Tailscale IPv4 address, optionally with `:port` (default 45874). A listed address includes the port when it is not
  the default. Anything else: "Enter an address like 192.168.1.20." Return in the field pairs.
- With no usable address: "Connect to a network to add a computer." instead of the list and the field.
- With 20 paired computers, only **Pair again** is offered, with "You can pair up to 20 computers. Remove one first."
- **Done** (`devices-done`) goes back to Devices. While connecting, that computer's row says "Connecting…" and the
  pair buttons are disabled.

**3. Pair with {0}** shows by itself on both computers once the code is known.

- The code (`devices-code`) in large digits, as two groups of three: "482 913". Assistive tech reads "Pairing code"
  and the digits one by one.
- "Does {0} show the same number?", **Cancel** (`devices-code-cancel`) and **They match** (`devices-match`, accent).
  Neither button is the default button or has the focus, so Return never confirms.
- After **They match**, the button is disabled and the text is "Waiting for {0}…". Cancel stays.
- Success goes to Devices with "Paired with {0}."

Any failure goes back to Add a computer with one inline message:

| Case | Message |
| --- | --- |
| No connection, or the other computer is not in add mode | "Couldn’t reach {0}. On that computer, open Settings, Devices and choose Add a computer." |
| Cancelled there | "{0} cancelled pairing." |
| Cancelled here | None |
| Two minutes passed, or the connection was lost with the code on screen | "Pairing stopped. Try again." |
| Either side could not store it | "Couldn’t save the pairing. Try again." |

Leaving the Devices page, closing Settings, turning the feature off and sleep all end add mode and cancel a
pairing in progress. Leaving with no paired computer also stops local sharing.

### Where received content goes

Modules reach each other through shell contracts, never by name. Files registers a file inbox, Clipboard a
text inbox.

- **Files** stay in Downloads/QNotch/Devices. The File tray also gets a reference at the front, as **Add files**
  does, whose size line reads "From {0}" until QNotch quits. A full tray does not drop an older item for it: the
  file is only in the folder. This does not count as an `add` in analytics.
- **Text** becomes a Clipboard history entry whose detail line starts with "From {0}". It never touches the
  system clipboard and is never synchronized onward. The history's own rules on saving and limits apply. Without a
  text inbox, or when it refuses the text (only spaces), save a .txt file and treat it as a received file.
- **Peek:** while the panel is closed, the `{surface}` shows "{0} from {1}" (file and computer) or "Text from {0}".

### Sending

- **Files:** the drop screen, or a tray tile's menu. **Text:** a Clipboard entry's menu. Both menus have **Send to
  {0}** for one computer, or **Send to** with a submenu of names for several (`devices-send-<index>`). Choosing it
  sends at once. Hide it when nothing is paired, while sharing is off, for images, and for folders and missing files.
  Disable it while a send runs, and for text over 16,000 characters with the tooltip "Text can be up to 16,000 characters."
- **Text feedback** is on the entry: its detail line shows "Sending…", then "Sent to {0}." or "Couldn’t send to {0}."
  for 4 seconds, then returns.
- **Transfer strip** (`devices-transfer`). While files move, the Files tab shows one strip between its header and its
  content, over the tray, its empty state and phone sharing alike: "Sending {0} to {1}", or "Sending {0} to {1} · {2} of
  {3}" for several files, a progress bar, and **Cancel** (`devices-transfer-cancel`) at the trailing end. Receiving
  shows "Receiving {0} from {1}" and no button. A send wins over a receive.
- The strip's result stays until the panel closes or another transfer starts: "Sent to {0}.", "Sending cancelled.",
  "Couldn’t send {0} to {1}." or "Couldn’t receive {0} from {1}." A successful receive has no text: the file is in the
  tray. Progress updates redraw at most four times a second and only while the strip is on screen.
- A drop on a computer selects the Files tab. When that tab is off or hidden, nothing opens: the same strip shows at
  the top of Settings, Devices, and the result is a peek.
- A running transfer keeps the Files tab from counting as empty.

### Analytics

Module `devices` in the [catalog](analytics.md), surface `ui`, identical on both platforms. As everywhere, an event
says that the user asked for something, never that it worked.

| Action | When | `target` | `enabled` |
| --- | --- | --- | --- |
| `add` | **Add a computer** opens | | |
| `pair` | **Pair** or **Pair again** is chosen. Not for an address that is refused as mistyped | `devices_nearby` for a listed computer, `devices_address` for a typed address, `devices_again` for a listed one that is already paired | |
| `confirm` | **They match** is chosen | | |
| `cancel_pair` | **Cancel** is chosen while the number shows | | |
| `send_files` | A drop, or **Send to** on a tray tile. One per send, however many files | | |
| `send_text` | **Send to** on a Clipboard entry | | |
| `cancel_send` | **Cancel** in the transfer strip | | |
| `remove` | **Remove** is chosen | | |
| `change` | The user turns a switch. Not when Add a computer starts sharing or leaving it stops sharing | `devices_sharing`, `devices_receive`, `devices_notes`, `devices_clipboard` | The new value |

Record nothing for discovery, the computer that is asked to pair until its user answers, incoming files or text,
synchronization, status checks, failures and timeouts. Never add names, addresses, ids, codes, file counts, sizes or
types. A received file or text records no `files` or `clipboard` action either.

`confirm` against `pair` says how pairing goes: the number only shows after the two computers found and reached each
other. Each computer's user confirms, so a pairing gives one `pair` and two `confirm`.

### Platform differences

| Area | Windows | macOS |
| --- | --- | --- |
| Discovery | `DnsServiceRegister` and `DnsServiceBrowse` (the DNS client service, so no firewall rule for port 5353) | `NWListener.service` and `NWBrowser`, with `_qnotch._tcp` in `NSBonjourServices` |
| Local network permission | None. Windows may ask to let QNotch through the firewall | When macOS reports that it denied access, Add a computer says "Allow QNotch in System Settings, Privacy & Security, Local Network." A slow start alone does not show it. After the user allows access, the text goes and the search and the announcement carry on without reopening the page |
| Advanced | The standard `Expander`, which opens at once | A disclosure row that opens with motion |
| Listening port | Saved when the field loses the focus | Saved with **Apply** |

### Checks

Tests on both platforms: the shared vectors; a full pairing over loopback with equal codes; no pairing outside
add mode; a wrong commitment, a bad point and the own id; cancel before and after one confirmation from each side;
a failed save on each side, which leaves neither side paired; pairing again, also after a failure, which keeps the
old pairing; both clicking Pair; five attempts a minute; a relay in the middle, which gives different codes; the choice between several addresses; a computer that
never answers, which fails after ten seconds; a missing key on either side, which says to pair again, and a key that can be read again; a transfer that lasts longer than the idle deadline and
succeeds, and one that stalls and fails;
name collisions on receive; a full tray; the analytics table, with nothing recorded for incoming content; text with and without a text inbox.

Snapshots, besides `settings-devices`: `devices-add` (two found computers), `devices-code` ("482 913") and
`files-transfer` (the strip over the demo tray).

`QNotch.DeviceTests` is the cross-platform partner for the native Mac tests. It confirms by itself:

- `--pair-host <inbox>` listens on loopback in add mode and prints `PORT <port>`, then `CODE <six digits>`, then
  echoes what it receives and answers sync, as `--serve` did.
- `--pair-join <port> <file>` pairs with 127.0.0.1, prints `CODE <six digits>`, then sends a text and the file.

## Known gaps

- A paired computer whose address changed shows as Not reachable until it is paired again.
- IPv6-only networks are not supported.
