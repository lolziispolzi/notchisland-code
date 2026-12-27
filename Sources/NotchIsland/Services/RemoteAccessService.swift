import AppKit
import Combine
import CoreImage
import CryptoKit

/// Remote Access: paired phones see and control this Mac, use it as a remote and move files,
/// from anywhere, through the relay on Cloudflare. Everything is encrypted end to end with a
/// key made when the phone was paired. See remote/PROTOCOL.md.
@MainActor
final class RemoteAccessService: ObservableObject {
    @Published private(set) var status = "Off"
    @Published private(set) var online = false
    /// The phone using this Mac now, if any.
    @Published private(set) var connectedPhone: String?
    @Published private(set) var phones: [PairedPhone] = []
    /// QR code for pairing a phone, while one is being paired.
    @Published private(set) var pairingCode: NSImage?

    private let settings: AppSettings
    private var socket: URLSessionWebSocketTask?
    private var session: URLSession?
    private var pending: [(secret: Data, expires: Date)] = []
    private var peers: [String: Peer] = [:]
    private var frameTimer: Timer?
    private var retry: TimeInterval = 1
    private var generation = 0
    private var lastPong = Date.distantPast
    private var cancellables = Set<AnyCancellable>()
    private let captureQueue = DispatchQueue(label: "NotchIsland.RemoteCapture")
    private static let keychainAccount = "remote-phones"
    private var home: String { FileManager.default.homeDirectoryForCurrentUser.path }

    private final class Peer {
        let phone: PairedPhone
        let key: SymmetricKey
        let phoneId: Data
        var session = RemoteSession()
        var screenOn = false
        var maxWidth = 1600
        var quality = 0.6
        var awaitingAck = false
        var capturing = false
        var lastFrame = Date.distantPast
        var lastSeen = Date()
        var downloads: [UInt32: Download] = [:]
        var uploads: [UInt32: Upload] = [:]

        init(phone: PairedPhone, key: SymmetricKey, phoneId: Data) {
            self.phone = phone
            self.key = key
            self.phoneId = phoneId
        }
    }

    private final class Download {
        let handle: FileHandle
        let size: UInt64
        var sent: UInt64 = 0
        var acked: UInt64 = 0
        init(handle: FileHandle, size: UInt64) {
            self.handle = handle
            self.size = size
        }
    }

    private final class Upload {
        let handle: FileHandle
        let path: String
        var received: UInt64 = 0
        init(handle: FileHandle, path: String) {
            self.handle = handle
            self.path = path
        }
    }

    init(settings: AppSettings) {
        self.settings = settings
        phones = Self.loadPhones()
        settings.$remoteAccess
            .dropFirst()
            .removeDuplicates()
            .receive(on: DispatchQueue.main)
            .sink { [weak self] _ in self?.restart() }
            .store(in: &cancellables)
    }

    func start() { restart() }

