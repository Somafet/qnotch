using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace QNotch.Modules.Devices;

// Platform-free wire contract. Linked directly into the protocol regression executable.
public static class DeviceProtocol
{
    public const int Chunk = 65536;
    public const long MaxFile = 2L * 1024 * 1024 * 1024;
    public const int MaxSync = 8 * 1024 * 1024;
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static byte[] Encode<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);
    public static T Decode<T>(byte[] bytes) => JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new IOException("Invalid message.");
    public static string Id() => Guid.NewGuid().ToString("D");
    public static bool ValidId(string value) => Guid.TryParseExact(value, "D", out var id) && id.ToString("D") == value;
    public static bool LocalAddress(string host) => IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork && ip.ToString() == host &&
        (IPAddress.IsLoopback(ip) || ip.GetAddressBytes() is [10, _, _, _] or [192, 168, _, _] or [172, >= 16 and <= 31, _, _] or [169, 254, _, _] or [100, >= 64 and <= 127, _, _]);
    public static void ValidateName(string name)
    {
        if (string.IsNullOrEmpty(name)) throw new IOException("Unsupported file name.");
        var stem = name.Split('.')[0].ToUpperInvariant();
        if (name.Length == 0 || Encoding.UTF8.GetByteCount(name) > 180 || name is "." or ".." || name.EndsWith('.') || name.EndsWith(' ') ||
            name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)) || stem is "CON" or "PRN" or "AUX" or "NUL" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && "123456789".Contains(stem[3])))
            throw new IOException("Unsupported file name.");
    }
    public static byte[] ConnectionKey(byte[] secret, byte[] challenge, byte[] hello) =>
        HMACSHA256.HashData(secret, (byte[])[.. challenge, .. SHA256.HashData(hello), .. Encoding.UTF8.GetBytes("qnotch-devices-v1")]);
    public static byte[] Aad(byte[] challenge, byte direction, ulong sequence)
    {
        byte[] aad = [.. challenge, direction, 0, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt64BigEndian(aad.AsSpan(33), sequence);
        return aad;
    }
    public static byte[] Seal(byte[] key, byte[] plain, byte[] aad, byte[]? nonce = null)
    {
        if (plain.Length > Chunk) throw new IOException("Message too large.");
        var result = new byte[plain.Length + 28];
        (nonce ?? RandomNumberGenerator.GetBytes(12)).CopyTo(result, 0);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(result.AsSpan(0, 12), plain, result.AsSpan(12, plain.Length), result.AsSpan(12 + plain.Length, 16), aad);
        return result;
    }
    public static byte[] Open(byte[] key, byte[] box, byte[] aad)
    {
        if (box.Length is < 28 or > Chunk + 28) throw new IOException("Invalid frame length.");
        var result = new byte[box.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(box.AsSpan(0, 12), box.AsSpan(12, result.Length), box.AsSpan(12 + result.Length, 16), result, aad);
        return result;
    }
    public static async Task WritePacket(Stream stream, byte[] bytes, CancellationToken ct)
    {
        var size = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(size, (uint)bytes.Length);
        await stream.WriteAsync(size, ct); await stream.WriteAsync(bytes, ct);
    }
    public static async Task<byte[]> ReadPacket(Stream stream, int max, CancellationToken ct)
    {
        var size = new byte[4]; await stream.ReadExactlyAsync(size, ct);
        var n = BinaryPrimitives.ReadUInt32BigEndian(size);
        if (n == 0 || n > max) throw new IOException("Invalid packet length.");
        var bytes = new byte[n]; await stream.ReadExactlyAsync(bytes, ct); return bytes;
    }
}

public sealed record DeviceHello(int V, string Id, bool Pair, string Nonce);
public sealed record DevicePeer(string Id, string Name, string Host, int Port, bool Receive = true, bool SyncNotes = false, bool SyncClipboard = false, string Credential = "");
public sealed record DeviceMessage(string Op, string Name = "", string Text = "", long Size = 0);
public sealed record PairHello(int V, string Id, bool Pair, string Name, int Port, byte[] Commit);
public sealed record PairReply(int V, string Id, string Name, int Port, byte[] Key, byte[] Nonce);
public sealed record PairReveal(byte[] Key, byte[] Nonce);

public static class PairProtocol
{
    public static byte[] Point(ECDiffieHellman local)
    {
        var q = local.ExportParameters(false).Q;
        return [4, .. q.X!, .. q.Y!];
    }

    public static byte[] Agreement(ECDiffieHellman local, byte[] point, byte[] nonce)
    {
        if (point is not { Length: 65 } || point[0] != 4 || nonce is not { Length: 32 }) throw new IOException("Invalid pairing key.");
        // Import checks that the affine point is on P-256 before the raw agreement.
        using var remote = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = point[1..33], Y = point[33..] }
        });
        return local.DeriveRawSecretAgreement(remote.PublicKey);
    }

    public static byte[] Commit(byte[] key, byte[] nonce) =>
        SHA256.HashData((byte[])[.. "qnotch-pair-commit-v1"u8, .. key, .. nonce]);

    public static byte[] Transcript(byte[] first, byte[] second, byte[] third)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("qnotch-pair-v1"u8);
        Span<byte> size = stackalloc byte[4];
        foreach (var packet in new[] { first, second, third })
        {
            BinaryPrimitives.WriteUInt32BigEndian(size, (uint)packet.Length);
            hash.AppendData(size);
            hash.AppendData(packet);
        }
        return hash.GetHashAndReset();
    }

    public static byte[] Keys(byte[] secret, byte[] transcript)
    {
        var result = new byte[72];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, result, transcript, "qnotch-pair-v1"u8);
        return result;
    }

    public static string Code(byte[] keys) => (BinaryPrimitives.ReadUInt64BigEndian(keys.AsSpan(64)) % 1000000)
        .ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record DeviceReply(bool Ok, string Error = "", string Id = "", string Name = "", long Size = 0);

