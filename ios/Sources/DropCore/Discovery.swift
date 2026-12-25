import Foundation

/// Finds computers that have Drop open.
///
/// Computers shout to the whole network at once. An iPhone app may only do that with a special permission from Apple,
/// so the phone says hello to each address on its own Wi-Fi instead, and computers answer it directly.
public final class Discovery: @unchecked Sendable {
    public static let port: UInt16 = 8910
    public let id = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
    private let name: String, tcpPort: UInt16, every: Double, bindTo: String, targets: () -> [String], changed: @Sendable ([Peer]) -> Void
    private let lock = NSLock(); private var peers: [String: (Peer, Date)] = [:], fd: Int32 = -1; private let stopper = Stopper()

    public init(name: String, tcpPort: UInt16, every: Double = 2, bindTo: String = "0.0.0.0", targets: @escaping () -> [String] = Discovery.neighbours, changed: @escaping @Sendable ([Peer]) -> Void) {
        self.name = name; self.tcpPort = tcpPort; self.every = every; self.bindTo = bindTo; self.targets = targets; self.changed = changed
    }

    public func start() throws {
        fd = socket(AF_INET, SOCK_DGRAM, 0); turnOn(fd, SO_REUSEADDR); turnOn(fd, SO_NOSIGPIPE); var a = ipv4(bindTo, Discovery.port)
        guard fd >= 0, withSockaddr(&a, { bind(fd, $0, $1) }) == 0 else { close(fd); throw DropError.said("Another app is using Drop's network port.") }
        Thread.detachNewThread { [self] in run() }
    }
    public func stop() { stopper.stop() }

    private func run() {
        var next = Date.distantPast, round = 0
        while !stopper.isStopped {
            if Date() >= next {
                let known = lock.withLock { peers.values.map { $0.0.address } }
                hello(to: Set(known + (round % 3 == 0 ? targets() : [])), bye: false)   // everyone every third time, known computers always
                round += 1; next = Date().addingTimeInterval(every)
                if lock.withLock({ let n = peers.count; peers = peers.filter { -$0.value.1.timeIntervalSinceNow < every * 4 }; return n != peers.count }) { tell() }
            }
            var p = pollfd(fd: fd, events: Int16(POLLIN), revents: 0); if poll(&p, 1, 200) > 0 { hear() }
        }
        hello(to: Set(lock.withLock { peers.values.map { $0.0.address } }), bye: true); close(fd)
    }

    private func hello(to all: Set<String>, bye: Bool) {
        guard let d = try? JSONEncoder().encode(Beacon(id: id, name: name, port: Int(tcpPort), bye: bye)) else { return }
        for (i, ip) in all.enumerated() {
            var a = ipv4(ip, Discovery.port); _ = d.withUnsafeBytes { b in withSockaddr(&a) { sendto(fd, b.baseAddress, b.count, MSG_DONTWAIT, $0, $1) } }
            if i % 32 == 31 { usleep(5000) }
        }
    }

    private func hear() {
        var buf = [UInt8](repeating: 0, count: 1025), a = sockaddr_in(), len = socklen_t(MemoryLayout<sockaddr_in>.size)
        let n = withSockaddr(&a) { s, _ in recvfrom(fd, &buf, buf.count, MSG_DONTWAIT, s, &len) }; let ip = text(a.sin_addr)
        guard n > 0, n <= 1024, isLan(ip), let b = try? JSONDecoder().decode(Beacon.self, from: Data(buf[..<n])), b.app == "drop", b.v == 2, b.id.count == 32, b.id != id, let port = UInt16(exactly: b.port), port > 0 else { return }
        let p = Peer(id: b.id, name: cleanLabel(b.name), address: ip, port: port, old: (b.safe ?? 0) < 3)
        let news: Bool = lock.withLock {
            if b.bye == true { return peers.removeValue(forKey: b.id) != nil }
            if peers.count >= 50 && peers[b.id] == nil { return false }
            let isNew = peers[b.id]?.0 != p; peers[b.id] = (p, Date()); return isNew
        }
        if news { tell() }
    }
    private func tell() { changed(lock.withLock { peers.values.map { $0.0 } }.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }) }

    /// Every address in the phone's own block of 256, on Wi-Fi or its own hotspot. Never on mobile data.
    public static func neighbours() -> [String] {
        var list: UnsafeMutablePointer<ifaddrs>?; guard getifaddrs(&list) == 0 else { return [] }; defer { freeifaddrs(list) }
        var out: [String] = []
        var next = list
        while let i = next?.pointee {
            next = i.ifa_next
            guard let sa = i.ifa_addr, sa.pointee.sa_family == UInt8(AF_INET), i.ifa_flags & UInt32(IFF_UP) != 0 else { continue }
            let nic = String(cString: i.ifa_name); guard nic.hasPrefix("en") || nic.hasPrefix("bridge") else { continue }
            let ip = text(sa.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee.sin_addr }); guard isLan(ip) else { continue }
            let base = ip.split(separator: ".").dropLast().joined(separator: "."); out += (1...254).map { "\(base).\($0)" }.filter { $0 != ip }
        }
        return out
    }
}
