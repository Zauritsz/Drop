#if os(iOS)
import DropCore
import PhotosUI
import SwiftUI

@MainActor
final class Model: ObservableObject {
    enum Ball: Equatable { case idle, ready(Int), waiting, moving, done }
    struct Note: Equatable { var text: String; var hint = "" }

    @Published var peers: [Peer] = []
    @Published var files: [URL] = []
    @Published var ball = Ball.idle
    @Published var progress = 0.0
    @Published var receiving = false
    @Published var flight: Flight?
    @Published var note: Note?
    @Published var question: Question?
    @Published var compare: Compare?
    @Published var inbox: [URL] = []
    @Published var choosing = false
    @Published var cancel: Stopper?
    @AppStorage("name") var name = UIDevice.current.name
    private var target: Peer?, receiver: Receiver?, discovery: Discovery?, run = 0

    let folder = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0]
    let me = Identity(file: FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("devices.json"))
    let outbox = FileManager.default.temporaryDirectory.appendingPathComponent("outbox")
    var busy: Bool { ball == .waiting || ball == .moving }

    // MARK: on and off. iOS stops an app's network soon after it leaves the screen.

    func wake() {
        guard receiver == nil else { return }
        run += 1; let mine = run
        let r = Receiver(inbox: Inbox(folder: folder), me: me) { e in Task { @MainActor [weak self] in self?.heard(e) } }
        var bind = "0.0.0.0", targets = Discovery.neighbours
        #if DEBUG
        if ProcessInfo.processInfo.environment["DROP_TEST"] != nil { bind = "127.0.0.2"; targets = { ["127.0.0.1"] } }   // simulator, see .github/workflows/iphone.yml
        #endif
        do {
            try r.start(address: bind); receiver = r
            let d = Discovery(name: name, tcpPort: r.port, bindTo: bind, targets: targets) { p in Task { @MainActor [weak self] in if self?.run == mine { self?.peers = p } } }
            try d.start(); discovery = d
        } catch { r.stop(); receiver = nil; note = Note(text: "Drop can't use the network", hint: error.localizedDescription) }
        refresh()
    }

    func sleep() {
        var task = UIBackgroundTaskIdentifier.invalid
        let end = { UIApplication.shared.endBackgroundTask(task); task = .invalid }
        task = UIApplication.shared.beginBackgroundTask { [weak self] in self?.off(); end() }
        Task { while busy { try? await Task.sleep(for: .milliseconds(300)) }; if UIApplication.shared.applicationState != .active { off() }; try? await Task.sleep(for: .milliseconds(400)); if task != .invalid { end() } }
    }
    private func off() { question?.answer(false); question = nil; cancel?.stop(); discovery?.stop(); receiver?.stop(); discovery = nil; receiver = nil; peers = [] }

    func rename(_ new: String) {
        let clean = new.trimmingCharacters(in: .whitespacesAndNewlines); name = clean.isEmpty ? UIDevice.current.model : String(clean.prefix(40))
        if !busy { off(); wake() }
    }

    // MARK: sending

    func pressBall() { switch ball { case .idle, .ready: target = nil; choosing = true; case .done: if files.isEmpty { clear() } else { ball = .ready(files.count); note = nil }; case .waiting, .moving: break } }
    func press(_ p: Peer) { guard !busy else { return }; if files.isEmpty { target = p; choosing = true } else { send(to: p) } }

    func add(_ new: [URL]) {
        guard !new.isEmpty else { return }
        files += new; ball = .ready(files.count)
        if let t = target, let p = peers.first(where: { $0.id == t.id }) { target = nil; send(to: p) } else { note = nil }
    }
    func clear() { files = []; try? FileManager.default.removeItem(at: outbox); ball = .idle; note = nil; progress = 0; target = nil }

    func take(photos: [PhotosPickerItem]) async {
        guard !photos.isEmpty else { return }
        note = Note(text: "Getting your photos ready"); var out: [URL] = [], missed = 0
        for p in photos { if let f = try? await p.loadTransferable(type: Picked.self) { out.append(f.url) } else { missed += 1 } }
        note = nil; add(out)
        if missed > 0 && ball != .waiting { note = Note(text: "\(missed) of \(photos.count) couldn't be opened", hint: "They may still be in iCloud. Check your connection.") }
    }
    func take(files picked: [URL]) {
        var out: [URL] = []
        for u in picked {
            let open = u.startAccessingSecurityScopedResource(); defer { if open { u.stopAccessingSecurityScopedResource() } }
            if let copy = try? Picked.keep(u) { out.append(copy) }
        }
        add(out); if out.count < picked.count && ball != .waiting { note = Note(text: "\(picked.count - out.count) couldn't be opened") }
    }

    private func send(to p: Peer) {
        let s = Stopper(), all = files, called = name, id = me; cancel = s; ball = .waiting; progress = 0; note = Note(text: "Waiting for \(p.name)", hint: "They have to accept first.")
        UIApplication.shared.isIdleTimerDisabled = true
        Thread.detachNewThread {
            var last = Date.distantPast
            let result = Result { try sendFiles(all, to: p, from: called, as: id, stopper: s, compare: { c in Task { @MainActor [weak self] in if self?.cancel === s { self?.compare = c } } }) { g in if -last.timeIntervalSinceNow > 0.08 || g.done == g.total { last = Date(); Task { @MainActor [weak self] in self?.moved(g, "Sending to \(p.name)") } } } }
            Task { @MainActor [weak self] in
                guard let self else { return }
                UIApplication.shared.isIdleTimerDisabled = false; self.cancel = nil; self.compare = nil
                switch result {
                case .success: self.files = []; self.finish("Sent \(count(all.count)) to \(p.name)", arriving: false); try? FileManager.default.removeItem(at: self.outbox)
                case .failure(let e): self.ball = .ready(all.count); self.progress = 0; self.note = Note(text: e.localizedDescription, hint: "Your files are still ready. Tap a computer to try again.")
                }
            }
        }
    }

    func same(_ y: Bool) { compare?.answer(y); compare = nil }

    // MARK: receiving

    private func heard(_ e: ReceiveEvent) {
        switch e {
        case .asks(let q):
            if busy { q.answer(false); return }
            question = q
            #if DEBUG
            if ProcessInfo.processInfo.environment["DROP_TEST"] == "accept" { accept() }
            #endif
        case .withdrawn: question = nil
        case .progress(let p): if -lastDraw.timeIntervalSinceNow > 0.08 || p.done == p.total { lastDraw = Date(); receiving = true; moved(p, "Receiving") }
        case .received(let urls, let from): UIApplication.shared.isIdleTimerDisabled = false; refresh(); finish("\(count(urls.count)) from \(from)", hint: "Find it under Received files.", arriving: true); receiving = false
        case .failed(let why): UIApplication.shared.isIdleTimerDisabled = false; ball = files.isEmpty ? .idle : .ready(files.count); progress = 0; receiving = false; note = Note(text: "It didn't arrive", hint: why)
        }
    }
    private var lastDraw = Date.distantPast
    func accept() { guard let q = question else { return }; question = nil; ball = .waiting; note = Note(text: "Receiving from \(q.offer.from)"); UIApplication.shared.isIdleTimerDisabled = true; q.answer(true) }
    func decline() { question?.answer(false); question = nil }

    private func moved(_ p: DropCore.Progress, _ what: String) {
        guard busy else { return }
        ball = .moving; progress = p.total == 0 ? 1 : Double(p.done) / Double(p.total); note = Note(text: what, hint: "\(size(p.done)) of \(size(p.total))")
    }
    private func finish(_ text: String, hint: String = "The copy was checked and is complete.", arriving: Bool) {
        ball = .done; progress = 1; flight = Flight(arriving: arriving, id: (flight?.id ?? 0) + 1); note = Note(text: text, hint: hint); UINotificationFeedbackGenerator().notificationOccurred(.success)
    }

    /// The drop has landed or left: show what is ready again, and keep the message.
    func settle() { if ball == .done { ball = files.isEmpty ? .idle : .ready(files.count); progress = 0 } }

    func refresh() {
        let k: Set<URLResourceKey> = [.contentModificationDateKey, .isRegularFileKey]; func date(_ u: URL) -> Date { (try? u.resourceValues(forKeys: k).contentModificationDate) ?? .distantPast }
        inbox = ((try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: Array(k), options: .skipsHiddenFiles)) ?? []).filter { (try? $0.resourceValues(forKeys: k).isRegularFile) == true }.sorted { date($0) > date($1) }
    }
    func delete(_ u: URL) { try? FileManager.default.removeItem(at: u); refresh() }
}

func count(_ n: Int) -> String { n == 1 ? "1 file" : "\(n) files" }
func size(_ n: Int64) -> String { n.formatted(.byteCount(style: .file)) }

/// A chosen photo, video or file, copied so it stays readable until it is sent.
struct Picked: Transferable {
    let url: URL
    static var transferRepresentation: some TransferRepresentation { FileRepresentation(importedContentType: .item) { Picked(url: try keep($0.file)) } }
    static func keep(_ u: URL) throws -> URL {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("outbox/" + UUID().uuidString); try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let to = dir.appendingPathComponent(u.lastPathComponent); try FileManager.default.copyItem(at: u, to: to); return to
    }
}
#endif