    private func restart() {
        generation += 1
        socket?.cancel(with: .goingAway, reason: nil)
        socket = nil
        frameTimer?.invalidate()
        frameTimer = nil
        disconnect()
        online = false
        guard settings.remoteAccess else {
            status = "Off"
            return
        }
        if settings.remoteLaptopId.isEmpty { settings.remoteLaptopId = RemoteProtocol.b64url(RemoteProtocol.random(16)) }
        // Showing and controlling the screen need these; macOS asks once.
        RemotePermissions.repairAfterUpdate()
        RemotePermissions.request()
        retry = 1
        connect()
        let timer = Timer(timeInterval: 1.0 / 15, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        RunLoop.main.add(timer, forMode: .common)
        frameTimer = timer
    }

    // MARK: - Pairing

    /// Makes a QR code a phone can scan to pair. It works once, for ten minutes.
    func startPairing() {
        if !settings.remoteAccess { settings.remoteAccess = true }
        let secret = RemoteProtocol.random(32)
        pending.removeAll { $0.expires < Date() }
        pending.append((secret, Date().addingTimeInterval(RemoteProtocol.pairingLifetime)))
        let name = Host.current().localizedName ?? "Mac"
        let link = RemoteProtocol.pairingLink(relay: RemoteProtocol.relay, laptopId: settings.remoteLaptopId, secret: secret, name: name)
        pairingCode = Self.qrCode(link)
    }

    func cancelPairing() { pairingCode = nil }

    private static func qrCode(_ text: String) -> NSImage? {
        guard let filter = CIFilter(name: "CIQRCodeGenerator") else { return nil }
        filter.setValue(Data(text.utf8), forKey: "inputMessage")
        filter.setValue("M", forKey: "inputCorrectionLevel")
        guard let output = filter.outputImage?.transformed(by: CGAffineTransform(scaleX: 8, y: 8)) else { return nil }
        let rep = NSCIImageRep(ciImage: output)
        let image = NSImage(size: rep.size)
        image.addRepresentation(rep)
        return image
    }

    func removePhone(_ phone: PairedPhone) {
        savePhones(phones.filter { $0.phoneId != phone.phoneId })
        if let peer = peers.removeValue(forKey: phone.phoneId) { closeTransfers(peer) }
        connectedPhone = peers.values.first?.phone.name
    }

    /// Ends the current phone sessions. Paired phones can connect again.
    func disconnect() {
        for peer in peers.values { closeTransfers(peer) }
        peers.removeAll()
        connectedPhone = nil
    }

    private static func loadPhones() -> [PairedPhone] {
        guard let text = Keychain.read(keychainAccount), let data = text.data(using: .utf8) else { return [] }
        return (try? JSONDecoder().decode([PairedPhone].self, from: data)) ?? []
    }

    /// Pairing secrets stay in the login keychain.
    private func savePhones(_ list: [PairedPhone]) {
        phones = list
        if let data = try? JSONEncoder().encode(list), let text = String(data: data, encoding: .utf8) {
            Keychain.save(text, account: Self.keychainAccount)
        }
    }

    // MARK: - Relay

    private func connect() {
        guard settings.remoteAccess, let url = RemoteProtocol.roomURL(relay: RemoteProtocol.relay, laptopId: settings.remoteLaptopId) else { return }
        let current = generation
        status = "Connecting…"
        let session = URLSession(configuration: .default)
        let task = session.webSocketTask(with: url)
        task.maximumMessageSize = 2 << 20
        self.session = session
        socket = task
        task.resume()
        receive(task, generation: current)
        // There's no "opened" callback before macOS 12; the first ping tells us it's up.
        task.sendPing { [weak self] error in
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard let self, self.generation == current else { return }
                    if error == nil {
                        self.retry = 1
                        self.online = true
                        self.status = "On: your paired phones can connect"
                    }
                }
            }
        }
        keepAlive(task, generation: current)
    }

    private func keepAlive(_ task: URLSessionWebSocketTask, generation current: Int) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 20) { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.generation == current, self.socket === task else { return }
                self.checkAlive(task, generation: current)
                self.keepAlive(task, generation: current)
            }
        }
    }

    /// After sleep or a network change the old connection can stay silently dead: reconnect
    /// when the relay doesn't answer a ping.
    private func checkAlive(_ task: URLSessionWebSocketTask, generation current: Int) {
        let sent = Date()
        task.sendPing { [weak self] error in
            guard error == nil else { return }
            DispatchQueue.main.async {
                MainActor.assumeIsolated { self?.lastPong = Date() }
            }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 10) { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.generation == current, self.socket === task, self.lastPong < sent else { return }
                self.connectionLost(generation: current)
            }
        }
    }

    private func receive(_ task: URLSessionWebSocketTask, generation current: Int) {
        task.receive { [weak self] result in
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard let self, self.generation == current else { return }
                    switch result {
                    case .success(.data(let data)):
                        self.handle(data)
                        self.receive(task, generation: current)
                    case .success:
                        self.receive(task, generation: current)
                    case .failure:
                        self.connectionLost(generation: current)
                    }
                }
            }
        }
    }

    private func connectionLost(generation current: Int) {
        guard generation == current, settings.remoteAccess else { return }
        socket?.cancel(with: .goingAway, reason: nil)
        socket = nil
        disconnect()
        online = false
        status = "Can't reach the relay. Trying again…"
        let wait = retry
        retry = min(retry * 2, 30)
        DispatchQueue.main.asyncAfter(deadline: .now() + wait) { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.generation == current else { return }
                self.generation += 1
                self.connect()
            }
        }
    }

    private func send(_ peer: Peer, type: UInt8, payload: Data) {
        guard let socket,
              let message = RemoteProtocol.seal(key: peer.key, phoneId: peer.phoneId, direction: RemoteProtocol.toPhone,
                                                type: type, session: peer.session.token, seq: peer.session.nextSeq(), payload: payload)
        else { return }
        socket.send(.data(message)) { _ in }
    }

    private func sendJSON(_ peer: Peer, _ object: [String: Any]) {
        guard let data = try? JSONSerialization.data(withJSONObject: object) else { return }
        send(peer, type: RemoteProtocol.typeJSON, payload: data)
    }

    private func handle(_ data: Data) {
        guard data.count > 16 else { return }
        let rawId = data.prefix(16)
        let phoneId = RemoteProtocol.b64url(rawId)
        var peer = peers[phoneId]
        var message = peer.flatMap { RemoteProtocol.open(key: $0.key, message: data, direction: RemoteProtocol.toLaptop) }

        if message == nil {
            // A paired phone starting a new session, or a new phone using a pairing code.
            if let phone = phones.first(where: { $0.phoneId == phoneId }), let secret = RemoteProtocol.fromB64url(phone.secret) {
                let key = RemoteProtocol.key(secret)
                message = RemoteProtocol.open(key: key, message: data, direction: RemoteProtocol.toLaptop)
                if message != nil { peer = Peer(phone: phone, key: key, phoneId: Data(rawId)) }
            } else {
                for candidate in pending where candidate.expires > Date() {
                    let key = RemoteProtocol.key(candidate.secret)
                    guard let opened = RemoteProtocol.open(key: key, message: data, direction: RemoteProtocol.toLaptop) else { continue }
                    guard opened.type == RemoteProtocol.typeJSON, opened.json?["t"] as? String == "hello" else { return }
                    pending.removeAll { $0.secret == candidate.secret }
                    let phone = PairedPhone(phoneId: phoneId, secret: RemoteProtocol.b64url(candidate.secret),
                                            name: opened.json?["name"] as? String ?? "Phone", paired: Date())
                    savePhones(phones + [phone])
                    pairingCode = nil
                    message = opened
                    peer = Peer(phone: phone, key: key, phoneId: Data(rawId))
                    break
                }
            }
        }
        guard let message, let peer else { return }

        if message.type == RemoteProtocol.typeJSON, message.json?["t"] as? String == "hello" {
            // A new session: earlier messages can no longer be replayed into it.
            closeTransfers(peer)
            peer.session = RemoteSession()
            peer.lastSeen = Date()
            peers[phoneId] = peer
            let bounds = CGDisplayBounds(CGMainDisplayID())
            sendJSON(peer, ["t": "welcome", "name": Host.current().localizedName ?? "Mac", "os": "mac",
                            "width": Int(bounds.width), "height": Int(bounds.height)])
            connectedPhone = peer.phone.name
            return
        }
        guard peer.session.accept(message) else { return }
        peer.lastSeen = Date()
        switch message.type {
        case RemoteProtocol.typeJSON:
            if let json = message.json { handleJSON(peer, json) }
        case RemoteProtocol.typeChunk:
            if let chunk = RemoteProtocol.parseChunk(message.payload) { handleChunk(peer, chunk) }
        default:
            break
        }
    }

    private func handleJSON(_ peer: Peer, _ m: [String: Any]) {
        func number(_ key: String) -> Double? { (m[key] as? NSNumber)?.doubleValue }
        switch m["t"] as? String {
        case "screen":
            peer.screenOn = m["on"] as? Bool ?? false
            peer.maxWidth = Int(min(max(number("maxWidth") ?? 1600, 320), 3840))
            peer.quality = min(max(number("quality") ?? 0.6, 0.2), 0.9)
            peer.awaitingAck = false
            if peer.screenOn, !CGPreflightScreenCaptureAccess() {
                sendJSON(peer, ["t": "error", "message": "Allow NotchIsland in System Settings › Privacy & Security › Screen Recording on the Mac, then reopen NotchIsland. Already on? Click Fix Permissions in NotchIsland's Settings › Remote."])
            }
        case "ack":
            peer.awaitingAck = false
        case "pointer":
            guard requireControl(peer) else { return }
            MacInput.pointer(m["a"] as? String ?? "", x: number("x"), y: number("y"), dx: number("dx") ?? 0, dy: number("dy") ?? 0)
        case "key":
            guard requireControl(peer) else { return }
            if let text = m["text"] as? String {
                KeyboardTyper.type(text)
            } else if let key = m["key"] as? String {
                MacInput.key(key, mods: m["mods"] as? [String] ?? [])
            }
        case "media":
            MacInput.media(m["a"] as? String ?? "")
        case "slide":
            guard requireControl(peer) else { return }
            MacInput.key(m["a"] as? String == "previous" ? "left" : "right", mods: [])
        case "system":
            systemAction(peer, m["a"] as? String ?? "")
        case "ls":
            listFolder(peer, m["path"] as? String ?? "")
        case "get":
            startDownload(peer, id: UInt32(number("id") ?? 0), path: m["path"] as? String ?? "")
        case "fack":
            let id = UInt32(number("id") ?? 0)
            if let download = peer.downloads[id] {
                download.acked = UInt64(number("offset") ?? 0)
                pump(peer, id: id, download: download)
            }
        case "put":
            startUpload(peer, id: UInt32(number("id") ?? 0), name: m["name"] as? String ?? "file")
        case "done":
            finishUpload(peer, id: UInt32(number("id") ?? 0))
        case "bye":
            closeTransfers(peer)
            peers.removeValue(forKey: RemoteProtocol.b64url(peer.phoneId))
            connectedPhone = peers.values.first?.phone.name
        default:
            break
        }
    }

    /// Controlling the Mac needs Accessibility access.
    private func requireControl(_ peer: Peer) -> Bool {
        if AXIsProcessTrusted() { return true }
        sendJSON(peer, ["t": "error", "message": "Allow NotchIsland in System Settings › Privacy & Security › Accessibility on the Mac to control it. Already on? Click Fix Permissions in NotchIsland's Settings › Remote."])
        return false
    }

    // MARK: - Screen

    private func tick() {
        // Phones ping every 15 seconds; one that's gone quiet has closed the page.
        for (id, peer) in peers where Date().timeIntervalSince(peer.lastSeen) > 45 {
            closeTransfers(peer)
            peers.removeValue(forKey: id)
            connectedPhone = peers.values.first?.phone.name
        }
        for peer in peers.values where peer.screenOn && !peer.capturing {
            // A lost acknowledgement must not freeze the picture.
            if peer.awaitingAck, Date().timeIntervalSince(peer.lastFrame) < 3 { continue }
            peer.capturing = true
            let width = peer.maxWidth
            let quality = peer.quality
            captureQueue.async {
                let jpeg = ScreenCapture.jpeg(maxWidth: width, quality: quality)
                DispatchQueue.main.async {
                    MainActor.assumeIsolated {
                        peer.capturing = false
                        guard let jpeg, peer.screenOn else { return }
                        peer.awaitingAck = true
                        peer.lastFrame = Date()
                        self.send(peer, type: RemoteProtocol.typeFrame, payload: jpeg)
                    }
                }
            }
        }
    }

    // MARK: - System

    private func systemAction(_ peer: Peer, _ action: String) {
        switch action {
        case "lock":
            // ⌃⌘Q locks the Mac.
            MacInput.key("q", mods: ["ctrl", "cmd"])
        case "sleep":
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
                let process = Process()
                process.executableURL = URL(fileURLWithPath: "/usr/bin/pmset")
                process.arguments = ["sleepnow"]
                try? process.run()
            }
        case "brightnessup":
            MacInput.special(2)
        case "brightnessdown":
            MacInput.special(3)
        default:
            break
        }
    }

    // MARK: - Files

    private func listFolder(_ peer: Peer, _ path: String) {
        let folder = path.isEmpty ? home : path
        var isFolder: ObjCBool = false
        guard RemoteProtocol.isInside(root: home, path: folder),
              FileManager.default.fileExists(atPath: folder, isDirectory: &isFolder), isFolder.boolValue
        else {
            sendJSON(peer, ["t": "error", "message": "That folder can't be opened. Remote Access only shows your home folder."])
            return
        }
        let url = URL(fileURLWithPath: folder)
        let keys: [URLResourceKey] = [.isDirectoryKey, .fileSizeKey, .contentModificationDateKey, .isPackageKey]
        guard let contents = try? FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: keys, options: [.skipsHiddenFiles]) else {
            sendJSON(peer, ["t": "error", "message": "macOS didn't allow reading that folder. Allow NotchIsland under Privacy & Security › Files and Folders."])
            return
        }
        let items: [[String: Any]] = contents.prefix(2000).compactMap { item in
            let values = try? item.resourceValues(forKeys: Set(keys))
            let dir = (values?.isDirectory ?? false) && !(values?.isPackage ?? false)
            return ["name": item.lastPathComponent, "dir": dir, "size": values?.fileSize ?? 0,
                    "modified": Int(values?.contentModificationDate?.timeIntervalSince1970 ?? 0)]
        }.sorted {
            let a = $0["dir"] as? Bool ?? false, b = $1["dir"] as? Bool ?? false
            if a != b { return a }
            return ($0["name"] as? String ?? "").localizedStandardCompare($1["name"] as? String ?? "") == .orderedAscending
        }
        let standard = url.standardizedFileURL.path
        let atHome = standard == URL(fileURLWithPath: home).standardizedFileURL.path
        let parent: Any = atHome ? NSNull() : url.deletingLastPathComponent().path
        sendJSON(peer, ["t": "ls", "path": standard, "parent": parent, "items": items])
    }

    private func startDownload(_ peer: Peer, id: UInt32, path: String) {
        guard RemoteProtocol.isInside(root: home, path: path), let handle = FileHandle(forReadingAtPath: path),
              let size = (try? FileManager.default.attributesOfItem(atPath: path)[.size] as? NSNumber)?.uint64Value
        else {
            sendJSON(peer, ["t": "error", "message": "That file can't be downloaded."])
            return
        }
        let download = Download(handle: handle, size: size)
        peer.downloads[id] = download
        sendJSON(peer, ["t": "file", "id": id, "name": (path as NSString).lastPathComponent, "size": size])
        pump(peer, id: id, download: download)
    }

    /// Keeps up to four chunks on the way to the phone.
    private func pump(_ peer: Peer, id: UInt32, download: Download) {
        let window = UInt64(RemoteProtocol.chunkSize * 4)
        while download.sent < download.size, download.sent - download.acked < window {
            let data = download.handle.readData(ofLength: RemoteProtocol.chunkSize)
            if data.isEmpty { break }
            send(peer, type: RemoteProtocol.typeChunk, payload: RemoteProtocol.chunkPayload(id: id, offset: download.sent, data: data))
            download.sent += UInt64(data.count)
        }
        if download.acked >= download.size {
            download.handle.closeFile()
            peer.downloads.removeValue(forKey: id)
            sendJSON(peer, ["t": "done", "id": id])
        }
    }

    private var downloadsFolder: String {
        FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first?.path ?? home + "/Downloads"
    }

    private func startUpload(_ peer: Peer, id: UInt32, name: String) {
        let folder = downloadsFolder
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        let path = (folder as NSString).appendingPathComponent(RemoteProtocol.uniqueName(folder: folder, name: name) + ".part")
        guard FileManager.default.createFile(atPath: path, contents: nil), let handle = FileHandle(forWritingAtPath: path) else {
            sendJSON(peer, ["t": "error", "message": "The file couldn't be saved in Downloads."])
            return
        }
        peer.uploads[id] = Upload(handle: handle, path: path)
    }

    private func handleChunk(_ peer: Peer, _ chunk: (id: UInt32, offset: UInt64, data: Data)) {
        guard let upload = peer.uploads[chunk.id], chunk.offset == upload.received else { return }
        upload.handle.write(chunk.data)
        upload.received += UInt64(chunk.data.count)
        sendJSON(peer, ["t": "fack", "id": chunk.id, "offset": upload.received])
    }

    private func finishUpload(_ peer: Peer, id: UInt32) {
        guard let upload = peer.uploads.removeValue(forKey: id) else { return }
        upload.handle.closeFile()
        let folder = downloadsFolder
        let name = RemoteProtocol.uniqueName(folder: folder, name: ((upload.path as NSString).lastPathComponent as NSString).deletingPathExtension)
        try? FileManager.default.moveItem(atPath: upload.path, toPath: (folder as NSString).appendingPathComponent(name))
        sendJSON(peer, ["t": "saved", "id": id, "name": name])
    }

    private func closeTransfers(_ peer: Peer) {
        for download in peer.downloads.values { download.handle.closeFile() }
        peer.downloads.removeAll()
        for upload in peer.uploads.values {
            upload.handle.closeFile()
            try? FileManager.default.removeItem(atPath: upload.path)
        }
        peer.uploads.removeAll()
        peer.screenOn = false
    }
}

