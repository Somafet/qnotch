using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QNotch.Modules.Devices;

static Task<Action<bool>?> Save(DevicePeer peer, byte[] key) => Task.FromResult<Action<bool>?>(_ => { });
static void Auto(DeviceNode node)
{
    node.Store = Save;
    node.ShowCode = (_, code) => { Console.WriteLine("CODE " + code); node.Confirm(); };
    node.AddMode(true);
}
if (args is ["--pair-join", var port, var sendPath])
{
    using var client = new DeviceNode(DeviceProtocol.Id(), "Windows client", Path.Combine(Path.GetTempPath(), DeviceProtocol.Id()));
    client.Start(0, IPAddress.Loopback);
    Auto(client);
    await client.Pair("127.0.0.1", int.Parse(port));
    await client.Send(client.Peers.Single().Id, text: "Windows → Mac 👋");
    await client.Send(client.Peers.Single().Id, path: sendPath);
    return;
}

// Native Swift integration tests start the exact transport compiled into the Windows app.
if (args is ["--pair-host", var serveInbox])
{
    using var server = new DeviceNode(DeviceProtocol.Id(), "Windows transport", serveInbox);
    Auto(server);
    var serverSync = new DeviceSync(server.Id, new());
    server.Exchange = (_, input) =>
    {
        var incoming = DeviceProtocol.Decode<SyncBundle>(input);
        if (incoming.NotesEnabled) { serverSync.ReceiveNotes(incoming.Notes); serverSync.EditNote("Windows read the native note"); }
        if (incoming.ClipboardEnabled) { serverSync.ReceiveClipboard(incoming.Clipboard); serverSync.CopyText("Windows clipboard reply"); }
        return Task.FromResult(DeviceProtocol.Encode(serverSync.Bundle(incoming.NotesEnabled, incoming.ClipboardEnabled)));
    };
    server.Received = (sender, path, file) => _ = Task.Run(async () =>
    {
        try { await server.Send(server.Peers.Single().Id, text: file ? null : await File.ReadAllTextAsync(path), path: file ? path : null); }
        catch { /* Test timeout reports an echo failure. */ }
    });
    server.Start(0, IPAddress.Loopback); Console.WriteLine("PORT " + server.Port);
    await Task.Delay(TimeSpan.FromMinutes(3)); return;
}

var checks = 0;
void Check(bool condition, string title) { if (!condition) throw new Exception(title); checks++; Console.WriteLine("ok " + title); }
async Task Reject(Func<Task> action, string title)
{
    try { await action(); } catch (Exception ex) when (ex is IOException or CryptographicException or SocketException or OperationCanceledException or FormatException) { Check(true, title); return; }
    throw new Exception("Expected rejection: " + title);
}
// Runs beside the other checks: a computer that accepts and never answers must fail in about ten seconds.
var silent = Task.Run(async () =>
{
    using var deaf = new TcpListener(IPAddress.Loopback, 0);
    deaf.Start();
    using var caller = new DeviceNode(DeviceProtocol.Id(), "Caller", Path.GetTempPath());
    caller.Start(0, IPAddress.Loopback);
    var target = DeviceProtocol.Id();
    caller.Restore(new(target, "Silent", "127.0.0.1", ((IPEndPoint)deaf.LocalEndpoint).Port), RandomNumberGenerator.GetBytes(32));
    var watch = System.Diagnostics.Stopwatch.StartNew();
    try { await caller.Send(target); return -1; }
    catch (OperationCanceledException) { return watch.Elapsed.TotalSeconds; }
});
var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "wire-v1.json"))).RootElement;
byte[] Bytes(string key) => Convert.FromHexString(fixture.GetProperty(key).GetString()!);
var derived = DeviceProtocol.ConnectionKey(Bytes("secret"), Bytes("challenge"), Bytes("hello"));
Check(derived.SequenceEqual(Bytes("key")), "independent Node.js HMAC vector");
Check(!DeviceProtocol.ConnectionKey(Bytes("secret"), Bytes("challenge"), DeviceProtocol.Encode(new DeviceHello(1, DeviceProtocol.Id(), false,
    Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))))).SequenceEqual(derived), "fresh client hello prevents server-ack replay");
