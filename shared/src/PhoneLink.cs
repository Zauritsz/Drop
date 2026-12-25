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
    public event Action<Progress>? Receiving;
    public string Url { get; private set; } = "";
    readonly string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim slots = new(8, 8);
    TcpListener? listener;
    volatile IReadOnlyList<string> shared = [];
    int given;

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
                Interlocked.Increment(ref given); Given?.Invoke(files[n]);
            }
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
<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover"><meta name="theme-color" content="#0d2b2a"><title>Drop</title>
<style>:root{color-scheme:dark;--ink:#f2f7e9;--soft:#a9c9bf;--line:#23504c;--light:#ffc3a0;--big:ui-rounded,"Segoe UI Variable Display",system-ui,sans-serif}*{box-sizing:border-box}html{background:#0d2b2a;overflow-x:clip}
body{margin:0;min-height:100vh;min-height:100dvh;overflow-x:clip;padding:32px 20px calc(40px + env(safe-area-inset-bottom));color:var(--ink);font:17px/1.45 -apple-system,system-ui,"Segoe UI",sans-serif}main{position:relative;max-width:440px;margin:auto}
label{position:relative;display:block;width:216px;height:279px;margin:0 auto 18px;cursor:pointer;text-align:center;color:#32110a;-webkit-tap-highlight-color:transparent;transition:transform .2s cubic-bezier(.3,1.6,.5,1)}label:active{transform:scale(.96)}
svg{position:absolute;inset:0;width:100%;height:100%;overflow:visible}#edge{fill:none;stroke:#fff;stroke-width:4;opacity:0}label:has(:focus-visible) #edge{opacity:1}
#air{transform:translateY(52px);transition:transform .35s ease-out}#wave{animation:drift 7s linear infinite}@keyframes drift{to{transform:translateX(-240px)}}
#words{position:absolute;inset:138px 0 auto}#words b{display:block;font:700 46px/1.1 var(--big);letter-spacing:-.02em}#words span{font-size:16px;font-weight:600}input{position:absolute;opacity:0;width:1px;height:1px}.busy #words{visibility:hidden}
#pct{display:none;text-align:center;font:700 56px/1.1 var(--big);font-variant-numeric:tabular-nums;letter-spacing:-.02em}.busy~#pct{display:block}
p{margin:4px auto 0;max-width:19em;text-align:center;color:var(--soft)}h2{font:700 22px/1.3 var(--big);margin:36px 0 10px;letter-spacing:-.01em}ul{list-style:none;margin:0;padding:0}#up{margin-top:24px}
li>*{display:flex;gap:16px;justify-content:space-between;align-items:center;min-height:62px;padding:11px 14px 11px 18px;margin-bottom:8px;border-radius:16px;background:#1b4a47;color:inherit;text-decoration:none}li>*>:first-child{overflow-wrap:anywhere;min-width:0}li>*>:last-child{flex:none;color:var(--soft)}li>a>:last-child{background:#ff8a5c;color:#32110a;font-weight:600;border-radius:11px;padding:8px 18px}a:focus-visible{outline:2px solid #fff;outline-offset:3px}small{display:block;font-size:14px;color:var(--soft)}
@media(prefers-reduced-motion:reduce){label,#air{transition:none}#wave{animation:none}}</style>
<main><label id="drop"><svg viewBox="0 0 240 310" aria-hidden="true"><defs><linearGradient id="g" gradientUnits="userSpaceOnUse" x1="48" y1="0" x2="168" y2="310"><stop stop-color="#ffd9a0"/><stop offset=".45" stop-color="#ff8a5c"/><stop offset="1" stop-color="#d83f6b"/></linearGradient><radialGradient id="l" gradientUnits="userSpaceOnUse" cx="158" cy="260" r="115"><stop stop-color="#fff0c2" stop-opacity=".95"/><stop offset="1" stop-color="#ffb37a" stop-opacity="0"/></radialGradient><clipPath id="c"><path d="M120 6C142 62 222 118 222 196a102 102 0 0 1-204 0C18 118 98 62 120 6z"/></clipPath></defs>
<g clip-path="url(#c)"><path fill="url(#g)" d="M0 0h240v310H0z"/><path fill="url(#l)" d="M0 0h240v310H0z"/><g id="air"><path id="wave" fill="#1d504d" d="M0-340H720V0C680 12 640 12 600 0S520-12 480 0C440 12 400 12 360 0S280-12 240 0C200 12 160 12 120 0S40-12 0 0z"/></g></g><path d="M56 150C62 126 77 108 92 94" fill="none" stroke="#fff" stroke-opacity=".85" stroke-width="11" stroke-linecap="round"/><path id="edge" d="M120-6C146 60 234 114 234 196a114 114 0 0 1-228 0C6 114 94 60 120-6z"/></svg>
<div id="words"><b id="big">Drop</b><span id="sub">Choose files</span></div><input type="file" multiple id="pick" aria-label="Choose photos or files to send"></label><div id="pct"></div>
<p id="note">Tap the drop. What you pick goes straight to the computer.</p><ul id="up" aria-live="polite"></ul><section id="box" hidden><h2>For your phone</h2><ul id="down"></ul></section></main>
<script>const K='/%KEY%',$=i=>document.getElementById(i),el=(t,x)=>{const e=document.createElement(t);if(x!=null)e.textContent=x;return e};
const row=(tag,a,b,small)=>{const l=el('li'),r=el(tag),n=el('span',a),s=el('span',b);if(small)n.append(el('small',small));r.append(n,s);l.append(r);return[l,s,r]};
const ball=(a,b,p)=>{$('big').textContent=a;$('sub').textContent=b;$('pct').textContent=a;$('drop').className=p<1?'busy':'';$('air').style.transform=`translateY(${p==null?52:p<1?300-296*p:-14}px)`};
const send=(f,before,all,left)=>new Promise(done=>{const[l,s]=row('div',f.name,'Waiting');$('up').prepend(l);const x=new XMLHttpRequest;x.open('POST',K+'/put?name='+encodeURIComponent(f.name)+'&left='+left);const end=(t,ok)=>{s.textContent=t;done(ok)};
x.upload.onprogress=e=>{s.textContent=Math.floor(e.loaded/Math.max(1,e.total)*100)+'%';const p=Math.min(1,(before+e.loaded)/Math.max(1,all));$('note').textContent='Sending to the computer. Keep this page open.';ball(Math.floor(p*100)+'%','sending',p)};x.onload=()=>x.status==200?end('Sent',1):end(x.responseText,0);x.onerror=()=>end('Not sent',0);x.send(f)});
const wait=ms=>new Promise(r=>setTimeout(r,ms)),D=$('drop'),still=matchMedia('(prefers-reduced-motion:reduce)');
const play=(frames,duration,easing)=>Promise.race([D.animate(frames,{duration,easing,fill:'forwards'}).finished,wait(duration+400)]);  // a locked phone pauses animations
const go=(from,to,duration,easing,origin)=>{D.style.transformOrigin=origin;return play([{transform:from},{transform:to}],duration,easing)};
const fly=async(f,word)=>{if(still.matches){ball('\u2713',word,1);await wait(1800);return ball('Drop','Choose files')}D.style.zIndex=5;await f();D.getAnimations().forEach(a=>{if(!a.animationName)a.cancel()});D.style.zIndex=''};
const fallOut=()=>fly(async()=>{const h=innerHeight+80;await wait(450);await go('none','scale(.9,1.12)',260,'ease-in-out','50% 0');await go('scale(.9,1.12)',`translateY(${h}px) scale(.9,1.12)`,520,'cubic-bezier(.5,0,.9,.6)','50% 0');ball('Drop','Send more');await go('scale(0)','scale(0)',500,'linear','50% 0');await go('scale(0)','none',520,'cubic-bezier(.3,1.5,.5,1)','50% 0')},'Sent');
const fallIn=()=>fly(async()=>{const h=scrollY+innerHeight;scrollTo({top:0,behavior:'smooth'});await go('none','scale(0)',200,'ease-in','50% 100%');ball('\u2713','Got it',1);await wait(850);await go(`translateY(${-h}px) scale(.88,1.14)`,'scale(.88,1.14)',460,'cubic-bezier(.5,0,.9,.6)','50% 100%');splash();await go('scale(.88,1.14)','scale(1.2,.74)',90,'ease-out','50% 100%');
D.style.transformOrigin='50% 100%';await play([{transform:'scale(1.2,.74)'},{transform:'scale(.92,1.09)',offset:.3},{transform:'scale(1.04,.96)',offset:.6},{transform:'none'}],800,'ease-in-out');await wait(500);ball('Drop','Choose files')},'Got it');
const splash=()=>{for(let i=0;i<14;i++){const d=el('i'),z=5+Math.random()*9,s=i%2?1:-1,x=s*(50+Math.random()*110),y=30+Math.random()*85;d.style.cssText=`position:absolute;left:50%;width:${z}px;height:${z}px;border-radius:50%;background:${i%3?'#ff8a5c':'#ffc3a0'}`;D.after(d);d.style.top=D.offsetTop+D.offsetHeight-12+'px';
d.animate([{transform:`translate(${s*22}px,0)`,easing:'ease-out'},{transform:`translate(${x/2}px,${-y}px)`,opacity:1,easing:'ease-in'},{transform:`translate(${x}px,0)`,opacity:0}],{duration:520+Math.random()*260}).finished.then(()=>d.remove())}};
$('pick').onchange=async e=>{const fs=[...e.target.files];if(!fs.length)return;e.target.disabled=true;const all=fs.reduce((n,f)=>n+f.size,0);let at=0,ok=0;for(const[i,f]of fs.entries()){ok+=await send(f,at,all,fs.length-1-i);at+=f.size}
ball(ok==fs.length?'\u2713':ok+' of '+fs.length,'sent',ok/fs.length);$('note').textContent=ok==fs.length?'The computer has '+(ok==1?'your file.':'all '+ok+' files.'):'Some files did not arrive. Check that Drop still shows the code, then try again.';e.target.value='';if(ok==fs.length)await fallOut();else await wait(2600);ball('Drop','Send more');e.target.disabled=false};
let last='',had=-1,soon=0;const list=async()=>{try{const t=await(await fetch(K+'/list')).text();if(t!=last){last=t;const j=JSON.parse(t);$('box').hidden=!j.length;$('down').replaceChildren(...j.map(f=>{const[l,,a]=row('a',f.name,'Save',f.size);a.href=K+'/get/'+f.i;a.addEventListener('click',()=>{soon=40});return l}))}const g=+await(await fetch(K+'/given')).text();if(had>=0&&g>had){soon=0;if(!$('pick').disabled){$('pick').disabled=true;await fallIn();$('pick').disabled=false}}had=g}catch{}soon=Math.max(0,soon-1);setTimeout(list,soon?400:2500)};list()</script></html>
""";
}
