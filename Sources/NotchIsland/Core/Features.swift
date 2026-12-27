import Foundation

// Logic shared with the Windows and Android apps: island themes, shortcuts, meeting
// links, the timer, score alerts, clipboard history, system numbers and Claude.

// MARK: - Themes

enum IslandTheme: String, CaseIterable, Identifiable, Codable {
    case black, album, midnight, graphite, aurora, sunset

    var id: String { rawValue }

    var title: String {
        switch self {
        case .black: "Black"
        case .album: "Album color"
        case .midnight: "Midnight"
        case .graphite: "Graphite"
        case .aurora: "Aurora"
        case .sunset: "Sunset"
        }
    }

    /// Top and bottom colors of the island's gradient ("#RRGGBB"). Album uses the artwork's color.
    func colors(albumHex: String? = nil) -> (top: String, bottom: String) {
        switch self {
        case .black: ("#000000", "#000000")
        case .album: ("#000000", Self.darken(albumHex ?? "#30D158", by: 0.45))
        case .midnight: ("#05070F", "#14204A")
        case .graphite: ("#141416", "#34343A")
        case .aurora: ("#03100D", "#0E4A3C")
        case .sunset: ("#120608", "#5A1F2A")
        }
    }

    /// Mixes a color toward black, so text stays readable on it.
    static func darken(_ hex: String, by amount: Double) -> String {
        let c = HexColor.parse(hex) ?? (r: 48 / 255, g: 209 / 255, b: 88 / 255)
        func d(_ v: CGFloat) -> Int { Int((Double(v) * 255 * (1 - amount)).rounded()) }
        return String(format: "#%02X%02X%02X", d(c.r), d(c.g), d(c.b))
    }
}

// MARK: - Shortcuts

/// A button in the Shortcuts widget: opens a website, a link or an app.
struct IslandShortcut: Codable, Identifiable, Equatable {
    var id = UUID().uuidString
    var name: String
    /// A URL ("https://…", "spotify:") or a path to an app or file.
    var target: String

    var isWeb: Bool {
        let lower = target.lowercased()
        return lower.hasPrefix("http://") || lower.hasPrefix("https://")
    }

    /// "example.com" becomes "https://example.com", so a typed address works.
    static func normalizeTarget(_ target: String) -> String {
        let t = target.trimmingCharacters(in: .whitespacesAndNewlines)
        if t.isEmpty || t.hasPrefix("/") || t.hasPrefix("~") { return t }
        if t.range(of: "^[a-zA-Z][a-zA-Z0-9+.-]*:", options: .regularExpression) != nil { return t }
        return t.contains(".") && !t.contains(" ") ? "https://" + t : t
    }

    /// A name from the target when none is given: the site's host or the app's name.
    static func defaultName(_ target: String) -> String {
        if let url = URL(string: target), let host = url.host, !host.isEmpty {
            return host.hasPrefix("www.") ? String(host.dropFirst(4)) : host
        }
        let file = (target as NSString).lastPathComponent
        let name = (file as NSString).deletingPathExtension
        return name.isEmpty ? target : name
    }
}

// MARK: - Calendar meeting links

enum MeetingLink {
    private static let pattern = #"https://[A-Za-z0-9.-]*(zoom\.us/(j|my|s|w)/|meet\.google\.com/|teams\.microsoft\.com/l/meetup-join/|teams\.live\.com/meet/|webex\.com/(meet|join)/|[a-z0-9-]+\.webex\.com/|whereby\.com/|meet\.jit\.si/|chime\.aws/)[^\s<>"')\]]*"#

    /// The first video-call link (Zoom, Meet, Teams, Webex, Whereby, Jitsi, Chime) in the given texts.
    static func find(_ texts: String?...) -> String? {
        for case let text? in texts where !text.isEmpty {
            if let range = text.range(of: pattern, options: [.regularExpression, .caseInsensitive]) {
                return String(text[range]).trimmingCharacters(in: CharacterSet(charactersIn: ".,;"))
            }
        }
        return nil
    }

    /// "Zoom", "Meet", "Teams"… for the button.
    static func serviceName(_ url: String) -> String {
        let lower = url.lowercased()
        if lower.contains("zoom.us") { return "Zoom" }
        if lower.contains("meet.google") { return "Meet" }
        if lower.contains("teams.") { return "Teams" }
        if lower.contains("webex") { return "Webex" }
        if lower.contains("whereby") { return "Whereby" }
        if lower.contains("jit.si") { return "Jitsi" }
        return "Call"
    }
}