var aad = DeviceProtocol.Aad(Bytes("challenge"), 0, 0);
Check(aad.SequenceEqual(Bytes("aad")), "AAD format");
var box = DeviceProtocol.Seal(derived, Bytes("plain"), aad, Bytes("nonce"));
Check(box.SequenceEqual(Bytes("box")), "independent Node.js AES-GCM vector");
Check(DeviceProtocol.Open(derived, box, aad).SequenceEqual(Bytes("plain")), "decrypt shared vector");
await Reject(() => Task.Run(() => DeviceProtocol.Open(derived, box, DeviceProtocol.Aad(Bytes("challenge"), 1, 0))), "reject reflected frame");
await Reject(() => Task.Run(() => DeviceProtocol.Open(derived, box, DeviceProtocol.Aad(Bytes("challenge"), 0, 1))), "reject reordered frame");
box[^1] ^= 1;
await Reject(() => Task.Run(() => DeviceProtocol.Open(derived, box, aad)), "reject tampered tag");
foreach (var invalid in new[] { "", "..", "../escape", "a\\b", "CON.txt", "LPT9", "a:", "x.", "x ", "a\0b" })
    await Reject(() => Task.Run(() => DeviceProtocol.ValidateName(invalid)), "unsafe name " + invalid.Replace('\0', '?'));
Check(DeviceProtocol.LocalAddress("192.168.1.20") && !DeviceProtocol.LocalAddress("8.8.8.8"), "LAN address policy");
Check(DeviceProtocol.LocalAddress("100.64.0.1") && DeviceProtocol.LocalAddress("100.127.255.254") && !DeviceProtocol.LocalAddress("100.128.0.1"), "Tailscale address boundaries");
var syncFixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "sync-v1.json"))).RootElement;
NoteRevision Revision(string key) => DeviceProtocol.Decode<NoteRevision>(Encoding.UTF8.GetBytes(syncFixture.GetProperty(key).GetRawText()));
var concurrent = DeviceSync.Merge([Revision("base"), Revision("windows")], [Revision("mac")]);
Check(concurrent.Count == 2 && concurrent.Select(i => i.Text).ToHashSet().SetEquals(["Edited on Windows", "Edited on Mac"]), "offline edits preserve both note versions");
Check(DeviceSync.Merge(concurrent, concurrent).SequenceEqual(concurrent), "duplicate note sync is idempotent");
var deleted = DeviceSync.Merge(concurrent, [Revision("resolvedDeletion")]);
Check(deleted.Count == 1 && deleted[0].Text == "", "explicit deletion resolves both conflicting branches");
Check(DeviceSync.Merge(deleted, [Revision("base"), Revision("windows"), Revision("mac")]).Single().Text == "", "stale replay cannot revive deleted note text");
await Reject(() => Task.Run(() => DeviceSync.Merge([Revision("base")], [Revision("base") with { Text = "tampered" }])), "reject revision identity mutation");
var journal = new SyncJournal { Notes = concurrent, ActiveClock = new(Revision("windows").Clock) };
var register = new DeviceSync("00000000-0000-0000-0000-000000000001", journal);
register.EditNote("Continue editing locally");
Check(register.Notes.Count == 2 && register.Notes.Any(i => i.Text == "Edited on Mac"), "editing through a conflict does not discard remote branch");
register.EditNote("Chosen resolution", resolveAll: true);
Check(register.Notes.Count == 1 && register.Notes[0].Text == "Chosen resolution", "user resolution advances every causal branch");
register.CopyText("Sensitive clipboard example");
var clipboardVersion = register.Clipboard;
Check(register.ReceiveClipboard(clipboardVersion) is null, "clipboard echo is suppressed");
var serializedJournal = Encoding.UTF8.GetString(DeviceProtocol.Encode(journal));
Check(!serializedJournal.Contains("Sensitive clipboard example", StringComparison.Ordinal), "clipboard text is never journaled to disk");
var restartedSync = new DeviceSync("00000000-0000-0000-0000-000000000001", DeviceProtocol.Decode<SyncJournal>(DeviceProtocol.Encode(journal)));
Check(restartedSync.ReceiveClipboard(clipboardVersion) is null, "clipboard replay remains suppressed after restart");
var recoveredSync = new DeviceSync("00000000-0000-0000-0000-000000000001", DeviceProtocol.Decode<SyncJournal>(DeviceProtocol.Encode(journal)));
recoveredSync.ReconcileEditor("Different note file after a crash");
Check(recoveredSync.Notes.Count == 2 && recoveredSync.Notes.Any(i => i.Text == "Chosen resolution"), "journal/file mismatch recovers both copies as a conflict");

