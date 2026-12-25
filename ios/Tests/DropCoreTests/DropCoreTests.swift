import CryptoKit
import XCTest
@testable import DropCore

final class DropCoreTests: XCTestCase {
    var root: URL!
    override func setUp() { root = FileManager.default.temporaryDirectory.appendingPathComponent("drop-" + UUID().uuidString); try? FileManager.default.createDirectory(at: root, withIntermediateDirectories: true) }
    override func tearDown() { try? FileManager.default.removeItem(at: root) }

    final class Log: @unchecked Sendable { let lock = NSLock(); var got: [URL] = [], failed: [String] = [], withdrawn = 0, peers: [Peer] = []; func with<T>(_ f: (Log) -> T) -> T { lock.withLock { f(self) } } }
    func dir(_ n: String) -> URL { let u = root.appendingPathComponent(n); try? FileManager.default.createDirectory(at: u, withIntermediateDirectories: true); return u }
    func make(_ n: String, _ size: Int) -> URL { let u = dir("out").appendingPathComponent(n); try! Data((0..<size).map { _ in UInt8.random(in: 0...255) }).write(to: u); return u }
    func box(_ to: URL, yes: Bool? = true, time: Double = 60, on address: String = "127.0.0.1", log: Log = Log()) throws -> (Receiver, Peer) {
        let r = Receiver(inbox: Inbox(folder: to), answerTime: time) { e in
            switch e { case .asks(let q): if let yes { q.answer(yes) }; case .received(let u, _): log.with { $0.got += u }; case .failed(let s): log.with { $0.failed.append(s) }; case .withdrawn: log.with { $0.withdrawn += 1 }; case .progress: break }
        }
        try r.start(address: address, port: 0); return (r, Peer(id: "x", name: "Test PC", address: address, port: r.port))
    }
    func until(_ s: Double = 6, _ f: () -> Bool) -> Bool { let end = Date().addingTimeInterval(s); while Date() < end { if f() { return true }; usleep(50000) }; return f() }
    func message(_ f: () throws -> Void) -> String { do { try f(); return "it worked" } catch { return error.localizedDescription } }
    func count(_ u: URL) -> Int { (try? FileManager.default.contentsOfDirectory(atPath: u.path).count) ?? 0 }
    func raw(_ p: Peer, _ head: String, _ body: Data) throws { let c = try Connection.open("127.0.0.1", p.port, seconds: 3, stopper: Stopper()); try? c.write(Data((head + "\n").utf8)); usleep(200_000); try? c.write(body); usleep(200_000) }

