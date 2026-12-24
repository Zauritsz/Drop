import Foundation

/// What two copies of Drop say to each other. The names must match shared/src/Transfer.cs and Discovery.cs.
public struct FileItem: Codable, Equatable, Sendable {
    public var name: String, size: Int64
    enum CodingKeys: String, CodingKey { case name = "Name", size = "Size" }
}

public struct Offer: Codable, Equatable, Sendable {
    // One per line: Xcode 27 does not build a default value and a value without one in the same `var`.
    public var v = 2
    public var from: String, files: [FileItem]
    public var total: Int64 { files.reduce(0) { $0 + $1.size } }
    enum CodingKeys: String, CodingKey { case v = "V", from = "From", files = "Files" }

    static let maxFiles = 1000, maxHeader = 256 * 1024

    /// Refuses nonsense and makes every name safe to show and to save.
    func checked() throws -> Offer {
        guard v == 2, (1...Offer.maxFiles).contains(files.count), files.allSatisfy({ $0.size >= 0 && $0.size <= 1 << 42 }) else { throw DropError.notDrop }
        return Offer(from: cleanLabel(from), files: files.map { FileItem(name: Inbox.safeName($0.name), size: $0.size) })
    }
}

struct Beacon: Codable {
    var app = "drop", v = 2
    var id: String, name: String, port: Int, bye: Bool?
    enum CodingKeys: String, CodingKey { case app = "App", v = "V", id = "Id", name = "Name", port = "Port", bye = "Bye" }
}

public struct Peer: Identifiable, Equatable, Sendable { public let id: String, name: String, address: String, port: UInt16 }
public struct Progress: Equatable, Sendable { public let done: Int64, total: Int64 }

public enum DropError: LocalizedError, Equatable {
    case notDrop, hungUp, damaged, tooLong, timedOut, network, cancelled, said(String)
    public var errorDescription: String? {
        switch self {
        case .notDrop: "That wasn't a Drop message."
        case .hungUp: "The connection stopped halfway."
        case .damaged: "The file arrived damaged."
        case .tooLong: "That message is too long."
        case .timedOut: "No answer."
        case .network: "The connection was lost."
        case .cancelled: "Cancelled."
        case .said(let s): s
        }
    }
}

/// A name from someone else, safe to show on one line.
public func cleanLabel(_ s: String, max: Int = 40) -> String {
    let t = String(String.UnicodeScalarView(s.unicodeScalars.filter { ![.control, .format].contains($0.properties.generalCategory) })).trimmingCharacters(in: .whitespaces)
    return t.isEmpty ? "Unknown" : String(t.prefix(max))
}
