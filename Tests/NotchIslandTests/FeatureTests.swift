import XCTest
@testable import NotchIsland

final class FeatureTests: XCTestCase {
    private func game(_ state: Game.State, home: String?, away: String?, id: String = "g1") -> Game {
        Game(id: id, date: Date(timeIntervalSince1970: 0), state: state, detail: "",
             home: TeamSide(team: SavedTeam(id: "1", name: "Home", abbreviation: "HOM", logoURL: nil), score: home, isHome: true),
             away: TeamSide(team: SavedTeam(id: "2", name: "Away", abbreviation: "AWY", logoURL: nil), score: away, isHome: false))
    }

    func testFindsMeetingLinks() {
        XCTAssertEqual(MeetingLink.find(nil, "Join: https://us02web.zoom.us/j/123456789?pwd=abc."), "https://us02web.zoom.us/j/123456789?pwd=abc")
        XCTAssertEqual(MeetingLink.find("Room 4", "<https://meet.google.com/abc-defg-hij>"), "https://meet.google.com/abc-defg-hij")
        XCTAssertNil(MeetingLink.find("https://example.com/j/123", "no link"))
        XCTAssertEqual(MeetingLink.serviceName("https://teams.microsoft.com/l/meetup-join/x"), "Teams")
    }

    func testTimerCountsDownPausesAndFinishes() {
        let t0 = Date(timeIntervalSince1970: 1_000_000)
        var timer = TimerState().with(minutes: 1).started(at: t0)
        XCTAssertEqual(timer.display(at: t0.addingTimeInterval(30)), "0:30")
        timer = timer.paused(at: t0.addingTimeInterval(30))
        XCTAssertEqual(timer.display(at: t0.addingTimeInterval(600)), "0:30")
        timer = timer.started(at: t0.addingTimeInterval(600))
        XCTAssertNil(timer.tick(at: t0.addingTimeInterval(629), focusMinutes: 25, breakMinutes: 5).finished)
        let done = timer.tick(at: t0.addingTimeInterval(630), focusMinutes: 25, breakMinutes: 5)
        XCTAssertEqual(done.finished, "Time's up")
        XCTAssertTrue(done.state.isIdle)
    }

    func testFocusAlternatesWorkAndBreak() {
        let t0 = Date(timeIntervalSince1970: 0)
        let focus = TimerState().with(mode: .focus, timerMinutes: 5, focusMinutes: 25).started(at: t0)
        let rest = focus.tick(at: t0.addingTimeInterval(25 * 60), focusMinutes: 25, breakMinutes: 5)
        XCTAssertNotNil(rest.finished)
        XCTAssertEqual(rest.state.phase, .rest)
        XCTAssertEqual(rest.state.sessions, 1)
        XCTAssertEqual(rest.state.display(at: t0.addingTimeInterval(25 * 60)), "5:00")
        XCTAssertEqual(rest.state.tick(at: t0.addingTimeInterval(30 * 60), focusMinutes: 25, breakMinutes: 5).state.phase, .work)
    }

    func testStopwatchCountsUp() {
        let watch = TimerState().with(mode: .stopwatch, timerMinutes: 5, focusMinutes: 25).started(at: Date(timeIntervalSince1970: 0))
        XCTAssertEqual(watch.display(at: Date(timeIntervalSince1970: 65.7)), "1:05")
        XCTAssertNil(watch.tick(at: Date(timeIntervalSince1970: 18000), focusMinutes: 25, breakMinutes: 5).finished)
    }

    func testDetectsScoreChanges() {
        XCTAssertTrue(ScoreAlert.detect(before: game(.pre, home: nil, away: nil), after: game(.live, home: "0", away: "0"))?.hasPrefix("Kick-off") == true)
        XCTAssertEqual(ScoreAlert.detect(before: game(.live, home: "0", away: "0"), after: game(.live, home: "1", away: "0")),
                       "HOM scores! · AWY 0 – 1 HOM")
        XCTAssertTrue(ScoreAlert.detect(before: game(.live, home: "1", away: "1"), after: game(.post, home: "1", away: "1"))?.hasPrefix("Final") == true)
        XCTAssertNil(ScoreAlert.detect(before: game(.live, home: "1", away: "1"), after: game(.live, home: "1", away: "1")))
        XCTAssertNil(ScoreAlert.detect(before: game(.live, home: "0", away: "0"), after: game(.live, home: "1", away: "0", id: "other")))
    }

    func testClipboardHistoryDedupesAndCaps() {
        var history = ClipboardHistory()
        let now = Date()
        XCTAssertTrue(history.add(text: "a", imagePNG: nil, at: now))
        XCTAssertFalse(history.add(text: "a", imagePNG: nil, at: now))
        XCTAssertFalse(history.add(text: "  ", imagePNG: nil, at: now))
        history.add(text: "b", imagePNG: nil, at: now)
        history.add(text: "a", imagePNG: nil, at: now)
        XCTAssertEqual(history.items.map(\.text), ["a", "b"])
        for i in 0..<40 { history.add(text: "x\(i)", imagePNG: nil, at: now) }
        XCTAssertEqual(history.items.count, ClipboardHistory.capacity)
        XCTAssertEqual(history.items.first?.text, "x39")
    }

