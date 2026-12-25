using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Drop.Shared;

/// <summary>
/// An encrypted connection between two copies of Drop. ios/Sources/DropCore/Secure.swift does exactly the same, and
/// ARCHITECTURE.md explains the steps. All the cryptography comes from the system: ECDH and ECDSA on P-256, HKDF,
/// SHA-256 and AES-256-GCM. Both sides make new keys for every transfer.
/// </summary>
public sealed class Secure : Stream
{
    public const string Hello = "DROP3\n";
    const int MaxRecord = 1 << 17, Tag = 16, Nonce = 32, Opening = Identity.KeySize + Nonce;

    readonly Stream wire; readonly AesGcm outgoing, incoming; ulong sent, got; int at, ready;
    byte[] pack = [], sealedIn = [], plain = [];   // used again for every record, so a big file needs no more memory than a small one
    /// <summary>Six digits that are only the same on both screens when nobody sits in between.</summary>
    public string Code { get; }
    /// <summary>The key of the device on the other side.</summary>
    public byte[] Them { get; private set; } = [];
    /// <summary>One of the two hasn't met the other yet, so people have to compare the code.</summary>
    public bool New { get; private set; }

    Secure(Stream wire, byte[] secret, byte[] talk, bool sender)
    {
        this.wire = wire;
        byte[] Make(string what, int size) => HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, size, talk, Encoding.ASCII.GetBytes("Drop 3 " + what));
        byte[] there = Make("to receiver", 32), back = Make("to sender", 32);
        outgoing = new(sender ? there : back, Tag); incoming = new(sender ? back : there, Tag);
        var n = (BinaryPrimitives.ReadUInt64BigEndian(Make("code", 8)) % 1_000_000).ToString("000000"); Code = n[..3] + " " + n[3..];
        CryptographicOperations.ZeroMemory(secret);
    }

    /// <summary>The sender's side. It first promises its key without showing it, so that nobody in between can search for keys that give the same code twice.</summary>
    /// <param name="name">Who the person chose. A device that is known by another name counts as new, or it could pass itself off as this one.</param>
    public static Task<Secure> Send(Stream wire, Identity me, string name, CancellationToken ct) => Guard(async () =>
    {
        using var mine = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256); var open = Open(mine); var promise = Promise(open);
        await wire.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(Hello), .. promise], ct);
        var theirs = await Read(wire, Opening, ct); await wire.WriteAsync(open, ct);
        var talk = Talk(promise, theirs, open); var s = new Secure(wire, Agree(mine, theirs), talk, true);
        s.Meet(await Read(s, Identity.KeySize + Identity.SignatureSize, ct), "receiver", talk);
        bool known = me.NameOf(s.Them) == name; await s.WriteAsync((byte[])[.. me.Public, .. Sign(me, "sender", talk), known ? (byte)1 : (byte)0], ct);
        s.New = !known | (await Read(s, 1, ct))[0] != 1; return s;
    });

    /// <summary>The receiver's side. The hello itself has been read already.</summary>
    public static Task<Secure> Receive(Stream wire, Identity me, CancellationToken ct) => Guard(async () =>
    {
        using var mine = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256); var open = Open(mine);
        var promise = await Read(wire, 32, ct); await wire.WriteAsync(open, ct); var theirs = await Read(wire, Opening, ct);
        if (!CryptographicOperations.FixedTimeEquals(promise, Promise(theirs))) throw new CryptographicException("Another key than promised.");
        var talk = Talk(promise, open, theirs); var s = new Secure(wire, Agree(mine, theirs), talk, false);
        await s.WriteAsync((byte[])[.. me.Public, .. Sign(me, "receiver", talk)], ct);
        var card = await Read(s, Identity.KeySize + Identity.SignatureSize + 1, ct); s.Meet(card[..^1], "sender", talk);
        bool known = me.Knows(s.Them); await s.WriteAsync((byte[])[known ? (byte)1 : (byte)0], ct);
        s.New = !known | card[^1] != 1; return s;
    });

    static async Task<Secure> Guard(Func<Task<Secure>> f) { try { return await f(); } catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException) { throw new InvalidDataException("The connection isn't safe.", e); } }   // Windows calls a false key "not supported"

    static byte[] Open(ECDiffieHellman k) => [.. Identity.Point(k.ExportParameters(false).Q), .. RandomNumberGenerator.GetBytes(Nonce)];
    static byte[] Promise(byte[] open) => SHA256.HashData([.. "Drop 3 promise"u8, .. open]);
    static byte[] Talk(byte[] promise, byte[] receiver, byte[] sender) => SHA256.HashData([.. "Drop 3 talk"u8, .. promise, .. receiver, .. sender]);
    static byte[] Agree(ECDiffieHellman mine, byte[] open) { using var other = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = Identity.Point(open[..Identity.KeySize]) }); return mine.DeriveRawSecretAgreement(other.PublicKey); }

    // The signature covers both fresh keys, so it is worth nothing in any other conversation.
    static byte[] Sign(Identity me, string role, byte[] talk) => me.Sign([.. Encoding.ASCII.GetBytes("Drop 3 " + role), .. talk]);
    void Meet(byte[] card, string role, byte[] talk)
    {
        Them = card[..Identity.KeySize];
        if (!Identity.Verify(Them, [.. Encoding.ASCII.GetBytes("Drop 3 " + role), .. talk], card[Identity.KeySize..])) throw new CryptographicException("Wrong signature.");
    }
    static async Task<byte[]> Read(Stream s, int n, CancellationToken ct) { var b = new byte[n]; await s.ReadExactlyAsync(b, ct); return b; }

    // ---- records: 4 bytes with the length, the encrypted bytes, 16 bytes that prove nothing was changed. The nonce counts up.

    static byte[] Room(ref byte[] b, int n) => b.Length >= n ? b : b = new byte[n];
    static byte[] Count(ref ulong n) { var b = new byte[12]; BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(4), checked(n++)); return b; }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        while (data.Length > 0)
        {
            int n = Math.Min(data.Length, MaxRecord); var r = Room(ref pack, 4 + n + Tag); BinaryPrimitives.WriteInt32BigEndian(r, n);
            outgoing.Encrypt(Count(ref sent), data.Span[..n], r.AsSpan(4, n), r.AsSpan(4 + n, Tag), r.AsSpan(0, 4)); await wire.WriteAsync(r.AsMemory(0, 4 + n + Tag), ct); data = data[n..];
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> to, CancellationToken ct = default)
    {
        if (to.Length == 0) return 0;
        if (at == ready)
        {
            var head = new byte[4]; if (await wire.ReadAsync(head.AsMemory(0, 1), ct) == 0) return 0; await wire.ReadExactlyAsync(head.AsMemory(1), ct);
            int n = BinaryPrimitives.ReadInt32BigEndian(head); if (n is <= 0 or > MaxRecord) throw new InvalidDataException("The connection isn't safe.");
            var r = Room(ref sealedIn, n + Tag); await wire.ReadExactlyAsync(r.AsMemory(0, n + Tag), ct); Room(ref plain, n); at = ready = 0;
            try { incoming.Decrypt(Count(ref got), r.AsSpan(0, n), r.AsSpan(n, Tag), plain.AsSpan(0, n), head); } catch (CryptographicException e) { throw new InvalidDataException("Something changed the file on its way.", e); }
            ready = n;
        }
        int k = Math.Min(to.Length, ready - at); plain.AsMemory(at, k).CopyTo(to); at += k; return k;
    }

    public override Task<int> ReadAsync(byte[] b, int offset, int count, CancellationToken ct) => ReadAsync(b.AsMemory(offset, count), ct).AsTask();
    public override Task WriteAsync(byte[] b, int offset, int count, CancellationToken ct) => WriteAsync(b.AsMemory(offset, count), ct).AsTask();
    public override int Read(byte[] b, int offset, int count) => throw new NotSupportedException();
    public override void Write(byte[] b, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) { outgoing.Dispose(); incoming.Dispose(); } base.Dispose(disposing); }
    public override bool CanRead => true; public override bool CanWrite => true; public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