/// Screen Recording and Accessibility access. macOS ties both to the app's signature, so an
/// update signed differently is refused while System Settings still shows it as allowed.
enum RemotePermissions {
    private static let checkedBuildKey = "remotePermissionsCheckedBuild"

    static func request() {
        _ = CGRequestScreenCaptureAccess()
        let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(options)
    }

    /// Once per version: clears entries left by an earlier version, so macOS can ask again.
    static func repairAfterUpdate() {
        guard let build = Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String,
              UserDefaults.standard.string(forKey: checkedBuildKey) != build else { return }
        UserDefaults.standard.set(build, forKey: checkedBuildKey)
        clearRefused()
    }

    /// Clears NotchIsland's own refused entries. Access that works is left alone.
    static func clearRefused() {
        if !CGPreflightScreenCaptureAccess() { reset("ScreenCapture") }
        if !AXIsProcessTrusted() { reset("Accessibility") }
    }

    private static func reset(_ service: String) {
        guard let bundleId = Bundle.main.bundleIdentifier else { return }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/tccutil")
        process.arguments = ["reset", service, bundleId]
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        guard (try? process.run()) != nil else { return }
        process.waitUntilExit()
    }
}

/// Pictures of the main display, as JPEG.
enum ScreenCapture {
    private typealias CreateImage = @convention(c) (UInt32) -> Unmanaged<CGImage>?
    /// CGDisplayCreateImage is hidden from the newest SDK but still works on every macOS
    /// NotchIsland supports, so it's looked up at run time.
    private static let createImage: CreateImage? = {
        guard let symbol = dlsym(UnsafeMutableRawPointer(bitPattern: -2), "CGDisplayCreateImage") else { return nil }
        return unsafeBitCast(symbol, to: CreateImage.self)
    }()

