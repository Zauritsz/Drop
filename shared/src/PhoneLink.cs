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
<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover"><meta name="theme-color" content="#151a3e"><title>Drop</title>
<style>:root{color-scheme:dark;--ink:#f4f3ff;--soft:#b4b8d6;--line:#2b3155;--light:#c9c5ff}*{box-sizing:border-box}html{background:#0c1024;overflow-x:clip}
body{margin:0;min-height:100vh;min-height:100dvh;overflow-x:clip;padding:24px 20px calc(40px + env(safe-area-inset-bottom));background:radial-gradient(130% 440px at 50% 210px,#1d2150,#12163a 55%,#0c1024) no-repeat;color:var(--ink);font:17px/1.45 -apple-system,system-ui,"Segoe UI",sans-serif}main{max-width:440px;margin:auto}
.pond{position:relative;display:grid;place-items:center;height:330px}.pond::before,.pond::after{content:"";position:absolute;border-radius:50%;border:1.5px solid #8f88ff4d;width:290px;height:290px}.pond::after{border:1px solid #8f88ff26;width:400px;height:400px}
label{position:relative;z-index:1;display:grid;place-content:center;text-align:center;width:184px;height:184px;border-radius:50%;cursor:pointer;-webkit-tap-highlight-color:transparent;background:radial-gradient(60% 42% at 62% 102%,#b9b3ff99,#b9b3ff00),radial-gradient(circle at 34% 24%,#a9a2ff,#6a5ff3 32%,#463ad0 72%,#2c2392);box-shadow:0 0 70px #5b50ee8c;transition:transform .2s cubic-bezier(.3,1.6,.5,1)}
label:active{transform:scale(.95)}label::before{content:"";position:absolute;left:30px;top:16px;width:74px;height:33px;border-radius:50%;transform:rotate(-24deg);background:linear-gradient(#ffffffb3,#fff0)}label:focus-within{outline:3px solid #fff;outline-offset:14px}
label b{font-size:38px;line-height:1.15;letter-spacing:-.02em}label span{font-size:15px}input{position:absolute;opacity:0;width:1px;height:1px}
svg.ring{position:absolute;z-index:1;width:212px;height:212px;transform:rotate(-90deg);pointer-events:none}.ring circle{fill:none;stroke:#fff;stroke-width:5;stroke-linecap:round;stroke-dasharray:100;stroke-dashoffset:100;opacity:0}.busy .ring circle{opacity:1}
p{margin:4px auto 0;max-width:19em;text-align:center;color:var(--soft)}h2{font-size:21px;margin:36px 0 6px;letter-spacing:-.01em}ul{list-style:none;margin:0;padding:0}#up{margin-top:24px}
li>*{display:flex;gap:16px;justify-content:space-between;align-items:center;min-height:56px;padding:12px 0;border-bottom:1px solid var(--line);color:inherit;text-decoration:none}li>*>:first-child{overflow-wrap:anywhere;min-width:0}li>*>:last-child{flex:none;color:var(--soft)}li>a>:last-child{color:var(--light);font-weight:600}a:focus-visible{outline:2px solid #fff;outline-offset:4px;border-radius:8px}small{display:block;font-size:14px;color:var(--soft)}
@media(prefers-reduced-motion:reduce){label{transition:none}}</style>
<main><div class="pond" id="pond"><svg class="ring" viewBox="0 0 212 212" aria-hidden="true"><circle id="arc" cx="106" cy="106" r="102" pathLength="100"/></svg><label><b id="big">Send</b><span id="sub">photos or files</span><input type="file" multiple id="pick" aria-label="Choose photos or files to send"></label></div>
<p id="note">Tap the drop. What you pick goes straight to the computer.</p><ul id="up" aria-live="polite"></ul><section id="box" hidden><h2>For your phone</h2><ul id="down"></ul></section></main>
<script>const K='/%KEY%',$=i=>document.getElementById(i),el=(t,x)=>{const e=document.createElement(t);if(x!=null)e.textContent=x;return e};
const row=(tag,a,b,small)=>{const l=el('li'),r=el(tag),n=el('span',a),s=el('span',b);if(small)n.append(el('small',small));r.append(n,s);l.append(r);return[l,s,r]};
const ball=(a,b,p)=>{$('big').textContent=a;$('sub').textContent=b;$('pond').className='pond'+(p==null?'':' busy');$('arc').style.strokeDashoffset=100-(p||0)*100};
const send=(f,before,all)=>new Promise(done=>{const[l,s]=row('div',f.name,'Waiting');$('up').prepend(l);const x=new XMLHttpRequest;x.open('POST',K+'/put?name='+encodeURIComponent(f.name));const end=(t,ok)=>{s.textContent=t;done(ok)};
x.upload.onprogress=e=>{s.textContent=Math.floor(e.loaded/Math.max(1,e.total)*100)+'%';const p=Math.min(1,(before+e.loaded)/Math.max(1,all));ball(Math.floor(p*100)+'%','sending',p)};x.onload=()=>x.status==200?end('Sent',1):end(x.responseText,0);x.onerror=()=>end('Not sent',0);x.send(f)});
$('pick').onchange=async e=>{const fs=[...e.target.files];if(!fs.length)return;e.target.disabled=true;const all=fs.reduce((n,f)=>n+f.size,0);let at=0,ok=0;for(const f of fs){ok+=await send(f,at,all);at+=f.size}
ball(ok==fs.length?'\u2713':ok+' of '+fs.length,'sent',ok/fs.length);$('note').textContent=ok==fs.length?'The computer has '+(ok==1?'your file.':'all '+ok+' files.'):'Some files did not arrive. Check that Drop still shows the code, then try again.';e.target.value='';e.target.disabled=false;setTimeout(()=>{if(!e.target.disabled)ball('Send','more files')},2600)};
let last='';const list=async()=>{try{const t=await(await fetch(K+'/list')).text();if(t!=last){last=t;const j=JSON.parse(t);$('box').hidden=!j.length;$('down').replaceChildren(...j.map(f=>{const[l,,a]=row('a',f.name,'Save',f.size);a.href=K+'/get/'+f.i;return l}))}}catch{}setTimeout(list,2500)};list()</script></html>
""";
}
