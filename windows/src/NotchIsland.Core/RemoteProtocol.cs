using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NotchIsland.Core;

/// <summary>A message after decryption. See remote/PROTOCOL.md.</summary>
public sealed record RemoteMessage(byte Type, byte[] Session, uint Seq, byte[] Payload)
{
    public JsonElement Json => JsonDocument.Parse(Payload).RootElement;
}

/// <summary>
/// NotchIsland Remote Access, the part shared with the phone app: pairing links, the relay
/// room, and end-to-end encryption (AES-256-GCM). See remote/PROTOCOL.md.
/// </summary>
public static class RemoteProtocol
{
    public const byte TypeJson = 0;
    public const byte TypeFrame = 1;
    public const byte TypeChunk = 2;
    public const byte ToLaptop = 1;
    public const byte ToPhone = 2;
    public const int ChunkSize = 192 * 1024;
    /// <summary>The relay and phone app, on Cloudflare (remote/ in the repository).</summary>
    public const string Relay = "https://notchisland-remote.shariarreyan.workers.dev";
    /// <summary>Pairing codes stop working after this long.</summary>
    public static readonly TimeSpan PairingLifetime = TimeSpan.FromMinutes(10);

    public static string B64Url(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromB64Url(string text)
    {
        var base64 = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(base64 + new string('=', (4 - base64.Length % 4) % 4));
    }

    public static string RoomId(string laptopId) =>
        B64Url(SHA256.HashData(Encoding.UTF8.GetBytes("notchisland-room:" + laptopId)).AsSpan(0, 16));

    public static byte[] Key(byte[] secret) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("notchisland-key:").Concat(secret).ToArray());

    /// <summary>The link in the QR code. Everything after "#" stays on the phone.</summary>
    public static string PairingLink(string relay, string laptopId, byte[] secret, string name) =>
        $"{relay.TrimEnd('/')}/#pair={laptopId}.{B64Url(secret)}.{B64Url(Encoding.UTF8.GetBytes(name))}";

    public static string RoomUrl(string relay, string laptopId) =>
        relay.TrimEnd('/').Replace("https://", "wss://").Replace("http://", "ws://") + $"/room/{RoomId(laptopId)}?role=laptop";

    /// <summary>phoneId | nonce | AES-GCM(type | session | seq | payload).</summary>
    public static byte[] Seal(byte[] key, byte[] phoneId, byte direction, byte type, byte[] session, uint seq, ReadOnlySpan<byte> payload)
    {
        var plain = new byte[13 + payload.Length];
        plain[0] = type;
        session.CopyTo(plain, 1);
        BinaryPrimitives.WriteUInt32BigEndian(plain.AsSpan(9), seq);
        payload.CopyTo(plain.AsSpan(13));
        var result = new byte[16 + 12 + plain.Length + 16];
        phoneId.CopyTo(result, 0);
        var nonce = result.AsSpan(16, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, result.AsSpan(28, plain.Length), result.AsSpan(28 + plain.Length, 16), Additional(phoneId, direction));
        return result;
    }

    /// <summary>Decrypts a message, or null if it isn't for this key and direction.</summary>
    public static RemoteMessage? Open(byte[] key, ReadOnlySpan<byte> message, byte direction)
    {
        if (message.Length < 16 + 12 + 13 + 16) return null;
        var phoneId = message[..16].ToArray();
        var nonce = message.Slice(16, 12);
        var cipher = message[28..^16];
        var tag = message[^16..];
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain, Additional(phoneId, direction));
        }
        catch (CryptographicException)
        {
            return null;
        }
        return new RemoteMessage(plain[0], plain[1..9], BinaryPrimitives.ReadUInt32BigEndian(plain.AsSpan(9)), plain[13..]);
    }

    private static byte[] Additional(byte[] phoneId, byte direction) => [.. phoneId, direction];

    public static byte[] JsonPayload(object value) => JsonSerializer.SerializeToUtf8Bytes(value);

    /// <summary>File chunk: transfer id (4) | offset (8) | data.</summary>
    public static byte[] ChunkPayload(uint id, long offset, ReadOnlySpan<byte> data)
    {
        var result = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(result, id);
        BinaryPrimitives.WriteInt64BigEndian(result.AsSpan(4), offset);
        data.CopyTo(result.AsSpan(12));
        return result;
    }

    public static (uint Id, long Offset, byte[] Data) ParseChunk(byte[] payload) =>
        (BinaryPrimitives.ReadUInt32BigEndian(payload), BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(4)), payload[12..]);

    /// <summary>
    /// True when <paramref name="path"/> is inside <paramref name="root"/>: files are limited to the
    /// home folder, and "..", links like "C:\Users\me\..\other" or another drive can't escape it.
    /// </summary>
    public static bool IsInside(string root, string path, bool ignoreCase)
    {
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var home = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full.Equals(home, comparison) || full.StartsWith(home + Path.DirectorySeparatorChar, comparison);
    }

    /// <summary>A safe file name in the folder: no path parts, and "photo 2.jpg" when "photo.jpg" is taken.</summary>
    public static string UniqueName(string folder, string name)
    {
        var clean = string.Concat(Path.GetFileName(name).Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        if (clean.Length == 0 || clean is "." or "..") clean = "file";
        return Path.GetFileName(ShelfLogic.UniqueDestination(clean, folder));
    }
}

/// <summary>A phone allowed to use this laptop.</summary>
public sealed record PairedPhone(string PhoneId, string Secret, string Name, DateTime Paired);

/// <summary>Tracks one phone's session: rejects replayed and out-of-session messages.</summary>
public sealed class RemoteSession
{
    public byte[] Token { get; } = RandomNumberGenerator.GetBytes(8);
    private uint _received;
    private uint _sent;

    public uint NextSeq() => ++_sent;

    public bool Accept(RemoteMessage message)
    {
        if (!message.Session.AsSpan().SequenceEqual(Token) || message.Seq <= _received) return false;
        _received = message.Seq;
        return true;
    }
}