// MARK: - Timer, stopwatch and focus

enum TimerMode: String, CaseIterable, Identifiable {
    case timer, stopwatch, focus

    var id: String { rawValue }
    var title: String { rawValue.capitalized }
}

enum FocusPhase { case work, rest }

/// The timer widget's state. Pure: every change returns a new state, and the time left is
/// computed from the clock, so it stays right while the Mac is busy or asleep.
struct TimerState: Equatable {
    var mode: TimerMode = .timer
    var running = false
    /// Length of the current countdown in seconds (Timer and Focus).
    var duration: Double = 300
    var startedAt: Date?
    /// Time counted before the current run (pauses).
    var banked: Double = 0
    var phase: FocusPhase = .work
    /// Completed focus sessions.
    var sessions = 0

    var countsDown: Bool { mode != .stopwatch }
    var isIdle: Bool { !running && banked == 0 }

    func elapsed(at now: Date) -> Double {
        banked + (running ? max(0, now.timeIntervalSince(startedAt ?? now)) : 0)
    }

    func remaining(at now: Date) -> Double { max(0, duration - elapsed(at: now)) }

    func progress(at now: Date) -> Double {
        countsDown && duration > 0 ? min(max(elapsed(at: now) / duration, 0), 1) : 0
    }

    /// Time left for countdowns, time elapsed for the stopwatch.
    func display(at now: Date) -> String {
        Self.clock(countsDown ? remaining(at: now).rounded(.up) : elapsed(at: now).rounded(.down))
    }

    /// "3:05" or "1:02:03".
    static func clock(_ seconds: Double) -> String {
        guard seconds.isFinite, seconds > 0 else { return "0:00" }
        let total = Int(seconds)
        let hours = total / 3600, minutes = total % 3600 / 60, secs = total % 60
        return hours > 0 ? String(format: "%d:%02d:%02d", hours, minutes, secs) : String(format: "%d:%02d", minutes, secs)
    }

    func started(at now: Date) -> TimerState {
        guard !running else { return self }
        var next = self
        next.running = true
        next.startedAt = now
        return next
    }

    func paused(at now: Date) -> TimerState {
        guard running else { return self }
        var next = self
        next.banked = elapsed(at: now)
        next.running = false
        next.startedAt = nil
        return next
    }

    func reset() -> TimerState {
        var next = self
        next.running = false
        next.banked = 0
        next.startedAt = nil
        next.phase = .work
        return next
    }

    func with(mode: TimerMode, timerMinutes: Int, focusMinutes: Int) -> TimerState {
        TimerState(mode: mode, duration: Double(mode == .focus ? focusMinutes : timerMinutes) * 60, sessions: sessions)
    }

    func with(minutes: Int) -> TimerState {
        guard isIdle, countsDown else { return self }
        var next = self
        next.duration = Double(min(max(minutes, 1), 600)) * 60
        return next
    }

    /// Called on every tick. When a countdown reaches zero it returns what finished; Focus
    /// then switches between work and a break and keeps going.
    func tick(at now: Date, focusMinutes: Int, breakMinutes: Int) -> (state: TimerState, finished: String?) {
        guard running, countsDown, remaining(at: now) <= 0 else { return (self, nil) }
        if mode == .timer { return (reset(), "Time's up") }
        var next = self
        next.banked = 0
        next.startedAt = now
        if phase == .work {
            next.phase = .rest
            next.duration = Double(breakMinutes) * 60
            next.sessions += 1
            return (next, "Focus done: take a break")
        }
        next.phase = .work
        next.duration = Double(focusMinutes) * 60
        return (next, "Break's over: back to it")
    }
}

// MARK: - Score alerts

