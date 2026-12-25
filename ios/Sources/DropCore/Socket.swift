import Foundation

/// Stops a transfer from another thread.
public final class Stopper: @unchecked Sendable {
    private let lock = NSLock(); private var stopped = false, actions: [() -> Void] = []
    public init() {}
    public var isStopped: Bool { lock.withLock { stopped } }
    public func stop() { let a = lock.withLock { stopped = true; defer { actions = [] }; return actions }; a.forEach { $0() } }
    func onStop(_ f: @escaping () -> Void) { if lock.withLock({ if !stopped { actions.append(f) }; return stopped }) { f() } }
}

func ipv4(_ text: String, _ port: UInt16) -> sockaddr_in {
    var a = sockaddr_in(); a.sin_len = UInt8(MemoryLayout<sockaddr_in>.size); a.sin_family = sa_family_t(AF_INET); a.sin_port = port.bigEndian; inet_pton(AF_INET, text, &a.sin_addr); return a
}
func text(_ a: in_addr) -> String { var a = a, b = [CChar](repeating: 0, count: 16); inet_ntop(AF_INET, &a, &b, 16); return String(cString: b) }
func withSockaddr<T>(_ a: inout sockaddr_in, _ f: (UnsafeMutablePointer<sockaddr>, socklen_t) -> T) -> T {
    withUnsafeMutablePointer(to: &a) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { f($0, socklen_t(MemoryLayout<sockaddr_in>.size)) } }
}
func turnOn(_ fd: Int32, _ option: Int32, level: Int32 = SOL_SOCKET) { var one: Int32 = 1; setsockopt(fd, level, option, &one, 4) }

/// Home and office networks only. Anything else is refused.
public func isLan(_ ip: String) -> Bool {
    let b = ip.split(separator: ".").compactMap { UInt8($0) }; guard b.count == 4 else { return false }
    return b[0] == 10 || b[0] == 127 || (b[0] == 172 && (16...31).contains(b[1])) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
}

/// A blocking TCP connection, encrypted from the moment there is a `seal`. Every transfer runs on its own thread.
final class Connection: @unchecked Sendable {
    let fd: Int32; var seal: Seal?; private var ready = Data()
    init(_ fd: Int32) { self.fd = fd; turnOn(fd, SO_NOSIGPIPE); turnOn(fd, TCP_NODELAY, level: IPPROTO_TCP); limit(30) }
    deinit { close(fd) }

    static func open(_ ip: String, _ port: UInt16, seconds: Int32, stopper: Stopper) throws -> Connection {
        let c = Connection(socket(AF_INET, SOCK_STREAM, 0)); guard c.fd >= 0 else { throw DropError.network }
        stopper.onStop { [weak c] in c?.shut() }
        let flags = fcntl(c.fd, F_GETFL); _ = fcntl(c.fd, F_SETFL, flags | O_NONBLOCK); var a = ipv4(ip, port)
        if withSockaddr(&a, { connect(c.fd, $0, $1) }) != 0 {
            guard errno == EINPROGRESS else { throw DropError.network }
            var p = pollfd(fd: c.fd, events: Int16(POLLOUT), revents: 0), left = seconds * 10
            while poll(&p, 1, 100) == 0 { left -= 1; if stopper.isStopped { throw DropError.cancelled }; if left <= 0 { throw DropError.timedOut } }
            var err: Int32 = 0, len = socklen_t(4); getsockopt(c.fd, SOL_SOCKET, SO_ERROR, &err, &len); if err != 0 { throw DropError.network }
        }
        _ = fcntl(c.fd, F_SETFL, flags); return c
    }

    func shut() { shutdown(fd, SHUT_RDWR) }
    func limit(_ seconds: Int) { var t = timeval(tv_sec: seconds, tv_usec: 0); for o in [SO_RCVTIMEO, SO_SNDTIMEO] { setsockopt(fd, SOL_SOCKET, o, &t, socklen_t(MemoryLayout<timeval>.size)) } }
    /// The other side says nothing while it waits, so an end of stream means it left.
    var hungUp: Bool { var b: UInt8 = 0; return recv(fd, &b, 1, MSG_PEEK | MSG_DONTWAIT) == 0 }

    /// There is something to read, or the other side left.
    var hasNews: Bool { var p = pollfd(fd: fd, events: Int16(POLLIN), revents: 0); return !ready.isEmpty || poll(&p, 1, 0) > 0 }

    func read(upTo n: Int) throws -> Data {
        guard let seal else { return try take(upTo: n) }
        if ready.isEmpty {
            let head = try take(exactly: 4), size = head.reduce(0) { $0 << 8 | Int($1) }; guard (1...Seal.maxRecord).contains(size) else { throw DropError.unsafe }
            ready = try seal.open(head, take(exactly: size + Seal.tag))
        }
        let d = Data(ready.prefix(n)); ready = ready.dropFirst(d.count); if ready.isEmpty { ready = Data() }; return d
    }
    func write(_ d: Data) throws {
        guard let seal else { return try put(d) }
        var left = d[...]; while !left.isEmpty { try put(seal.close(Data(left.prefix(Seal.maxRecord)))); left = left.dropFirst(Seal.maxRecord) }
    }

    // The same without encryption.
    private func take(exactly n: Int) throws -> Data { var d = Data(); while d.count < n { d += try take(upTo: n - d.count) }; return d }
    private func take(upTo n: Int) throws -> Data {
        var d = Data(count: n)
        let got = d.withUnsafeMutableBytes { b in while true { let r = recv(fd, b.baseAddress, n, 0); if r >= 0 || errno != EINTR { return r } } }
        if got == 0 { throw DropError.hungUp }; if got < 0 { throw errno == EAGAIN ? DropError.timedOut : DropError.network }
        return d.prefix(got)
    }
    func read(exactly n: Int) throws -> Data { var d = Data(); while d.count < n { d += try read(upTo: n - d.count) }; return d }
    func readLine(max: Int) throws -> Data {
        var d = Data()
        while true { let b = try read(upTo: 1); if b.first == 10 { return d }; d += b; if d.count >= max { throw DropError.tooLong } }
    }
    private func put(_ d: Data) throws {
        try d.withUnsafeBytes { b in
            var sent = 0
            while sent < b.count { let r = send(fd, b.baseAddress! + sent, b.count - sent, 0); if r > 0 { sent += r } else if errno != EINTR { throw errno == EAGAIN ? DropError.timedOut : DropError.network } }
        }
    }
    func say(_ s: String) throws { try write(Data((s + "\n").utf8)) }
}
