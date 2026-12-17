# Local devices protocol, version 1

Devices is an independently enabled module with its own Settings page. Networking is off until
the user enables local sharing. There is no cloud service. Version 1 uses reachable IPv4 LAN
addresses (including loopback for tests and Tailscale's 100.64.0.0/10 overlay); guest-network
isolation, overlay ACLs and firewalls can prevent access.

## Trust

An invitation is `qnotch-device:` followed by base64 of UTF-8 JSON with `v:1`, `id`, `name`,
`host`, `port`, `secret` (base64 of 32 random bytes) and `expires` (Unix seconds).
It expires after five minutes. Exchange it privately, outside the network connection.
Treat it as a password, never log it. Generating another invitation revokes the previous one.
Adding it is explicit consent on the joining device; the inviting device must approve the
incoming device's name before trust is stored. Invitations are single-use after approval.
The joining device generates a fresh independent 32-byte permanent pair key. Store that key in
Credential Manager / Keychain, not JSON. Each pairing is independent; unpairing removes the key.
Pairing accepts at most five attempts per minute per instance, using a monotonic clock. The
four-connection limit also bounds unauthenticated sockets and pending work.
Unauthenticated clients have ten seconds to send a valid first request. Authenticated sessions
have a two-minute operation deadline. Open receive files are tracked and deleted during stop,
including while their asynchronous I/O is unwinding, so normal application exit leaves no parts.

## Wire encoding

One TCP connection per operation. The client sends a length-prefixed UTF-8 JSON hello:
`{"v":1,"id":"<sender UUID>","pair":false,"nonce":"<base64 of 32 fresh random bytes>"}`.
The client nonce prevents a recorded server challenge and acknowledgement from being replayed to
a new client connection. Lengths are unsigned 32-bit big-endian.
Hello is at most 1024 bytes. UUIDs use lowercase hyphenated strings.
The server sends a fresh random 32-byte challenge before authentication.

Derive the connection key as HMAC-SHA256(pair key or invitation secret,
`challenge || SHA256(exact hello bytes) || UTF8("qnotch-devices-v1")`).
Every subsequent frame is length-prefixed `nonce[12] || ciphertext || tag[16]`, using AES-256-GCM.
The encrypted plaintext is at most 65536 bytes. Nonces are independently random.
AAD is `challenge[32] || direction[1] || sequence[8]`, sequence unsigned big-endian,
starting at zero independently in each direction. Direction is 0 for client to server, 1 for
server to client. Wrong keys, replays on another connection, reordered frames and tampering fail
authentication. Close on malformed or unauthenticated input. Connection slots and timeouts are bounded.

JSON uses camelCase keys, UTF-8, no BOM. Unknown versions and operations are rejected.
Request and reply metadata are encrypted. Replies have `ok` and optional `error`, `id`, `name`.

- `pair`: `id`, `name`, `port`, `key` (base64 permanent key). Request id must match hello.
  Host approval stores the peer and returns its id/name. Both devices store the reachable
  remote address with the advertised listening port. No network request accepts a filesystem path.
- `text`: `text` (up to 16000 characters). Save to the receiving inbox; do not automatically
  execute it or put it on the system clipboard. Reply only after receipt is committed.
- `file`: `name`, `size` (0 through 2147483648). Receiver checks permission and replies `ok`.
  Client streams encrypted raw chunks of at most 65536 bytes until exactly `size` bytes have
  arrived. Receiver commits a uniquely named inbox file atomically and replies `ok` again.
  Empty files still get the final acknowledgement. Failures remove partial files.
- `ping`: authenticated connection check, reply `ok`.
- `sync`: `size` is the byte length of a UTF-8 SyncBundle, at most 8 MiB. Receiver replies `ok`,
  then reads exactly that many bytes in encrypted chunks. It merges the bundle and sends a reply
  with `ok` and `size`, followed by the response bundle in encrypted chunks. Unknown/disabled
  sync sources are ignored. Both directions require local, per-peer consent for each source.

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
to reject replay after restart. Native clipboard writes suppress their own capture event. While local sharing is off, do not queue clipboard updates. Never automatically share text containing the invitation prefix `qnotch-device:`.

Local sync journals store note branches and the editor's active clock. A note file that differs
from every journal branch after restart is recovered as an independent branch, preserving both
copies instead of overwriting one. Source loading is explicit: an unavailable/unloaded note
must not be interpreted as an empty edit. Corrupt journals pause sync and are left intact.

Notes remain in the journal while a peer is offline. Changes and network/wake events trigger
exchanges; failures schedule bounded exponential retries (at most once every five minutes).
No recurring heartbeat runs once all enabled peers have exchanged their current state.

File names must be a single portable component: reject empty names, `.`, `..`, path separators,
control characters, Windows reserved names and `<>:"|?*`, and trailing dots/spaces.
Limit names to 180 UTF-8 bytes. Files are received into Downloads/QNotch/Devices, with random
unique prefixes to preserve existing files. Never open received files automatically.

## Scope and validation

Version 1 provides explicit text/file sending and separately enabled clipboard/note synchronization.
Shared fixtures in `tests/fixtures/devices/` pin the cryptographic bytes across native implementations.
Native tests must exercise actual sockets, approvals, rejection, truncation, empty and multi-chunk files,
restarts and revoked trust. A Windows loopback test cannot establish macOS execution or LAN reachability.

## Shared controls

- The feature and Settings section are both called **Devices** (id `devices`). The module and Local sharing both default off. Enable Devices under Features. The analytics target is the fixed module id only. Never record invitations, peer metadata, content or paths. Show **Local sharing** and **Listening port** first. Only the stopped listener permits port changes. Diagnostics never start networking or load saved peers.
- When sharing is on, show the address choice, **Create invitation**, the generated invitation only while available, a field for an incoming invitation and **Add device**. Require approval on the inviting computer.
- With a paired device selected, show **Allow incoming text and files**, **Sync notes with this device**, **Automatically share clipboard text**, any conflicting versions with **Use version {0}**, then **Check connection** and **Remove device**. Sync requires receiving permission and separate opt-in on each computer.
- Show a text field, **Send text**, **Send file** and **Cancel**. Disable sends without an active peer or during another operation. Enable cancellation during an operation. Show transfer status and **Open received folder**. Native file dialogs, symbols and capitalization follow the platform.
- For clipboard text, **Send to device…** opens Devices with that text ready to send. Files use the [drop screen](drop-screen.md). Local sharing and Taildrop are independent. Diagnostics and setup codes must never include pairing secrets.
