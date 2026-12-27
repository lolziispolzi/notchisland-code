import AppKit
import AVFoundation
import SwiftUI

// MARK: - Timer

/// Timer, stopwatch and focus sessions (25 minutes of work, then a 5 minute break).
struct TimerWidgetView: View {
    @ObservedObject var timer: TimerService

    var body: some View {
        HStack(spacing: 16) {
            VStack(alignment: .leading, spacing: 4) {
                ForEach(TimerMode.allCases) { mode in
                    Button(action: { timer.setMode(mode) }) {
                        Text(mode.title)
                            .font(.system(size: 11.5, weight: .semibold))
                            .padding(.horizontal, 12)
                            .padding(.vertical, 5)
                            .frame(width: 96, alignment: .leading)
                            .background(Capsule().fill(Color.white.opacity(timer.state.mode == mode ? 0.18 : 0)))
                            .contentShape(Capsule())
                    }
                    .buttonStyle(PlainButtonStyle())
                }
            }

            Ticker(every: 0.25, paused: !timer.state.running) { context in
                let state = timer.state
                VStack(spacing: 6) {
                    Text(label(state))
                        .font(.system(size: 9.5, weight: .bold))
                        .foregroundColor(.white.opacity(0.45))
                    HStack(spacing: 10) {
                        if state.mode == .timer, state.isIdle {
                            Button("−") { timer.addMinutes(-1) }.buttonStyle(PillButtonStyle())
                        }
                        Text(state.display(at: context.date))
                            .font(.system(size: 38, weight: .semibold, design: .rounded))
                            .compatMonospacedDigit()
                        if state.mode == .timer, state.isIdle {
                            Button("+") { timer.addMinutes(1) }.buttonStyle(PillButtonStyle())
                        }
                    }
                    if state.countsDown {
                        GeometryReader { geometry in
                            ZStack(alignment: .leading) {
                                Capsule().fill(Color.white.opacity(0.15))
                                Capsule().fill(state.phase == .rest ? Color.green : Color.orange)
                                    .frame(width: geometry.size.width * CGFloat(state.progress(at: context.date)))
                            }
                        }
                        .frame(height: 4)
                        .padding(.horizontal, 20)
                    }
                    HStack(spacing: 8) {
                        Button(state.running ? "Pause" : state.isIdle ? "Start" : "Resume") { timer.startPause() }
                            .buttonStyle(PillButtonStyle())
                        Button("Reset") { timer.reset() }
                            .buttonStyle(PillButtonStyle())
                    }
                }
                .frame(maxWidth: .infinity)
            }
        }
    }

    private func label(_ state: TimerState) -> String {
        switch state.mode {
        case .focus:
            return (state.phase == .work ? "FOCUS" : "BREAK") + (state.sessions > 0 ? " · \(state.sessions) DONE" : "")
        case .stopwatch: return "STOPWATCH"
        case .timer: return "TIMER"
        }
    }
}

// MARK: - Shortcuts

/// One-click buttons for websites, links and apps.
struct ShortcutsWidgetView: View {
    @ObservedObject var vm: NotchViewModel
    @ObservedObject var settings: AppSettings
    @State private var adding = ""

