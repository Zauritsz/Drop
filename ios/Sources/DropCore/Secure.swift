import CryptoKit
import Foundation

/// The keys of one encrypted connection. Does exactly what shared/src/Secure.cs does on Windows, and ARCHITECTURE.md
/// explains the steps. All the cryptography is Apple's: ECDH and ECDSA on P-256, HKDF, SHA-256 and AES-256-GCM.
final class Seal {
    static let maxRecord = 1 << 17, tag = 16
    private let outgoing: SymmetricKey, incoming: SymmetricKey; private var sent: UInt64 = 0, got: UInt64 = 0
    let code: String

    init(_ secret: SharedSecret, _ talk: Data, sender: Bool) {
        func make(_ what: String, _ size: Int) -> SymmetricKey { secret.hkdfDerivedSymmetricKey(using: SHA256.self, salt: talk, sharedInfo: Data("Drop 3 \(what)".utf8), outputByteCount: size) }
        let there = make("to receiver", 32), back = make("to sender", 32); outgoing = sender ? there : back; incoming = sender ? back : there
        let n = make("code", 8).withUnsafeBytes { $0.reduce(UInt64(0)) { $0 << 8 | UInt64($1) } } % 1_000_000, s = String(repeating: "0", count: 6 - String(n).count) + String(n)
        code = s.prefix(3) + " " + s.suffix(3)
    }

    // The nonce counts up, and every direction has its own key.
    private static func count(_ n: inout UInt64) throws -> AES.GCM.Nonce { let b = Data(count: 4) + withUnsafeBytes(of: n.bigEndian) { Data($0) }; n += 1; return try AES.GCM.Nonce(data: b) }
    func close(_ d: Data) throws -> Data {
        let head = withUnsafeBytes(of: UInt32(d.count).bigEndian) { Data($0) }, box = try AES.GCM.seal(d, using: outgoing, nonce: Seal.count(&sent), authenticating: head); return head + box.ciphertext + box.tag
    }
    func open(_ head: Data, _ r: Data) throws -> Data {
        guard let box = try? AES.GCM.SealedBox(nonce: Seal.count(&got), ciphertext: r.dropLast(Seal.tag), tag: r.suffix(Seal.tag)), let d = try? AES.GCM.open(box, using: incoming, authenticating: head) else { throw DropError.changed }
        return d
    }
}

/// What both sides know after the hello: the code for the screen, the other's key, and whether people have to compare the code.
struct Met { let code: String, them: Data, new: Bool }

extension Connection {
    static let hello = Data("DROP3\n".utf8)
    private static let opening = Identity.keySize + 32, card = Identity.keySize + Identity.signatureSize

    /// The sender's side. It first promises its key without showing it, so that nobody in between can search for keys that give the same code twice.
    /// `name` is who the person chose. A device that is known by another name counts as new, or it could pass itself off as this one.
    func meetAsSender(_ me: Identity, _ name: String) throws -> Met {
        let mine = P256.KeyAgreement.PrivateKey(), open = Connection.open(mine), promise = Connection.promise(open)
        try write(Connection.hello + promise); let theirs = try read(exactly: Connection.opening); try write(open)
        let talk = Connection.talk(promise, receiver: theirs, sender: open); try start(mine, theirs, talk, sender: true)
        let them = try check(read(exactly: Connection.card), "receiver", talk), known = me.nameOf(them) == name
        try write(me.publicKey + sign(me, "sender", talk) + Data([known ? 1 : 0])); let theyKnow = try read(exactly: 1) == Data([1])
        return Met(code: seal!.code, them: them, new: !known || !theyKnow)
    }

    /// The receiver's side. The hello itself has been read already.
    func meetAsReceiver(_ me: Identity) throws -> Met {
        let mine = P256.KeyAgreement.PrivateKey(), open = Connection.open(mine), promise = try read(exactly: 32); try write(open)
        let theirs = try read(exactly: Connection.opening); guard Connection.promise(theirs) == promise else { throw DropError.unsafe }
        let talk = Connection.talk(promise, receiver: open, sender: theirs); try start(mine, theirs, talk, sender: false)
        try write(me.publicKey + sign(me, "receiver", talk)); let c = try read(exactly: Connection.card + 1)
        let them = try check(c.prefix(Connection.card), "sender", talk), known = me.knows(them); try write(Data([known ? 1 : 0]))
        return Met(code: seal!.code, them: them, new: !known || c.last != 1)
    }

    private static func open(_ k: P256.KeyAgreement.PrivateKey) -> Data { k.publicKey.x963Representation + SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) } }
    private static func promise(_ open: Data) -> Data { Data(SHA256.hash(data: Data("Drop 3 promise".utf8) + open)) }
    private static func talk(_ promise: Data, receiver: Data, sender: Data) -> Data { Data(SHA256.hash(data: Data("Drop 3 talk".utf8) + promise + receiver + sender)) }
    private func start(_ mine: P256.KeyAgreement.PrivateKey, _ theirs: Data, _ talk: Data, sender: Bool) throws {
        guard let k = try? P256.KeyAgreement.PublicKey(x963Representation: theirs.prefix(Identity.keySize)), let secret = try? mine.sharedSecretFromKeyAgreement(with: k) else { throw DropError.unsafe }
        seal = Seal(secret, talk, sender: sender)
    }
    // The signature covers both fresh keys, so it is worth nothing in any other conversation.
    private func sign(_ me: Identity, _ role: String, _ talk: Data) throws -> Data { try me.sign(Data("Drop 3 \(role)".utf8) + talk) }
    private func check(_ card: Data, _ role: String, _ talk: Data) throws -> Data {
        let them = Data(card.prefix(Identity.keySize)); guard Identity.verify(them, Data("Drop 3 \(role)".utf8) + talk, Data(card.dropFirst(Identity.keySize))) else { throw DropError.unsafe }; return them
    }
}
