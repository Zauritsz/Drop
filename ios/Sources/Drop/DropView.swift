import SwiftUI

extension Color {
    init(_ hex: UInt32) { self.init(red: Double(hex >> 16 & 255) / 255, green: Double(hex >> 8 & 255) / 255, blue: Double(hex & 255) / 255) }
    static let ink = Color(0xF2F7E9), soft = Color(0xA9C9BF), ground = Color(0x0D2B2A), panel = Color(0x143837), raised = Color(0x1B4A47), empty = Color(0x1D504D)
    static let warm = Color(0xFF8A5C), onWarm = Color(0x32110A), light = Color(0xFFC3A0)
}

/// The outline of the drop, drawn in a 240 x 310 box.
struct DropShape: Shape {
    func path(in r: CGRect) -> Path {
        let k = min(r.width / 240, r.height / 310), dx = r.midX - 120 * k, dy = r.midY - 155 * k
        func at(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: dx + x * k, y: dy + y * k) }
        var p = Path()
        p.move(to: at(120, 6)); p.addCurve(to: at(222, 196), control1: at(142, 62), control2: at(222, 118))
        p.addArc(center: at(120, 196), radius: 102 * k, startAngle: .degrees(0), endAngle: .degrees(180), clockwise: false)
        p.addCurve(to: at(120, 6), control1: at(18, 118), control2: at(98, 62)); p.closeSubpath()
        return p
    }
}

/// The empty part above the liquid, with a wavy lower edge.
struct Air: Shape {
    var level: Double, phase: Double
    var animatableData: Double { get { level } set { level = newValue } }
    func path(in r: CGRect) -> Path {
        let k = r.height / 310, y = level >= 1 ? -14 * k : (300 - 296 * level) * k
        var p = Path(); p.move(to: CGPoint(x: r.minX, y: -20 * k)); p.addLine(to: CGPoint(x: r.maxX, y: -20 * k))
        for i in stride(from: 24, through: 0, by: -1) {
            let t = Double(i) / 24; p.addLine(to: CGPoint(x: r.minX + r.width * t, y: y + sin((t + phase) * 2 * .pi) * 7 * k))
        }
        p.closeSubpath(); return p
    }
}

/// The drop. It is full to `level`; without a level it is waiting, and a little liquid sloshes at the bottom.
struct DropView: View {
    let title: String, sub: String, level: Double?
    @Environment(\.accessibilityReduceMotion) private var still
    var body: some View {
        GeometryReader { g in
            let k = min(g.size.width / 240, g.size.height / 310)
            ZStack {
                LinearGradient(stops: [.init(color: Color(0xFFD9A0), location: 0), .init(color: .warm, location: 0.45), .init(color: Color(0xD83F6B), location: 1)], startPoint: .init(x: 0.2, y: 0), endPoint: .init(x: 0.7, y: 1))
                RadialGradient(colors: [Color(0xFFF0C2).opacity(0.95), Color(0xFFB37A).opacity(0)], center: .init(x: 0.66, y: 0.84), startRadius: 0, endRadius: 115 * k)
                TimelineView(.animation(paused: still)) { t in
                    let s = still ? 0 : t.date.timeIntervalSinceReferenceDate
                    Air(level: level ?? 0.15 + 0.05 * sin(s * 2.8), phase: (s / 7).truncatingRemainder(dividingBy: 1)).fill(Color.empty)
                }
                Path { p in p.move(to: CGPoint(x: 56 * k, y: 150 * k)); p.addCurve(to: CGPoint(x: 92 * k, y: 94 * k), control1: CGPoint(x: 62 * k, y: 126 * k), control2: CGPoint(x: 77 * k, y: 108 * k)) }
                    .stroke(.white.opacity(0.85), style: .init(lineWidth: 11 * k, lineCap: .round))
                VStack(spacing: 0) {
                    Text(title).font(.system(size: 50 * k, weight: .bold, design: .rounded)).minimumScaleFactor(0.5)
                    Text(sub).font(.system(size: max(14, 17 * k), weight: .semibold))
                }.lineLimit(1).foregroundStyle(Color.onWarm).frame(width: 180 * k).offset(y: 40 * k)
            }
            .frame(width: 240 * k, height: 310 * k).clipShape(DropShape()).contentShape(DropShape()).position(x: g.size.width / 2, y: g.size.height / 2)
        }.aspectRatio(240 / 310, contentMode: .fit)
    }
}

