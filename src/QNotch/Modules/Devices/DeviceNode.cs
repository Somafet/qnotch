using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace QNotch.Modules.Devices;

/// <summary>The network works, but one of the two computers has no key for the other: only pairing again helps.</summary>
public sealed class PairAgainException(Exception? inner = null) : IOException("Pair these computers again.", inner);
public enum PairResult { Paired, Cancelled, RemoteCancelled, SaveFailed, Unreachable, Stopped }

/// <summary>One native peer's transport. No UI dependencies, polling, disk settings or global state.</summary>
public sealed class DeviceNode(string id, string name, string inbox, Queue<long>? attempts = null) : IDisposable
{
    readonly ConcurrentDictionary<string, (DevicePeer Peer, byte[] Key)> peers = new();
    readonly ConcurrentDictionary<TcpClient, string> connections = new();
    readonly CancellationTokenSource stopping = new();
    readonly SemaphoreSlim slots = new(4);
    TcpListener? listener;
    readonly Queue<long> pairingAttempts = attempts ?? new();
    readonly object partialGate = new();
    readonly HashSet<string> partialFiles = [];
    /// <summary>An authenticated operation may take any time, but ends when nothing has moved for this long.</summary>
    internal TimeSpan Idle { get; init; } = TimeSpan.FromMinutes(2);
    public string Id => id;
    public int Port => (listener?.LocalEndpoint as IPEndPoint)?.Port ?? 0;
    public DevicePeer[] Peers => peers.Values.Select(p => p.Peer).OrderBy(p => p.Name).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray();
    public Func<string, string, Task<bool>>? ReceiveText { get; set; }
    public Action<string, string, bool>? Received { get; set; }
    public Action<string, string, long, long>? IncomingProgress { get; set; }
    public Action<string, string>? IncomingFailed { get; set; }
    public Func<string, byte[], Task<byte[]>>? Exchange { get; set; }
    public bool Knows(string peerId) => peers.ContainsKey(peerId);
    public void Restore(DevicePeer peer, byte[] key) { if (key.Length == 32) peers[peer.Id] = (peer, key); }
    public void Remove(string peerId)
    {
        peers.TryRemove(peerId, out _);
        // Revocation also ends already-authenticated transfers.
        Disconnect(peerId);
    }
    void Disconnect(string peerId)
    {
        foreach (var (client, remoteId) in connections)
            if (peerId == remoteId) client.Dispose();
    }
    public void SetReceive(string peerId, bool receive)
    {
        if (peers.TryGetValue(peerId, out var p)) peers[peerId] = (p.Peer with { Receive = receive }, p.Key);
        if (!receive) Disconnect(peerId);
    }
    public void SetSync(string peerId, bool notes, bool clipboard)
    {
        if (peers.TryGetValue(peerId, out var p)) peers[peerId] = (p.Peer with { SyncNotes = notes, SyncClipboard = clipboard }, p.Key);
    }
    public void Start(int port = 45874, IPAddress? bind = null)
    {
        listener = new TcpListener(bind ?? IPAddress.Any, port); listener.Start(); _ = Accept();
    }
    sealed class Attempt(string host, int port, string? expectedId, bool outgoing)
    {
        public readonly string Host = host;
        public readonly int Port = port;
        public readonly string? ExpectedId = expectedId;
        public readonly bool Outgoing = outgoing;
        public readonly TaskCompletionSource Answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Confirm = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly CancellationTokenSource Cancel = new();
        public bool Showing;
        public string Name = host;
    }

    readonly object gate = new();
    bool adding;
    Attempt? current;
    public Action<string, string>? ShowCode { get; set; }
    public Action<PairResult, string>? Finished { get; set; }
    public Func<DevicePeer, byte[], Task<Action<bool>?>>? Store { get; set; }

    public void AddMode(bool enabled)
    {
        lock (gate)
        {
            adding = enabled;
            if (!enabled) current?.Cancel.Cancel();
        }
    }

