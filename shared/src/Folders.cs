using System.IO.Compression;

namespace Drop.Shared;

/// <summary>Turns chosen folders into zip files, so every device can receive them. The zips live in a temporary folder until this is disposed.</summary>
public sealed class Folders : IDisposable
{
    static readonly string Shelf = Path.Combine(Path.GetTempPath(), "Drop-folders");
    readonly string mine = Path.Combine(Shelf, Guid.NewGuid().ToString("N"));

    /// <summary>Files stay as they are, each folder becomes one zip.</summary>
    public async Task<List<string>> Pack(IEnumerable<string> paths, Action<long>? progress, CancellationToken ct)
    {
        var files = new List<string>(); long done = 0;
        foreach (var path in paths)
        {
            if (File.Exists(path)) { files.Add(path); continue; }
            if (!Directory.Exists(path)) continue;
            Sweep(); var folder = new DirectoryInfo(path);
            // A whole drive has no folder name, only "D:\".
            var name = Inbox.SafeName(folder.Parent == null ? "Drive " + folder.Name[0] : folder.Name);
            var zip = Path.Combine(Directory.CreateDirectory(Path.Combine(mine, files.Count.ToString())).FullName, name + ".zip");
            await Task.Run(() =>
            {
                using var z = ZipFile.Open(zip, ZipArchiveMode.Create);
                Add(z, folder, name + "/", ct, n => progress?.Invoke(done += n));
            }, ct);
            files.Add(zip);
        }
        return files;
    }

    static void Add(ZipArchive z, DirectoryInfo from, string into, CancellationToken ct, Action<long> count)
    {
        z.CreateEntry(into);
        foreach (var i in from.EnumerateFileSystemInfos())
        {
            ct.ThrowIfCancellationRequested();
            // Links can point outside the folder or back into it.
            if (i.LinkTarget != null) continue;
            if (i is DirectoryInfo d) { Add(z, d, into + d.Name + "/", ct, count); continue; }
            var entry = z.CreateEntry(into + i.Name, CompressionLevel.Fastest);
            // Zip files can't hold dates before 1980.
            if (i.LastWriteTime.Year is >= 1980 and <= 2107) entry.LastWriteTime = i.LastWriteTime;
            using var a = new FileStream(i.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var b = entry.Open();
            var buffer = new byte[1 << 18];
            for (int n; (n = a.Read(buffer)) > 0;) { ct.ThrowIfCancellationRequested(); b.Write(buffer, 0, n); count(n); }
        }
    }

    // A crash can leave zips behind. Yesterday's are certainly not in use any more.
    static void Sweep()
    {
        if (!Directory.Exists(Shelf)) return;
        foreach (var d in new DirectoryInfo(Shelf).EnumerateDirectories()) if (d.CreationTimeUtc < DateTime.UtcNow.AddDays(-1)) Remove(d.FullName);
    }

    static void Remove(string folder) { try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    public void Dispose() { if (Directory.Exists(mine)) Remove(mine); }
}