    static func jpeg(maxWidth: Int, quality: Double) -> Data? {
        guard let image = capture() else { return nil }
        let scale = min(1, Double(maxWidth) / Double(image.width))
        let width = max(1, Int(Double(image.width) * scale))
        let height = max(1, Int(Double(image.height) * scale))
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { return nil }
        context.interpolationQuality = .medium
        context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        drawCursor(context, imageSize: CGSize(width: width, height: height))
        guard let scaled = context.makeImage() else { return nil }
        let rep = NSBitmapImageRep(cgImage: scaled)
        let data = rep.representation(using: .jpeg, properties: [.compressionFactor: quality])
        // The relay takes messages up to 1 MiB: try again smaller if needed.
        if let data, data.count > 900_000, maxWidth > 640 { return jpeg(maxWidth: maxWidth * 3 / 4, quality: max(0.3, quality - 0.1)) }
        return data
    }

    private static func capture() -> CGImage? {
        createImage?(CGMainDisplayID())?.takeRetainedValue()
    }

    /// The pointer isn't part of the picture; draw a simple one so the phone shows where it is.
    private static func drawCursor(_ context: CGContext, imageSize: CGSize) {
        let bounds = CGDisplayBounds(CGMainDisplayID())
        guard let location = CGEvent(source: nil)?.location, bounds.contains(location) else { return }
        let x = (location.x - bounds.minX) / bounds.width * imageSize.width
        let y = imageSize.height - (location.y - bounds.minY) / bounds.height * imageSize.height
        let size = max(12, imageSize.width / 90)
        let path = CGMutablePath()
        path.move(to: CGPoint(x: x, y: y))
        path.addLine(to: CGPoint(x: x, y: y - size * 1.4))
        path.addLine(to: CGPoint(x: x + size * 0.4, y: y - size * 1.05))
        path.addLine(to: CGPoint(x: x + size, y: y - size))
        path.closeSubpath()
        context.addPath(path)
        context.setFillColor(CGColor(gray: 0, alpha: 1))
        context.setStrokeColor(CGColor(gray: 1, alpha: 1))
        context.setLineWidth(max(1.5, size / 8))
        context.drawPath(using: .fillStroke)
    }
}

