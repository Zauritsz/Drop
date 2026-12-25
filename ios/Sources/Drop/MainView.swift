#if os(iOS)
import DropCore
import PhotosUI
import SwiftUI

extension Color {
    init(_ hex: UInt32) { self.init(red: Double(hex >> 16 & 255) / 255, green: Double(hex >> 8 & 255) / 255, blue: Double(hex & 255) / 255) }
    static let ink = Color(0xF4F3FF), soft = Color(0xB4B8D6), raised = Color(0x232948), panel = Color(0x181D38), brand = Color(0x5B50EE), light = Color(0xC9C5FF)
}

struct MainView: View {
    @EnvironmentObject var m: Model
    @State private var photos: [PhotosPickerItem] = []
    @State private var pickPhotos = false
    @State private var pickFiles = false
    @State private var showInbox = false
    @State private var naming = false
    @State private var newName = ""

    var body: some View {
        VStack(spacing: 0) {
            Pond().frame(maxWidth: .infinity, maxHeight: .infinity)
            words.frame(minHeight: 118, alignment: .top).padding(.horizontal, 24)
            Button { m.refresh(); showInbox = true } label: {
                Label(m.inbox.isEmpty ? "Received files" : "Received files (\(m.inbox.count))", systemImage: "folder").frame(maxWidth: .infinity, minHeight: 50)
            }.background(Color.raised, in: .rect(cornerRadius: 14)).foregroundStyle(Color.ink).padding(.horizontal, 24).padding(.bottom, 12)
        }
        .background { RadialGradient(colors: [Color(0x1B1F4B), Color(0x0B0F22)], center: .init(x: 0.5, y: 0.4), startRadius: 20, endRadius: 520).ignoresSafeArea() }
        .foregroundStyle(Color.ink)
        .confirmationDialog("What do you want to send?", isPresented: $m.choosing, titleVisibility: .visible) { Button("Photos and videos") { pickPhotos = true }; Button("Files") { pickFiles = true } }
        .photosPicker(isPresented: $pickPhotos, selection: $photos, maxSelectionCount: 200, preferredItemEncoding: .current)
        .onChange(of: photos) { _, p in photos = []; Task { await m.take(photos: p) } }
        .fileImporter(isPresented: $pickFiles, allowedContentTypes: [.item], allowsMultipleSelection: true) { if case .success(let u) = $0 { m.take(files: u) } }
        .sheet(item: $m.question, onDismiss: {}) { q in AskView(offer: q.offer).presentationDetents([.medium]).interactiveDismissDisabled().presentationBackground(Color.panel) }
        .sheet(isPresented: $showInbox) { InboxView() }
        .alert("This phone's name", isPresented: $naming) { TextField("Name", text: $newName); Button("Save") { m.rename(newName) }; Button("Cancel", role: .cancel) {} } message: { Text("Computers see this name.") }
    }

    @ViewBuilder private var words: some View {
        VStack(spacing: 5) {
            if let n = m.note {
                Text(n.text).font(.headline).multilineTextAlignment(.center); if !n.hint.isEmpty { Text(n.hint).font(.subheadline).foregroundStyle(Color.soft).multilineTextAlignment(.center).monospacedDigit() }
            } else if !m.files.isEmpty {
                Text(m.files.count == 1 ? m.files[0].lastPathComponent : "\(count(m.files.count)) ready").font(.headline).lineLimit(1).truncationMode(.middle)
                Text(m.peers.isEmpty ? "No computer found yet." : "Tap a computer on the ring.").font(.subheadline).foregroundStyle(Color.soft)
            } else {
                Text(m.peers.isEmpty ? "Looking for computers" : "Choose files, then a computer").font(.headline)
                if m.peers.isEmpty { Text("Open Drop on a computer on the same Wi-Fi.").font(.subheadline).foregroundStyle(Color.soft) }
            }
            if let c = m.cancel { quiet("Cancel") { c.stop() } }
            else if m.ball == .done || !m.files.isEmpty { quiet("Clear") { m.clear() } }
            else if !m.busy { quiet("Computers see “\(m.name)”") { newName = m.name; naming = true } }
        }.accessibilityElement(children: .contain)
    }
    private func quiet(_ t: String, _ f: @escaping () -> Void) -> some View { Button(t, action: f).font(.subheadline.weight(.semibold)).foregroundStyle(Color.light).frame(minHeight: 44) }
}

