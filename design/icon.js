// Draws Drop's app icon with the pond's own colours and drop shape: node design/icon.js [output folder]
const fs = require('fs'), path = require('path'), zlib = require('zlib');
const root = path.join(__dirname, '..'), pond = fs.readFileSync(path.join(root, 'shared/src/pond.js'), 'utf8');
const { B, TIMES, WARM, FOAM, HW } = new Function(pond + ';return{B,TIMES,WARM,FOAM,HW}')();
const [SKY, SEA, HILL] = TIMES.dusk, mix = (a, b, m) => a.map((v, i) => v * (1 - m) + b[i] * m), clamp = (v, a, b) => Math.max(a, Math.min(b, v));

// One picture of n by n blocks. Small ones leave out what would only be noise. `tile` cuts the corners, for Windows.
function draw(n, tile) {
  const small = n <= 24, u = n / 64, out = new Uint8Array(n * n * 4), sea = Math.round(n * .735), cx = (n - 1) / 2, bottom = sea + n * (small ? .02 : .022), tall = bottom - n * (small ? .03 : .085), k = tall / 292;
  const surf = x => sea + (small ? 0 : Math.round(.9 * Math.sin(x / u * .16 + .5)));
  const half = y => { const v = 298 - (bottom - y) / k; return v < 6 || v > 298 ? 0 : HW[Math.round(v)] * k; };
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
    const b = small ? 0 : B[(y & 3) * 4 + (x & 3)], X = x / u, Y = y / u, e = y - surf(x), a = Math.abs(x - cx), s = x - cx; let c;
    if (e < 0) {
      c = SKY[clamp(Math.floor(y / sea * 4.6 + b * .9), 0, 4)];
      if (Y > 37 - 3 * Math.sin(X * .1 + 1) - 1.5 * Math.sin(X * .23 + 2)) c = HILL[0];
      if (Y > 41 - 2 * Math.sin(X * .1 + 3.6)) c = HILL[1];
    } else {
      const E = e / u;
      c = e === 0 ? FOAM : SEA[clamp(Math.floor(1 + E / 20 * 4.6 + b * .8), 1, 5)];
      // The drop's colour runs out into the water and thins away.
      const g = 1.12 - E / 17 - Math.max(0, a / u - (13 - E * .35 + 1.6 * Math.sin(E * .75 + (s > 0 ? 2 : 0)))) / 3.2 + b * .55;
      if (e > 0 && g > .62) c = WARM[clamp(Math.floor(2 + E / 7 + b * .6), 2, 3)]; else if (e > 0 && g > .3) c = mix(c, WARM[3], .5);
    }
    const w = half(y), foot = e < (small ? 1 : 2) ? Math.min(5 * u, 5 * u * Math.exp(Math.min(0, e / u) / 1.3)) : 0;
    if (w > 0 && e < (small ? 1 : 2) && a < w + foot) {
      // Light gathers low on the right; the left edge and the underside stay warm.
      const lx = (s / k - 34) / 102, ly = (y - (bottom - 84 * k)) / k / 102, q = .55 + Math.hypot(lx, ly * .8) * 1.35 - Math.max(0, -ly - .7) * 1.1 + (a > w - 1.6 * u && s < 0 ? .9 : 0);
      c = WARM[clamp(Math.floor(q + b * .55), 0, 3)];
      const v = 298 - (bottom - y) / k, h = s / k;
      if (!small && v > 118 && v < 176 && Math.abs(h + 38 + (v - 118) * .42) < 6.5) c = FOAM;
    }
    // Rounded corners, cut along the blocks.
    const r = n * .2, dx = Math.max(0, r - x - .5, x + .5 - n + r), dy = Math.max(0, r - y - .5, y + .5 - n + r), p = (y * n + x) * 4;
    if (tile && dx * dx + dy * dy > r * r) continue;
    out[p] = c[0]; out[p + 1] = c[1]; out[p + 2] = c[2]; out[p + 3] = 255;
  }
  return out;
}

function png(px, n, size, alpha) {
  const f = size / n, ch = alpha ? 4 : 3, raw = Buffer.alloc((size * ch + 1) * size);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) for (let i = 0; i < ch; i++) raw[y * (size * ch + 1) + 1 + x * ch + i] = px[((y / f | 0) * n + (x / f | 0)) * 4 + i];
  const chunk = (t, d) => { const o = Buffer.alloc(12 + d.length); o.writeUInt32BE(d.length); o.write(t, 4, 'latin1'); d.copy(o, 8); o.writeUInt32BE(zlib.crc32(o.subarray(4, 8 + d.length)), 8 + d.length); return o; };
  const head = Buffer.alloc(13); head.writeUInt32BE(size); head.writeUInt32BE(size, 4); head[8] = 8; head[9] = alpha ? 6 : 2;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head), chunk('IDAT', zlib.deflateSync(raw, { level: 9 })), chunk('IEND', Buffer.alloc(0))]);
}

function ico(sizes) {
  const list = sizes.map(s => { const n = s === 256 ? 64 : s; return png(draw(n, true), n, s, true); }), head = Buffer.alloc(6 + 16 * sizes.length); let at = head.length;
  head.writeUInt16LE(1, 2); head.writeUInt16LE(sizes.length, 4);
  sizes.forEach((s, i) => { const o = 6 + 16 * i; head[o] = head[o + 1] = s & 255; head.writeUInt16LE(1, o + 4); head.writeUInt16LE(32, o + 6); head.writeUInt32LE(list[i].length, o + 8); head.writeUInt32LE(at, o + 12); at += list[i].length; });
  return Buffer.concat([head, ...list]);
}

const to = process.argv[2], put = (f, b) => { const p = to ? path.join(to, path.basename(f)) : path.join(root, f); fs.writeFileSync(p, b); };
put('ios/Resources/AppIcon.png', png(draw(64), 64, 1024));
put('windows/assets/drop.png', png(draw(64, true), 64, 256, true));
put('windows/assets/drop.ico', ico([16, 20, 24, 32, 48, 64, 256]));
if (to) for (const s of [16, 20, 24, 32, 48]) put(`s${s}.png`, png(draw(s, true), s, s, true));
