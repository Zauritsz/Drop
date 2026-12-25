import CryptoKit
import XCTest
@testable import DropCore

final class DropCoreTests: XCTestCase {
    var root: URL!; let me = Identity()
    func give(_ f: [URL], _ p: Peer, _ s: Stopper = Stopper(), _ g: (DropCore.Progress) -> Void = { _ in }) throws { try sendFiles(f, to: p, from: "me", as: me, stopper: s, compare: { $0.answer(true) }, progress: g) }
    override func setUp() { root = FileManager.default.temporaryDirectory.appendingPathComponent("drop-" + UUID().uuidString); try? FileManager.default.createDirectory(at: root, withIntermediateDirectories: true) }
    override func tearDown() { try? FileManager.default.removeItem(at: root) }

    final class Log: @unchecked Sendable { let lock = NSLock(); var got: [URL] = [], failed: [String] = [], withdrawn = 0, peers: [Peer] = [], from: [String] = []; func with<T>(_ f: (Log) -> T) -> T { lock.withLock { f(self) } } }
    func dir(_ n: String) -> URL { let u = root.appendingPathComponent(n); try? FileManager.default.createDirectory(at: u, withIntermediateDirectories: true); return u }
    func make(_ n: String, _ size: Int) -> URL { let u = dir("out").appendingPathComponent(n); try! Data((0..<size).map { _ in UInt8.random(in: 0...255) }).write(to: u); return u }
    func box(_ to: URL, yes: Bool? = true, time: Double = 60, id: Identity = Identity(), codes: Log? = nil, on address: String = "127.0.0.1", log: Log = Log()) throws -> (Receiver, Peer) {
        let r = Receiver(inbox: Inbox(folder: to), me: id, answerTime: time) { e in
            switch e { case .asks(let q): codes?.with { $0.failed.append((q.offer.code ?? "-") + (q.offer.changed ? "!" : "")) }; if let yes { q.answer(yes) }; case .received(let u, let n): log.with { $0.got += u; $0.from.append(n) }; case .failed(let s): log.with { $0.failed.append(s) }; case .withdrawn: log.with { $0.withdrawn += 1 }; case .progress: break }
        }
        try r.start(address: address, port: 0); return (r, Peer(id: "x", name: "Test PC", address: address, port: r.port))
    }
    func until(_ s: Double = 6, _ f: () -> Bool) -> Bool { let end = Date().addingTimeInterval(s); while Date() < end { if f() { return true }; usleep(50000) }; return f() }
    func message(_ f: () throws -> Void) -> String { do { try f(); return "it worked" } catch { return error.localizedDescription } }
    func count(_ u: URL) -> Int { (try? FileManager.default.contentsOfDirectory(atPath: u.path).count) ?? 0 }
    func raw(_ p: Peer, _ head: String, _ body: Data) throws { let c = try Connection.open("127.0.0.1", p.port, seconds: 3, stopper: Stopper()); _ = try c.meetAsSender(me, p.name); try? c.write(Data((head + "\ngo\n").utf8)); usleep(200_000); try? c.write(body); usleep(200_000) }