enum ScoreAlert {
    /// What to flash when a followed game changes: a score, kick-off or the final result.
    static func detect(before: Game?, after: Game?) -> String? {
        guard let before, let after, before.id == after.id else { return nil }
        func line(_ g: Game) -> String {
            "\(g.away.team.shortLabel) \(g.away.score ?? "0") – \(g.home.score ?? "0") \(g.home.team.shortLabel)"
        }
        if before.state == .pre, after.state == .live { return "Kick-off · " + line(after) }
        if before.state != .post, after.state == .post { return "Final · " + line(after) }
        if after.state == .live, before.home.score != after.home.score || before.away.score != after.away.score {
            let homeUp = (Double(after.home.score ?? "0") ?? 0) > (Double(before.home.score ?? "0") ?? 0)
            let scorer = homeUp ? after.home.team.shortLabel : after.away.team.shortLabel
            return "\(scorer) scores! · " + line(after)
        }
        return nil
    }
}

// MARK: - Clipboard history

struct ClipboardEntry: Identifiable, Equatable {
    let id = UUID()
    let text: String?
    let imagePNG: Data?
    let copiedAt: Date

    var preview: String {
        guard let text else { return "Image" }
        let flat = text.replacingOccurrences(of: "\n", with: " ")
        return flat.count > 120 ? String(flat.prefix(120)) + "…" : flat
    }
}

/// The last things you copied, newest first. Kept in memory only, never saved.
struct ClipboardHistory {
    static let capacity = 25
    private(set) var items: [ClipboardEntry] = []

    /// Adds a copy. Copying the same text again moves it to the top instead of repeating it.
    @discardableResult
    mutating func add(text: String?, imagePNG: Data?, at date: Date) -> Bool {
        let blank = text?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ?? true
        if blank && imagePNG == nil { return false }
        if let text, !blank {
            if items.first?.text == text { return false }
            items.removeAll { $0.text == text }
        }
        items.insert(ClipboardEntry(text: blank ? nil : text, imagePNG: imagePNG, copiedAt: date), at: 0)
        if items.count > Self.capacity { items.removeLast(items.count - Self.capacity) }
        return true
    }

    mutating func remove(_ id: UUID) { items.removeAll { $0.id == id } }
    mutating func clear() { items.removeAll() }
}

// MARK: - System numbers

enum SystemFormat {
    /// "1.2 MB/s", "350 KB/s".
    static func rate(_ bytesPerSecond: Double) -> String {
        let units = ["B/s", "KB/s", "MB/s", "GB/s"]
        var value = max(0, bytesPerSecond)
        var unit = 0
        while value >= 1000, unit < units.count - 1 { value /= 1024; unit += 1 }
        return unit == 0 ? String(format: "%.0f %@", value, units[unit]) : "\(trim(value)) \(units[unit])"
    }

    /// "7.8 GB".
    static func size(_ bytes: Double) -> String {
        let units = ["B", "KB", "MB", "GB", "TB"]
        var value = max(0, bytes)
        var unit = 0
        while value >= 1024, unit < units.count - 1 { value /= 1024; unit += 1 }
        return "\(trim(value)) \(units[unit])"
    }

    /// One decimal, without a trailing ".0".
    private static func trim(_ value: Double) -> String {
        let text = String(format: "%.1f", value)
        return text.hasSuffix(".0") ? String(text.dropLast(2)) : text
    }

    /// CPU use between two (idle, total) tick samples, 0…1.
    static func cpuUsage(idleBefore: UInt64, totalBefore: UInt64, idleAfter: UInt64, totalAfter: UInt64) -> Double {
        guard totalAfter > totalBefore else { return 0 }
        let total = Double(totalAfter - totalBefore)
        let idle = Double(idleAfter >= idleBefore ? idleAfter - idleBefore : 0)
        return min(max(1 - idle / total, 0), 1)
    }
}

// MARK: - Claude

/// A turn in the Ask Claude conversation.
struct ChatTurn: Identifiable, Equatable {
    let id = UUID()
    let fromUser: Bool
    let text: String
}

enum ClaudeError: LocalizedError, Equatable {
    case missingKey
    case refused
    case api(status: Int, message: String)
    case badResponse

    var errorDescription: String? {
        switch self {
        case .missingKey: "Add your Anthropic API key in Settings › Claude first."
        case .refused: "Claude declined to answer that one."
        case .api(let status, let message): "The Claude API returned \(status): \(message)"
        case .badResponse: "Claude's reply couldn't be read. Try again."
        }
    }
}