    var body: some View {
        VStack(spacing: 8) {
            if settings.shortcuts.isEmpty {
                Text("Add websites and apps you open often.")
                    .font(.system(size: 12))
                    .foregroundColor(.white.opacity(0.55))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 8) {
                        ForEach(settings.shortcuts) { shortcut in
                            Button(action: { open(shortcut) }) {
                                VStack(spacing: 5) {
                                    icon(for: shortcut)
                                    Text(shortcut.name)
                                        .font(.system(size: 11))
                                        .lineLimit(1)
                                }
                                .frame(width: 76, height: 66)
                                .background(RoundedRectangle(cornerRadius: 12).fill(Color.white.opacity(0.08)))
                                .contentShape(RoundedRectangle(cornerRadius: 12))
                            }
                            .buttonStyle(PlainButtonStyle())
                            .contextMenu {
                                Button("Remove Shortcut") {
                                    settings.shortcuts.removeAll { $0.id == shortcut.id }
                                }
                            }
                        }
                    }
                }
                .frame(maxHeight: .infinity)
            }
            HStack(spacing: 6) {
                TextField("Website, e.g. github.com", text: $adding, onCommit: add)
                    .textFieldStyle(PlainTextFieldStyle())
                    .font(.system(size: 12))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 6)
                    .background(RoundedRectangle(cornerRadius: 9).fill(Color.white.opacity(0.08)))
                Button("App…", action: pickApp).buttonStyle(PillButtonStyle())
                Button("Add", action: add).buttonStyle(PillButtonStyle())
            }
        }
    }

    @ViewBuilder
    private func icon(for shortcut: IslandShortcut) -> some View {
        if !shortcut.isWeb, FileManager.default.fileExists(atPath: shortcut.target) {
            Image(nsImage: NSWorkspace.shared.icon(forFile: shortcut.target))
                .resizable()
                .frame(width: 28, height: 28)
        } else {
            SymbolImage(shortcut.isWeb ? "globe" : "app.fill")
                .font(.system(size: 20))
                .frame(height: 28)
        }
    }

    private func add() {
        let target = IslandShortcut.normalizeTarget(adding)
        guard !target.isEmpty else { return }
        settings.shortcuts.append(IslandShortcut(name: IslandShortcut.defaultName(target), target: target))
        adding = ""
    }

    private func pickApp() {
        let panel = NSOpenPanel()
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        panel.allowedFileTypes = ["app"]
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        NSApp.activateCompat()
        guard panel.runModal() == .OK, let url = panel.url else { return }
        settings.shortcuts.append(IslandShortcut(name: url.deletingPathExtension().lastPathComponent, target: url.path))
    }

    private func open(_ shortcut: IslandShortcut) {
        let url = shortcut.target.hasPrefix("/") ? URL(fileURLWithPath: shortcut.target) : URL(string: shortcut.target)
        if let url { NSWorkspace.shared.open(url) }
    }
}

// MARK: - Ask Claude

/// A short conversation with Claude, right from the island.
struct AskWidgetView: View {
    @ObservedObject var ask: AskService
    @State private var question = ""

    var body: some View {
        VStack(spacing: 6) {
            if ask.turns.isEmpty, !ask.busy, ask.error == nil {
                WidgetMessage(symbol: "sparkles", title: "Ask Claude anything",
                              message: "Uses your Anthropic API key from Settings › Claude.")
            } else {
                // Newest at the bottom: the list is flipped so it starts scrolled to the end.
                ScrollView(.vertical, showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 5) {
                        ForEach(ask.turns) { turn in
                            HStack {
                                if turn.fromUser { Spacer(minLength: 40) }
                                Text(turn.text)
                                    .font(.system(size: 12))
                                    .compatTextSelection()
                                    .fixedSize(horizontal: false, vertical: true)
                                    .padding(.horizontal, 9)
                                    .padding(.vertical, 5)
                                    .background(RoundedRectangle(cornerRadius: 10)
                                        .fill(turn.fromUser ? Color.blue.opacity(0.8) : Color.white.opacity(0.1)))
                                if !turn.fromUser { Spacer(minLength: 40) }
                            }
                        }
                        if ask.busy {
                            Text("Claude is thinking…").font(.system(size: 11)).foregroundColor(.white.opacity(0.55))
                        }
                        if let error = ask.error {
                            Text(error).font(.system(size: 11)).foregroundColor(.orange)
                        }
                    }
                    .rotationEffect(.degrees(180))
                    .scaleEffect(x: -1, y: 1)
                }
                .rotationEffect(.degrees(180))
                .scaleEffect(x: -1, y: 1)
            }
            HStack(spacing: 6) {
                TextField("Ask Claude…", text: $question, onCommit: send)
                    .textFieldStyle(PlainTextFieldStyle())
                    .font(.system(size: 12))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 6)
                    .background(RoundedRectangle(cornerRadius: 9).fill(Color.white.opacity(0.08)))
                Button(action: { ask.clear() }) { SymbolImage("trash") }
                    .buttonStyle(PlainButtonStyle())
                    .compatHelp("New conversation")
                Button(action: send) { SymbolImage("paperplane.fill") }
                    .buttonStyle(PlainButtonStyle())
                    .compatHelp("Send")
            }
        }
    }

    private func send() {
        ask.ask(question)
        question = ""
    }
}