var pair = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "pair-v1.json"))).RootElement;
byte[] Hex(string key) => Convert.FromHexString(pair.GetProperty(key).GetString()!);
using var clientKey = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = Hex("initiatorPrivate") });
var shared = PairProtocol.Agreement(clientKey, Hex("responderPublic"), Hex("responderNonce"));
Check(shared.SequenceEqual(Hex("shared")) && PairProtocol.Point(clientKey).SequenceEqual(Hex("initiatorPublic")), "P-256 agreement vector");
Check(PairProtocol.Commit(PairProtocol.Point(clientKey), Hex("initiatorNonce")).SequenceEqual(Hex("commit")), "commitment vector");
var transcript = PairProtocol.Transcript(Hex("packet1"), Hex("packet2"), Hex("packet3"));
var keys = PairProtocol.Keys(shared, transcript);
Check(transcript.SequenceEqual(Hex("transcript")) && keys.SequenceEqual(Hex("keys")) &&
    PairProtocol.Code(keys) == pair.GetProperty("code").GetString(), "exact transcript, HKDF and six digits");
Check(DeviceProtocol.Open(keys[..32], Hex("confirmBox"), DeviceProtocol.Aad(transcript, 0, 0)).SequenceEqual(Hex("confirmPlain")), "encrypted confirmation vector");
var root = Path.Combine(Path.GetTempPath(), "qnotch-devices-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
try
{
    const string host = "127.0.0.1";
    var bound = TimeSpan.FromSeconds(5);
    DeviceNode Start(string name, string? id = null)
    {
        var node = new DeviceNode(id ?? DeviceProtocol.Id(), name, Path.Combine(root, name));
        node.Start(0, IPAddress.Loopback);
        node.AddMode(true);
        node.Store = Save;
        return node;
    }
    TaskCompletionSource<PairResult> Result(DeviceNode node)
    {
        var t = new TaskCompletionSource<PairResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        node.Finished = (result, _) => t.TrySetResult(result);
        return t;
    }
    Task<string> Code(DeviceNode node, bool confirm = false)
    {
        var t = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        node.ShowCode = (_, code) => { t.TrySetResult(code); if (confirm) node.Confirm(); };
        return t.Task.WaitAsync(bound);
    }
    async Task Connect(DeviceNode x, DeviceNode y, PairResult expected = PairResult.Paired, bool both = false)
    {
        x.AddMode(true); y.AddMode(true);
        var xc = Code(x, true); var yc = Code(y, true);
        var xr = Result(x); var yr = Result(y);
        var first = x.Pair(host, y.Port, y.Id);
        if (both) await y.Pair(host, x.Port, x.Id).WaitAsync(bound);
        await first.WaitAsync(bound);
        Check(await xc == await yc && await xr.Task.WaitAsync(bound) == expected && await yr.Task.WaitAsync(bound) == expected,
            both ? $"simultaneous connections agree ({xr.Task.Result}, {yr.Task.Result})" : "matching codes and outcome " + expected);
    }
    using (var limited = Start("limited"))
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var reveal = new PairReveal(PairProtocol.Point(ecdh), RandomNumberGenerator.GetBytes(32));
        var request = new PairHello(1, DeviceProtocol.Id(), true, "Other", 45874, PairProtocol.Commit(reveal.Key, reveal.Nonce));
        var shown = false;
        limited.ShowCode = (_, _) => shown = true;
        async Task Probe(PairHello hello, bool answered, PairReveal? last = null)
        {
            using var timeout = new CancellationTokenSource(bound);
            using var client = new TcpClient();
            await client.ConnectAsync(host, limited.Port);
            var stream = client.GetStream();
            await DeviceProtocol.WritePacket(stream, DeviceProtocol.Encode(hello), timeout.Token);
            if (answered) await DeviceProtocol.ReadPacket(stream, 1024, timeout.Token);
            if (last != null) await DeviceProtocol.WritePacket(stream, DeviceProtocol.Encode(last), timeout.Token);
            try { Check(await stream.ReadAsync(new byte[1], timeout.Token) == 0, "connection closed"); }
            catch (IOException) { }
        }
        limited.AddMode(false); await Probe(request, false);
        limited.AddMode(true); await Probe(request with { Id = limited.Id }, false);
        await Probe(request with { Commit = new byte[32] }, true, reveal);
        Check(!shown, "wrong commitment never shows a code");
        var bad = reveal with { Key = [4, .. new byte[64]] };
        await Probe(request with { Commit = PairProtocol.Commit(bad.Key, bad.Nonce) }, true, bad);
        Check(!shown, "point off curve never shows a code");
        for (var n = 0; n < 3; n++) await Probe(request with { Commit = new byte[32] }, true, reveal);
        await Probe(request, false);
        Check(!shown, "five attempts per minute");
    }
    foreach (var initiates in new[] { true, false })
    foreach (var confirmed in new[] { false, true })
    {
        using var left = Start("left"); using var right = Start("right");
        var leftCode = Code(left); var rightCode = Code(right);
        var lr = Result(left); var rr = Result(right);
        var stores = 0;
        left.Store = right.Store = (p, key) => { Interlocked.Increment(ref stores); return Save(p, key); };
        var task = left.Pair(host, right.Port);
        Check(await leftCode == await rightCode, "same six digits");
        if (confirmed) { (initiates ? right : left).Confirm(); await Task.Delay(100); }
        (initiates ? left : right).CancelPair();
        await task.WaitAsync(bound);
        Check(await lr.Task.WaitAsync(bound) == (initiates ? PairResult.Cancelled : PairResult.RemoteCancelled) &&
            await rr.Task.WaitAsync(bound) == (initiates ? PairResult.RemoteCancelled : PairResult.Cancelled) &&
            stores == 0 && left.Peers.Length + right.Peers.Length == 0, "cancel from either side without mutual confirmation");
    }
    using (var left = Start("left"))
    using (var right = Start("right"))
    using (var relayLeft = Start("relayLeft", right.Id))
    using (var relayRight = Start("relayRight", left.Id))
    {
        var lc = Code(left); var rc = Code(right);
        var l = left.Pair(host, relayLeft.Port, right.Id);
        var r = relayRight.Pair(host, right.Port, right.Id);
        Check(await lc != await rc, "two terminating relay legs give different endpoint codes");
        left.CancelPair(); right.CancelPair();
        await Task.WhenAll(l, r).WaitAsync(bound);
    }
    foreach (var failLeft in new[] { true, false })
    {
        using var left = Start("left"); using var right = Start("right");
        var records = 0;
        (failLeft ? left : right).Store = (_, _) => Task.FromResult<Action<bool>?>(null);
        (failLeft ? right : left).Store = (_, _) =>
        {
            records++;
            return Task.FromResult<Action<bool>?>(ok => { if (!ok) records--; });
        };
        await Connect(left, right, PairResult.SaveFailed);
        Check(records == 0 && left.Peers.Length + right.Peers.Length == 0, "failed save rolls back both stores");
    }
    // The other side leaves while this one still saves. Its reason must survive the send that then fails.
    foreach (var (reason, expected) in new[] { ("failed", PairResult.SaveFailed), ("cancel", PairResult.RemoteCancelled) })
    {
        using var node = Start("held");
        var saving = new TaskCompletionSource(); var release = new TaskCompletionSource(); var undone = false;
        node.Store = async (_, _) => { saving.SetResult(); await release.Task; return ok => undone = !ok; };
        _ = Code(node, true);
        var result = Result(node);
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var client = new TcpClient();
        await client.ConnectAsync(host, node.Port);
        var stream = client.GetStream();
        var (point, nonce) = (PairProtocol.Point(ecdh), RandomNumberGenerator.GetBytes(32));
        var one = DeviceProtocol.Encode(new PairHello(1, DeviceProtocol.Id(), true, "Leaving", 45874, PairProtocol.Commit(point, nonce)));
        await DeviceProtocol.WritePacket(stream, one, default);
        var two = await DeviceProtocol.ReadPacket(stream, 1024, default);
        var three = DeviceProtocol.Encode(new PairReveal(point, nonce));
        await DeviceProtocol.WritePacket(stream, three, default);
        var reply = DeviceProtocol.Decode<PairReply>(two);
        var packets = PairProtocol.Transcript(one, two, three);
        var channel = new DeviceChannel(stream, PairProtocol.Keys(PairProtocol.Agreement(ecdh, reply.Key, reply.Nonce), packets)[..32], packets, true, default);
        await channel.Send(DeviceProtocol.Encode(new { op = "confirm" }));
        await channel.Read();
        await saving.Task.WaitAsync(bound);
        await channel.Send(DeviceProtocol.Encode(new { op = reason }));
        await Task.Delay(100);
        client.LingerState = new LingerOption(true, 0);
        client.Close();
        await Task.Delay(100);
        release.SetResult();
        Check(await result.Task.WaitAsync(bound) == expected && undone && node.Peers.Length == 0, "the other side's reason survives: " + reason);
    }
    using var a = Start("a");
    using var b = Start("b");
    var persisted = new Dictionary<string, (DevicePeer, byte[])>();
    a.Store = (p, key) => Task.FromResult<Action<bool>?>(ok => { if (ok) persisted[p.Id] = (p, key); });
    await Connect(a, b, both: true);
    a.SetSync(b.Id, true, true);
    var old = persisted[b.Id].Item2;
    b.Store = (_, _) => Task.FromResult<Action<bool>?>(null);
    await Connect(a, b, PairResult.SaveFailed);
    await b.Send(a.Id);
    Check(a.Peers.Single().SyncNotes && old == persisted[b.Id].Item2, "failed replacement keeps the old trust");
    b.Store = Save;
    await Connect(a, b);
    Check(!a.Peers.Single().SyncNotes && !old.SequenceEqual(persisted[b.Id].Item2), "pair again resets switches and rotates the key");
    string? accepted = null;
    a.ReceiveText = (_, text) => Task.FromResult(!string.IsNullOrWhiteSpace(accepted = text));
    await b.Send(a.Id, text: "history");
    Check(accepted == "history" && !Directory.Exists(Path.Combine(root, "a")), "text inbox commits before acknowledgement");
    await b.Send(a.Id, text: "   ");
    Check(File.ReadAllText(Directory.GetFiles(Path.Combine(root, "a")).Single()) == "   ", "refused text falls back to file");
    a.ReceiveText = null;
    await a.Send(b.Id, text: "Hello Mac 👋\nárvíztűrő tükörfúrógép");
    await b.Send(a.Id, text: "Hello Windows");
    Check(File.ReadAllText(Directory.GetFiles(Path.Combine(root, "b")).Single()) == "Hello Mac 👋\nárvíztűrő tükörfúrógép", "Unicode text committed");
    Check(Directory.GetFiles(Path.Combine(root, "a")).Length == 2, "reverse text committed");
    var originalPeer = b.Peers.Single();
    b.Restore(originalPeer, RandomNumberGenerator.GetBytes(32));
    await Reject(() => b.Send(a.Id, text: "wrong key"), "reject incorrect peer key");
    b.Restore(originalPeer, persisted[b.Id].Item2);
    var syncA = new DeviceSync(a.Id, new()); var syncB = new DeviceSync(b.Id, new());
    syncA.EditNote(new string('a', DeviceProtocol.Chunk + 50));
    a.Exchange = (_, input) =>
    {
        var incoming = DeviceProtocol.Decode<SyncBundle>(input); syncA.ReceiveNotes(incoming.Notes);
        return Task.FromResult(DeviceProtocol.Encode(syncA.Bundle(true, false)));
    };
    var pulled = DeviceProtocol.Decode<SyncBundle>(await b.Synchronize(a.Id, DeviceProtocol.Encode(syncB.Bundle(true, false))));
    Check(syncB.ReceiveNotes(pulled.Notes)?.Length == DeviceProtocol.Chunk + 50, "encrypted sync streams notes larger than one frame");
    syncA.EditNote("Offline Windows edit"); syncB.EditNote("Offline other-device edit");
    var reconciled = DeviceProtocol.Decode<SyncBundle>(await b.Synchronize(a.Id, DeviceProtocol.Encode(syncB.Bundle(true, false))));
    Check(syncB.ReceiveNotes(reconciled.Notes) is null && syncA.Notes.Count == 2 && syncB.Notes.Count == 2, "socket reconciliation preserves concurrent offline changes");
    var path = Path.Combine(root, "payload.bin"); var content = RandomNumberGenerator.GetBytes(DeviceProtocol.Chunk * 3 + 123);
    await File.WriteAllBytesAsync(path, content);
    await Task.WhenAll(a.Send(b.Id, path: path), a.Send(b.Id, path: path));
    var copies = Directory.GetFiles(Path.Combine(root, "b"), "payload*.bin");
    Check(copies.Select(Path.GetFileName).ToHashSet().SetEquals(["payload.bin", "payload (2).bin"]) && copies.All(p => File.ReadAllBytes(p).SequenceEqual(content)), "multi-chunk file and duplicate name preservation");
    await File.WriteAllBytesAsync(path, []); await b.Send(a.Id, path: path);
    Check(new FileInfo(Directory.GetFiles(Path.Combine(root, "a"), "payload*.bin").Single()).Length == 0, "empty file");
    a.SetReceive(b.Id, false); await Reject(() => b.Send(a.Id, text: "blocked"), "receive permission"); a.SetReceive(b.Id, true);
    // Send a valid authenticated offer, then close midway through its declared payload.
    var failedTransfer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    a.IncomingFailed = (_, _) => failedTransfer.TrySetResult();
    using (var truncated = new TcpClient())
    {
        await truncated.ConnectAsync("127.0.0.1", a.Port);
        var stream = truncated.GetStream();
        var hello = DeviceProtocol.Encode(new DeviceHello(1, b.Id, false, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
        await DeviceProtocol.WritePacket(stream, hello, CancellationToken.None);
        var challenge = new byte[32]; await stream.ReadExactlyAsync(challenge);
        var channel = new DeviceChannel(stream, DeviceProtocol.ConnectionKey(persisted[b.Id].Item2, challenge, hello), challenge, true, CancellationToken.None);
        await channel.Send(DeviceProtocol.Encode(new DeviceMessage("file", Name: "interrupted.bin", Size: 100)));
        await channel.CheckReply(); await channel.Send([1, 2, 3]);
    }
    for (var attempt = 0; attempt < 100 && Directory.GetFiles(root, "*.part", SearchOption.AllDirectories).Any(); attempt++) await Task.Delay(10);
    await failedTransfer.Task.WaitAsync(TimeSpan.FromSeconds(2)); Check(true, "incoming transfer failures are reported to the native UI");
    Check(!Directory.GetFiles(Path.Combine(root, "a"), "*interrupted.bin").Any() && !Directory.GetFiles(root, "*.part", SearchOption.AllDirectories).Any(), "truncated transfer is removed");
    using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
    await Reject(() => b.Send(a.Id, text: "cancelled", ct: cancelled.Token), "cancelled send");
    Check(!Directory.GetFiles(root, "*.part", SearchOption.AllDirectories).Any(), "no partial files after checks");
    using (var shutdownHost = new DeviceNode(DeviceProtocol.Id(), "Exiting receiver", Path.Combine(root, "shutdown")))
    using (var partialClient = new TcpClient())
    {
        var key = RandomNumberGenerator.GetBytes(32); shutdownHost.Restore(new(b.Id, "Sender", "127.0.0.1", b.Port), key);
        shutdownHost.Start(0, IPAddress.Loopback); await partialClient.ConnectAsync("127.0.0.1", shutdownHost.Port);
        var stream = partialClient.GetStream();
        var hello = DeviceProtocol.Encode(new DeviceHello(1, b.Id, false, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
        await DeviceProtocol.WritePacket(stream, hello, CancellationToken.None);
        var challenge = new byte[32]; await stream.ReadExactlyAsync(challenge);
        var channel = new DeviceChannel(stream, DeviceProtocol.ConnectionKey(key, challenge, hello), challenge, true, CancellationToken.None);
        await channel.Send(DeviceProtocol.Encode(new DeviceMessage("file", Name: "unfinished.bin", Size: 1000000))); await channel.CheckReply();
        await channel.Send(new byte[1024]); shutdownHost.Dispose();
        for (var attempt = 0; attempt < 100 && Directory.GetFiles(Path.Combine(root, "shutdown")).Length > 0; attempt++) await Task.Delay(10);
        Check(Directory.GetFiles(Path.Combine(root, "shutdown")).Length == 0, "receiver shutdown removes active partial files");
    }
    // The deadline is about silence, not about the total time.
    using (var slowHost = new DeviceNode(DeviceProtocol.Id(), "Slow receiver", Path.Combine(root, "slow")) { Idle = TimeSpan.FromSeconds(1) })
    {
        var key = RandomNumberGenerator.GetBytes(32);
        slowHost.Restore(new(b.Id, "Sender", "127.0.0.1", b.Port), key);
        var failed = new TaskCompletionSource();
        slowHost.IncomingFailed = (_, _) => failed.TrySetResult();
        slowHost.Start(0, IPAddress.Loopback);
        async Task<DeviceChannel> Begin(TcpClient client, string file)
        {
            await client.ConnectAsync("127.0.0.1", slowHost.Port);
            var stream = client.GetStream();
            var hello = DeviceProtocol.Encode(new DeviceHello(1, b.Id, false, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
            await DeviceProtocol.WritePacket(stream, hello, CancellationToken.None);
            var challenge = new byte[32]; await stream.ReadExactlyAsync(challenge);
            var channel = new DeviceChannel(stream, DeviceProtocol.ConnectionKey(key, challenge, hello), challenge, true, CancellationToken.None);
            await channel.Send(DeviceProtocol.Encode(new DeviceMessage("file", Name: file, Size: 1000))); await channel.CheckReply();
            return channel;
        }
        using var slow = new TcpClient(); using var stalled = new TcpClient();
        var steady = await Begin(slow, "slow.bin");
        for (var i = 0; i < 10; i++) { await Task.Delay(250); await steady.Send(new byte[100]); }
        await steady.CheckReply();
        Check(new FileInfo(Path.Combine(root, "slow", "slow.bin")).Length == 1000, "a slow transfer outlasts the idle deadline");
        await (await Begin(stalled, "stalled.bin")).Send(new byte[100]);
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 0; i < 100 && Directory.GetFiles(Path.Combine(root, "slow")).Length > 1; i++) await Task.Delay(10);
        Check(Directory.GetFiles(Path.Combine(root, "slow")).Length == 1, "a stalled transfer ends and is removed");
    }
    // A restarted transport can authenticate using only persisted metadata and the credential-store key.
    using var restored = new DeviceNode(a.Id, "Windows A restarted", Path.Combine(root, "restored"));
    var saved = persisted[b.Id]; restored.Restore(saved.Item1, saved.Item2); restored.Start(0, IPAddress.Loopback);
    var bp = b.Peers.Single(); b.Restore(bp with { Port = restored.Port }, saved.Item2);
    await b.Send(a.Id, text: "after restart");
    Check(Directory.GetFiles(Path.Combine(root, "restored")).Length == 1, "restored trust works after restart");
    restored.Remove(b.Id); await Reject(() => b.Send(a.Id, text: "unpaired"), "revoked trust");
    async Task<bool> PairAgain(Func<Task> action) { try { await action(); } catch (PairAgainException) { return true; } catch (Exception) { } return false; }
    Check(!restored.Knows(b.Id) && await PairAgain(() => b.Send(a.Id)) && await PairAgain(() => restored.Send(b.Id)), "a missing key on either side says to pair again");
    var closed = new TcpListener(IPAddress.Loopback, 0); closed.Start(); var closedPort = ((IPEndPoint)closed.LocalEndpoint).Port; closed.Stop();
    b.Restore(bp with { Port = closedPort }, saved.Item2);
    Check(!await PairAgain(() => b.Send(a.Id)), "a computer that is off is not reachable, not unpaired");
    b.Restore(bp with { Port = restored.Port }, saved.Item2);
    restored.Restore(saved.Item1, saved.Item2); await b.Send(a.Id); await restored.Send(b.Id);
    Check(restored.Knows(b.Id), "a key that can be read again works without pairing");
    restored.Remove(b.Id);
    restored.Store = Save;
    await Connect(restored, b);
    await b.Send(restored.Id);
    Check(restored.Peers.Length == 1, "repair after one-sided removal");
}
finally { Directory.Delete(root, true); }
Check(await silent.WaitAsync(TimeSpan.FromSeconds(20)) is > 9 and < 15, "a silent computer fails after ten seconds");
Console.WriteLine($"{checks} device checks passed.");
