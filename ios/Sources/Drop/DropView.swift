#if os(iOS)
import DropCore
import SwiftUI

extension Color {
    init(_ hex: UInt32) { self.init(red: Double(hex >> 16 & 255) / 255, green: Double(hex >> 8 & 255) / 255, blue: Double(hex & 255) / 255) }
    static let ink = Color(0xFBFFF0), soft = Color(0xD5ECE2), panel = Color(0x173450), raised = Color(0x1E4766)
    static let warm = Color(0xFFA676), onWarm = Color(0x3A140C), light = Color(0xFFCF92)
}

/// A file has just left or arrived: the drop leaves through the water, or falls in from the sky.
struct Flight: Equatable { let arriving: Bool, id: Int }

/// The pond with the drop and the computers on it. Words and buttons ride on what the pond has just drawn.
struct PondView: View {
    @EnvironmentObject var m: Model
    @Environment(\.accessibilityReduceMotion) private var still
    @State private var pond = Pond(hour: ProcessInfo.processInfo.environment["DROP_TIME"])
    @State private var landed = 0

    var body: some View {
        GeometryReader { g in
            TimelineView(.animation(minimumInterval: 1 / 30, paused: still)) { t in
                let image = draw(t.date, g.size)
                ZStack(alignment: .topLeading) {
                    if let image { Image(decorative: image, scale: 1).resizable().interpolation(.none).frame(width: g.size.width, height: g.size.height).gesture(DragGesture(minimumDistance: 0).onChanged { pond.touch($0.location, press: $0.translation == .zero) }) }
                    if !m.busy { ForEach(Array(m.peers.prefix(Self.most))) { lantern($0) } }
                    drop
                }
            }
        }
        .onChange(of: m.receiving) { _, on in if still { return }; if on { pond.out() } else if m.ball != .done { pond.next(fallsIn: false, delay: 0.3) {} } }
        .task(id: m.flight) {
            guard let f = m.flight else { return }
            if still { landed = f.id; try? await Task.sleep(for: .seconds(1.8)); if !Task.isCancelled { m.settle() }; return }
            if f.arriving {
                pond.next(fallsIn: true, delay: 0.5) { landed = f.id }   // late, so it has left the other screen first
                try? await Task.sleep(for: .seconds(5.2)); if !Task.isCancelled { landed = f.id; m.settle() }
            } else {
                try? await Task.sleep(for: .milliseconds(450)); if !Task.isCancelled { pond.next(fallsIn: false, delay: 0.7) { m.settle() } }
            }
        }
    }

    private static let most = 8

    /// Tells the pond what is going on, and gets the picture.
    private func draw(_ now: Date, _ size: CGSize) -> CGImage? {
        let peers = m.busy ? [] : Array(m.peers.prefix(Self.most)), across = min(3, max(1, peers.count)), rows = (peers.count + across - 1) / across
        pond.dropHeight = min(216, Double(size.height) * 0.28); pond.sloshing = m.ball == .waiting
        pond.level = m.ball == .done ? 1 : m.ball == .moving && (still || !m.receiving) ? m.progress : 0.95
        let step = min(150, (Double(size.width) - 16) / Double(across)), first = Double(size.height) * pond.seaAt + (rows > 1 ? 92 : 180), old = pond.lanterns; pond.lanterns = [:]
        for (i, p) in peers.enumerated() {
            let row = i / across, n = min(across, peers.count - row * across), x = Double(size.width) / 2 + (Double(i % across) - Double(n - 1) / 2) * step
            pond.lanterns[p.id] = Pond.Lantern(x: x, y: first + Double(row) * 112, lit: !m.files.isEmpty, glow: old[p.id]?.glow ?? 0, bob: 0)
        }
        return pond.picture(at: now, size: size, still: still)
    }

    private func lantern(_ p: Peer) -> some View {
        let l = pond.lanterns[p.id] ?? Pond.Lantern(x: 0, y: 0, lit: false, glow: 0, bob: 0)
        return Button { m.press(p) } label: {
            Text(p.name).font(.subheadline.weight(.semibold)).lineLimit(1).truncationMode(.middle).shadow(color: .black.opacity(0.7), radius: 2, y: 1).frame(width: 116, height: 116, alignment: .bottom).contentShape(.rect)
        }.buttonStyle(Bare()).accessibilityLabel(m.files.isEmpty ? "\(p.name), choose files first" : "Send to \(p.name)").position(x: l.x, y: l.y + l.bob - 20)
    }

    private var drop: some View {
        let (title, sub) = said, w = pond.words, low = m.ball == .moving && m.progress < 0.4
        return Button { m.pressBall() } label: {
            VStack(spacing: 0) {
                Text(title).font(.system(size: 38, weight: .bold, design: .rounded)).monospacedDigit().minimumScaleFactor(0.5)
                Text(sub).font(.system(size: 15, weight: .semibold))
            }.lineLimit(1).foregroundStyle(low ? Color.ink : .onWarm).scaleEffect(x: w.sx, y: w.sy).opacity(w.opacity)
                .frame(width: 146, height: 200, alignment: .center).contentShape(.rect(cornerRadius: 73))
        }.buttonStyle(Bare()).disabled(m.busy).position(x: w.x, y: w.y)
    }

    private var said: (String, String) {
        switch m.ball {
        case .idle: ("Drop", "Choose files")
        case .ready(let n): (count(n), "Add more")
        case .waiting: ("", "")
        case .moving: m.receiving && !still ? ("", "") : ("\(Int(m.progress * 100))%", "")
        case .done: m.flight?.arriving == true ? (landed == m.flight?.id ? ("\u{2713}", "Got it") : ("", "")) : ("\u{2713}", "Sent")
        }
    }
}

/// No look of its own, also not while it is switched off: the pond draws it.
struct Bare: ButtonStyle { func makeBody(configuration c: Configuration) -> some View { c.label } }
#endif
