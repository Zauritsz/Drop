using System.Security.Cryptography;
using System.Text.Json;

namespace Drop.Shared;

/// <summary>
/// How devices recognise each other. Every copy of Drop has its own signing key, and a list of the keys it has met.
/// The key stays in the user's own profile, the same way an SSH key does.
/// </summary>
public sealed class Identity
{
    public const int KeySize = 65, SignatureSize = 64;
    const int MostKnown = 200;
    record Friend(string Key, string Name);
    record Saved(string Key, List<Friend> Known);

    readonly string? file; readonly ECDsa key; readonly List<Friend> known = [];
    public byte[] Public { get; }

    /// <param name="file">Where to keep it. Without a file it lasts as long as the program.</param>
    public Identity(string? file = null)
    {
        this.file = file; key = ECDsa.Create(ECCurve.NamedCurves.nistP256); bool found = false;
        if (file != null && File.Exists(file))
            try
            {
                var s = JsonSerializer.Deserialize<Saved>(File.ReadAllBytes(file)) ?? throw new JsonException();
                key.ImportPkcs8PrivateKey(Convert.FromBase64String(s.Key), out _); known.AddRange(s.Known); found = key.KeySize == 256;
            }
            catch (Exception e) when (e is JsonException or FormatException or CryptographicException or IOException or UnauthorizedAccessException or ArgumentException) { known.Clear(); key = ECDsa.Create(ECCurve.NamedCurves.nistP256); }
        Public = Point(key.ExportParameters(false).Q); if (!found) Save();
    }

    public byte[] Sign(byte[] what) => key.SignData(what, HashAlgorithmName.SHA256);

    public static bool Verify(byte[] who, byte[] what, byte[] signature)
    {
        try { using var k = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = Point(who) }); return k.VerifyData(what, signature, HashAlgorithmName.SHA256); }
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException) { return false; }
    }

    public bool Knows(byte[] who) { var k = Convert.ToBase64String(who); lock (known) return known.Any(f => f.Key == k); }
    /// <summary>The name this device had when the codes were compared.</summary>
    public string? NameOf(byte[] who) { var k = Convert.ToBase64String(who); lock (known) return known.FirstOrDefault(f => f.Key == k)?.Name; }
    /// <summary>A device with this name is known, but it isn't this one.</summary>
    public bool KnowsOther(string name, byte[] who) { lock (known) return NameOf(who) != name && known.Any(f => f.Name == name); }

    public void Remember(byte[] who, string name)
    {
        var k = Convert.ToBase64String(who);
        lock (known) { if (known.Any(f => f.Key == k && f.Name == name)) return; known.RemoveAll(f => f.Key == k); known.Add(new(k, name)); if (known.Count > MostKnown) known.RemoveAt(0); Save(); }
    }

    void Save()
    {
        if (file == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!); var next = file + ".new";
            File.WriteAllBytes(next, JsonSerializer.SerializeToUtf8Bytes(new Saved(Convert.ToBase64String(key.ExportPkcs8PrivateKey()), known))); File.Move(next, file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // then it lasts until Drop closes, and the code is shown again
    }

    // A point on the curve the way every platform writes it: 4, then X and Y.
    internal static byte[] Point(ECPoint q) => [4, .. q.X!, .. q.Y!];
    internal static ECPoint Point(byte[] b) => b.Length == KeySize && b[0] == 4 ? new ECPoint { X = b[1..33], Y = b[33..] } : throw new CryptographicException("Not a key.");
}
