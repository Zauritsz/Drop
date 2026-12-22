import CryptoKit
import Foundation

/// The folder that received files go to. Every incoming file passes through here.
public struct Inbox: Sendable {
    public let folder: URL
    public init(folder: URL) { self.folder = folder }
    private static let nameLock = NSLock()

    /// Turns any name from the network into a plain file name: no folders, no odd or hidden characters.
    public static func safeName(_ raw: String) -> String {
        let last = raw.replacingOccurrences(of: "\\", with: "/").components(separatedBy: "/").last ?? ""
        var s = String(String.UnicodeScalarView(last.unicodeScalars.map { [.control, .format].contains($0.properties.generalCategory) || "<>:\"|?*".unicodeScalars.contains($0) ? "_" : $0 }))
        s = s.trimmingCharacters(in: .whitespaces); while let c = s.last, c == "." || c == " " { s.removeLast() }
        while s.hasPrefix(".") { s.removeFirst() }   // a leading dot hides a file
        if s.utf8.count > 200 {
            var ext = (s as NSString).pathExtension; if ext.utf8.count > 20 { ext = "" }
            var stem = ext.isEmpty ? s : (s as NSString).deletingPathExtension; while stem.utf8.count > 180 { stem.removeLast() }
            s = ext.isEmpty ? stem : stem + "." + ext
        }
        return s.trimmingCharacters(in: CharacterSet(charactersIn: "._ ")).isEmpty ? "file" : s
    }

    func hasRoom(for bytes: Int64) -> Bool {
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        guard let free = try? FileManager.default.attributesOfFileSystem(forPath: folder.path)[.systemFreeSize] as? Int64 else { return true }
        return free > bytes + 50 << 20
    }

    /// Saves exactly `size` bytes. The file gets its real name only when it is complete and its checksum is right.
    func save(from c: Connection, name: String, size: Int64, stopper: Stopper, progress: (Int64) -> Void) throws -> URL {
        let part = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".part")
        guard FileManager.default.createFile(atPath: part.path, contents: nil) else { throw DropError.said("Drop can't save files here.") }
        defer { try? FileManager.default.removeItem(at: part) }
        let f = try FileHandle(forWritingTo: part); defer { try? f.close() }
        var sha = SHA256(), left = size
        while left > 0 {
            try autoreleasepool {
                if stopper.isStopped { throw DropError.cancelled }
                let d = try c.read(upTo: Int(min(left, 1 << 17))); sha.update(data: d); try f.write(contentsOf: d); left -= Int64(d.count); progress(Int64(d.count))
            }
        }
        guard try c.read(exactly: 32) == Data(sha.finalize()) else { throw DropError.damaged }
        try f.close()
        return try Inbox.nameLock.withLock { let to = free(Inbox.safeName(name)); try FileManager.default.moveItem(at: part, to: to); return to }
    }

    private func free(_ name: String) -> URL {
        let stem = (name as NSString).deletingPathExtension, ext = (name as NSString).pathExtension
        var url = folder.appendingPathComponent(name), i = 2
        while FileManager.default.fileExists(atPath: url.path) { url = folder.appendingPathComponent(ext.isEmpty ? "\(stem) (\(i))" : "\(stem) (\(i)).\(ext)"); i += 1 }
        return url
    }
}
