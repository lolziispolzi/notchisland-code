import AppKit
import Combine

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private let settings = AppSettings.shared
    private let settingsWindow = SettingsWindowController()
    private let tourWindow = TourWindowController()
    private var viewModel: NotchViewModel?
    private var controller: NotchController?
    private var desktopLyrics: DesktopLyricsController?
    private var edgeGlow: EdgeGlowController?
    private var lockScreen: LockScreenController?
    private var statusItem: NSStatusItem?
    private var updateItem: NSMenuItem?
    private var cancellables = Set<AnyCancellable>()

    func applicationDidFinishLaunching(_ notification: Notification) {
        let viewModel = NotchViewModel(settings: settings)
        viewModel.openSettings = { [weak self] in self?.showSettings() }
        viewModel.showTour = { [weak self] in self?.showTour() }
        self.viewModel = viewModel
        controller = NotchController(viewModel: viewModel, settings: settings)
        desktopLyrics = DesktopLyricsController(viewModel: viewModel)
        let glow = EdgeGlowController(viewModel: viewModel)
        edgeGlow = glow
        let lock = LockScreenController(viewModel: viewModel, glow: glow)
        lockScreen = lock
        viewModel.previewLockScreen = { [weak lock] in lock?.preview() }

        setUpStatusItem()
        // Test and screenshot runs never update themselves.
        if !CommandLine.arguments.dropFirst().contains(where: { $0.hasPrefix("--") }) {
            viewModel.updater.start()
            viewModel.remote.start()
            if !settings.tourSeen { showTour() }
        }

        NotificationCenter.default.addObserver(
            self,
            selector: #selector(screensChanged),
            name: NSApplication.didChangeScreenParametersNotification,
            object: nil
        )
    }

    @objc private func screensChanged() {
        controller?.reposition()
        desktopLyrics?.update()
        edgeGlow?.update()
        lockScreen?.update()
    }

    @objc private func installUpdate() {
        viewModel?.updater.install(automatic: false)
    }

    @objc private func showSettings() {
        guard let viewModel else { return }
        settingsWindow.show(settings: settings, viewModel: viewModel)
    }

    /// The first-run tour. Also opened from Settings › General.
    private func showTour() {
        guard let viewModel else { return }
        tourWindow.show(settings: settings, viewModel: viewModel) { [weak self] in self?.controller?.showIsland() }
    }

    /// Menu bar icon for macOS 10.15, which has no SF Symbols: a small filled capsule.
    private static func capsuleIcon() -> NSImage {
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { rect in
            NSColor.black.setFill()
            NSBezierPath(roundedRect: NSRect(x: 2, y: 6, width: rect.width - 4, height: 7),
                         xRadius: 3.5, yRadius: 3.5).fill()
            return true
        }
        image.isTemplate = true
        return image
    }

    private func setUpStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage.symbol("capsule.fill", description: "NotchIsland") ?? Self.capsuleIcon()

        let menu = NSMenu()
        // Shown while a new version waits for you (with automatic updates off).
        let updateItem = NSMenuItem(title: "", action: #selector(installUpdate), keyEquivalent: "")
        updateItem.target = self
        updateItem.isHidden = true
        menu.addItem(updateItem)
        self.updateItem = updateItem
        let settingsItem = NSMenuItem(title: "Settings…", action: #selector(showSettings), keyEquivalent: ",")
        settingsItem.target = self
        menu.addItem(settingsItem)
        menu.addItem(.separator())
        menu.addItem(NSMenuItem(title: "Quit NotchIsland",
                                action: #selector(NSApplication.terminate(_:)),
                                keyEquivalent: "q"))
        item.menu = menu
        item.isVisible = settings.showMenuBarIcon
        statusItem = item

        settings.$showMenuBarIcon
            .sink { [weak self] visible in self?.statusItem?.isVisible = visible }
            .store(in: &cancellables)

        viewModel?.updater.$available
            .receive(on: DispatchQueue.main)
            .sink { [weak self] update in
                self?.updateItem?.title = update.map { "Update to NotchIsland \($0.version)…" } ?? ""
                self?.updateItem?.isHidden = update == nil
            }
            .store(in: &cancellables)
    }
}