/// Mouse, keyboard and media keys, as if used on this Mac. Needs Accessibility access.
enum MacInput {
    private static var buttonDown = false

    private static var screen: CGRect { CGDisplayBounds(CGMainDisplayID()) }

    private static func current() -> CGPoint { CGEvent(source: nil)?.location ?? .zero }

    private static func post(_ type: CGEventType, at point: CGPoint, button: CGMouseButton = .left, clicks: Int64 = 1) {
        let event = CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: point, mouseButton: button)
        event?.setIntegerValueField(.mouseEventClickState, value: clicks)
        event?.post(tap: .cghidEventTap)
    }

    static func pointer(_ action: String, x: Double?, y: Double?, dx: Double, dy: Double) {
        var point = current()
        if let x, let y {
            point = CGPoint(x: screen.minX + min(max(x, 0), 1) * (screen.width - 1), y: screen.minY + min(max(y, 0), 1) * (screen.height - 1))
            post(buttonDown ? .leftMouseDragged : .mouseMoved, at: point)
        }
        switch action {
        case "moveby":
            let next = CGPoint(x: min(max(point.x + dx, screen.minX), screen.maxX - 1), y: min(max(point.y + dy, screen.minY), screen.maxY - 1))
            post(buttonDown ? .leftMouseDragged : .mouseMoved, at: next)
        case "down":
            buttonDown = true
            post(.leftMouseDown, at: point)
        case "up":
            buttonDown = false
            post(.leftMouseUp, at: point)
        case "click":
            post(.leftMouseDown, at: point)
            post(.leftMouseUp, at: point)
        case "double":
            post(.leftMouseDown, at: point)
            post(.leftMouseUp, at: point)
            post(.leftMouseDown, at: point, clicks: 2)
            post(.leftMouseUp, at: point, clicks: 2)
        case "right":
            post(.rightMouseDown, at: point, button: .right)
            post(.rightMouseUp, at: point, button: .right)
        case "scroll":
            CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 2,
                    wheel1: Int32(-dy.rounded()), wheel2: Int32(-dx.rounded()), wheel3: 0)?.post(tap: .cghidEventTap)
        default:
            break
        }
    }

    private static let keys: [String: CGKeyCode] = [
        "enter": 36, "tab": 48, "space": 49, "backspace": 51, "escape": 53, "delete": 117,
        "home": 115, "end": 119, "pageup": 116, "pagedown": 121,
        "left": 123, "right": 124, "down": 125, "up": 126,
        "a": 0, "s": 1, "d": 2, "f": 3, "h": 4, "g": 5, "z": 6, "x": 7, "c": 8, "v": 9, "b": 11, "q": 12,
        "w": 13, "e": 14, "r": 15, "y": 16, "t": 17, "1": 18, "2": 19, "3": 20, "4": 21, "6": 22, "5": 23,
        "9": 25, "7": 26, "8": 28, "0": 29, "o": 31, "u": 32, "i": 34, "p": 35, "l": 37, "j": 38, "k": 40,
        "n": 45, "m": 46,
    ]

    static func key(_ name: String, mods: [String]) {
        guard let code = keys[name.lowercased()] else { return }
        var flags: CGEventFlags = []
        if mods.contains("cmd") { flags.insert(.maskCommand) }
        if mods.contains("ctrl") { flags.insert(.maskControl) }
        if mods.contains("alt") { flags.insert(.maskAlternate) }
        if mods.contains("shift") { flags.insert(.maskShift) }
        for down in [true, false] {
            let event = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: down)
            event?.flags = flags
            event?.post(tap: .cghidEventTap)
        }
    }

    static func media(_ action: String) {
        // NX_KEYTYPE_* values for the media keys.
        let key: Int32? = ["playpause": 16, "next": 17, "previous": 18, "volumeup": 0, "volumedown": 1, "mute": 7][action]
        if let key { special(key) }
    }

    /// Presses a media or brightness key (an NX_KEYTYPE value).
    static func special(_ key: Int32) {
        for down in [true, false] {
            let flags = NSEvent.ModifierFlags(rawValue: down ? 0xA00 : 0xB00)
            let data1 = Int((key << 16) | ((down ? 0xA : 0xB) << 8))
            let event = NSEvent.otherEvent(with: .systemDefined, location: .zero, modifierFlags: flags, timestamp: 0,
                                           windowNumber: 0, context: nil, subtype: 8, data1: data1, data2: -1)
            event?.cgEvent?.post(tap: .cghidEventTap)
        }
    }
}
