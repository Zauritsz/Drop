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
    public event Action<string>? Received;
    public event Action<Progress>? Receiving;
    public string Url { get; private set; } = "";
    readonly string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim slots = new(8, 8);
    TcpListener? listener;
    volatile IReadOnlyList<string> shared = [];

    /// <summary>The files the phone may download. Only these: the page never sees any other path.</summary>
    public void Share(IEnumerable<string> paths) => shared = paths.ToList();

    public void Start()
    {
        var lan = Net.Lans(); if (lan.Count == 0) throw new InvalidOperationException("This computer isn't on a local network.");
        listener = Net.Listen(8912); Url = $"http://{lan[0].Address}:{((IPEndPoint)listener.LocalEndpoint).Port}/{key}";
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
            if (path.Length < 2 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(path[1]), Encoding.UTF8.GetBytes(key))) { await Reply(s, 404, "text/plain", "Not found"); return; }
            var what = string.Join('/', path.Skip(2)); var files = shared;
            if (req[0] == "GET" && what == "") await Reply(s, 200, "text/html; charset=utf-8", Page.Replace("%KEY%", key));
            else if (req[0] == "GET" && what == "list") await Reply(s, 200, "application/json", JsonSerializer.Serialize(files.Where(File.Exists).Select((f, i) => new { i = files.ToList().IndexOf(f), name = Path.GetFileName(f), size = Net.Size(new FileInfo(f).Length) })));
            else if (req[0] == "GET" && path.Length == 4 && path[2] == "get" && int.TryParse(path[3], out int n) && n >= 0 && n < files.Count && File.Exists(files[n]))
            {
                await using var f = new FileStream(files[n], FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
                await Head(s, 200, "application/octet-stream", f.Length, $"Content-Disposition: attachment; filename*=UTF-8''{Uri.EscapeDataString(Path.GetFileName(files[n]))}\r\n");
                await Inbox.Pipe(f, s, f.Length, null, null, stop.Token);
            }
            else if (req[0] == "POST" && what == "put")
            {
                var len = lines.Skip(1).Select(l => l.Split(':', 2)).Where(l => l.Length == 2 && l[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).Select(l => l[1].Trim()).ToList();
                if (len.Count != 1 || !long.TryParse(len[0], System.Globalization.NumberStyles.None, null, out long size)) { await Reply(s, 411, "text/plain", "Size missing"); await Drain(client, s); return; }
                if (!Inbox.HasRoomFor(size)) { await Reply(s, 507, "text/plain", "The computer is full"); await Drain(client, s); return; }
                var name = url.Length > 1 && url[1].StartsWith("name=") ? Uri.UnescapeDataString(url[1][5..]) : ""; long done = 0;
                var saved = await Inbox.Save(s, name, size, null, k => Receiving?.Invoke(new(done += k, size)), stop.Token);
                await Reply(s, 200, "text/plain", "ok"); Received?.Invoke(saved);
            }
            else await Reply(s, 404, "text/plain", "Not found");
        }
        catch (Exception e) when (e is IOException or SocketException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException) { }
        finally { slots.Release(); }
    }

    // Closing while the phone is still sending would hide our answer from it, so read on for a moment.
    async Task Drain(TcpClient c, Stream s)
    {
        c.Client.Shutdown(SocketShutdown.Send); using var t = Net.Limit(stop.Token, 3); var buf = new byte[1 << 16]; while (await s.ReadAsync(buf, t.Token) > 0) { }
    }

    static async Task Reply(Stream s, int code, string type, string body) { var b = Encoding.UTF8.GetBytes(body); await Head(s, code, type, b.Length); await s.WriteAsync(b); }
    static Task Head(Stream s, int code, string type, long length, string extra = "") => s.WriteAsync(Encoding.ASCII.GetBytes(
        $"HTTP/1.1 {code} {(code == 200 ? "OK" : "Error")}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'\r\n{extra}\r\n")).AsTask();

    public void Dispose() { if (stop.IsCancellationRequested) return; stop.Cancel(); listener?.Stop(); GC.SuppressFinalize(this); }

    const string Page = """
<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Drop</title>
<style>:root{color-scheme:dark}*{box-sizing:border-box}body{margin:0;min-height:100vh;padding:48px 20px;background:linear-gradient(#1b2735,#090a0f) fixed;color:#fff;font:17px/1.45 -apple-system,system-ui,sans-serif}main{max-width:440px;margin:auto}
label.big{display:grid;place-items:center;width:200px;height:200px;margin:0 auto 20px;border-radius:50%;background:#4f46e5;font-size:30px;font-weight:700}label.big:focus-within{outline:3px solid #fff;outline-offset:4px}input{position:absolute;opacity:0;width:1px;height:1px}
p{margin:0 0 28px;text-align:center;color:#cbd5e1}h2{font-size:19px;margin:32px 0 8px}ul{list-style:none;margin:0;padding:0}li{display:flex;gap:12px;justify-content:space-between;padding:14px 0;border-top:1px solid #334155}li>:first-child{overflow-wrap:anywhere;min-width:0}a{color:#c7d2fe}li>:last-child{flex:none;color:#cbd5e1}</style>
<main><label class="big">Send<input type="file" multiple id="pick"></label><p>Pick photos or files to send to the computer.</p><ul id="up" aria-live="polite"></ul><section id="box" hidden><h2>From the computer</h2><ul id="down"></ul></section></main>
<script>const K='/%KEY%',$=i=>document.getElementById(i);
const row=(a,b)=>{const l=document.createElement('li'),s=document.createElement('span');s.textContent=b;l.append(a,s);return[l,s]};
const send=f=>new Promise(done=>{const n=document.createElement('span');n.textContent=f.name;const[l,s]=row(n,'0%');$('up').prepend(l);const x=new XMLHttpRequest;x.open('POST',K+'/put?name='+encodeURIComponent(f.name));x.upload.onprogress=e=>s.textContent=Math.floor(e.loaded/Math.max(1,e.total)*100)+'%';x.onload=()=>{s.textContent=x.status==200?'Sent':x.responseText;done()};x.onerror=()=>{s.textContent='Not sent';done()};x.send(f)});
$('pick').onchange=async e=>{const fs=[...e.target.files];for(const f of fs)await send(f);e.target.value=''};
let last='';const list=async()=>{try{const t=await(await fetch(K+'/list')).text();if(t!=last){last=t;const j=JSON.parse(t);$('box').hidden=!j.length;$('down').replaceChildren(...j.map(f=>{const a=document.createElement('a');a.href=K+'/get/'+f.i;a.textContent=f.name;return row(a,f.size)[0]}))}}catch{}setTimeout(list,2500)};list()</script></html>
""";
}
