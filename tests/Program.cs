// Run with: dotnet run --project tests      Everything stays on this computer (127.0.0.1).
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Drop.Shared;

Net.LocalOnly = true;
if (args is ["peer", var into, var gift, var called])   // a stand-in computer for the iPhone tests: accepts everything and sends one file back
{
    using var box = new Transfer { Inbox = new Inbox(into), Ask = (o, _) => { Console.WriteLine($"{o.From} sends {o.Files.Count}"); return Task.FromResult(true); } }; box.Start(0);
    using var here = new Discovery(called, box.Port) { Every = TimeSpan.FromMilliseconds(500) }; here.Start();
    while (here.Peers.Count == 0) await Task.Delay(100);
    if (File.Exists(gift)) try { await Transfer.Send(here.Peers[0], called, [gift], null, default); Console.WriteLine("sent"); } catch (InvalidOperationException e) { Console.WriteLine(e.Message); }
    await Task.Delay(-1);
}
var root = Directory.CreateTempSubdirectory("drop-tests-").FullName; int bad = 0, n = 0;
void Is(bool ok, string what) { if (!ok) throw new Exception(what); }
string Dir() => Directory.CreateDirectory(Path.Combine(root, "d" + n++)).FullName;
string Make(string dir, string name, int size) { var p = Path.Combine(dir, name); File.WriteAllBytes(p, RandomNumberGenerator.GetBytes(size)); return p; }
bool Same(string a, string b) => File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
Transfer Box(string dir, bool yes = true) { var t = new Transfer { Inbox = new Inbox(dir), Ask = (_, _) => Task.FromResult(yes) }; t.Start(0); return t; }
Peer To(Transfer t) => new("x", "Test PC", IPAddress.Loopback, t.Port);
async Task<string> Fails(Func<Task> f) { try { await f(); } catch (InvalidOperationException e) { return e.Message; } throw new Exception("should have failed"); }
async Task<bool> Until(Func<bool> f, int ms = 6000) { for (int i = 0; i < ms / 50; i++) { if (f()) return true; await Task.Delay(50); } return f(); }
async Task Raw(Transfer t, string header, byte[] body) { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, t.Port); var s = c.GetStream(); await s.WriteAsync(Encoding.UTF8.GetBytes(header + "\n")); await Task.Delay(300); try { await s.WriteAsync(body); } catch (IOException) { } await Task.Delay(300); }

async Task Test(string name, Func<Task> f) { try { await f(); Console.WriteLine("ok   " + name); } catch (Exception e) { bad++; Console.WriteLine($"FAIL {name}: {e.GetType().Name} {e.Message}"); } }