    func testFormatsSystemNumbers() {
        XCTAssertEqual(SystemFormat.rate(512), "512 B/s")
        XCTAssertEqual(SystemFormat.rate(1.5 * 1024 * 1024), "1.5 MB/s")
        XCTAssertEqual(SystemFormat.size(8 * 1024 * 1024 * 1024), "8 GB")
        XCTAssertEqual(SystemFormat.cpuUsage(idleBefore: 100, totalBefore: 1000, idleAfter: 125, totalAfter: 1100), 0.75, accuracy: 0.001)
        XCTAssertEqual(SystemFormat.cpuUsage(idleBefore: 1, totalBefore: 1, idleAfter: 1, totalAfter: 1), 0)
    }

    func testShortcutsNormalizeTargets() {
        XCTAssertEqual(IslandShortcut.normalizeTarget(" github.com "), "https://github.com")
        XCTAssertEqual(IslandShortcut.normalizeTarget("spotify:"), "spotify:")
        XCTAssertEqual(IslandShortcut.normalizeTarget("/Applications/Safari.app"), "/Applications/Safari.app")
        XCTAssertEqual(IslandShortcut.defaultName("https://www.github.com/x"), "github.com")
        XCTAssertEqual(IslandShortcut.defaultName("/Applications/Safari.app"), "Safari")
    }

    func testThemesDarkenTheAlbumColor() {
        XCTAssertEqual(IslandTheme.darken("#FF0000", by: 0.5), "#800000")
        XCTAssertEqual(IslandTheme.black.colors().bottom, "#000000")
    }