// MARK: - Mirror

/// The camera, mirrored: check your hair before a call. Runs only while this tab shows.
struct MirrorWidgetView: View {
    @ObservedObject var mirror: MirrorService

    var body: some View {
        ZStack {
            CameraPreview(session: mirror.session)
            if let error = mirror.error {
                WidgetMessage(symbol: "camera.fill", title: "Mirror", message: error)
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: 14))
    }
}

/// AVFoundation's live preview, mirrored like a real mirror.
struct CameraPreview: NSViewRepresentable {
    let session: AVCaptureSession

    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        let layer = AVCaptureVideoPreviewLayer(session: session)
        layer.videoGravity = .resizeAspectFill
        layer.backgroundColor = NSColor.black.cgColor
        // Set the layer first, then turn layers on: the view then hosts the preview layer
        // directly and keeps it sized, instead of replacing it with its own.
        view.layer = layer
        view.wantsLayer = true
        Self.mirror(layer)
        return view
    }

    func updateNSView(_ nsView: NSView, context: Context) {
        // The connection only exists once the camera has an input.
        if let layer = nsView.layer as? AVCaptureVideoPreviewLayer { Self.mirror(layer) }
    }

    private static func mirror(_ layer: AVCaptureVideoPreviewLayer) {
        guard let connection = layer.connection, connection.isVideoMirroringSupported, !connection.isVideoMirrored else { return }
        connection.automaticallyAdjustsVideoMirroring = false
        connection.isVideoMirrored = true
    }
}

// MARK: - Clipboard

/// The last 25 things you copied. Click one to copy it again.
struct ClipboardWidgetView: View {
    @ObservedObject var clipboard: ClipboardService

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack {
                Text("RECENTLY COPIED · CLICK TO COPY AGAIN")
                    .font(.system(size: 9.5, weight: .bold))
                    .foregroundColor(.white.opacity(0.45))
                Spacer()
                Button(action: { clipboard.clear() }) { SymbolImage("trash") }
                    .buttonStyle(PlainButtonStyle())
                    .compatHelp("Clear history")
            }
            if clipboard.history.items.isEmpty {
                Text("Copy something and it shows up here. History stays in memory only and is never saved. Passwords from password managers are skipped.")
                    .font(.system(size: 11))
                    .foregroundColor(.white.opacity(0.55))
                    .multilineTextAlignment(.center)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView(.vertical, showsIndicators: false) {
                    VStack(spacing: 2) {
                        ForEach(clipboard.history.items) { entry in
                            Button(action: { clipboard.restore(entry) }) {
                                HStack(spacing: 8) {
                                    if let png = entry.imagePNG, let image = NSImage(data: png) {
                                        Image(nsImage: image).resizable().aspectRatio(contentMode: .fit).frame(height: 26)
                                    }
                                    Text(entry.preview)
                                        .font(.system(size: 12))
                                        .lineLimit(1)
                                    Spacer()
                                    Text(age(entry.copiedAt))
                                        .font(.system(size: 10))
                                        .foregroundColor(.white.opacity(0.45))
                                }
                                .padding(.horizontal, 8)
                                .padding(.vertical, 4)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(PlainButtonStyle())
                            .contextMenu {
                                Button("Remove") { clipboard.remove(entry) }
                            }
                        }
                    }
                }
            }
        }
    }

    private func age(_ date: Date) -> String {
        let seconds = Date().timeIntervalSince(date)
        if seconds < 60 { return "now" }
        if seconds < 3600 { return "\(Int(seconds / 60))m" }
        return "\(Int(seconds / 3600))h"
    }
}

// MARK: - System

/// CPU, memory, network and disk at a glance.
struct SystemWidgetView: View {
    @ObservedObject var monitor: SystemMonitorService

