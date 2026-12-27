import CryptoKit
import Foundation

/// A message after decryption. See remote/PROTOCOL.md.
struct RemoteMessage {
    let type: UInt8
    let session: Data
    let seq: UInt32
    let payload: Data

    var json: [String: Any]? { (try? JSONSerialization.jsonObject(with: payload)) as? [String: Any] }
}

/// A phone allowed to use this Mac.
struct PairedPhone: Codable, Identifiable, Equatable {
    var id: String { phoneId }
    let phoneId: String
    let secret: String
    let name: String
    let paired: Date
}

/// NotchIsland Remote Access, the part shared with the phone app: pairing links, the relay
/// room, and end-to-end encryption (AES-256-GCM). See remote/PROTOCOL.md.
enum RemoteProtocol {
    static let typeJSON: UInt8 = 0
    static let typeFrame: UInt8 = 1
    static let typeChunk: UInt8 = 2
    static let toLaptop: UInt8 = 1
    static let toPhone: UInt8 = 2
    static let chunkSize = 192 * 1024
    /// Pairing codes stop working after this long.
    static let pairingLifetime: TimeInterval = 600
    /// The relay and phone app, on Cloudflare (remote/ in the repository).
    static let relay = "https://notchisland-remote.shariarreyan.workers.dev"

    static func b64url(_ data: Data) -> String {
        data.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }

    static func fromB64url(_ text: String) -> Data? {
        var base = text.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        base += String(repeating: "=", count: (4 - base.count % 4) % 4)
        return Data(base64Encoded: base)
    }

    static func random(_ count: Int) -> Data {
        var bytes = [UInt8](repeating: 0, count: count)
        _ = SecRandomCopyBytes(kSecRandomDefault, count, &bytes)
        return Data(bytes)
    }

    static func roomId(_ laptopId: String) -> String {
        b64url(Data(SHA256.hash(data: Data("notchisland-room:\(laptopId)".utf8))).prefix(16))
    }

    static func key(_ secret: Data) -> SymmetricKey {
        SymmetricKey(data: Data(SHA256.hash(data: Data("notchisland-key:".utf8) + secret)))
    }

    /// The link in the QR code. Everything after "#" stays on the phone.
    static func pairingLink(relay: String, laptopId: String, secret: Data, name: String) -> String {
        let base = relay.hasSuffix("/") ? String(relay.dropLast()) : relay
        return "\(base)/#pair=\(laptopId).\(b64url(secret)).\(b64url(Data(name.utf8)))"
    }

    static func roomURL(relay: String, laptopId: String) -> URL? {
        let base = relay.hasSuffix("/") ? String(relay.dropLast()) : relay
        let socket = base.replacingOccurrences(of: "https://", with: "wss://").replacingOccurrences(of: "http://", with: "ws://")
        return URL(string: "\(socket)/room/\(roomId(laptopId))?role=laptop")
    }

    /// phoneId | nonce | AES-GCM(type | session | seq | payload).
    static func seal(key: SymmetricKey, phoneId: Data, direction: UInt8, type: UInt8, session: Data, seq: UInt32, payload: Data) -> Data? {
        var plain = Data([type]) + session
        withUnsafeBytes(of: seq.bigEndian) { plain.append(contentsOf: $0) }
        plain += payload
        guard let box = try? AES.GCM.seal(plain, using: key, nonce: AES.GCM.Nonce(), authenticating: phoneId + Data([direction])) else { return nil }
        return phoneId + Data(box.nonce) + box.ciphertext + box.tag
    }

    /// Decrypts a message, or nil if it isn't for this key and direction.
    static func open(key: SymmetricKey, message: Data, direction: UInt8) -> RemoteMessage? {
        let bytes = Data(message)
        guard bytes.count >= 16 + 12 + 13 + 16 else { return nil }
        let phoneId = bytes.prefix(16)
        guard let nonce = try? AES.GCM.Nonce(data: bytes.subdata(in: 16..<28)),
              let box = try? AES.GCM.SealedBox(nonce: nonce, ciphertext: bytes.subdata(in: 28..<(bytes.count - 16)), tag: bytes.suffix(16)),
              let plain = try? AES.GCM.open(box, using: key, authenticating: Data(phoneId) + Data([direction]))
        else { return nil }
        let p = Data(plain)
        let seq = p.subdata(in: 9..<13).reduce(UInt32(0)) { $0 << 8 | UInt32($1) }
        return RemoteMessage(type: p[0], session: p.subdata(in: 1..<9), seq: seq, payload: p.subdata(in: 13..<p.count))
    }

    /// File chunk: transfer id (4) | offset (8) | data.
    static func chunkPayload(id: UInt32, offset: UInt64, data: Data) -> Data {
        var result = Data()
        withUnsafeBytes(of: id.bigEndian) { result.append(contentsOf: $0) }
        withUnsafeBytes(of: offset.bigEndian) { result.append(contentsOf: $0) }
        return result + data
    }

    static func parseChunk(_ payload: Data) -> (id: UInt32, offset: UInt64, data: Data)? {
        let p = Data(payload)
        guard p.count >= 12 else { return nil }
        let id = p.subdata(in: 0..<4).reduce(UInt32(0)) { $0 << 8 | UInt32($1) }
        let offset = p.subdata(in: 4..<12).reduce(UInt64(0)) { $0 << 8 | UInt64($1) }
        return (id, offset, p.subdata(in: 12..<p.count))
    }

    /// True when `path` is inside `root`: files are limited to the home folder.
    static func isInside(root: String, path: String) -> Bool {
        let home = URL(fileURLWithPath: root).standardizedFileURL.resolvingSymlinksInPath().path
        let full = URL(fileURLWithPath: path).standardizedFileURL.resolvingSymlinksInPath().path
        return full == home || full.hasPrefix(home + "/")
    }

    /// A safe file name in the folder: no path parts, and "photo 2.jpg" when "photo.jpg" is taken.
    static func uniqueName(folder: String, name: String) -> String {
        var clean = (name as NSString).lastPathComponent.replacingOccurrences(of: ":", with: "-")
        if clean.isEmpty || clean == "." || clean == ".." || clean.hasPrefix(".") { clean = "file" + clean }
        let stem = (clean as NSString).deletingPathExtension
        let ext = (clean as NSString).pathExtension
        var candidate = clean
        var n = 2
        while FileManager.default.fileExists(atPath: (folder as NSString).appendingPathComponent(candidate)) {
            candidate = ext.isEmpty ? "\(stem) \(n)" : "\(stem) \(n).\(ext)"
            n += 1
        }
        return candidate
    }
}

/// Tracks one phone's session: rejects replayed and out-of-session messages.
struct RemoteSession {
    let token = RemoteProtocol.random(8)
    private var received: UInt32 = 0
    private var sent: UInt32 = 0

    mutating func nextSeq() -> UInt32 {
        sent += 1
        return sent
    }

    mutating func accept(_ message: RemoteMessage) -> Bool {
        guard message.session == token, message.seq > received else { return false }
        received = message.seq
        return true
    }
}
