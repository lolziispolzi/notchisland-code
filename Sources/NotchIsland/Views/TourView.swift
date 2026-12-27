import SwiftUI

/// What someone sees the first time they start NotchIsland: four short steps, guided by Blot.
struct TourView: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject var remote: RemoteAccessService
    @ObservedObject private var launchAtLogin = LaunchAtLogin.shared
    /// Closes the window. True when the last step was reached.
    let finish: (Bool) -> Void

    @State private var step = 0
    private static let lastStep = 3

    init(settings: AppSettings, remote: RemoteAccessService, finish: @escaping (Bool) -> Void) {
        self.settings = settings
        self.remote = remote
        self.finish = finish
    }

    var body: some View {
        VStack(spacing: 0) {
            BlotView(happy: step == Self.lastStep, width: 380)
                .frame(maxWidth: .infinity)
                .frame(height: 190, alignment: .top)
                .background(Color(red: 1, green: 0.553, blue: 0.471))
            VStack(alignment: .leading, spacing: 10) {
                content
                Spacer(minLength: 0)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .padding(EdgeInsets(top: 22, leading: 28, bottom: 0, trailing: 28))
            footer
        }
        .font(.system(size: 14))
        .frame(width: 560, height: 610)
    }

    @ViewBuilder
    private var content: some View {
        if step == 0 {
            heading("Hi, I'm Blot")
            text("I live in your island, at the notch or the top center of your screen.")
            text(settings.openOnHover
                ? "Move the pointer to the island to open it. Move away to close it."
                : "Click the island to open it. Move away to close it.")
            text("While it's closed, it shows what's happening: music, a live score, your next event or a timer.")
            text("Drag a file onto it to keep the file handy.")
        } else if step == 1 {
            heading("Pick your widgets")
            text("Each one is a tab in the island. You can change this any time in Settings › Layout.")
            HStack(alignment: .top, spacing: 24) {
                widgets(Array(settings.widgetOrder.prefix(half)))
                widgets(Array(settings.widgetOrder.dropFirst(half)))
            }
        } else if step == 2 {
            heading("What macOS will ask")
            text("macOS asks the first time a widget needs something. Say no to any of them, and the rest still works.")
            reason("Control Spotify or Music", "to show and control what's playing")
            reason("Location", "for the weather where you are; you can pick a city instead")
            reason("Calendars", "to show your events and add new ones")
            Toggle("Use my location for the weather", isOn: $settings.useCurrentLocation)
            Toggle("Start NotchIsland when I log in", isOn: Binding(
                get: { launchAtLogin.isEnabled },
                set: { launchAtLogin.set($0) }
            ))
            Toggle("Install updates automatically", isOn: $settings.autoUpdate)
        } else {
            phone
        }
    }

    @ViewBuilder
    private var phone: some View {
        heading("Bring your phone")
        text("Control this Mac from your iPhone or Android phone, and move files both ways. It's off until you pair a phone.")
        if let code = remote.pairingCode {
            HStack(spacing: 18) {
                Image(nsImage: code)
                    .interpolation(.none)
                    .resizable()
                    .frame(width: 170, height: 170)
                text("Scan this with your phone's camera, then open the link. The code works once, for 10 minutes. Anyone who scans it can use this Mac, so don't share it.")
            }
        } else {
            Button("Pair a Phone…") { remote.startPairing() }
            text("macOS then asks for Screen Recording and Accessibility access, so the phone can see and control the screen.")
        }
    }

    private var footer: some View {
        ZStack {
            HStack(spacing: 6) {
                ForEach(0...Self.lastStep, id: \.self) { index in
                    Circle()
                        .fill(Color.primary.opacity(index == step ? 1 : 0.25))
                        .frame(width: 8, height: 8)
                }
            }
            HStack {
                Button(step == 0 ? "Skip" : "Back") {
                    if step == 0 { finish(false) } else { step -= 1 }
                }
                Spacer()
                Button(step == Self.lastStep ? "Done" : "Next") {
                    if step == Self.lastStep { finish(true) } else { step += 1 }
                }
                .compatDefaultAction()
            }
        }
        .padding(EdgeInsets(top: 12, leading: 28, bottom: 20, trailing: 28))
    }

    private var half: Int { (settings.widgetOrder.count + 1) / 2 }

    private func widgets(_ list: [WidgetKind]) -> some View {
        VStack(alignment: .leading, spacing: 9) {
            ForEach(list) { widget in
                Toggle(widget.title, isOn: Binding(
                    get: { settings.isVisible(widget) },
                    set: { settings.setVisible(widget, $0) }
                ))
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func heading(_ title: String) -> some View {
        Text(title).font(.system(size: 28, weight: .bold))
    }

    private func text(_ body: String) -> some View {
        Text(body).fixedSize(horizontal: false, vertical: true)
    }

    private func reason(_ title: String, _ why: String) -> some View {
        (Text(title).fontWeight(.semibold) + Text(": \(why)")).fixedSize(horizontal: false, vertical: true)
    }
}
