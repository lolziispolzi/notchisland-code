import AppKit
import Combine

/// Keeps NotchIsland up to date from the public downloads page: checks every few hours,
/// downloads the new version, replaces the app and relaunches it. With automatic updates
/// off, it asks first (in Settings and the menu bar menu).
@MainActor
final class UpdateService: ObservableObject {
    @Published private(set) var available: AvailableUpdate?
    @Published private(set) var status = ""
    @Published private(set) var isWorking = false

    /// True when restarting now wouldn't interrupt anything (the island is closed).
    var canRestartNow: () -> Bool = { true }

    private let settings: AppSettings
    private var timer: Timer?
    private var lastCheck = Date.distantPast

    init(settings: AppSettings) {
        self.settings = settings
        status = "You have NotchIsland \(Self.currentVersion)."
    }

    static var currentVersion: String {
        Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "dev"
    }

    /// Builds made outside a release (`swift run`, local builds) never update themselves.
    static var isReleaseBuild: Bool {
        Bundle.main.bundleURL.pathExtension == "app" && Updates.isNewer(currentVersion, than: "0.1.0")
    }

    func start() {
        guard Self.isReleaseBuild, timer == nil else { return }
        let timer = Timer(timeInterval: 30 * 60, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
        // First check a little after launch, so starting up stays quick.
        DispatchQueue.main.asyncAfter(deadline: .now() + 30) { [weak self] in
            MainActor.assumeIsolated { self?.tick() }
        }
    }

    private func tick() {
        if Date().timeIntervalSince(lastCheck) >= Updates.checkInterval {
            check(manual: false)
        } else if available != nil, settings.autoUpdate {
            install(automatic: true)
        }
    }

    func check(manual: Bool) {
        guard !isWorking else { return }
        isWorking = true
        if manual { status = "Checking for updates…" }
        var request = URLRequest(url: Updates.latestURL, timeoutInterval: 30)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue("NotchIsland-Updater (Mac)", forHTTPHeaderField: "User-Agent")
        Task {
            defer { isWorking = false }
            guard let (data, response) = try? await URLSession.shared.compatData(for: request),
                  (response as? HTTPURLResponse)?.statusCode == 200,
                  let update = Updates.parse(data)
            else {
                if manual { status = "Couldn't check for updates. Check your connection." }
                return
            }
            lastCheck = Date()
            guard Updates.isNewer(update.version, than: Self.currentVersion), update.macAsset != nil else {
                available = nil
                status = "NotchIsland \(Self.currentVersion) is the newest version."
                return
            }
            available = update
            status = "NotchIsland \(update.version) is available."
            if settings.autoUpdate {
                isWorking = false
                install(automatic: true)
            }
        }
    }

    /// Downloads the new version, then relaunches into it.
    func install(automatic: Bool) {
        guard let update = available, let asset = update.macAsset, !isWorking else { return }
        // Don't restart while you're using the island; try again later.
        if automatic, !canRestartNow() { return }
        let app = Bundle.main.bundleURL
        guard FileManager.default.isWritableFile(atPath: app.deletingLastPathComponent().path) else {
            status = "NotchIsland can't update itself in \(app.deletingLastPathComponent().path). Download \(update.version) from the downloads page instead."
            return
        }
        isWorking = true
        status = "Downloading NotchIsland \(update.version)…"
        Task {
            do {
                let newApp = try await Self.download(asset, version: update.version)
                status = "Installing NotchIsland \(update.version)…"
                try Self.relaunch(replacing: app, with: newApp)
                NSApp.terminate(nil)
            } catch {
                status = "The update couldn't be installed: \(error.localizedDescription)"
                isWorking = false
            }
        }
    }

    private struct UpdateError: LocalizedError {
        let errorDescription: String?
    }

    /// Downloads and unzips the new app into a temporary folder.
    private static func download(_ url: URL, version: String) async throws -> URL {
        let work = FileManager.default.temporaryDirectory.appendingPathComponent("NotchIsland-update-\(version)")
        try? FileManager.default.removeItem(at: work)
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
        var request = URLRequest(url: url, timeoutInterval: 600)
        request.setValue("NotchIsland-Updater (Mac)", forHTTPHeaderField: "User-Agent")
        let (data, response) = try await URLSession.shared.compatData(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw UpdateError(errorDescription: "The download failed.") }
        let zip = work.appendingPathComponent("NotchIsland.zip")
        try data.write(to: zip)
        let unzip = Process()
        unzip.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        unzip.arguments = ["-x", "-k", zip.path, work.path]
        try unzip.run()
        unzip.waitUntilExit()
        let app = work.appendingPathComponent("NotchIsland.app")
        guard unzip.terminationStatus == 0,
              Bundle(url: app)?.bundleIdentifier == Bundle.main.bundleIdentifier
        else { throw UpdateError(errorDescription: "The download isn't a NotchIsland app.") }
        return app
    }

    /// A small script waits for NotchIsland to quit, swaps in the new app and opens it.
    private static func relaunch(replacing app: URL, with newApp: URL) throws {
        let old = app.path + ".old"
        let script = """
        while kill -0 \(ProcessInfo.processInfo.processIdentifier) 2>/dev/null; do sleep 0.3; done
        rm -rf "\(old)"
        if mv "\(app.path)" "\(old)" && mv "\(newApp.path)" "\(app.path)"; then
          rm -rf "\(old)"
        else
          mv "\(old)" "\(app.path)" 2>/dev/null
        fi
        xattr -dr com.apple.quarantine "\(app.path)" 2>/dev/null
        open "\(app.path)"
        """
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sh")
        process.arguments = ["-c", script]
        try process.run()
    }
}