/// The drop with computers floating on the ring around it.
struct Pond: View {
    @EnvironmentObject var m: Model
    var body: some View {
        GeometryReader { g in
            let ring = min(g.size.width * 0.37, g.size.height * 0.36), ball = ring * 1.06, mid = CGPoint(x: g.size.width / 2, y: g.size.height / 2)
            ZStack {
                ForEach(0..<3) { i in Circle().stroke(Color(0x6A6FD8).opacity([0.55, 0.28, 0.12][i]), lineWidth: 1.5).frame(width: ring * 2 * [1, 1.34, 1.72][i]).position(mid) }
                Stars().allowsHitTesting(false)
                Button { m.pressBall() } label: { Ball(ball: m.ball, progress: m.progress, width: ball) }.buttonStyle(Press()).position(mid).disabled(m.busy)
                ForEach(Array(m.peers.prefix(8).enumerated()), id: \.element.id) { i, p in
                    let turn = angle(i, m.peers.prefix(8).count)
                    Button { m.press(p) } label: { Orb(name: p.name) }.buttonStyle(Press()).disabled(m.busy).opacity(m.busy ? 0.5 : 1)
                        .accessibilityLabel("Send to \(p.name)").position(x: mid.x + cos(turn) * ring, y: mid.y + sin(turn) * ring + 11).transition(.scale.combined(with: .opacity))
                }
            }.animation(.spring(duration: 0.45), value: m.peers)
        }
    }
    private func angle(_ i: Int, _ n: Int) -> Double { (-50 + Double(i) * 360 / Double(max(n, 1))) * .pi / 180 }
}

struct Ball: View {
    let ball: Model.Ball, progress: Double, width: CGFloat
    var body: some View {
        ZStack {
            Circle().fill(RadialGradient(stops: [.init(color: Color(0xA9A2FF), location: 0), .init(color: Color(0x6A5FF3), location: 0.32), .init(color: Color(0x463AD0), location: 0.72), .init(color: Color(0x2C2392), location: 1)], center: .init(x: 0.36, y: 0.27), startRadius: 0, endRadius: width * 0.78))
                .overlay { Circle().fill(RadialGradient(colors: [Color(0xB9B3FF).opacity(0.5), .clear], center: .init(x: 0.62, y: 1.02), startRadius: 0, endRadius: width * 0.5)) }
                .shadow(color: Color.brand.opacity(0.6), radius: 34)
            Ellipse().fill(LinearGradient(colors: [.white.opacity(0.65), .white.opacity(0)], startPoint: .top, endPoint: .bottom)).frame(width: width * 0.4, height: width * 0.2).rotationEffect(.degrees(-24)).offset(x: -width * 0.13, y: -width * 0.33)
            VStack(spacing: 2) {
                switch ball {
                case .idle: big("Drop"); small("Choose files")
                case .ready(let n): big("\(n)"); small(n == 1 ? "file ready" : "files ready")
                case .waiting: ProgressView().controlSize(.large).tint(.white)
                case .moving: big("\(Int(progress * 100))%")
                case .done: Image(systemName: "checkmark").font(.system(size: width * 0.24, weight: .bold))
                }
            }.foregroundStyle(.white).offset(y: width * 0.04)
            Circle().trim(from: 0, to: ball == .moving || ball == .done ? progress : 0).stroke(.white, style: .init(lineWidth: 5, lineCap: .round)).rotationEffect(.degrees(-90)).padding(-12).animation(.linear(duration: 0.12), value: progress)
        }.frame(width: width, height: width).contentShape(.circle)
    }
    private func big(_ s: String) -> some View { Text(s).font(.system(size: width * 0.23, weight: .bold)).monospacedDigit() }
    private func small(_ s: String) -> some View { Text(s).font(.system(size: max(15, width * 0.095))) }
}