/// <param name="moved">Called after every frame sent, and every frame received that authenticated.</param>
public sealed class DeviceChannel(Stream stream, byte[] key, byte[] challenge, bool client, CancellationToken ct, Action? moved = null)
{
    ulong sent, received;
    public async Task Send(byte[] plain)
    {
        await DeviceProtocol.WritePacket(stream, DeviceProtocol.Seal(key, plain, DeviceProtocol.Aad(challenge, (byte)(client ? 0 : 1), sent++)), ct);
        moved?.Invoke();
    }
    public async Task<byte[]> Read()
    {
        var plain = DeviceProtocol.Open(key, await DeviceProtocol.ReadPacket(stream, DeviceProtocol.Chunk + 28, ct),
            DeviceProtocol.Aad(challenge, (byte)(client ? 1 : 0), received++));
        moved?.Invoke();
        return plain;
    }
    public Task Reply(DeviceReply reply) => Send(DeviceProtocol.Encode(reply));
    public async Task SendBytes(byte[] data)
    {
        for (var offset = 0; offset < data.Length; offset += DeviceProtocol.Chunk)
            await Send(data[offset..Math.Min(data.Length, offset + DeviceProtocol.Chunk)]);
    }
    public async Task<byte[]> ReadBytes(long count)
    {
        if (count is < 1 or > DeviceProtocol.MaxSync) throw new IOException("Invalid synchronization size.");
        var result = new byte[count]; var offset = 0;
        while (offset < result.Length)
        {
            var chunk = await Read();
            if (chunk.Length == 0 || chunk.Length > result.Length - offset) throw new IOException("Invalid synchronization chunk.");
            chunk.CopyTo(result, offset); offset += chunk.Length;
        }
        return result;
    }
    public async Task CheckReply()
    {
        var reply = DeviceProtocol.Decode<DeviceReply>(await Read());
        if (!reply.Ok) throw new IOException(reply.Error.Length > 0 ? reply.Error : "Device declined the request.");
    }
}
