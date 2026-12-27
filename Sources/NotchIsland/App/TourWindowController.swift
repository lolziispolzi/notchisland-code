import AppKit
import SwiftUI

/// Hosts the first-run tour. Closing the window at any step counts as seen.
@MainActor
final class TourWindowController: NSObject, NSWindowDelegate {
    private var window: NSWindow?
    private var settings: AppSettings?
    private var remote: RemoteAccessService?
    private var hadRemoteAccess = false

    func show(settings: AppSettings, viewModel: NotchViewModel, openIsland: @escaping () -> Void) {
        if window == nil {
            self.settings = settings
            remote = viewModel.remote
            hadRemoteAccess = settings.remoteAccess
            let view = TourView(settings: settings, remote: viewModel.remote) { [weak self] completed in
                self?.window?.close()
                if completed { openIsland() }
            }
            let window = NSWindow(contentViewController: NSHostingController(rootView: view))
            window.title = "Welcome to NotchIsland"
            window.styleMask = [.titled, .closable]
            window.isReleasedWhenClosed = false
            window.delegate = self
            window.center()
            self.window = window
        }
        NSApp.activateCompat()
        window?.makeKeyAndOrderFront(nil)
    }

    func windowWillClose(_ notification: Notification) {
        remote?.cancelPairing()
        // Pairing turns Remote Access on. Without a phone, leave it off as before.
        if !hadRemoteAccess, remote?.phones.isEmpty == true { settings?.remoteAccess = false }
        settings?.tourSeen = true
        window = nil
    }
}