    public void Confirm() { lock (gate) if (current is { Showing: true }) current.Confirm.TrySetResult(); }
    public void CancelPair() { lock (gate) current?.Cancel.Cancel(); }

    public Task Pair(string host, int port, string? expectedId = null, string? displayName = null)
    {
        lock (gate)
        {
            if (!adding || current != null || Port == 0 || !DeviceProtocol.LocalAddress(host) || port is < 1 or > 65535)
                throw new IOException("Cannot pair.");
            var attempt = current = new(host, port, expectedId, true) { Name = displayName ?? host };
            return Task.Run(async () =>
            {
                using var client = new TcpClient(AddressFamily.InterNetwork);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                await ExchangePair(attempt, client, timeout, null);
            });
        }
    }

    DevicePeer Partner(string remoteId, string remoteName, string host, int port)
    {
        if (!DeviceProtocol.ValidId(remoteId) || remoteId == id || string.IsNullOrWhiteSpace(remoteName) ||
            remoteName.Length > 80 || remoteName.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029' ||
                char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) ||
            port is < 1 or > 65535 || peers.Count >= 20 && !peers.ContainsKey(remoteId)) throw new IOException("Invalid peer.");
        return new(remoteId, remoteName, host, port);
    }

    async Task AnswerPair(TcpClient client, string host, byte[] first, CancellationTokenSource timeout)
    {
        var hello = DeviceProtocol.Decode<PairHello>(first);
        Attempt? attempt = null;
        Task? crossing = null;
        lock (gate)
        {
            if (!adding || !AllowPairAttempt() || hello.Commit is not { Length: 32 }) return;
            var peer = Partner(hello.Id, hello.Name, host, hello.Port);
            if (current is { } pending)
            {
                if (!pending.Outgoing || pending.Showing ||
                    (pending.ExpectedId is string target ? target != hello.Id : pending.Host != host || pending.Port != hello.Port)) return;
                if (string.CompareOrdinal(id, hello.Id) < 0) crossing = pending.Answered.Task;
                else pending.Cancel.Cancel();
            }
            if (crossing == null) attempt = current = new(host, peer.Port, peer.Id, false) { Name = peer.Name };
        }
        // Let the other computer see the winning connection before closing its
        // outgoing one. Otherwise it can briefly report an unreachable peer.
        if (crossing != null) await crossing.WaitAsync(timeout.Token);
        else await ExchangePair(attempt!, client, timeout, first);
    }

    async Task ExchangePair(Attempt attempt, TcpClient client, CancellationTokenSource timeout, byte[]? first)
    {
        var result = PairResult.Unreachable;
        try
        {
            using var exchange = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, attempt.Cancel.Token);
            var ct = exchange.Token;
            using var local = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var key = PairProtocol.Point(local);
            var nonce = RandomNumberGenerator.GetBytes(32);
            if (attempt.Outgoing) await client.ConnectAsync(attempt.Host, attempt.Port, ct);
            var stream = client.GetStream();
            DevicePeer peer;
            byte[] second, third, secret;
            if (first == null)
            {
                first = DeviceProtocol.Encode(new PairHello(1, id, true, name, Port, PairProtocol.Commit(key, nonce)));
                await DeviceProtocol.WritePacket(stream, first, ct);
                second = await DeviceProtocol.ReadPacket(stream, 1024, ct);
                attempt.Answered.TrySetResult();
                var reply = DeviceProtocol.Decode<PairReply>(second);
                if (reply.V != 1 || attempt.ExpectedId != null && reply.Id != attempt.ExpectedId) return;
                peer = Partner(reply.Id, reply.Name, attempt.Host, reply.Port);
                secret = PairProtocol.Agreement(local, reply.Key, reply.Nonce);
                third = DeviceProtocol.Encode(new PairReveal(key, nonce));
                await DeviceProtocol.WritePacket(stream, third, ct);
            }
            else
            {
                var hello = DeviceProtocol.Decode<PairHello>(first);
                peer = Partner(hello.Id, hello.Name, attempt.Host, hello.Port);
                second = DeviceProtocol.Encode(new PairReply(1, id, name, Port, key, nonce));
                await DeviceProtocol.WritePacket(stream, second, ct);
                third = await DeviceProtocol.ReadPacket(stream, 1024, ct);
                var reveal = DeviceProtocol.Decode<PairReveal>(third);
                if (reveal.Key == null || reveal.Nonce == null ||
                    !CryptographicOperations.FixedTimeEquals(hello.Commit, PairProtocol.Commit(reveal.Key, reveal.Nonce))) return;
                secret = PairProtocol.Agreement(local, reveal.Key, reveal.Nonce);
            }
            var transcript = PairProtocol.Transcript(first, second, third);
            var keys = PairProtocol.Keys(secret, transcript);
            CryptographicOperations.ZeroMemory(secret);
            var channel = new DeviceChannel(stream, keys[..32], transcript, attempt.Outgoing, timeout.Token);
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                attempt.Showing = true;
                attempt.Name = peer.Name;
            }
            result = PairResult.Stopped;
            timeout.CancelAfter(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(2)); // Leaves time to say goodbye.
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            using var decision = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, attempt.Cancel.Token);
            ShowCode?.Invoke(peer.Name, PairProtocol.Code(keys));
            var permanent = keys[32..64];
            CryptographicOperations.ZeroMemory(keys);
            result = await ConfirmPair(attempt, channel, peer, permanent, decision.Token);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or CryptographicException
            or System.Text.Json.JsonException or FormatException or ArgumentException or ObjectDisposedException) { }
        finally
        {
            lock (gate)
            {
                if (current == attempt)
                {
                    current = null;
                    if (result == PairResult.Paired) adding = false;
                    else if (attempt.Cancel.IsCancellationRequested) result = PairResult.Cancelled;
                    Finished?.Invoke(result, attempt.Name);
                }
            }
            attempt.Answered.TrySetResult();
            attempt.Cancel.Dispose();
        }
    }

    static async Task<bool> Say(DeviceChannel channel, string op)
    {
        try { await channel.Send(DeviceProtocol.Encode(new { op })); return true; }
        catch (IOException) { return false; }
    }

    async Task<PairResult> ConfirmPair(Attempt attempt, DeviceChannel channel, DevicePeer peer, byte[] key, CancellationToken ct)
    {
        var read = channel.Read();
        try { return await Decide(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { await Leave("cancel"); return PairResult.Stopped; }

        // Closing with unread data resets the connection, which can destroy the last message on its way.
        async Task Leave(string op)
        {
            if (!await Say(channel, op)) return;
            try { await read.WaitAsync(TimeSpan.FromSeconds(1)); }
            catch (Exception ex) when (ex is IOException or TimeoutException or CryptographicException or OperationCanceledException or ObjectDisposedException) { }
        }

        async Task<PairResult> Decide()
        {
            // A send can fail because the other side just said why it left. Then its message is the result, never success.
            bool sent = false, received = false, reached = true;
            while (!sent || !received)
            {
                if (!sent && await Task.WhenAny(attempt.Confirm.Task, read).WaitAsync(ct) == attempt.Confirm.Task)
                {
                    reached = await Say(channel, "confirm");
                    sent = true;
                }
                else
                {
                    var op = DeviceProtocol.Decode<DeviceMessage>(await read.WaitAsync(ct)).Op;
                    if (op == "cancel") return PairResult.RemoteCancelled;
                    if (received || op != "confirm") return PairResult.Stopped;
                    received = true;
                    read = channel.Read();
                }
            }
            ct.ThrowIfCancellationRequested();
            var finish = !reached || Store == null ? null : await Store(peer, key);
            if (finish == null && reached)
            {
                await Leave("failed");
                return PairResult.SaveFailed;
            }
            var finalized = false;
            try
            {
                ct.ThrowIfCancellationRequested();
                reached = reached && await Say(channel, "saved");
                var op = DeviceProtocol.Decode<DeviceMessage>(await read.WaitAsync(ct)).Op;
                if (op == "failed") return PairResult.SaveFailed;
                if (op == "cancel") return PairResult.RemoteCancelled;
                if (op != "saved" || !reached) return PairResult.Stopped;
                ct.ThrowIfCancellationRequested();
                try { finish!(true); }
                catch (IOException) { return PairResult.SaveFailed; }
                finalized = true;
                Disconnect(peer.Id);
                peers[peer.Id] = (peer, key);
                return PairResult.Paired;
            }
            finally { if (!finalized) finish?.Invoke(false); }
        }
    }

    bool AllowPairAttempt()
    {
        lock (pairingAttempts)
        {
            var now = Environment.TickCount64;
            while (pairingAttempts.TryPeek(out var time) && now - time >= 60000) pairingAttempts.Dequeue();
            if (pairingAttempts.Count >= 5) return false;
            pairingAttempts.Enqueue(now); return true;
        }
    }
    FileStream CreatePartial(string path, CancellationToken ct)
    {
        lock (partialGate)
        {
            ct.ThrowIfCancellationRequested();
            var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Delete, DeviceProtocol.Chunk, true);
            partialFiles.Add(path); return file;
        }
    }
    void DiscardPartial(string path)
    {
        lock (partialGate) { if (File.Exists(path)) File.Delete(path); partialFiles.Remove(path); }
    }
    async Task Accept()
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                var client = await listener!.AcceptTcpClientAsync(stopping.Token);
                if (!slots.Wait(0)) { client.Dispose(); continue; }
                connections[client] = "";
                _ = Task.Run(async () =>
                {
                    try { await Serve(client); }
                    catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or CryptographicException or System.Text.Json.JsonException or FormatException or ArgumentException or ObjectDisposedException) { /* Untrusted input: close without logging payloads. */ }
                    finally { connections.TryRemove(client, out _); client.Dispose(); slots.Release(); }
                });
            }
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException) { }
    }
    async Task Serve(TcpClient client)
    {
        if (client.Client.RemoteEndPoint is not IPEndPoint remote || !DeviceProtocol.LocalAddress(remote.Address.ToString())) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10)); // Unauthenticated connections cannot occupy a slot for two minutes.
        var stream = client.GetStream();
        var helloBytes = await DeviceProtocol.ReadPacket(stream, 1024, timeout.Token);
        var hello = DeviceProtocol.Decode<DeviceHello>(helloBytes);
        if (hello.V != 1 || !DeviceProtocol.ValidId(hello.Id) || hello.Id == id) return;
        if (hello.Pair)
        {
            await AnswerPair(client, remote.Address.ToString(), helloBytes, timeout);
            return;
        }
        if (Convert.FromBase64String(hello.Nonce).Length != 32 || !peers.TryGetValue(hello.Id, out var peer)) return;
        connections[client] = hello.Id;
        var secret = peer.Key;
        var challenge = RandomNumberGenerator.GetBytes(32); await stream.WriteAsync(challenge, timeout.Token);
        var channel = new DeviceChannel(stream, DeviceProtocol.ConnectionKey(secret, challenge, helloBytes), challenge, false, timeout.Token, () => timeout.CancelAfter(Idle));
        var message = DeviceProtocol.Decode<DeviceMessage>(await channel.Read());
        // Re-check trust at the point of accepting data, including after an unpair.
        if (!peers.TryGetValue(hello.Id, out var trusted) || trusted.Key != secret || !trusted.Peer.Receive) { await channel.Reply(new(false, "Receiving from this device is off.")); return; }
        if (message.Op == "ping") { await channel.Reply(new(true)); return; }
        if (message.Op == "sync")
        {
            if (Exchange is null || message.Size is < 1 or > DeviceProtocol.MaxSync) { await channel.Reply(new(false, "Synchronization is unavailable.")); return; }
            await channel.Reply(new(true));
            var input = await channel.ReadBytes(message.Size);
            if (!peers.TryGetValue(hello.Id, out var active) || active.Key != secret || !active.Peer.Receive) return;
            var output = await Exchange(hello.Id, input).WaitAsync(timeout.Token);
            if (output.Length is < 1 or > DeviceProtocol.MaxSync) throw new IOException("Synchronization response too large.");
            await channel.Reply(new(true, Size: output.Length)); await channel.SendBytes(output); return;
        }
        if (message.Op == "text" && message.Text is { Length: <= 16000 })
        {
            if (ReceiveText != null && await ReceiveText(trusted.Peer.Name, message.Text).WaitAsync(timeout.Token))
            {
                Received?.Invoke(trusted.Peer.Name, "", false);
                await channel.Reply(new(true)); return;
            }
            var path = Path.Combine(inbox, Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                Directory.CreateDirectory(inbox);
                await using (var output = CreatePartial(path + ".part", timeout.Token))
                    await output.WriteAsync(System.Text.Encoding.UTF8.GetBytes(message.Text), timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
                if (!peers.TryGetValue(hello.Id, out var current) || current.Key != secret || !current.Peer.Receive) throw new IOException("Receiving ended.");
                File.Move(path + ".part", path);
            }
            catch { IncomingFailed?.Invoke(trusted.Peer.Name, Path.GetFileName(path)); throw; }
            finally { DiscardPartial(path + ".part"); }
            Received?.Invoke(trusted.Peer.Name, path, false); await channel.Reply(new(true)); return;
        }
        if (message.Op != "file" || message.Size < 0 || message.Size > DeviceProtocol.MaxFile) { await channel.Reply(new(false, "Unsupported request.")); return; }
        DeviceProtocol.ValidateName(message.Name);
        var part = Path.Combine(inbox, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            Directory.CreateDirectory(inbox);
            IncomingProgress?.Invoke(trusted.Peer.Name, message.Name, 0, message.Size);
            var progressAt = Environment.TickCount64;
            await using (var file = CreatePartial(part, timeout.Token))
            {
                await channel.Reply(new(true));
                long count = 0;
                while (count < message.Size)
                {
                    var bytes = await channel.Read();
                    if (bytes.Length == 0 || bytes.Length > message.Size - count || !peers.ContainsKey(hello.Id)) throw new IOException("Transfer ended.");
                    await file.WriteAsync(bytes, timeout.Token); count += bytes.Length;
                    if (Environment.TickCount64 - progressAt >= 250)
                    { progressAt = Environment.TickCount64; IncomingProgress?.Invoke(trusted.Peer.Name, message.Name, count, message.Size); }
                }
                await file.FlushAsync(timeout.Token);
            }
            timeout.Token.ThrowIfCancellationRequested();
            if (!peers.TryGetValue(hello.Id, out var current) || current.Key != secret || !current.Peer.Receive) throw new IOException("Receiving ended.");
            var target = CommitFile(part, message.Name); Received?.Invoke(trusted.Peer.Name, target, true); await channel.Reply(new(true));
        }
        catch { IncomingFailed?.Invoke(trusted.Peer.Name, message.Name); throw; }
        finally { DiscardPartial(part); }
    }

    string CommitFile(string part, string filename)
    {
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? filename : $"{Path.GetFileNameWithoutExtension(filename)} ({n}){Path.GetExtension(filename)}";
            var target = Path.Combine(inbox, candidate);
            // Only Windows moves without a gap between checking the name and taking it.
            try { lock (partialGate) File.Move(part, target); return target; }
            catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { }
        }
    }

    async Task Use(DevicePeer peer, byte[] key, Func<DeviceChannel, Task> action, CancellationToken ct)
    {
        if (Port == 0 || !DeviceProtocol.LocalAddress(peer.Host) || peer.Port is < 1 or > 65535) throw new IOException("Enable sharing and check the device address.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        linked.CancelAfter(TimeSpan.FromSeconds(10)); // A computer that is off must not look busy for two minutes.
        using var client = new TcpClient(); connections[client] = peer.Id;
        try
        {
            await client.ConnectAsync(peer.Host, peer.Port, linked.Token);
            var stream = client.GetStream(); var hello = DeviceProtocol.Encode(new DeviceHello(1, id, false, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
            await DeviceProtocol.WritePacket(stream, hello, linked.Token);
            var challenge = new byte[32];
            // It read the hello and hung up: it does not know this computer.
            try { await stream.ReadExactlyAsync(challenge, linked.Token); }
            catch (IOException ex) when (ex is EndOfStreamException || ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset }) { throw new PairAgainException(ex); }
            linked.CancelAfter(Idle);
            await action(new DeviceChannel(stream, DeviceProtocol.ConnectionKey(key, challenge, hello), challenge, true, linked.Token, () => linked.CancelAfter(Idle)));
        }
        finally { connections.TryRemove(client, out _); }
    }
    public async Task Send(string peerId, string? text = null, string? path = null, Action<long, long>? progress = null, CancellationToken ct = default)
    {
        if (!peers.TryGetValue(peerId, out var p)) throw new PairAgainException();
        await Use(p.Peer, p.Key, async channel =>
        {
            if (path is null)
            {
                if (text?.Length > 16000) throw new IOException("Text is too long.");
                await channel.Send(DeviceProtocol.Encode(new DeviceMessage(text is null ? "ping" : "text", Text: text ?? "")));
                if (text == null) _ = DeviceProtocol.Decode<DeviceReply>(await channel.Read());
                else await channel.CheckReply();
                return;
            }
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, DeviceProtocol.Chunk, true);
            var size = file.Length; DeviceProtocol.ValidateName(Path.GetFileName(path));
            if (size > DeviceProtocol.MaxFile) throw new IOException("Files must be at most 2 GiB.");
            await channel.Send(DeviceProtocol.Encode(new DeviceMessage("file", Name: Path.GetFileName(path), Size: size)));
            await channel.CheckReply();
            var buffer = new byte[DeviceProtocol.Chunk]; long sent = 0;
            while (sent < size)
            {
                var n = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, size - sent)), ct);
                if (n == 0) throw new IOException("File changed during transfer.");
                await channel.Send(buffer[..n]); sent += n; progress?.Invoke(sent, size);
            }
            await channel.CheckReply();
        }, ct);
    }
    public async Task<byte[]> Synchronize(string peerId, byte[] payload, CancellationToken ct = default)
    {
        if (payload.Length is < 1 or > DeviceProtocol.MaxSync || !peers.TryGetValue(peerId, out var peer)) throw new IOException("Synchronization is unavailable.");
        byte[] result = [];
        await Use(peer.Peer, peer.Key, async channel =>
        {
            await channel.Send(DeviceProtocol.Encode(new DeviceMessage("sync", Size: payload.Length)));
            await channel.CheckReply(); await channel.SendBytes(payload);
            var response = DeviceProtocol.Decode<DeviceReply>(await channel.Read());
            if (!response.Ok) throw new IOException("Synchronization was declined.");
            result = await channel.ReadBytes(response.Size);
        }, ct);
        return result;
    }
    public void Dispose()
    {
        AddMode(false); stopping.Cancel(); listener?.Stop(); listener = null;
        foreach (var client in connections.Keys) client.Dispose();
        // Mark open receive files for deletion before the UI can exit. FileShare.Delete lets
        // Windows finish deletion when the process closes a still-unwinding file handle.
        lock (partialGate)
            foreach (var path in partialFiles.ToArray())
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
