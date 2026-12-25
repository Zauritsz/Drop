using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Drop.Shared;

/// <summary>
/// A small web page for phones, so an iPhone or Android needs no app. It exists only while it is switched on.
/// The link holds a random 128-bit key, and every request without that key gets a 404.
/// </summary>
public class PhoneLink : IDisposable
{
    public required Inbox Inbox { get; init; }
    /// <summary>A file from the phone, and how many more it is about to send.</summary>
    public event Action<string, int>? Received;
    /// <summary>The phone has downloaded this file.</summary>
    public event Action<string>? Given;
    /// <summary>The phone shows the first picture of what is shared now.</summary>
    public event Action<string>? Shown;
    /// <summary>A key from an earlier time, so a saved link keeps working.</summary>
    public string? Kept { get; init; }
    public event Action<Progress>? Receiving;
    public string Url { get; private set; } = "";
    string? key;
    string Key => key ??= Kept ?? NewKey();
    public static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim slots = new(8, 8);
    TcpListener? listener;
    volatile IReadOnlyList<string> shared = [];
    int given, shown;

    /// <summary>The files the phone may download. Only these: the page never sees any other path.</summary>
    public void Share(IEnumerable<string> paths) { shared = paths.ToList(); Interlocked.Exchange(ref shown, 0); }

    // A kept link uses the computer's name, because its address can change from day to day.
    string Host(IPAddress a) => Kept != null && !Net.LocalOnly && Environment.MachineName is var n && n.Length <= 15 && n.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? n.ToLowerInvariant() + ".local" : a.ToString();