/// A file has just left or arrived: the drop falls out at the bottom, or in from the top.
struct Flight: Equatable { let arriving: Bool, id: Int }

/// Moves the drop for each new flight. `landed` runs when it is over.
struct Falling<Content: View>: View {
    let flight: Flight?, height: CGFloat, landed: () -> Void
    @ViewBuilder let content: Content
    @Environment(\.accessibilityReduceMotion) private var still
    @State private var wide: CGFloat = 1
    @State private var tall: CGFloat = 1
    @State private var fall: CGFloat = 0
    @State private var hold = UnitPoint.bottom
    @State private var splash = 0

    var body: some View {
        content.scaleEffect(x: wide, y: tall, anchor: hold).offset(y: fall)
            .overlay(alignment: .bottom) { if splash > 0 { Splash().id(splash) } }
            .task(id: flight) {
                guard let f = flight else { return }
                if still { try? await Task.sleep(for: .seconds(1.8)) } else if f.arriving { await fallIn() } else { await fallOut() }
                wide = 1; tall = 1; fall = 0
                if !Task.isCancelled { landed() }
            }
    }
    private func go(_ a: Animation, _ ms: Int, _ f: () -> Void) async { withAnimation(a, f); try? await Task.sleep(for: .milliseconds(ms)) }

    private func fallOut() async {
        try? await Task.sleep(for: .milliseconds(450)); hold = .top
        await go(.easeInOut(duration: 0.26), 260) { wide = 0.9; tall = 1.12 }
        await go(.timingCurve(0.5, 0, 0.9, 0.6, duration: 0.52), 1020) { fall = height }
        wide = 0; tall = 0; fall = 0; if !Task.isCancelled { landed() }
        await go(.spring(duration: 0.5, bounce: 0.35), 600) { wide = 1; tall = 1 }
    }
    // It starts late, so the drop has left the other screen first.
    private func fallIn() async {
        hold = .bottom
        await go(.easeIn(duration: 0.2), 1050) { wide = 0; tall = 0 }
        fall = -height; wide = 0.88; tall = 1.14; try? await Task.sleep(for: .milliseconds(20))
        await go(.timingCurve(0.5, 0, 0.9, 0.6, duration: 0.46), 460) { fall = 0 }
        if !Task.isCancelled { splash += 1 }
        await go(.easeOut(duration: 0.09), 90) { wide = 1.2; tall = 0.74 }
        await go(.spring(duration: 0.4, bounce: 0.6), 1500) { wide = 1; tall = 1 }
    }
}

/// Little drops jump away from where the big one landed.
struct Splash: View {
    @State private var t = 0.0
    private let dots = (0..<14).map { i in (side: i % 2 == 0 ? 1.0 : -1.0, far: Double.random(in: 50...160), high: Double.random(in: 30...115), size: Double.random(in: 5...14)) }
    var body: some View {
        ZStack {
            ForEach(dots.indices, id: \.self) { i in
                let d = dots[i]
                Circle().fill(i % 3 == 0 ? Color.light : .warm).frame(width: d.size, height: d.size).modifier(Hop(t: t, side: d.side, far: d.far, high: d.high))
            }
        }.frame(width: 1, height: 1).allowsHitTesting(false).accessibilityHidden(true).onAppear { withAnimation(.linear(duration: 0.65)) { t = 1 } }
    }
}
struct Hop: ViewModifier, Animatable {
    var t: Double, side: Double, far: Double, high: Double
    var animatableData: Double { get { t } set { t = newValue } }
    func body(content: Content) -> some View { content.offset(x: side * (22 + far * t), y: -high * 4 * t * (1 - t)).opacity(t < 0.5 ? 1 : 2 - 2 * t) }
}
