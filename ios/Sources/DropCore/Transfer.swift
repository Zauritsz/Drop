import CryptoKit
import Foundation

/// The person's answer to "accept these files?".
public final class Question: Identifiable, @unchecked Sendable {
    public let offer: Offer
    private let done = DispatchSemaphore(value: 0), lock = NSLock(); private var yes: Bool?
    init(_ o: Offer) { offer = o }
    public func answer(_ y: Bool) { if lock.withLock({ if yes == nil { yes = y; return true }; return false }) { done.signal() } }
    func wait(_ seconds: Double) -> Bool? { done.wait(timeout: .now() + seconds) == .success ? lock.withLock { yes } : nil }
}

public enum ReceiveEvent: Sendable { case asks(Question), withdrawn, progress(Progress), received([URL], from: String), failed(String) }

/// Listens for files. See ARCHITECTURE.md for the steps.
public final class Receiver: @unchecked Sendable {
    public static let defaultPort: UInt16 = 8911
    public private(set) var port: UInt16 = 0
    private let inbox: Inbox, answerTime: Double, event: @Sendable (ReceiveEvent) -> Void
    private var fd: Int32 = -1; private let busy = NSLock(); public let stopper = Stopper()

    public init(inbox: Inbox, answerTime: Double = 60, event: @escaping @Sendable (ReceiveEvent) -> Void) { self.inbox = inbox; self.answerTime = answerTime; self.event = event }

    public func start(address: String = "0.0.0.0", port wanted: UInt16 = Receiver.defaultPort) throws {
        for p in [wanted, 0] {   // port in use: take any free one
            fd = socket(AF_INET, SOCK_STREAM, 0); turnOn(fd, SO_REUSEADDR); var a = ipv4(address, p)
            if withSockaddr(&a, { bind(fd, $0, $1) }) == 0, listen(fd, 8) == 0 { break }
            close(fd); fd = -1
        }
        guard fd >= 0 else { throw DropError.network }
        var a = sockaddr_in(), len = socklen_t(MemoryLayout<sockaddr_in>.size); _ = withSockaddr(&a) { s, _ in getsockname(fd, s, &len) }; port = UInt16(bigEndian: a.sin_port)
        let listener = self.fd
        Thread.detachNewThread { [weak self] in
            defer { close(listener) }
            while true {
                var p = pollfd(fd: listener, events: Int16(POLLIN), revents: 0); _ = poll(&p, 1, 250)
                guard let self, !self.stopper.isStopped else { return }
                if p.revents == 0 { continue }
                var a = sockaddr_in(), len = socklen_t(MemoryLayout<sockaddr_in>.size); let c = withSockaddr(&a) { s, _ in accept(listener, s, &len) }
                if c < 0 { if p.revents & Int16(POLLNVAL | POLLERR) != 0 { return }; continue }
                let conn = Connection(c); if isLan(text(a.sin_addr)) { Thread.detachNewThread { self.receive(conn) } }
            }
        }
    }
    public func stop() { stopper.stop() }

    private func receive(_ c: Connection) {
        var agreed = false
        do {
            stopper.onStop { [weak c] in c?.shut() }
            c.limit(10); let offer = try JSONDecoder().decode(Offer.self, from: c.readLine(max: Offer.maxHeader)).checked(); c.limit(30)
            guard busy.try() else { return try c.say("busy") }
            defer { busy.unlock() }
            guard inbox.hasRoom(for: offer.total) else { return try c.say("full") }
            let q = Question(offer), end = Date().addingTimeInterval(answerTime); var yes: Bool?; event(.asks(q))
            while yes == nil && Date() < end { yes = q.wait(0.2); if yes == nil && (c.hungUp || stopper.isStopped) { event(.withdrawn); return } }
            guard yes == true else { event(.withdrawn); return try c.say("no") }
            agreed = true; try c.say("yes")
            var done: Int64 = 0, saved: [URL] = []
            for f in offer.files { saved.append(try inbox.save(from: c, name: f.name, size: f.size, stopper: stopper) { done += $0; event(.progress(.init(done: done, total: offer.total))) }) }
            try? c.say("ok"); event(.received(saved, from: offer.from))
        } catch { if agreed { event(.failed((error as? DropError)?.errorDescription ?? "Drop couldn't save the file.")) } }
    }
}

/// Sends files to another computer. Blocks, so call it from its own thread. The error text can be shown as it is.
public func sendFiles(_ files: [URL], to peer: Peer, from me: String, stopper: Stopper = .init(), progress: (Progress) -> Void = { _ in }) throws {
    guard (1...Offer.maxFiles).contains(files.count) else { throw DropError.said("Choose 1 to \(Offer.maxFiles) files.") }
    do {
        // Apple can hand out "é" as two characters. Windows would show that name oddly and not find it when searching.
        let items = try files.map { u in FileItem(name: u.lastPathComponent.precomposedStringWithCanonicalMapping, size: (try FileManager.default.attributesOfItem(atPath: u.path)[.size] as? Int64) ?? 0) }
        let offer = Offer(from: me, files: items), c = try Connection.open(peer.address, peer.port, seconds: 6, stopper: stopper)
        try c.write(JSONEncoder().encode(offer) + [10]); c.limit(90)
        switch String(decoding: try c.readLine(max: 64), as: UTF8.self) {
        case "yes": break
        case "no": throw DropError.said("\(peer.name) said no.")
        case "busy": throw DropError.said("\(peer.name) is busy with another transfer.")
        case "full": throw DropError.said("\(peer.name) doesn't have enough space.")
        default: throw DropError.said("\(peer.name) gave an answer Drop doesn't know.")
        }
        c.limit(30); var done: Int64 = 0
        for (url, item) in zip(files, items) {
            let f = try FileHandle(forReadingFrom: url); defer { try? f.close() }; var sha = SHA256(), left = item.size
            while left > 0 {
                try autoreleasepool {
                    guard let d = try f.read(upToCount: Int(min(left, 1 << 17))), !d.isEmpty else { throw DropError.said("\(item.name) changed while it was being sent.") }
                    sha.update(data: d); try c.write(d); left -= Int64(d.count); done += Int64(d.count); progress(.init(done: done, total: offer.total))
                }
            }
            try c.write(Data(sha.finalize()))
        }
        c.limit(60); guard try c.readLine(max: 64) == Data("ok".utf8) else { throw DropError.network }
    } catch {
        if stopper.isStopped { throw DropError.cancelled }
        switch error as? DropError {
        case .said?: throw error
        case .timedOut?: throw DropError.said("\(peer.name) didn't answer.")
        case nil: throw DropError.said("Drop can't read one of the files.")
        default: throw DropError.said("Lost the connection with \(peer.name).")
        }
    }
}