    public void Start()
    {
        var lan = Net.Lans(); if (lan.Count == 0) throw new InvalidOperationException("This computer isn't on a local network.");
        listener = Net.Listen(8912); Url = $"http://{Host(lan[0].Address)}:{((IPEndPoint)listener.LocalEndpoint).Port}/{Key}";
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
                try { var c = await listener.AcceptTcpClientAsync(stop.Token); _ = Task.Run(() => Serve(c)); }
                catch (SocketException) { }
                catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
        });
    }

    async Task Serve(TcpClient client)
    {
        using var _ = client; if (!slots.Wait(0)) return;
        try
        {
            if (!Net.IsLan(((IPEndPoint)client.Client.RemoteEndPoint!).Address)) return;
            var s = client.GetStream(); string head; using (var t = Net.Limit(stop.Token, 10)) head = await Net.ReadUntil(s, "\r\n\r\n", 16384, t.Token);
            var lines = head.Split("\r\n"); var req = lines[0].Split(' ');
            if (req.Length != 3) { await Reply(s, 400, "text/plain", "Bad request"); return; }
            var url = req[1].Split('?', 2); var path = url[0].Split('/');
            if (path.Length < 2 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(path[1]), Encoding.UTF8.GetBytes(Key))) { await Reply(s, 404, "text/plain", "Not found"); return; }
            var what = string.Join('/', path.Skip(2)); var files = shared;
            if (req[0] == "GET" && what == "") await Reply(s, 200, "text/html; charset=utf-8", Page.Replace("%KEY%", Key).Replace("%KEEP%", Kept != null ? "1" : "0"));
            else if (req[0] == "GET" && what == "list") await Reply(s, 200, "application/json", List(files));
            else if (req[0] == "GET" && path.Length == 4 && path[2] == "get" && int.TryParse(path[3], out int n) && n >= 0 && n < files.Count && File.Exists(files[n]))
            {
                var type = Pictures.GetValueOrDefault(Path.GetExtension(files[n])); bool show = url.Length > 1 && url[1].StartsWith("show") && type != null;
                await using var f = new FileStream(files[n], FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
                await Head(s, 200, show ? type! : "application/octet-stream", f.Length, show ? "" : $"Content-Disposition: attachment; filename*=UTF-8''{Uri.EscapeDataString(Path.GetFileName(files[n]))}\r\n");
                await Inbox.Pipe(f, s, f.Length, null, null, stop.Token);
                if (!show) { Interlocked.Increment(ref given); Given?.Invoke(files[n]); }
                else if (Interlocked.Exchange(ref shown, 1) == 0) Shown?.Invoke(files[n]);
            }
            else if (req[0] == "GET" && what == "icon") { var b = Own("icon.png"); await Head(s, 200, "image/png", b.Length); await s.WriteAsync(b); }
            else if (req[0] == "GET" && what == "given") await Reply(s, 200, "text/plain", Volatile.Read(ref given).ToString());
            else if (req[0] == "POST" && what == "put")
            {
                var len = lines.Skip(1).Select(l => l.Split(':', 2)).Where(l => l.Length == 2 && l[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).Select(l => l[1].Trim()).ToList();
                if (len.Count != 1 || !long.TryParse(len[0], System.Globalization.NumberStyles.None, null, out long size)) { await Reply(s, 411, "text/plain", "Size missing"); await Drain(client, s); return; }
                if (!Inbox.HasRoomFor(size)) { await Reply(s, 507, "text/plain", "The computer is full"); await Drain(client, s); return; }
                var ask = (url.Length > 1 ? url[1] : "").Split('&'); string Ask(string k) => ask.FirstOrDefault(x => x.StartsWith(k + "="))?[(k.Length + 1)..] ?? "";
                var name = Uri.UnescapeDataString(Ask("name")); long done = 0;
                var saved = await Inbox.Save(s, name, size, null, k => Receiving?.Invoke(new(done += k, size)), stop.Token);
                await Reply(s, 200, "text/plain", "ok"); Received?.Invoke(saved, int.TryParse(Ask("left"), out int left) ? left : 0);
            }
            else await Reply(s, 404, "text/plain", "Not found");
        }
        catch (Exception e) when (e is IOException or SocketException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException) { }
        finally { slots.Release(); }
    }

    static string List(IReadOnlyList<string> files)
    {
        int pictures = 0;
        return JsonSerializer.Serialize(files.Select((f, i) => (f, i)).Where(x => File.Exists(x.f)).Select(x => new { x.i, name = Path.GetFileName(x.f), size = Net.Size(new FileInfo(x.f).Length), pic = Pictures.ContainsKey(Path.GetExtension(x.f)) && ++pictures <= MostPictures, at = File.GetLastWriteTimeUtc(x.f).Ticks }));
    }

    // Closing while the phone is still sending would hide our answer from it, so read on for a moment.
    async Task Drain(TcpClient c, Stream s)
    {
        c.Client.Shutdown(SocketShutdown.Send); using var t = Net.Limit(stop.Token, 3); var buf = new byte[1 << 16]; while (await s.ReadAsync(buf, t.Token) > 0) { }
    }

    static async Task Reply(Stream s, int code, string type, string body) { var b = Encoding.UTF8.GetBytes(body); await Head(s, code, type, b.Length); await s.WriteAsync(b); }
    static Task Head(Stream s, int code, string type, long length, string extra = "") => s.WriteAsync(Encoding.ASCII.GetBytes(
        $"HTTP/1.1 {code} {(code == 200 ? "OK" : "Error")}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; img-src 'self'; base-uri 'none'; form-action 'none'\r\n{extra}\r\n")).AsTask();

    public void Dispose() { if (stop.IsCancellationRequested) return; stop.Cancel(); listener?.Stop(); GC.SuppressFinalize(this); }

    static readonly string Page = Encoding.UTF8.GetString(Own("phone.html")).Replace("%POND%", Encoding.UTF8.GetString(Own("pond.js")));
    static byte[] Own(string name) { using var s = typeof(PhoneLink).Assembly.GetManifestResourceStream(name)!; var b = new byte[s.Length]; s.ReadExactly(b); return b; }

    // Pictures a phone can show, so they can be saved to its photo library from the page.
    static readonly Dictionary<string, string> Pictures = new(StringComparer.OrdinalIgnoreCase) { [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".png"] = "image/png", [".gif"] = "image/gif", [".webp"] = "image/webp", [".heic"] = "image/heic", [".heif"] = "image/heif", [".avif"] = "image/avif" };
    public static int Shows(IEnumerable<string> files) => Math.Min(MostPictures, files.Count(f => Pictures.ContainsKey(Path.GetExtension(f))));
    const int MostPictures = 24;   // more would fill a phone's memory
}
