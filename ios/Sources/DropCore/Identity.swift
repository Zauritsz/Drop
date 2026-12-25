import CryptoKit
import Foundation

/// How devices recognise each other. Every copy of Drop has its own signing key, and a list of the keys it has met.
public final class Identity: @unchecked Sendable {
    static let keySize = 65, signatureSize = 64, mostKnown = 200
    struct Friend: Codable { var key: Data, name: String }
    struct Saved: Codable { var key: Data, known: [Friend] }

    private let file: URL?, key: P256.Signing.PrivateKey, lock = NSRecursiveLock(); private var known: [Friend] = []
    var publicKey: Data { key.publicKey.x963Representation }

    /// - Parameter file: Where to keep it. Without a file it lasts as long as the app runs.
    public init(file: URL? = nil) {
        self.file = file
        if let file, let d = try? Data(contentsOf: file), let s = try? JSONDecoder().decode(Saved.self, from: d), let k = try? P256.Signing.PrivateKey(rawRepresentation: s.key) { key = k; known = s.known }
        else { key = P256.Signing.PrivateKey(); save() }
    }

    func sign(_ what: Data) throws -> Data { try key.signature(for: what).rawRepresentation }
    static func verify(_ who: Data, _ what: Data, _ signature: Data) -> Bool {
        guard let k = try? P256.Signing.PublicKey(x963Representation: who), let s = try? P256.Signing.ECDSASignature(rawRepresentation: signature) else { return false }
        return k.isValidSignature(s, for: what)
    }

    func knows(_ who: Data) -> Bool { lock.withLock { known.contains { $0.key == who } } }
    /// The name this device had when the codes were compared.
    func nameOf(_ who: Data) -> String? { lock.withLock { known.first { $0.key == who }?.name } }
    /// A device with this name is known, but it isn't this one.
    func knowsOther(_ name: String, _ who: Data) -> Bool { lock.withLock { nameOf(who) != name && known.contains { $0.name == name } } }
    func remember(_ who: Data, _ name: String) {
        lock.withLock {
            if known.contains(where: { $0.key == who && $0.name == name }) { return }
            known.removeAll { $0.key == who }; known.append(Friend(key: who, name: name)); if known.count > Identity.mostKnown { known.removeFirst() }; save()
        }
    }

    // Readable only after the phone has been unlocked once, and never part of a backup.
    private func save() {
        guard var file, let d = try? JSONEncoder().encode(Saved(key: key.rawRepresentation, known: known)) else { return }
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        #if os(iOS)
        try? d.write(to: file, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
        #else
        try? d.write(to: file, options: .atomic)
        #endif
        var v = URLResourceValues(); v.isExcludedFromBackup = true; try? file.setResourceValues(v)
    }
}
