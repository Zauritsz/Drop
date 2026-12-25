#if os(iOS)
import SwiftUI

/// The pond behind everything: a low-bit picture drawn pixel by pixel. The water is a row of springs, so it answers
/// to whatever touches it. The same picture as shared/src/pond.js and windows/Pond.cs.
@MainActor final class Pond {
    struct Hour { let sky: [UInt32], sea: [UInt32], hill: [UInt32], reed: UInt32 }
    static let hours: [String: Hour] = [
        "night": Hour(sky: [0x0b1430, 0x101f40, 0x17304f, 0x21485f, 0x356a76], sea: [0xa6e6d8, 0x3f9c9f, 0x277c88, 0x1b6074, 0x154a60, 0x10374d, 0x0b283b], hill: [0x1b3c50, 0x122b3f], reed: 0x081a28),
        "dusk": Hour(sky: [0x1c2048, 0x342f66, 0x63447c, 0xa75d7e, 0xea9478], sea: [0xffe2ba, 0x6cbcae, 0x3c989b, 0x277689, 0x1c5873, 0x16415c, 0x102d47], hill: [0x4a3a68, 0x2c2c55], reed: 0x151a38),
        "morning": Hour(sky: [0x244a74, 0x34628a, 0x6f9fb0, 0xb4cdba, 0xffe0a8], sea: [0xfff6d8, 0x93d5bd, 0x58b9ae, 0x2b8296, 0x26758c, 0x1c5874, 0x153f5a], hill: [0x5f8f9c, 0x3b6f84], reed: 0x1a4358),
        "day": Hour(sky: [0x174c7d, 0x215f92, 0x5a9fc3, 0x96cad2, 0xd8eed6], sea: [0xf4fff0, 0x86d6c4, 0x4cbab4, 0x237f98, 0x207792, 0x185a7a, 0x12415f], hill: [0x5ea08f, 0x38807e], reed: 0x17505a),
    ]
    static let warm: [UInt32] = [0xfff0c4, 0xffcf92, 0xffa676, 0xf77f66, 0xdc5a64], wood: [UInt32] = [0x8a5a44, 0x5d3a38], off: [UInt32] = [0x2f6f7c, 0x3f8790]
    static let foam: UInt32 = 0xfffff0, dark: UInt32 = 0x181c30
    static let dither: [Double] = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5].map { $0 / 16 - 0.47 }
    static let wave: [Double] = (0..<4096).map { sin(Double($0) * .pi / 2048) }
    private func sn(_ a: Double) -> Double { Pond.wave[Int((a * (2048 / Double.pi)).rounded(.down)) & 4095] }

    /// Half the drop's width at each height, in a 240 x 310 box.
    static let half: [Double] = {
        var o = [Double](repeating: 0, count: 311)
        for i in 0...600 {
            let t = Double(i) / 600, u = 1 - t, a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t
            let y: Double = a * 6 + b * 62 + c * 118 + d * 196
            o[Int(y.rounded())] = b * 22 + c * 102 + d * 102
        }
        for y in 196...298 { let d = Double(y - 196); o[y] = max(0, 10404 - d * d).squareRoot() }
        for y in 7..<196 where o[y] == 0 { o[y] = o[y - 1] }
        return o
    }()

    struct Lantern { var x: Double, y: Double, lit: Bool, glow: Double, bob: Double }
    private struct Dot { var x: Double, y: Double, a: Double, b: Double, z: Int }
    private enum Mode { case float, fall, melt, away, rise }

    let hour: String
    var level = 0.95, sloshing = false, dropHeight = 216.0, seaAt = 0.5
    var lanterns: [String: Lantern] = [:]
    /// Where the words on the drop belong, after each picture.
    private(set) var words = (x: 0.0, y: 0.0, sx: 1.0, sy: 1.0, opacity: 0.0)
    private(set) var block = 3.0
    var seaTop: Double { Double(sea) * block }

    private var W = 0, H = 0, sea = 0, h: [Double] = [], v: [Double] = [], px: [UInt32] = [], dots: [Dot] = []
    private var t = 20.0, y = 0.0, vy = 0.0, squash = 0.0, squashSpeed = 0.0, shown = 0.95, left = 0.0, last: Date?
    private var mode = Mode.float, half = false
    // Colour in the water, in blocks of two, and the whirls that carry it.
    private var dye: [Double] = [], old: [Double] = [], cw = 0, ch = 0, wetness = 0.0, ringY = 0.0, ringR = 0.0, ringS = 0.0
    private var want: (fallsIn: Bool, delay: Double, show: @MainActor () -> Void)?

    init(hour: String? = nil) {
        let n = Calendar.current.component(.hour, from: Date())
        self.hour = hour ?? (n < 6 || n >= 21 ? "night" : n < 10 ? "morning" : n < 17 ? "day" : "dusk")
    }

    // ---- what happens to the drop

    /// The drop melts into the water and colours it.
    func out() { if mode == .float { mode = .melt; vy = 0; ringY = 4; ringR = 12; ringS = 0.085; push(Double(W) / 2, 0.9, 16) } }
    /// The drop leaves. Then a new one falls in from the sky, or the water gathers into one again.
    func next(fallsIn: Bool, delay: Double, show: @escaping @MainActor () -> Void) { out(); want = (fallsIn, delay, show) }
    /// A finger on the water.
    func touch(_ p: CGPoint, press: Bool) { if W > 0, Double(p.y) / block > Double(sea) - 8 { push(Double(p.x) / block, press ? 3 : 0.35, 3) } }

    /// The picture for this moment.
    func picture(at now: Date, size: CGSize, still: Bool) -> CGImage? {
        fit(size); guard W > 0 else { return nil }
        if still { shown = level; for k in lanterns.keys { lanterns[k]!.glow = lanterns[k]!.lit ? 1 : 0 } }
        else {
            left += min(0.1, max(0, now.timeIntervalSince(last ?? now))); last = now
            while left >= 1 / 60.0 { step(1 / 60.0); left -= 1 / 60.0 }
        }
        paint(still: still)
        let info = CGBitmapInfo(rawValue: CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        guard let data = CGDataProvider(data: px.withUnsafeBytes { Data($0) } as CFData) else { return nil }
        return CGImage(width: W, height: H, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: W * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: info, provider: data, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
    }

    private func fit(_ s: CGSize) {
        guard s.width > 1, s.height > 1 else { return }
        let p = max(3, (Double(s.height) / 260).rounded()), w = max(40, Int((Double(s.width) / p).rounded(.up))), z = max(60, Int((Double(s.height) / p).rounded(.up))); if w == W && z == H { return }
        block = p; W = w; H = z; sea = Int((Double(H) * seaAt).rounded()); h = Array(repeating: 0, count: W); v = h; px = Array(repeating: 0, count: W * H); if mode == .float { y = Double(sea) + 6 }
        cw = (W + 1) / 2; ch = (H - sea + 1) / 2 + 2; dye = Array(repeating: 0, count: cw * ch); old = dye; ringS = 0
    }

    private func push(_ x: Double, _ f: Double, _ r: Double) {
        let a = max(0, Int(x - r * 3)), b = min(W, Int(x + r * 3) + 1); guard a < b else { return }
        for i in a..<b { let d = (Double(i) - x) / r; v[i] += f * exp(-d * d) }
    }
    private func surf(_ x: Double) -> Double {
        let i = min(W - 1, max(0, Int(x.rounded()))), q = Double(i)
        return Double(sea) + h[i] + 1.5 * sn(q * 0.045 + t * 0.7) + 0.9 * sn(q * 0.095 - t * 0.95)
    }

    private func step(_ d: Double) {
        t += d
        for _ in 0..<2 {
            for i in 0..<W { let sides = h[i > 0 ? i - 1 : 0] + h[i < W - 1 ? i + 1 : W - 1]; v[i] += (sides - 2 * h[i]) * 0.16 - h[i] * 0.004; v[i] *= 0.988 }
            for i in 0..<W { h[i] = min(13, max(-13, h[i] + v[i] * 0.5)) }
        }
        let mid = Double(W / 2), top = Double(sea), s = surf(mid), bh = 292 * dropHeight / block / 298; var lean = 0.0
        switch mode {
        case .fall:
            vy += 330 * d; y += vy * d; lean = min(0.14, vy * 0.0009)
            if y > s + 3 {
                push(mid, 2.2, 15); ringY = 3; ringR = 7; ringS = 0.1
                for i in 0..<20 {
                    let side: Double = i % 2 == 0 ? -1 : 1
                    dots.append(Dot(x: mid + side * Double.random(in: 8...20), y: top - 2, a: side * Double.random(in: 8...42), b: -Double.random(in: 30...88), z: Double.random(in: 0...1) < 0.35 ? 2 : 1))
                }
                vy *= 0.3; mode = .float; squashSpeed -= 5
            }
        case .melt:
            vy += (66 - vy) * 1.5 * d; y += vy * d; lean = -0.2; if Double.random(in: 0...1) < 0.12 { push(mid + Double.random(in: -15...15), 0.7, 5) }
            if y > s + bh * (1 + squash) + 2 { mode = .away; push(mid, -1.3, 9) }
        case .away:
            if var w = want {
                w.delay -= d; want = w
                if w.delay <= 0 {
                    want = nil; let show = w.show; Task { @MainActor in show() }   // not while the screen is being drawn
                    shown = level; if w.fallsIn { mode = .fall; y = -10; vy = 40 } else { mode = .rise; y = s + bh + 3; vy = 0; ringS = 0 }
                }
            }
        case .rise:
            vy += (-58 - vy) * 2.2 * d; y += vy * d; lean = 0.1; if y < s + 12 { mode = .float; push(mid, -1.2, 12) }
        case .float:
            let pull = min(26, max(-26, s + 6 - y)) * 15; vy += (pull - vy * 3) * d; y += vy * d
        }
        half.toggle(); if half { stir() }
        if Double.random(in: 0...1) < 0.02 { push(Double.random(in: 0...Double(W)), 0.35, 3) }
        squashSpeed += ((lean - squash) * 130 - squashSpeed * (mode == .melt ? 16 : 7)) * d; squash += squashSpeed * d
        let to = sloshing ? 0.14 + 0.05 * sn(t * 2.8) : level
        shown += (to - shown) * min(1, 6 * d)
        for k in lanterns.keys { let l = lanterns[k]!; lanterns[k]!.glow = l.glow + ((l.lit ? 1 : 0) - l.glow) * min(1, 4 * d) }
        var kept: [Dot] = []
        for var q in dots { q.b += 190 * d; q.x += q.a * d; q.y += q.b * d; if q.b > 0, q.y > surf(q.x) { push(q.x, 0.5 * Double(q.z), 1.5) } else { kept.append(q) } }
        dots = kept
    }

    /// How far from the middle the drop reaches where it meets the water.
    private func foot(_ s: Double) -> Double { let k = dropHeight / block / 298, v = 298 - (y - s) / k; return v > 6 && v < 298 ? Pond.half[Int(v.rounded())] * k : 0 }

    /// Colour in the water: carried by the current, by two whirls under the melting drop, and slowly thinning out.
    private func stir() {
        let melt = mode == .melt, flow = melt || mode == .away, up = mode == .rise, cx = Double(W) / 4, keep = up ? 0.955 : mode == .away ? 0.972 : 0.984, f = mode == .away ? 0 : foot(surf(Double(W / 2))) / 2
        if wetness < 0.01 && f <= 0 { return }
        if ringS > 0 { ringY += 0.1 + ringS * 1.5; ringR += 0.17; ringS *= 0.985; if ringS < 0.004 { ringS = 0 } }
        swap(&dye, &old); var sum = 0.0, p = 0
        for j in 0..<ch {
            let yy = Double(j), u0 = 0.3 * sn(yy * 0.27 + t * 1.1), near = 0.075 * exp(-yy / 7), dy = yy - ringY
            for i in 0..<cw {
                let x = Double(i), dx = x - cx; var u = u0 + 0.2 * sn(x * 0.21 - t * 0.8 + yy * 0.11), w = 0.2 * sn(x * 0.33 + t * 0.9) + 0.12 * sn(x * 0.71 - t * 1.3)
                if flow { u += min(1.1, max(-1.1, dx * near)) }
                if ringS > 0 {
                    for q in [-1.0, 1.0] { let a = dx - q * ringR, r = (a * a + dy * dy) / (ringR * ringR * 1.1); if r > 9 { continue }; let g = q * ringS * exp(-r); u += g * dy; w -= g * a }
                }
                if up { let l = (dx * dx + yy * yy).squareRoot() + 4; u -= dx / l * 0.9; w -= yy / l * 0.9 }
                let c = sample(old, x - u, yy - w) * keep; dye[p] = c; sum += c; p += 1
            }
        }
        wetness = sum; if f <= 0 { return }
        let full = melt ? 1 : up ? 0.75 : 0.5, a = max(0, Int((cx - f).rounded(.up))), b = min(cw - 1, Int(cx + f)); if a > b { return }
        for j in 0..<(melt ? 4 : 2) { for i in a...b { dye[j * cw + i] = max(dye[j * cw + i], full * (1 - Double(j) * 0.12)) } }
    }
    private func sample(_ a: [Double], _ px: Double, _ py: Double) -> Double {
        let x = min(Double(cw) - 1.01, max(0, px)), yy = min(Double(ch) - 1.01, max(0, py)), i = Int(x), j = Int(yy), z = j * cw + i, m = x - Double(i), n = yy - Double(j)
        let top = a[z] * (1 - m) + a[z + 1] * m, low = a[z + cw] * (1 - m) + a[z + cw + 1] * m
        return top * (1 - n) + low * n
    }

    // ---- the picture

    private func set(_ x: Double, _ yy: Double, _ c: UInt32) { let a = Int(x.rounded(.down)), b = Int(yy.rounded(.down)); if a >= 0, a < W, b >= 0, b < H { px[b * W + a] = c } }
    private func pick(_ from: [UInt32], _ q: Double, _ low: Int, _ high: Int) -> UInt32 { from[min(high, max(low, Int(q.rounded(.down))))] }
    private func mix(_ a: UInt32, _ b: UInt32, _ m: Double) -> UInt32 {
        var r: UInt32 = 0
        for s: UInt32 in [0, 8, 16] { let p = Double(a >> s & 255), q = Double(b >> s & 255); r |= UInt32(p * (1 - m) + q * m) << s }
        return r
    }

    private func paint(still: Bool) {
        let c0 = Pond.hours[hour]!, sky = c0.sky, water = c0.sea, hill = c0.hill, warm = Pond.warm, night = hour == "night", dusk = hour == "dusk", morning = hour == "morning"
        let top0 = Double(sea), deep = Double(H - sea), k = dropHeight / block / 298, cx = Double(W) / 2 + 1.3 * sn(t * 0.6), sy = 1 + squash, sx = 1 - squash * 0.8
        let bh = 292 * k * sy, top = y - bh, lean = 0.05 * sn(t * 0.6 + 1), vis = mode != .away, glow = vis ? max(0, 1 - abs(y - top0 - 9) / 90) : 0
        let ox = (Double(W) * 0.79).rounded(), oy = dusk ? top0 - 26 : morning ? top0 - 34 : (Double(H) * 0.17).rounded(), or: Double = dusk ? 13 : 9, orb: UInt32 = night ? 0xeef4dc : dusk ? 0xffd08c : 0xfff6cd
        let touch = min(1, max(0, (y - surf(Double(W / 2)) + 1) / 5)), wet = wetness > 0.5
        var sf = [Int](repeating: 0, count: W), h1 = [Double](repeating: 0, count: W), h2 = h1
        for x in 0..<W {
            let q = Double(x); sf[x] = Int(surf(q).rounded())
            h1[x] = top0 - 17 - 7 * sn(q * 0.035 + 1) - 3.5 * sn(q * 0.083 + 2); h2[x] = top0 - 7 - 5 * sn(q * 0.035 + 3.4) - 2.5 * sn(q * 0.083 + 6.8)
        }
        var p = 0
        for yi in 0..<H {
            let yy = Double(yi), c1 = sn(yy * 0.11) * 1.3, c2 = sn(yy * 0.33 + 1), r1 = sn(yy * 1.5 - t), r2 = 2 * sn(yy * 0.7 + t * 1.4), g1 = 3.5 * sn(yy * 0.55 + t * 1.7), g2 = sn(yy * 1.25 + t * 1.1)
            let vv = (yy - top) / bh * 292 + 6, row = vis && yy >= top && yy <= y
            var wide = 0.0; if row { wide = Pond.half[min(298, max(0, Int(vv.rounded())))] + 4 * min(1, vv / 160) * sn(vv * 0.035 - t * 2.2) }
            for xi in 0..<W {
                let x = Double(xi), b = Pond.dither[(yi & 3) * 4 + (xi & 3)], e = yi - sf[xi], ed = Double(e); var c: UInt32
                if e < 0 {
                    var q = yy / top0 * 4.5 + b * 0.9; let dx = x - ox, dy = yy - oy, r = dx * dx + dy * dy
                    if r > or * or, r < (or + 18) * (or + 18) { q += max(0, 1.1 - (r.squareRoot() - or) / 16) }
                    if yy < top0 * 0.8 { let n = sn(x * 0.052 + t * 0.05 + c1) + sn(x * 0.021 - t * 0.03 + yy * 0.19) + c2; if n > 1.55 { q += 0.8 * (n - 1.2) } }
                    c = pick(sky, q, 0, 4)
                    if night, yy < top0 * 0.8 { let n = (xi * 7919 + yi * 104729) % 2311; if n < 7, sn(t * 1.3 + Double(n) * 9) > -0.3 { c = n < 2 ? Pond.foam : water[0] } }
                    if r < or * or { c = orb; if night, (dx + 4) * (dx + 4) + (dy - 3) * (dy - 3) < (or - 1.6) * (or - 1.6) { c = sky[1] } }
                    if yy > h1[xi] { c = hill[0] }; if yy > h2[xi] { c = hill[1] }
                } else if e == 0 { c = Pond.foam } else if e == 1 { c = water[0] } else {
                    let s1 = sn(x * 0.07 + yy * 0.21 + t * 0.55), s2 = sn(x * 0.031 - yy * 0.13 - t * 0.4)
                    var q = 0.9 + ed / deep * 6.2 + 0.55 * s1 * s2
                    if e > 3 { let s3 = sn(yy * 1.9 + sn(x * 0.05 + t * 0.5) * 1.4), s4 = sn(x * 0.09 + yy * 0.7 + t * 0.45); if s3 * s4 > 0.86 { q -= 1.5 } }
                    c = pick(water, q + b * 0.75, 1, 6)
                    if e < 44, r1 > 0.25, abs(x - ox + r2) < or * 0.8 - ed * 0.1 { c = orb }
                    if glow > 0, e < 58, g2 > 0.1 || e < 4, b < 0.42 - ed * 0.012, abs(x - cx + g1) < (24 - ed * 0.3) * glow { c = e < 26 ? warm[2] : warm[3] }
                    if wet {
                        let g = sample(dye, x / 2, ed / 2), z = g + b * 0.42
                        if g > 0.05 { if z > 0.4 { c = pick(warm, 4.5 - g * 3 + b * 0.8, 1, 4) } else if z > 0.17 { c = mix(c, warm[3], 0.45) } }
                    }
                }
                if row, e < 2 {
                    let u = (x - cx - (y - yy) * lean) / (k * sx), a = abs(u); var edge = wide
                    if touch > 0 { edge += min(wide + 3 / k, touch * 8 / k * exp(min(0, ed) / 3.2)) }   // its foot runs out into the water
                    if a < edge {
                        let line = 300 - 296 * shown + 7 * sn(u * 0.03 + t * 2.1) + 3 * sn(u * 0.055 - t * 1.5); var w: UInt32
                        if shown < 0.995, vv < line { w = Pond.off[a > edge - 1.3 / k ? 1 : 0] } else if shown < 0.995, vv < line + 2 / k { w = warm[0] } else {
                            let lx = u - 38, ly = vv - 245, shine = max(0, 1 - (lx * lx + ly * ly).squareRoot() / 120) * 2.4
                            var q = 0.9 + vv / 310 * 2.6 - u / 240 * 1.3; q += b * 0.8 - shine; if a > edge - 1.2 / k { q += u < 0 ? 1.3 : -1 }; w = pick(warm, q, 0, 4)
                        }
                        if vv > 95, vv < 152, abs(u + 34 + (vv - 95) * 0.55) < 6.5 { w = Pond.foam }
                        c = w
                    }
                }
                px[p] = c; p += 1
            }
        }
        for key in lanterns.keys { draw(key, water, still) }
        let reeds: [(Double, Int)] = [(4, 34), (8, 46), (12, 29), (17, 20), (Double(W - 5), 40), (Double(W - 10), 27), (Double(W - 14), 36)]
        for (x0, z) in reeds {
            for i in -10..<z {
                let bend = i > 0 ? Double(i * i) : 0, x = x0 + sn(t * 0.55 + x0) * bend * 0.0028, yy = top0 + 4 - Double(i); set(x, yy, c0.reed)
                if i > z - 9, i < z - 2, z > 28 { set(x + 1, yy, c0.reed); set(x - 1, yy, c0.reed) }
            }
        }
        if night || dusk {
            for n in 0..<9 {
                let i = Double(n), x = Double(W) * (0.5 + 0.47 * sn(t * 0.11 + i * 2.4)), on = sn(t * 1.1 + i * 2.1); if on < 0.1 { continue }
                let rise = 22 * (0.5 + 0.5 * sn(t * 0.17 + i * 1.7)), yy = top0 - 14 - rise - 4 * sn(t * 0.9 + i); set(x, yy, warm[0])
                if on > 0.7 { set(x + 1, yy, warm[1]); set(x - 1, yy, warm[1]); set(x, yy + 1, warm[1]); set(x, yy - 1, warm[1]) }
            }
        }
        for q in dots { for a in 0..<q.z { for b in 0..<q.z { set(q.x + Double(a), q.y + Double(b), q.z > 1 ? water[0] : Pond.foam) } } }
        let sunk = y - surf(Double(W / 2)), under = mode == .melt ? (sunk - 10) / 14 : (sunk - 22) / 20
        words = (cx * block, (y - bh * 0.4) * block, sx, sy, vis ? min(1, max(0, 1 - under)) : 0)
    }

    /// A computer on the water: a little lantern on a raft. It glows when it can be sent to.
    private func draw(_ key: String, _ water: [UInt32], _ still: Bool) {
        let w = 29, z = 19, l = lanterns[key]!, cx = l.x / block, bob = still ? 0 : (surf(cx) - Double(sea)) * 0.8, x0 = (cx - 14.5 + sn(t * 0.5 + cx)).rounded(), y0 = (l.y / block + bob).rounded() - 19
        lanterns[key]!.bob = bob * block
        for i in 0..<z {
            for j in 0..<w {
                let ex = i == 0 || i == z - 1, ey = j == 0 || j == w - 1; if ex && ey { continue }
                let x = x0 + Double(j), yy = y0 + Double(i); if ex || ey { set(x, yy, Pond.dark); continue }
                let q = Pond.dither[(i & 3) * 4 + (j & 3)], mx = (Double(j) - 14) * 0.8, my = Double(i) - 10.45, m = (mx * mx + my * my).squareRoot() / 9
                if l.glow > 0.5 + q * 0.9 { set(x, yy, pick(Pond.warm, m * 1.8 + q + 0.35 - 0.15 * sn(t * 2 + cx), 0, 3)) } else { set(x, yy, Pond.off[i + j > 5 && i + j < 9 ? 1 : 0]) }
            }
        }
        for j in -3..<(w + 3) {
            let x = x0 + Double(j), yy = y0 + Double(z); set(x, yy, Pond.wood[0]); if j > -3, j < w + 2 { set(x, yy + 1, Pond.wood[1]) }
            if (j + Int(t * 2)) % 5 != 0 { set(x, yy + 2, water[1]) }
        }
        if l.glow > 0.1 { for i in [1, 3, 5] { for j in 0..<w where Pond.dither[(i & 3) * 4 + (j & 3)] < 0.45 * l.glow - Double(i) * 0.07 { set(x0 + Double(j) + 1.5 * sn(Double(i) * 0.8 + t * 1.5), y0 + Double(z + 3 + i), Pond.warm[2]) } } }
    }
}
#endif