struct Orb: View {
    let name: String
    var body: some View {
        VStack(spacing: 5) {
            Image(systemName: "laptopcomputer").font(.system(size: 24)).foregroundStyle(Color.light).frame(width: 64, height: 64).background(Color.raised, in: .circle).overlay { Circle().stroke(Color(0x4A5290), lineWidth: 1.5) }
            Text(name).font(.footnote.weight(.semibold)).lineLimit(1).foregroundStyle(Color.ink)
        }.frame(width: 104)
    }
}

struct Press: ButtonStyle {
    @Environment(\.accessibilityReduceMotion) private var still
    func makeBody(configuration c: Configuration) -> some View { c.label.scaleEffect(c.isPressed && !still ? 0.95 : 1).brightness(c.isPressed ? 0.06 : 0).animation(.spring(duration: 0.25), value: c.isPressed) }
}

struct Stars: View {
    var body: some View {
        Canvas { c, s in
            var r: UInt64 = 7; func next() -> Double { r = r &* 6364136223846793005 &+ 1442695040888963407; return Double(r >> 33) / Double(1 << 31) }
            for _ in 0..<26 { let d = 1 + next() * 1.4; c.fill(Path(ellipseIn: CGRect(x: next() * s.width, y: next() * s.height, width: d, height: d)), with: .color(.white.opacity(0.2 + next() * 0.4))) }
        }.accessibilityHidden(true)
    }
}

struct AskView: View {
    @EnvironmentObject var m: Model
    let offer: Offer
    var body: some View {
        VStack(spacing: 14) {
            Text("\(offer.from) wants to send you \(offer.files.count == 1 ? "a file" : "\(offer.files.count) files")").font(.title2.bold()).multilineTextAlignment(.center).padding(.top, 30)
            VStack(spacing: 4) {
                ForEach(Array(offer.files.prefix(3).enumerated()), id: \.offset) { _, f in Text(f.name).lineLimit(1).truncationMode(.middle) }
                Text((offer.files.count > 3 ? "and \(offer.files.count - 3) more, " : "") + size(offer.total)).foregroundStyle(Color.soft)
            }
            Spacer(minLength: 0)
            Button { m.accept() } label: { Text("Accept").font(.headline).frame(maxWidth: .infinity, minHeight: 52) }.background(Color.brand, in: .rect(cornerRadius: 14))
            Button { m.decline() } label: { Text("Decline").font(.headline).frame(maxWidth: .infinity, minHeight: 52) }.background(Color.raised, in: .rect(cornerRadius: 14))
        }.foregroundStyle(Color.ink).padding(.horizontal, 24).padding(.bottom, 16)
    }
}

struct InboxView: View {
    @EnvironmentObject var m: Model
    @Environment(\.dismiss) private var dismiss
    var body: some View {
        NavigationStack {
            List {
                ForEach(m.inbox, id: \.self) { u in
                    ShareLink(item: u) { HStack { Text(u.lastPathComponent).lineLimit(1).truncationMode(.middle).foregroundStyle(Color.ink); Spacer(); Text(size(Int64((try? u.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0))).foregroundStyle(Color.soft).font(.subheadline); Image(systemName: "square.and.arrow.up") } }
                        .listRowBackground(Color.raised)
                }.onDelete { $0.map { m.inbox[$0] }.forEach(m.delete) }
            }
            .scrollContentBackground(.hidden).background(Color.panel)
            .overlay { if m.inbox.isEmpty { ContentUnavailableView("Nothing received yet", systemImage: "folder", description: Text("Files a computer sends you show up here and in the Files app, under Drop.")) } }
            .navigationTitle("Received files").navigationBarTitleDisplayMode(.inline).toolbar { Button("Done") { dismiss() } }
        }
    }
}
#endif