    func testFilesArriveUnchanged() throws {
        let to = dir("in"), log = Log(), (r, p) = try box(to, log: log); defer { r.stop() }
        let files = [make("photo.jpg", 5000), make("empty.txt", 0), make("größe 日本.bin", 3_000_000)]; var last: Int64 = 0
        try give(files, p) { last = $0.done }
        for f in files { XCTAssertEqual(try Data(contentsOf: f), try Data(contentsOf: to.appendingPathComponent(f.lastPathComponent))) }
        XCTAssertEqual(last, 3_005_000); XCTAssertTrue(until { log.with { $0.got.count == 3 } }); XCTAssertEqual(count(to), 3)
    }
    func testNoAndNoAnswer() throws {
        let to = dir("in"), (a, p) = try box(to, yes: false), (b, q) = try box(to, yes: nil, time: 1); defer { a.stop(); b.stop() }; let f = make("x", 10)
        XCTAssertEqual(message { try give([f], p) }, "Test PC said no."); XCTAssertEqual(message { try give([f], q) }, "Test PC said no."); XCTAssertEqual(count(to), 0)
    }
    func testCancelWithdrawsTheQuestion() throws {
        let log = Log(), (r, p) = try box(dir("in"), yes: nil, log: log); defer { r.stop() }; let s = Stopper(), f = make("x", 10)
        DispatchQueue.global().asyncAfter(deadline: .now() + 0.6) { s.stop() }
        XCTAssertEqual(message { try give([f], p, s) }, "Cancelled."); XCTAssertTrue(until { log.with { $0.withdrawn == 1 } })
    }
    func testBusy() throws {
        let (r, p) = try box(dir("in"), yes: nil); defer { r.stop() }; let f = make("x", 10), s = Stopper()
        DispatchQueue.global().async { [self] in try? give([f], p, s) }; usleep(400_000)
        XCTAssertTrue(message { try give([f], p) }.contains("busy")); s.stop()
    }
    func testNamesStayInTheFolder() throws {
        let up = dir("up"), to = up.appendingPathComponent("in"), (r, p) = try box(to); defer { r.stop() }
        let body = Data("evil".utf8), full = body + Data(SHA256.hash(data: body))
        for n in ["../../out.txt", "..\\\\..\\\\out.txt", "/etc/out.txt"] { try raw(p, "{\"V\":3,\"From\":\"x\",\"Files\":[{\"Name\":\"\(n)\",\"Size\":4}]}", full) }
        XCTAssertTrue(until { count(to) == 3 }, "\(count(to))"); XCTAssertEqual(count(up), 1)
        for (i, o) in [("a:b?.txt", "a_b_.txt"), ("..", "file"), ("", "file"), ("x. . ", "x"), (".hidden", "hidden"), ("photo\u{202E}gpj.exe", "photo_gpj.exe")] { XCTAssertEqual(Inbox.safeName(i), o) }
        let long = Inbox.safeName(String(repeating: "日", count: 400) + ".jpg"); XCTAssertTrue(long.utf8.count <= 200 && long.hasSuffix(".jpg"))
    }
    func testNothingIsOverwritten() throws {
        let to = dir("in"), (r, p) = try box(to); defer { r.stop() }; try Data("mine".utf8).write(to: to.appendingPathComponent("x.txt")); try give([make("x.txt", 9)], p)
        XCTAssertEqual(try String(contentsOf: to.appendingPathComponent("x.txt"), encoding: .utf8), "mine"); XCTAssertEqual(count(to), 2)
    }
    func testDamagedAndNonsense() throws {
        let to = dir("in"), log = Log(), (r, p) = try box(to, log: log); defer { r.stop() }; let h = "{\"V\":3,\"From\":\"x\",\"Files\":[{\"Name\":\"x\",\"Size\":4}]}"
        try raw(p, h, Data(count: 36)); try raw(p, h, Data(count: 2)); XCTAssertTrue(until { log.with { $0.failed.count == 2 } })
        for bad in ["hello", "{}", "null", "{\"V\":3,\"From\":\"x\",\"Files\":[{\"Name\":\"x\",\"Size\":-5}]}", String(repeating: "x", count: 300_000)] { try raw(p, bad, Data(count: 8)) }
        XCTAssertEqual(count(to), 0); try give([make("x", 10)], p); XCTAssertEqual(count(to), 1)
    }
    func testCodesAndMemory() throws {
        let to = dir("in"), keep = root.appendingPathComponent("k/devices.json"), phone = Identity(file: keep), codes = Log(), f = [make("x", 10)]; var seen: [String] = []
        func go(_ pc: Identity, _ who: Identity) throws { let (r, p) = try box(to, id: pc, codes: codes); defer { r.stop() }; try sendFiles(f, to: p, from: "Me", as: who, compare: { seen.append($0.code + ($0.changed ? "!" : "")); $0.answer(true) }) }
        let pc = Identity(); try go(pc, phone); try go(pc, Identity(file: keep)); try go(Identity(), phone)
        XCTAssertEqual(codes.with { $0.failed }, [seen[0], "-", String(seen[1].dropLast())]); XCTAssertTrue(seen[1].hasSuffix("!")); XCTAssertEqual(seen.count, 2); XCTAssertNotEqual(seen[0] + "!", seen[1])
    }
    func testAKnownDeviceCantPoseAsAnother() throws {
        let to = dir("in"), log = Log(), i = Identity(), friend = Identity(), phone = Identity(), f = [make("x", 10)]; var seen: [String] = []
        let (a, one) = try box(to, id: friend), (b, two) = try box(to, id: phone), (c, mine) = try box(to, id: i, log: log); defer { a.stop(); b.stop(); c.stop() }
        func go(_ p: Peer, _ name: String, _ same: Bool = true) throws { try sendFiles(f, to: Peer(id: "x", name: name, address: p.address, port: p.port), from: "Me", as: i, compare: { seen.append(name + ($0.changed ? "!" : "")); $0.answer(same) }) }
        for _ in 0..<2 { try go(one, "Laptop"); try go(two, "iPhone") }; XCTAssertEqual(seen, ["Laptop", "iPhone"])
        XCTAssertTrue(message { try go(one, "iPhone", false) }.contains("codes were different")); XCTAssertEqual(seen.last, "iPhone!"); XCTAssertEqual(i.nameOf(friend.publicKey), "Laptop")
        try sendFiles(f, to: Peer(id: "x", name: "Me", address: mine.address, port: mine.port), from: "iPhone", as: friend, compare: { $0.answer(true) }); XCTAssertTrue(until { log.with { $0.from } == ["iPhone (was Laptop)"] })
    }
    func testDifferentCodesAndOldDrop() throws {
        let to = dir("in"), log = Log(), (r, p) = try box(to, log: log); defer { r.stop() }; let f = [make("x", 10)]
        XCTAssertTrue(message { try sendFiles(f, to: p, from: "me", as: me, compare: { $0.answer(false) }) }.contains("codes were different")); XCTAssertFalse(me.knowsOther("Test PC", Data()))
        var old = p; old.old = true; XCTAssertTrue(message { try give(f, old) }.contains("older Drop"))
        let c = try Connection.open("127.0.0.1", p.port, seconds: 3, stopper: Stopper()); try c.write(Data("{\"V\":2,\"From\":\"x\",\"Files\":[{\"Name\":\"x\",\"Size\":4}]}\n".utf8)); XCTAssertEqual(try c.readLine(max: 64), Data("update".utf8)); XCTAssertEqual(count(to), 0)
    }
    func testSealNoticesChanges() throws {
        let a = P256.KeyAgreement.PrivateKey(), b = P256.KeyAgreement.PrivateKey(), t = Data(count: 32)
        let s = Seal(try a.sharedSecretFromKeyAgreement(with: b.publicKey), t, sender: true), r = Seal(try b.sharedSecretFromKeyAgreement(with: a.publicKey), t, sender: false); XCTAssertEqual(s.code, r.code)
        let one = try s.close(Data("hello".utf8)); XCTAssertEqual(try r.open(one.prefix(4), Data(one.dropFirst(4))), Data("hello".utf8)); XCTAssertThrowsError(try r.open(one.prefix(4), Data(one.dropFirst(4))), "played again")
        var two = try s.close(Data("hello".utf8)); two[5] ^= 1; XCTAssertThrowsError(try r.open(two.prefix(4), Data(two.dropFirst(4)))); XCTAssertFalse(Identity.verify(Data([4] + [UInt8](repeating: 1, count: 64)), t, Data(count: 64)))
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
        let f = [make("IMG é.HEIC", 3_000_000), make("empty.txt", 0)]; var shown: [String] = []; for _ in 0..<2 { try sendFiles(f, to: peer, from: "iPhone é", as: me, compare: { shown.append($0.code); $0.answer(true) }) }; XCTAssertEqual(shown.count, 1)
        XCTAssertTrue(until { (try? String(contentsOf: said, encoding: .utf8))?.contains("code " + shown[0]) == true }, "another code on the computer")
        for u in f { XCTAssertEqual(try Data(contentsOf: u), try Data(contentsOf: pcIn.appendingPathComponent(u.lastPathComponent))) }
        XCTAssertTrue(until(20) { log.with { !$0.got.isEmpty } }, "the computer doesn't see the phone"); XCTAssertEqual(try Data(contentsOf: XCTUnwrap(log.with { $0.got.first })), try Data(contentsOf: big)); d.stop()
        #endif
    }
}