    var body: some View {
        HStack(spacing: 8) {
            StatGauge(title: "CPU", value: percent(monitor.cpu), detail: "", fraction: monitor.cpu, color: .blue)
            StatGauge(title: "MEMORY",
                  value: percent(monitor.memoryTotal > 0 ? monitor.memoryUsed / monitor.memoryTotal : 0),
                  detail: "\(SystemFormat.size(monitor.memoryUsed)) of \(SystemFormat.size(monitor.memoryTotal))",
                  fraction: monitor.memoryTotal > 0 ? monitor.memoryUsed / monitor.memoryTotal : 0, color: .purple)
            StatGauge(title: "NETWORK", value: "↓ " + SystemFormat.rate(monitor.download),
                  detail: "↑ " + SystemFormat.rate(monitor.upload), fraction: nil, color: .green)
            StatGauge(title: "DISK",
                  value: percent(monitor.diskTotal > 0 ? 1 - monitor.diskFree / monitor.diskTotal : 0),
                  detail: "\(SystemFormat.size(monitor.diskFree)) free",
                  fraction: monitor.diskTotal > 0 ? 1 - monitor.diskFree / monitor.diskTotal : 0, color: .orange)
        }
    }

    private func percent(_ value: Double) -> String { "\(Int((value * 100).rounded()))%" }

    private struct StatGauge: View {
        let title: String
        let value: String
        let detail: String
        let fraction: Double?
        let color: Color

        var body: some View {
            VStack(spacing: 6) {
                Text(title)
                    .font(.system(size: 9.5, weight: .bold))
                    .foregroundColor(.white.opacity(0.45))
                ZStack {
                    if let fraction {
                        Circle().stroke(Color.white.opacity(0.15), lineWidth: 6)
                        Circle()
                            .trim(from: 0, to: CGFloat(min(max(fraction, 0), 1)))
                            .stroke(color, style: StrokeStyle(lineWidth: 6, lineCap: .round))
                            .rotationEffect(.degrees(-90))
                    }
                    Text(value)
                        .font(.system(size: fraction == nil ? 11 : 13, weight: .semibold))
                        .compatMonospacedDigit()
                        .foregroundColor(fraction == nil ? color : .white)
                }
                .frame(width: 66, height: 66)
                Text(detail)
                    .font(.system(size: 10))
                    .foregroundColor(.white.opacity(0.55))
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity)
        }
    }
}

// MARK: - Dictation

/// Start and stop dictation. What you say is typed into the app you're using.
struct DictationWidgetView: View {
    @ObservedObject var dictation: DictationService
    @ObservedObject var settings: AppSettings

    var body: some View {
        VStack(spacing: 8) {
            Button(action: { dictation.toggle() }) {
                SymbolImage("mic.fill")
                    .font(.system(size: 22))
                    .frame(width: 56, height: 56)
                    .background(Circle().fill(dictation.isListening ? Color.red : Color.white.opacity(0.15)))
                    .contentShape(Circle())
            }
            .buttonStyle(PlainButtonStyle())
            Text(dictation.isListening ? "Listening…" : "Dictation")
                .font(.system(size: 13, weight: .semibold))
            Text(detail)
                .font(.system(size: 11))
                .foregroundColor(.white.opacity(0.55))
                .multilineTextAlignment(.center)
                .lineLimit(2)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var detail: String {
        if let error = dictation.error { return error }
        if dictation.isListening, !dictation.lastText.isEmpty { return "“\(dictation.lastText)”" }
        return settings.dictationHotkey
            ? "Click in any text field, then press ⌃⇧Space and talk. Press it again to stop."
            : "Click in any text field, then start dictation here and talk."
    }
}

// MARK: - Lock

/// Shown instead of a locked widget until you unlock with Touch ID or your password.
struct LockedWidgetView: View {
    @ObservedObject var vm: NotchViewModel

    var body: some View {
        VStack(spacing: 8) {
            SymbolImage("lock.fill")
                .font(.system(size: 22))
            Text("\(vm.tab.title) is locked")
                .font(.system(size: 13, weight: .semibold))
            Button("Unlock with Touch ID") { vm.unlock() }
                .buttonStyle(PillButtonStyle())
            if let error = vm.unlockError {
                Text(error)
                    .font(.system(size: 11))
                    .foregroundColor(.orange)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