/// Ask Claude and lyrics translation with your own API key. Calls the Messages API over
/// HTTP (there is no official Swift SDK), on Claude Opus 5.5 with server-side fallbacks,
/// so a declined request is re-served by another model instead of failing.
enum ClaudeAssistant {
    static let askSystem = """
    You are Claude, answering inside NotchIsland, a small panel at the top of the user's Mac screen. \
    Keep answers short and direct: a few sentences or a short list. Use plain text, no Markdown headings or tables.
    """

    static func translateSystem(_ language: String) -> String {
        """
        Translate song lyrics into \(language). Return exactly one translation per numbered input line, in order, \
        without the numbers. Keep the meaning and tone; don't explain. If a line is already in that language, \
        or is a sound like "♪" or "oh", return it unchanged. An empty line stays empty.
        """
    }

    static let translationSchema: [String: Any] = [
        "type": "object",
        "properties": ["translations": ["type": "array", "items": ["type": "string"]]],
        "required": ["translations"],
        "additionalProperties": false,
    ]

    static func askBody(_ conversation: [ChatTurn]) -> [String: Any] {
        [
            "model": WallpaperDesigner.model,
            "max_tokens": 16000,
            "system": askSystem,
            "messages": conversation.suffix(20).map { ["role": $0.fromUser ? "user" : "assistant", "content": $0.text] },
            "output_config": ["effort": "low"],
            "fallbacks": "default",
        ]
    }

    static func translateBody(_ lines: [String], language: String) -> [String: Any] {
        let numbered = lines.enumerated().map { "\($0.offset + 1). \($0.element)" }.joined(separator: "\n")
        return [
            "model": WallpaperDesigner.model,
            "max_tokens": 16000,
            "system": translateSystem(language),
            "messages": [["role": "user", "content": numbered]],
            "output_config": ["effort": "low", "format": ["type": "json_schema", "schema": translationSchema]],
            "fallbacks": "default",
        ]
    }

    static func ask(_ conversation: [ChatTurn], apiKey: String?) async throws -> String {
        let text = try await send(askBody(conversation), apiKey: apiKey)
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { throw ClaudeError.badResponse }
        return trimmed
    }

    /// Translates lyric lines, one output line per input line.
    static func translate(_ lines: [String], into language: String, apiKey: String?) async throws -> [String] {
        let text = try await send(translateBody(lines, language: language), apiKey: apiKey)
        return try alignTranslations(text, count: lines.count)
    }

    /// Reads {"translations": [...]} and pads or trims it to the number of lines.
    static func alignTranslations(_ text: String, count: Int) throws -> [String] {
        guard let json = (try? JSONSerialization.jsonObject(with: Data(text.utf8))) as? [String: Any],
              let list = json["translations"] as? [Any]
        else { throw ClaudeError.badResponse }
        var result = list.map { $0 as? String ?? "" }
        while result.count < count { result.append("") }
        return Array(result.prefix(count))
    }

    /// The text of a Messages API response. Thinking blocks may come first.
    static func text(fromResponse data: Data) throws -> String {
        guard let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            throw ClaudeError.badResponse
        }
        if json["stop_reason"] as? String == "refusal" { throw ClaudeError.refused }
        let blocks = json["content"] as? [[String: Any]] ?? []
        let texts = blocks.filter { $0["type"] as? String == "text" }.compactMap { $0["text"] as? String }
        guard !texts.isEmpty else { throw ClaudeError.badResponse }
        return texts.joined(separator: "\n")
    }

    private static func send(_ body: [String: Any], apiKey: String?) async throws -> String {
        guard let apiKey, !apiKey.isEmpty else { throw ClaudeError.missingKey }
        var request = URLRequest(url: WallpaperDesigner.endpoint, timeoutInterval: 120)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "content-type")
        request.setValue(apiKey, forHTTPHeaderField: "x-api-key")
        request.setValue(WallpaperDesigner.apiVersion, forHTTPHeaderField: "anthropic-version")
        request.setValue(WallpaperDesigner.fallbackBeta, forHTTPHeaderField: "anthropic-beta")
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        let (data, response) = try await URLSession.shared.compatData(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard status == 200 else {
            let error = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
            let message = (error?["error"] as? [String: Any])?["message"] as? String ?? "Unknown error"
            throw ClaudeError.api(status: status, message: message)
        }
        return try text(fromResponse: data)
    }
}
