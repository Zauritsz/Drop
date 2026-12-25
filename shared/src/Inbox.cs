using System.Security.Cryptography;

namespace Drop.Shared;

/// <summary>The folder that received files go to. Every incoming file passes through here.</summary>
public class Inbox(string folder)
{
    public string Folder { get; } = folder;
    static readonly object NameLock = new();
    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

    // Windows reads these as soon as it shows the folder, and they can make it sign in to a stranger's computer.
    static readonly string[] Acts = [".lnk", ".url", ".scf", ".library-ms", ".searchconnector-ms", ".search-ms", "desktop.ini"];

    /// <summary>Turns any name from the network into a plain file name: no folders, no odd characters, no device names.</summary>
    public static string SafeName(string? name)
    {
        name = (name ?? "").Replace('\\', '/').Split('/')[^1];
        try { name = name.Normalize(); } catch (ArgumentException) { }   // Apple can send "é" as two characters, which Windows shows oddly
        name = new string(name.Select(c => char.IsControl(c) || "<>:\"|?*".Contains(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (name.Length > 120) { var ext = Path.GetExtension(name); if (ext.Length > 20) ext = ""; name = name[..(120 - ext.Length)] + ext; }
        if (name.Trim('.', '_', ' ').Length == 0) name = "file";
        if (Acts.Any(x => x[0] == '.' ? name.EndsWith(x, StringComparison.OrdinalIgnoreCase) : name.Equals(x, StringComparison.OrdinalIgnoreCase))) name += "_";
        return Reserved.Contains(name.Split('.')[0].Trim()) ? "_" + name : name;
    }

    public bool HasRoomFor(long bytes)
    {
        Directory.CreateDirectory(Folder);
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Folder))!).AvailableFreeSpace > bytes + (50L << 20); } catch (ArgumentException) { return true; }
    }

    /// <summary>Saves exactly <paramref name="size"/> bytes. The file gets its real name only when it is complete and, if there is a checksum, correct.</summary>
    public async Task<string> Save(Stream from, string? name, long size, Func<byte[], Task<bool>>? check, Action<long>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder);
        var part = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var f = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, true))
                await Pipe(from, f, size, sha, progress, ct);
            if (check != null && !await check(sha.GetHashAndReset())) throw new InvalidDataException("The file arrived damaged.");
            MarkFromNetwork(part);
            lock (NameLock)
            {
                var path = Free(SafeName(name)); File.Move(part, path); return path;
            }
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }

    public static async Task Pipe(Stream from, Stream to, long size, IncrementalHash? sha, Action<long>? progress, CancellationToken ct)
    {
        var buf = new byte[1 << 17];
        for (long left = size; left > 0;)
        {
            using var idle = Net.Limit(ct, 30);
            int n = await from.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, left)), idle.Token);
            if (n == 0) throw new EndOfStreamException("The connection stopped halfway.");
            sha?.AppendData(buf, 0, n); await to.WriteAsync(buf.AsMemory(0, n), idle.Token); left -= n; progress?.Invoke(n);
        }
    }

    string Free(string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name), path = Path.Combine(Folder, name);
        for (int i = 2; File.Exists(path) || Directory.Exists(path); i++) path = Path.Combine(Folder, $"{stem} ({i}){ext}");
        return path;
    }

    // Windows then warns before it opens a program that came from someone else, the same as for a download.
    static void MarkFromNetwork(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException) { }
    }
}