await Test("several files arrive unchanged, also an empty one and a big one", async () =>
{
    string a = Dir(), b = Dir(); using var t = Box(b); var files = new[] { Make(a, "photo.jpg", 5000), Make(a, "empty.txt", 0), Make(a, "größe 日本.bin", 40_000_000) }; long last = 0; int got = 0;
    t.Received += (l, _) => got = l.Count; await Transfer.Send(To(t), "me", files, p => last = p.Done, default);
    foreach (var f in files) Is(Same(f, Path.Combine(b, Path.GetFileName(f))), f); Is(last == 40_005_000, "progress " + last); Is(await Until(() => got == 3), "event"); Is(Directory.GetFiles(b).Length == 3, "left-overs");
});
await Test("a folder arrives as one zip, complete, without what its links point to", async () =>
{
    string a = Dir(), b = Dir(), outside = Dir(), trip = Path.Combine(a, "Trip 日本"); using var t = Box(b); Directory.CreateDirectory(Path.Combine(trip, "days", "empty"));
    var one = Make(trip, "map.bin", 3_000_000); var two = Make(Path.Combine(trip, "days"), "größe.txt", 77); var loose = Make(a, "note.txt", 9); Make(outside, "secret.txt", 5); File.SetLastWriteTime(two, new DateTime(1975, 1, 1));
    using (var link = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{Path.Combine(trip, "link")}\" \"{outside}\"") { RedirectStandardOutput = true })!) link.WaitForExit();
    Is(Directory.Exists(Path.Combine(trip, "link")), "no link made"); long told = 0; List<string> files;
    using (var pack = new Folders())
    {
        files = await pack.Pack([trip, loose, Path.Combine(a, "gone")], d => told = d, default); Is(files.Count == 2 && files[1] == loose, "files"); Is(told == 3_000_077, "progress " + told);
        await Transfer.Send(To(t), "me", files, null, default);
        using var stop = new CancellationTokenSource(); stop.Cancel(); try { await pack.Pack([trip], null, stop.Token); throw new Exception("not cancelled"); } catch (OperationCanceledException) { }
    }
    Directory.Delete(Path.Combine(trip, "link"));   // the link only, .NET trips over it when it deletes the whole folder
    Is(!File.Exists(files[0]) && File.Exists(loose), "clean up"); var back = Dir(); System.IO.Compression.ZipFile.ExtractToDirectory(Path.Combine(b, "Trip 日本.zip"), back);
    Is(Same(one, Path.Combine(back, "Trip 日本", "map.bin")) && Same(two, Path.Combine(back, "Trip 日本", "days", "größe.txt")), "content"); Is(Directory.Exists(Path.Combine(back, "Trip 日本", "days", "empty")), "empty folder"); Is(!Directory.Exists(Path.Combine(back, "Trip 日本", "link")), "followed a link");
});
await Test("saying no writes nothing", async () =>
{
    string a = Dir(), b = Dir(); using var t = Box(b, false); Is((await Fails(() => Transfer.Send(To(t), "me", [Make(a, "x", 10)], null, default))).Contains("said no"), "message"); Is(Directory.GetFiles(b).Length == 0, "file written");
});
await Test("no answer counts as no", async () =>
{
    string a = Dir(), b = Dir(); using var t = new Transfer { Inbox = new Inbox(b), AnswerTime = TimeSpan.FromSeconds(1), Ask = async (_, ct) => { await Task.Delay(-1, ct); return true; } }; t.Start(0);
    Is((await Fails(() => Transfer.Send(To(t), "me", [Make(a, "x", 10)], null, default))).Contains("said no"), "message");
});
await Test("the question goes away when the sender leaves", async () =>
{
    string a = Dir(); bool gone = false; using var t = new Transfer { Inbox = new Inbox(Dir()), Ask = async (_, ct) => { try { await Task.Delay(-1, ct); } catch (OperationCanceledException) { gone = true; throw; } return true; } }; t.Start(0);
    using var c = new CancellationTokenSource(600); try { await Transfer.Send(To(t), "me", [Make(a, "x", 10)], null, c.Token); } catch (OperationCanceledException) { } Is(await Until(() => gone, 3000), "still asking");
});
await Test("a second sender hears that we're busy", async () =>
{
    string a = Dir(); var go = new TaskCompletionSource<bool>(); using var t = new Transfer { Inbox = new Inbox(Dir()), Ask = (_, _) => go.Task }; t.Start(0); var f = Make(a, "x", 10);
    var first = Transfer.Send(To(t), "me", [f], null, default); await Task.Delay(300); Is((await Fails(() => Transfer.Send(To(t), "me", [f], null, default))).Contains("busy"), "message"); go.SetResult(true); await first;
});
await Test("a name can't escape the folder", async () =>
{
    string b = Path.Combine(Dir(), "in"); using var t = Box(b); var body = Encoding.ASCII.GetBytes("evil"); var full = body.Concat(SHA256.HashData(body)).ToArray();
    foreach (var name in new[] { "../../out.txt", "..\\\\..\\\\out.txt", "C:\\\\Windows\\\\out.txt", "/etc/out.txt" }) await Raw(t, "{\"V\":2,\"From\":\"x\",\"Files\":[{\"Name\":\"" + name + "\",\"Size\":4}]}", full);
    Is(Directory.GetFiles(b).Length == 4, "count " + Directory.GetFiles(b).Length); Is(Directory.GetFiles(Path.GetDirectoryName(b)!).Length == 0, "escaped");
});
await Test("odd names become safe names", () =>
{
    foreach (var (i, o) in new[] { ("CON.txt", "_CON.txt"), ("a:b?.txt", "a_b_.txt"), ("..", "file"), ("", "file"), ("x. . ", "x"), ("nul", "_nul"), ("ok.txt", "ok.txt"), ("e\u0301.jpg", "\u00E9.jpg"), ("photo\u202Egpj.exe", "photo_gpj.exe") }) Is(Inbox.SafeName(i) == o, $"{i} -> {Inbox.SafeName(i)}");
    Is(Inbox.SafeName(new string('a', 400) + ".jpg") is { Length: 120 } s && s.EndsWith(".jpg"), "long"); return Task.CompletedTask;
});
await Test("an existing file is never overwritten", async () =>
{
    string a = Dir(), b = Dir(); File.WriteAllText(Path.Combine(b, "x.txt"), "mine"); using var t = Box(b); await Transfer.Send(To(t), "me", [Make(a, "x.txt", 9)], null, default);
    Is(File.ReadAllText(Path.Combine(b, "x.txt")) == "mine" && File.Exists(Path.Combine(b, "x (2).txt")), "overwritten");
});
await Test("damaged and half files are thrown away", async () =>
{
    string b = Dir(); using var t = Box(b); var fails = new List<string>(); t.ReceiveFailed += fails.Add; const string h = "{\"V\":2,\"From\":\"x\",\"Files\":[{\"Name\":\"x\",\"Size\":4}]}";
    await Raw(t, h, new byte[36]); await Raw(t, h, new byte[2]); Is(await Until(() => fails.Count == 2), "failures " + fails.Count); Is(Directory.GetFiles(b).Length == 0, "kept");
});
await Test("nonsense offers are ignored and the app keeps working", async () =>
{
    string a = Dir(), b = Dir(); using var t = Box(b);
    foreach (var h in new[] { "hello", "{}", "null", "{\"V\":2,\"Files\":[{\"Name\":\"x\",\"Size\":-5}]}", "{\"V\":2,\"Files\":[null]}", new string('x', 300_000) }) await Raw(t, h, new byte[8]);
    Is(Directory.GetFiles(b).Length == 0, "wrote something"); await Transfer.Send(To(t), "me", [Make(a, "x", 10)], null, default); Is(Directory.GetFiles(b).Length == 1, "stopped working");
});
await Test("received files carry the Windows download warning", async () =>
{
    if (!OperatingSystem.IsWindows()) return; string a = Dir(), b = Dir(); using var t = Box(b); await Transfer.Send(To(t), "me", [Make(a, "x.exe", 10)], null, default); Is(File.ReadAllText(Path.Combine(b, "x.exe:Zone.Identifier")).Contains("ZoneId=3"), "mark");
});
await Test("two computers find each other, not themselves, and notice when one leaves", async () =>
{
    using var a = new Discovery("PC A", 1111) { Every = TimeSpan.FromMilliseconds(300) }; var b = new Discovery("PC B", 2222) { Every = TimeSpan.FromMilliseconds(300) }; a.Start(); b.Start();
    Is(await Until(() => a.Peers.Any(p => p.Id == b.Id) && b.Peers.Any(p => p.Id == a.Id)), $"a sees {a.Peers.Count}, b sees {b.Peers.Count}"); Is(a.Peers.All(p => p.Id != a.Id), "sees itself"); Is(a.Peers.First(p => p.Id == b.Id) is { Name: "PC B", Port: 2222 }, "details");
    b.Dispose(); Is(await Until(() => a.Peers.All(p => p.Id != b.Id), 3000), "still listed");
});
await Test("only home network addresses are allowed", () =>
{
    foreach (var (ip, ok) in new[] { ("192.168.1.5", true), ("10.0.0.2", true), ("172.20.1.1", true), ("172.32.0.1", false), ("8.8.8.8", false), ("100.90.1.1", false) }) Is(Net.IsLan(IPAddress.Parse(ip)) == ok, ip); return Task.CompletedTask;
});
await Test("phone page: send, download, and nothing without the key", async () =>
{
    string a = Dir(), b = Dir(); using var p = new PhoneLink { Inbox = new Inbox(b) }; var f = Make(a, "from pc é.bin", 700_000); p.Share([f]); p.Start(); string? gave = null; int more = -1; p.Given += x => gave = x; p.Received += (_, left) => more = left; using var web = new HttpClient();
    Is((await web.GetStringAsync(p.Url)).Contains("<title>Drop</title>"), "page"); Is((await web.GetStringAsync(p.Url + "/list")).Contains("from pc"), "list"); Is((await web.GetByteArrayAsync(p.Url + "/get/0")).SequenceEqual(File.ReadAllBytes(f)), "download"); await Task.Delay(100); Is(gave == f && await web.GetStringAsync(p.Url + "/given") == "1", "not told about the download");
    var up = RandomNumberGenerator.GetBytes(3_000_000); Is((await web.PostAsync(p.Url + "/put?name=" + Uri.EscapeDataString("../../IMG 1.HEIC") + "&left=2", new ByteArrayContent(up))).IsSuccessStatusCode, "upload"); Is(File.ReadAllBytes(Path.Combine(b, "IMG 1.HEIC")).SequenceEqual(up), "upload differs"); await Task.Delay(100); Is(more == 2, "files left");
    var host = p.Url[..p.Url.LastIndexOf('/')]; foreach (var u in new[] { host + "/", host + "/wrong/list", p.Url[..^1] + "!/list", p.Url + "/get/1", p.Url + "/get/-1", p.Url + "/get/..%2f..%2fx" }) Is((await web.GetAsync(u)).StatusCode == HttpStatusCode.NotFound, u);
    using var c = new HttpRequestMessage(HttpMethod.Post, p.Url + "/put?name=x") { Content = new StreamContent(new MemoryStream(new byte[5])) }; c.Headers.TransferEncodingChunked = true; Is((int)(await web.SendAsync(c)).StatusCode == 411, "no size"); p.Dispose(); await Task.Delay(100);
    try { await web.GetAsync(p.Url); Is(false, "still open"); } catch (HttpRequestException) { }
});
await Test("phone page: pictures are shown, and a kept link comes back", async () =>
{
    string a = Dir(); var pic = Make(a, "sea.JPG", 90_000); var other = Make(a, "page.html", 500); var kept = PhoneLink.NewKey(); using var web = new HttpClient(); string first;
    using (var p = new PhoneLink { Inbox = new Inbox(Dir()), Kept = kept })
    {
        int shown = 0, given = 0; p.Shown += _ => shown++; p.Given += _ => given++; p.Share([pic, other]); p.Start(); first = p.Url; Is(first.EndsWith("/" + kept), "key");
        var page = await web.GetStringAsync(p.Url); Is(!page.Contains('%' + "KEY%") && !page.Contains("%POND%") && page.Contains("class Pond"), "page parts");
        var list = await web.GetStringAsync(p.Url + "/list"); Is(list.Contains("\"pic\":true") && list.Contains("\"pic\":false"), "list");
        for (int i = 0; i < 2; i++) { using var x = await web.GetAsync(p.Url + "/get/0?show"); Is(x.Content.Headers.ContentType!.MediaType == "image/jpeg" && x.Content.Headers.ContentDisposition == null && (await x.Content.ReadAsByteArrayAsync()).SequenceEqual(File.ReadAllBytes(pic)), "picture"); }
        using var y = await web.GetAsync(p.Url + "/get/1?show"); Is(y.Content.Headers.ContentType!.MediaType == "application/octet-stream" && y.Content.Headers.ContentDisposition != null, "a web page must never be shown");
        await y.Content.ReadAsByteArrayAsync(); await Task.Delay(100); Is(shown == 1 && given == 1, "told once"); Is((await web.GetAsync(p.Url + "/icon")).IsSuccessStatusCode, "icon");
    }
    using var again = new PhoneLink { Inbox = new Inbox(Dir()), Kept = kept }; again.Start(); Is(again.Url.EndsWith("/" + kept) && (await web.GetAsync(again.Url)).IsSuccessStatusCode, "kept link");
});
await Test("the QR code reads back as the same text", () =>
{
    // A reader written separately from the encoder: format bits from the published table, then unmask, error check and text.
    foreach (var text in new[] { "http://192.168.178.123:65535/abcdefghijklmnopqrstuv", "http://10.0.0.2:8912/A-_9", "x" })
    {
        var q = Qr.Encode(text); int[] table = [0b111011111000100, 0b111001011110011, 0b111110110101010, 0b111100010011101, 0b110011000101111, 0b110001100011000, 0b110110001000001, 0b110100101110110];
        int f = 0; foreach (var c in new[] { 0, 1, 2, 3, 4, 5, 7, 8 }) f = f << 1 | (q[8, c] ? 1 : 0); foreach (var r in new[] { 7, 5, 4, 3, 2, 1, 0 }) f = f << 1 | (q[r, 8] ? 1 : 0);
        int f2 = 0; for (int r = 28; r > 21; r--) f2 = f2 << 1 | (q[r, 8] ? 1 : 0); for (int c = 21; c < 29; c++) f2 = f2 << 1 | (q[8, c] ? 1 : 0);
        int mask = Array.IndexOf(table, f); Is(mask >= 0 && f == f2, "format bits");
        bool Fixed(int r, int c) => (r < 9 && (c < 9 || c > 20)) || (r > 20 && c < 9) || r == 6 || c == 6 || (r is > 19 and < 25 && c is > 19 and < 25);
        bool Flip(int i, int j) => mask switch { 0 => (i + j) % 2 == 0, 1 => i % 2 == 0, 2 => j % 3 == 0, 3 => (i + j) % 3 == 0, 4 => (i / 2 + j / 3) % 2 == 0, 5 => i * j % 2 + i * j % 3 == 0, 6 => (i * j % 2 + i * j % 3) % 2 == 0, _ => ((i + j) % 2 + i * j % 3) % 2 == 0 };
        var bits = new List<int>(); bool up = true;
        foreach (int right in new[] { 28, 26, 24, 22, 20, 18, 16, 14, 12, 10, 8, 5, 3, 1 }) { for (int v = 0; v < 29; v++) for (int c = right; c > right - 2; c--) { int r = up ? 28 - v : v; if (!Fixed(r, c)) bits.Add(q[r, c] ^ Flip(r, c) ? 1 : 0); } up = !up; }
        var w = Enumerable.Range(0, 70).Select(i => bits.Skip(i * 8).Take(8).Aggregate(0, (x, y) => x * 2 + y)).ToArray();
        var exp = new int[255]; var log = new int[256]; for (int i = 0, x = 1; i < 255; i++) { exp[i] = x; log[x] = i; x <<= 1; if (x > 255) x ^= 285; }
        for (int k = 0; k < 15; k++) { int z = 0; foreach (var d in w) z = (z == 0 ? 0 : exp[(log[z] + k) % 255]) ^ d; Is(z == 0, "error correction " + k); }
        int len = (w[0] & 15) << 4 | w[1] >> 4; Is(w[0] >> 4 == 4 && Encoding.UTF8.GetString(Enumerable.Range(1, len).Select(i => (byte)((w[i] & 15) << 4 | w[i + 1] >> 4)).ToArray()) == text, "text");
    }
    return Task.CompletedTask;
});
Directory.Delete(root, true); Console.WriteLine(bad == 0 ? "ALL PASSED" : $"{bad} FAILED"); return bad;