    func testFilesArriveUnchanged() throws {
        let to = dir("in"), log = Log(), (r, p) = try box(to, log: log); defer { r.stop() }
        let files = [make("photo.jpg", 5000), make("empty.txt", 0), make("größe 日本.bin", 3_000_000)]; var last: Int64 = 0
        try sendFiles(files, to: p, from: "me") { last = $0.done }
        for f in files { XCTAssertEqual(try Data(contentsOf: f), try Data(contentsOf: to.appendingPathComponent(f.lastPathComponent))) }
        XCTAssertEqual(last, 3_005_000); XCTAssertTrue(until { log.with { $0.got.count == 3 } }); XCTAssertEqual(count(to), 3)
    }
    func testNoAndNoAnswer() throws {
        let to = dir("in"), (a, p) = try box(to, yes: false), (b, q) = try box(to, yes: nil, time: 1); defer { a.stop(); b.stop() }; let f = make("x", 10)
        XCTAssertEqual(message { try sendFiles([f], to: p, from: "me") }, "Test PC said no."); XCTAssertEqual(message { try sendFiles([f], to: q, from: "me") }, "Test PC said no."); XCTAssertEqual(count(to), 0)
    }
    func testCancelWithdrawsTheQuestion() throws {
        let log = Log(), (r, p) = try box(dir("in"), yes: nil, log: log); defer { r.stop() }; let s = Stopper(), f = make("x", 10)
        DispatchQueue.global().asyncAfter(deadline: .now() + 0.6) { s.stop() }
        XCTAssertEqual(message { try sendFiles([f], to: p, from: "me", stopper: s) }, "Cancelled."); XCTAssertTrue(until { log.with { $0.withdrawn == 1 } })
    }
    func testBusy() throws {
        let (r, p) = try box(dir("in"), yes: nil); defer { r.stop() }; let f = make("x", 10), s = Stopper()
        DispatchQueue.global().async { try? sendFiles([f], to: p, from: "me", stopper: s) }; usleep(400_000)
        XCTAssertTrue(message { try sendFiles([f], to: p, from: "me") }.contains("busy")); s.stop()
    }
    func testNamesStayInTheFolder() throws {
        let up = dir("up"), to = up.appendingPathComponent("in"), (r, p) = try box(to); defer { r.stop() }
        let body = Data("evil".utf8), full = body + Data(SHA256.hash(data: body))
        for n in ["../../out.txt", "..\\\\..\\\\out.txt", "/etc/out.txt"] { try raw(p, "{\"V\":2,\"From\":\"x\",\"Files\":[{\"Name\":\"\(n)\",\"Size\":4}]}", full) }
        XCTAssertTrue(until { count(to) == 3 }, "\(count(to))"); XCTAssertEqual(count(up), 1)
        for (i, o) in [("a:b?.txt", "a_b_.txt"), ("..", "file"), ("", "file"), ("x. . ", "x"), (".hidden", "hidden"), ("photo\u{202E}gpj.exe", "photo_gpj.exe")] { XCTAssertEqual(Inbox.safeName(i), o) }
        let long = Inbox.safeName(String(repeating: "日", count: 400) + ".jpg"); XCTAssertTrue(long.utf8.count <= 200 && long.hasSuffix(".jpg"))
    }
    func testNothingIsOverwritten() throws {
        let to = dir("in"), (r, p) = try box(to); defer { r.stop() }; try Data("mine".utf8).write(to: to.appendingPathComponent("x.txt")); try sendFiles([make("x.txt", 9)], to: p, from: "me")
        XCTAssertEqual(try String(contentsOf: to.appendingPathComponent("x.txt"), encoding: .utf8), "mine"); XCTAssertEqual(count(to), 2)
    }
    func testDamagedAndNonsense() throws {
        let to = dir("in"), log = Log(), (r, p) = try box(to, log: log); defer { r.stop() }; let h = "{\"V\":2,\"From\":\"x\",\"Files\":[{\"Name\":\"x\",\"Size\":4}]}"
        try raw(p, h, Data(count: 36)); try raw(p, h, Data(count: 2)); XCTAssertTrue(until { log.with { $0.failed.count == 2 } })
        for bad in ["hello", "{}", "null", "{\"V\":2,\"From\":\"x\",\"Files\":[{\"Name\":\"x\",\"Size\":-5}]}", String(repeating: "x", count: 300_000)] { try raw(p, bad, Data(count: 8)) }
        XCTAssertEqual(count(to), 0); try sendFiles([make("x", 10)], to: p, from: "me"); XCTAssertEqual(count(to), 1)
    }
    func testOnlyHomeNetworks() { for (ip, ok) in [("192.168.1.5", true), ("10.0.0.2", true), ("172.20.1.1", true), ("172.32.0.1", false), ("8.8.8.8", false), ("100.90.1.1", false), ("x", false)] { XCTAssertEqual(isLan(ip), ok, ip) } }

    /// The real Windows code on the other side (tests/Program.cs "peer"). Needs `ifconfig lo0 alias 127.0.0.2`.
    func testAgainstTheComputerVersion() throws {
        guard let dll = ProcessInfo.processInfo.environment["DROP_PEER"] else { throw XCTSkip("set DROP_PEER to Drop.Tests.dll") }
        #if os(macOS)
        let pcIn = dir("pc"), phoneIn = dir("phone"), log = Log(), big = make("from pc é.bin", 2_000_000), (r, _) = try box(phoneIn, on: "127.0.0.2", log: log); defer { r.stop() }
        let d = Discovery(name: "iPhone é", tcpPort: r.port, every: 0.5, bindTo: "127.0.0.2", targets: { ["127.0.0.1"] }) { p in log.with { $0.peers = p } }; try d.start()
        let pc = Process(); pc.executableURL = URL(fileURLWithPath: "/usr/bin/env"); pc.arguments = ["dotnet", dll, "peer", pcIn.path, big.path, "Laptop"]; // Its own output file: with the test's output it would keep "swift test" waiting after the test has ended.
        let said = dir("said").appendingPathComponent("pc.txt"); FileManager.default.createFile(atPath: said.path, contents: nil); let out = try FileHandle(forWritingTo: said)
        pc.standardInput = FileHandle.nullDevice; pc.standardOutput = out; pc.standardError = out; try pc.run()
        defer { kill(pc.processIdentifier, SIGKILL); pc.waitUntilExit(); print("the computer said:", (try? String(contentsOf: said, encoding: .utf8)) ?? "") }
        XCTAssertTrue(until(20) { log.with { !$0.peers.isEmpty } }, "the phone doesn't see the computer"); let peer = try XCTUnwrap(log.with { $0.peers.first }); XCTAssertEqual(peer.name, "Laptop")
        let f = [make("IMG é.HEIC", 3_000_000), make("empty.txt", 0)]; try sendFiles(f, to: peer, from: "iPhone é")
        for u in f { XCTAssertEqual(try Data(contentsOf: u), try Data(contentsOf: pcIn.appendingPathComponent(u.lastPathComponent))) }
        XCTAssertTrue(until(20) { log.with { !$0.got.isEmpty } }, "the computer doesn't see the phone"); XCTAssertEqual(try Data(contentsOf: XCTUnwrap(log.with { $0.got.first })), try Data(contentsOf: big)); d.stop()
        #endif
    }
}