    func testReadsClaudeReplies() throws {
        XCTAssertEqual(try ClaudeAssistant.alignTranslations(#"{"translations":["hola"]}"#, count: 2), ["hola", ""])
        XCTAssertEqual(try ClaudeAssistant.alignTranslations(#"{"translations":["a","b"]}"#, count: 1), ["a"])
        XCTAssertThrowsError(try ClaudeAssistant.alignTranslations("nope", count: 1))
        let reply = #"{"stop_reason":"end_turn","content":[{"type":"thinking","thinking":""},{"type":"text","text":"Hi"}]}"#
        XCTAssertEqual(try ClaudeAssistant.text(fromResponse: Data(reply.utf8)), "Hi")
        let refusal = #"{"stop_reason":"refusal","content":[]}"#
        XCTAssertThrowsError(try ClaudeAssistant.text(fromResponse: Data(refusal.utf8))) { error in
            XCTAssertEqual(error as? ClaudeError, .refused)
        }
        let body = ClaudeAssistant.askBody([ChatTurn(fromUser: true, text: "hi")])
        XCTAssertEqual(body["model"] as? String, "claude-opus-5-5")
        XCTAssertEqual(body["fallbacks"] as? String, "default")
    }

    @MainActor
    func testTourShowsOnlyOnNewInstalls() {
        let new = UserDefaults(suiteName: "FeatureTests-\(UUID().uuidString)")!
        XCTAssertFalse(AppSettings(defaults: new).tourSeen)
        // Quitting halfway through the tour shows it again next time.
        let settings = AppSettings(defaults: new)
        XCTAssertFalse(settings.tourSeen)
        settings.tourSeen = true
        XCTAssertTrue(AppSettings(defaults: new).tourSeen)
        // Used before the tour existed.
        let old = UserDefaults(suiteName: "FeatureTests-\(UUID().uuidString)")!
        old.set(["media"], forKey: "knownWidgets")
        XCTAssertTrue(AppSettings(defaults: old).tourSeen)
    }

    @MainActor
    func testNewWidgetsStartHidden() {
        let defaults = UserDefaults(suiteName: "FeatureTests-\(UUID().uuidString)")!
        let settings = AppSettings(defaults: defaults)
        XCTAssertTrue(settings.isVisible(.timer))
        XCTAssertFalse(settings.isVisible(.mirror))
        settings.setVisible(.mirror, true)
        // Showing a widget sticks: it isn't hidden again on the next launch.
        XCTAssertTrue(AppSettings(defaults: defaults).isVisible(.mirror))
    }
}

final class HeaderLayoutTests: XCTestCase {
    func testTabsFitWithoutPaging() {
        let layout = HeaderLayout.make(count: 6, selected: 0, start: 0, left: 160, right: 60)
        XCTAssertEqual(layout, HeaderLayout(start: 0, left: 5, right: 1, paged: false))
    }

    func testManyTabsArePagedAndKeepTheirSize() {
        let first = HeaderLayout.make(count: 13, selected: 0, start: 0, left: 160, right: 40)
        XCTAssertTrue(first.paged)
        XCTAssertEqual(first.start, 0)
        XCTAssertEqual(first.left, 4)
        // The selected tab is always on the page.
        let last = HeaderLayout.make(count: 13, selected: 12, start: 0, left: 160, right: 40)
        XCTAssertTrue((last.start..<(last.start + last.left + last.right)).contains(12))
    }
}

final class UpdateTests: XCTestCase {
    func testReadsTheLatestRelease() {
        let reply = #"{"tag_name":"v1.0.3","html_url":"https://github.com/x/y/releases/tag/v1.0.3","draft":false,"prerelease":false,"body":"Fixed things","assets":[{"name":"NotchIsland-1.0.3.zip","browser_download_url":"https://example.com/mac.zip"},{"name":"NotchIsland-1.0.3.dmg","browser_download_url":"https://example.com/mac.dmg"}]}"#
        let update = Updates.parse(Data(reply.utf8))
        XCTAssertEqual(update?.version, "1.0.3")
        XCTAssertEqual(update?.macAsset?.absoluteString, "https://example.com/mac.zip")
        XCTAssertNil(Updates.parse(Data("nope".utf8)))
        XCTAssertNil(Updates.parse(Data(#"{"tag_name":"v2","draft":true}"#.utf8)))
    }

    func testComparesVersions() {
        XCTAssertTrue(Updates.isNewer("1.0.10", than: "1.0.9"))
        XCTAssertTrue(Updates.isNewer("v1.1", than: "1.0.9"))
        XCTAssertFalse(Updates.isNewer("1.0.2", than: "1.0.2.0"))
        XCTAssertFalse(Updates.isNewer("1.0.1", than: "1.0.2"))
        XCTAssertFalse(Updates.isNewer("latest", than: "1.0.2"))
        XCTAssertFalse(Updates.isNewer("1.0.2", than: "dev"))
    }
}

final class RemoteProtocolTests: XCTestCase {
    private let secret = Data((0..<32).map { UInt8($0) })
    private let phoneId = Data((100..<116).map { UInt8($0) })

    func testOpensWhatThePhoneAppSealed() throws {
        // Made by remote/public/protocol.js with the same secret and phone id.
        let message = try XCTUnwrap(Data(base64Encoded: "ZGVmZ2hpamtsbW5vcHFyc0dro/zA3IUKABikQaK2zf4WjejC2p8baCUlWloju0GPr56zELUWbDMRyfEDPeGaG1r4SSR64QnNYopzicRDjmB4+eqaPJ8="))
        let opened = try XCTUnwrap(RemoteProtocol.open(key: RemoteProtocol.key(secret), message: message, direction: RemoteProtocol.toLaptop))
        XCTAssertEqual(opened.type, RemoteProtocol.typeJSON)
        XCTAssertEqual(opened.seq, 1)
        XCTAssertEqual(opened.json?["t"] as? String, "hello")
        XCTAssertEqual(opened.json?["name"] as? String, "iPhone")
        XCTAssertNil(RemoteProtocol.open(key: RemoteProtocol.key(secret), message: message, direction: RemoteProtocol.toPhone))
        XCTAssertEqual(RemoteProtocol.roomId("AAECAwQFBgcICQoLDA0ODw"), "qlDy848h7wYyVL9m29NzPg")
    }

    func testSealsAndRejectsReplays() throws {
        let key = RemoteProtocol.key(secret)
        var session = RemoteSession()
        let sealed = try XCTUnwrap(RemoteProtocol.seal(key: key, phoneId: phoneId, direction: RemoteProtocol.toLaptop, type: 0, session: session.token, seq: 5, payload: Data("{}".utf8)))
        let first = try XCTUnwrap(RemoteProtocol.open(key: key, message: sealed, direction: RemoteProtocol.toLaptop))
        XCTAssertTrue(session.accept(first))
        XCTAssertFalse(session.accept(first))
        let chunk = try XCTUnwrap(RemoteProtocol.parseChunk(RemoteProtocol.chunkPayload(id: 7, offset: 1 << 33, data: Data([1, 2, 3]))))
        XCTAssertEqual(chunk.id, 7)
        XCTAssertEqual(chunk.offset, 1 << 33)
        XCTAssertEqual(chunk.data, Data([1, 2, 3]))
    }

    func testPairingLinksAndPaths() {
        let link = RemoteProtocol.pairingLink(relay: "https://relay.example/", laptopId: "AAECAwQFBgcICQoLDA0ODw", secret: secret, name: "My Mac")
        XCTAssertTrue(link.hasPrefix("https://relay.example/#pair=AAECAwQFBgcICQoLDA0ODw."))
        XCTAssertEqual(RemoteProtocol.roomURL(relay: "https://relay.example", laptopId: "AAECAwQFBgcICQoLDA0ODw")?.absoluteString,
                       "wss://relay.example/room/qlDy848h7wYyVL9m29NzPg?role=laptop")
        let home = NSTemporaryDirectory() + "home-\(UUID().uuidString)"
        try? FileManager.default.createDirectory(atPath: home, withIntermediateDirectories: true)
        XCTAssertTrue(RemoteProtocol.isInside(root: home, path: home + "/Documents/a.txt"))
        XCTAssertFalse(RemoteProtocol.isInside(root: home, path: home + "/../other"))
        XCTAssertFalse(RemoteProtocol.isInside(root: home, path: home + "2"))
        XCTAssertEqual(RemoteProtocol.uniqueName(folder: home, name: "../../evil.txt"), "evil.txt")
    }
}
