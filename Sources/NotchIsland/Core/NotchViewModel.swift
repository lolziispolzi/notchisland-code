import AppKit
import Combine

/// What the island shows while closed, in priority order (see `closedActivity`).
enum ClosedActivity: Equatable {
    case none
    case charging
    case liveScore
    case upcomingEvent
    case nowPlaying
    case timer
    case scoreAlert
    case hud
    case dictation
    case remote

    /// Extra width added on each side of the notch.
    var sideWidth: CGFloat {
        switch self {
        case .none: 0
        case .nowPlaying: 40
        case .charging: 64
        case .liveScore: 70
        case .upcomingEvent: 84
        case .timer: 64
        case .scoreAlert: 120
        case .hud: 70
        case .dictation: 80
        case .remote: 80
        }
    }
}

@MainActor
final class NotchViewModel: ObservableObject {
    @Published var isOpen = false
    @Published var geometry: NotchGeometry
    @Published var tab: WidgetKind {
        didSet { updateActiveWidgets() }
    }
    /// First tab shown in the header when there are more tabs than fit.
    @Published var tabPageStart = 0
    @Published var isDropTargeted = false
    /// The customize bar is showing.
    @Published var isEditing = false
    /// A text field in the island needs the keyboard. Keeps the island open.
    @Published var wantsKeyboard = false
    /// The Music tab shows lyrics instead of the full player.
    @Published var mediaShowsLyrics = false
    /// What the lock screen shows; clicking the cover steps through the modes.
    @Published var lockScreenMode: LockScreenMode = .compact
    /// What the lock-screen code last saw, shown in Settings to help find problems.
    @Published var lockScreenStatus = LockScreenStatus()

    @Published private(set) var transientActivity: ClosedActivity?
    /// The pointer is in the menu bar beside the notch: closed activities step aside
    /// so the app's menus there can be seen and clicked.
    @Published var pointerInMenuBar = false

    let settings: AppSettings
    let nowPlaying = NowPlayingService()
    let battery = BatteryService()
    let shelf: ShelfStore
    let weather: WeatherService
    let sports: SportsService
    let calendar: CalendarService
    let notes = NotesStore()
    let lyrics: LyricsService
    /// Not forwarded to `objectWillChange`: it updates 30 times a second and only the glow reads it.
    let audio = AudioLevelMonitor()
    /// Not forwarded either: only the Settings window shows it.
    let wallpapers = WallpaperLibrary()

    let timer: TimerService
    let clipboard: ClipboardService
    let systemMonitor = SystemMonitorService()
    let hud = HudService()
    let dictation: DictationService
    let mirror = MirrorService()
    let ask = AskService()
    let updater: UpdateService
    let remote: RemoteAccessService

    /// Locked widgets were unlocked with Touch ID since the island opened.
    @Published var isUnlocked = false
    @Published var unlockError: String?
    /// Text of a score alert or a finished timer, shown on the closed island.
    @Published private(set) var flashMessage: String?
    @Published private(set) var hudSymbol = "speaker.wave.2.fill"
    @Published private(set) var hudLevel: Double = 0

    /// Set by the app delegate.
    var openSettings: () -> Void = {}
    var showTour: () -> Void = {}
    /// Set by the app delegate: shows the lock-screen layout on the desktop for a moment.
    var previewLockScreen: () -> Void = {}

    /// Header button frames in island coordinates (top-left origin), reported by
    /// `HeaderBar`. The controller hit-tests clicks against them.
    var headerTargets: [String: CGRect] = [:]

    private var transientWork: DispatchWorkItem?
    private var cancellables = Set<AnyCancellable>()

    init(settings: AppSettings) {
        self.settings = settings
        geometry = NotchGeometry.current(for: settings.displayChoice) ?? .placeholder
        tab = settings.visibleWidgets.first ?? .media
        shelf = ShelfStore(settings: settings)
        weather = WeatherService(settings: settings)
        sports = SportsService(settings: settings)
        calendar = CalendarService(settings: settings)
        lyrics = LyricsService(settings: settings, nowPlaying: nowPlaying)
        timer = TimerService(settings: settings)
        clipboard = ClipboardService(settings: settings)
        dictation = DictationService(settings: settings)
        updater = UpdateService(settings: settings)
        remote = RemoteAccessService(settings: settings)

        battery.onPluggedIn = { [weak self] in
            guard let self, self.settings.showLiveActivities, self.settings.showBattery else { return }
            self.flash(.charging)
        }
        timer.onFinished = { [weak self] message in
            self?.flash(.timer, duration: 6, message: message)
        }
        sports.onAlert = { [weak self] message in
            guard let self, !self.isOpen else { return }
            self.flash(.scoreAlert, duration: 6, message: message)
        }
        hud.onChange = { [weak self] symbol, level in
            guard let self, !self.isOpen else { return }
            self.hudSymbol = symbol
            self.hudLevel = level
            self.flash(.hud, duration: 1.6)
        }
        updater.canRestartNow = { [weak self] in
            guard let self else { return false }
            return !self.isOpen && !self.timer.state.running && !self.dictation.isListening
        }
        hud.setEnabled(settings.volumeHud)
        settings.$volumeHud
            .dropFirst()
            .receive(on: DispatchQueue.main)
            .sink { [weak self] on in self?.hud.setEnabled(on) }
            .store(in: &cancellables)

        // Re-render the island when any service changes.
        let children: [AnyPublisher<Void, Never>] = [
            settings.objectWillChange.eraseToAnyPublisher(),
            nowPlaying.objectWillChange.eraseToAnyPublisher(),
            battery.objectWillChange.eraseToAnyPublisher(),
            shelf.objectWillChange.eraseToAnyPublisher(),
            weather.objectWillChange.eraseToAnyPublisher(),
            sports.objectWillChange.eraseToAnyPublisher(),
            calendar.objectWillChange.eraseToAnyPublisher(),
            notes.objectWillChange.eraseToAnyPublisher(),
            lyrics.objectWillChange.eraseToAnyPublisher(),
            timer.objectWillChange.eraseToAnyPublisher(),
            clipboard.objectWillChange.eraseToAnyPublisher(),
            systemMonitor.objectWillChange.eraseToAnyPublisher(),
            dictation.objectWillChange.eraseToAnyPublisher(),
            mirror.objectWillChange.eraseToAnyPublisher(),
            ask.objectWillChange.eraseToAnyPublisher(),
            remote.objectWillChange.eraseToAnyPublisher(),
        ]
        Publishers.MergeMany(children)
            .sink { [weak self] in self?.objectWillChange.send() }
            .store(in: &cancellables)

        // If the selected tab gets hidden, fall back to the first visible one.
        settings.$hiddenWidgets
            .receive(on: DispatchQueue.main)
            .sink { [weak self] _ in self?.ensureVisibleTab() }
            .store(in: &cancellables)
    }

    var closedActivity: ClosedActivity {
        if pointerInMenuBar { return .none }
        if let transientActivity { return transientActivity }
        // A phone using this Mac always shows, so you know.
        if remote.connectedPhone != nil { return .remote }
        // You started these yourself, so they show even with live activities off.
        if dictation.isListening { return .dictation }
        if shows(.timer), timer.state.running { return .timer }
        guard settings.showLiveActivities else { return .none }
        if shows(.sports), sports.snapshot?.featured?.state == .live {
            return .liveScore
        }
        if shows(.calendar), calendar.headsUp != nil {
            return .upcomingEvent
        }
        if shows(.media), nowPlaying.isPlaying, nowPlaying.track != nil {
            return .nowPlaying
        }
        return .none
    }

    /// Visible and not locked: a locked widget never shows on the closed island.
    private func shows(_ widget: WidgetKind) -> Bool {
        settings.isVisible(widget) && !settings.lockedWidgets.contains(widget)
    }

    /// The selected widget is locked: show the unlock screen instead.
    var tabIsLocked: Bool { settings.lockedWidgets.contains(tab) && !isUnlocked }

    func unlock() {
        unlockError = nil
        Task {
            if let error = await IslandLock.verify(reason: "unlock \(tab.title)") {
                if !error.isEmpty { unlockError = error }
            } else {
                isUnlocked = true
                updateActiveWidgets()
            }
        }
    }

    /// The camera and the system monitor only run while their widget is on screen.
    func updateActiveWidgets() {
        let showing = isOpen && !tabIsLocked
        systemMonitor.setActive(showing && tab == .system)
        mirror.setActive(showing && tab == .mirror)
    }

    var closedExtraWidth: CGFloat { closedActivity.sideWidth * 2 }

    /// While music plays, the closed island grows a row under the notch with the sung line.
    var showsClosedLyrics: Bool {
        closedActivity == .nowPlaying
            && settings.lyricsEnabled
            && settings.lyricsUnderNotch
            && lyrics.lyrics?.isSynced == true
    }

    static let closedLyricsHeight: CGFloat = 24

    /// Size of the closed island, including any live activity.
    var closedSize: CGSize {
        let notch = geometry.notchRect.size
        var size = CGSize(width: notch.width + closedExtraWidth, height: notch.height)
        if showsClosedLyrics {
            size.width = max(size.width, notch.width + 220)
            size.height += Self.closedLyricsHeight
        }
        return size
    }

    /// Current size of the open island.
    var openSize: CGSize {
        var size = settings.islandSize.openSize
        if isEditing { size.height += NotchGeometry.editBarHeight }
        return size
    }

    /// Shows a closed activity for a few seconds, e.g. "Charging".
    func flash(_ activity: ClosedActivity, duration: TimeInterval = 3, message: String? = nil) {
        transientWork?.cancel()
        transientActivity = activity
        flashMessage = message
        let work = DispatchWorkItem { [weak self] in
            MainActor.assumeIsolated {
                self?.transientActivity = nil
                self?.flashMessage = nil
            }
        }
        transientWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + duration, execute: work)
    }

    /// Refreshes data that is only read while open.
    func willOpen() {
        ensureVisibleTab()
        battery.refresh()
        shelf.refreshDestinations()
        if settings.isVisible(.media) {
            nowPlaying.refreshPosition()
            nowPlaying.refreshModes()
        }
        if settings.isVisible(.weather) { weather.refreshIfStale() }
        if settings.isVisible(.sports) { sports.refreshIfStale() }
        DispatchQueue.main.async { MainActor.assumeIsolated { self.updateActiveWidgets() } }
    }

    func didClose() {
        isEditing = false
        wantsKeyboard = false
        isDropTargeted = false
        // Locked widgets lock again every time the island closes.
        isUnlocked = false
        unlockError = nil
        updateActiveWidgets()
    }

    // MARK: - Header buttons

    nonisolated static func headerAction(at point: CGPoint, in targets: [String: CGRect]) -> String? {
        targets.first { $0.value.insetBy(dx: -2, dy: -3).contains(point) }?.key
    }

    /// Which tabs the header shows: roomy fixed-size tabs, paged with arrows when they don't all fit.
    var headerLayout: HeaderLayout {
        let inner = openSize.width - 36
        let side = max((inner - geometry.notchRect.width - 12) / 2, 0)
        // Battery, customize and settings sit on the right.
        let rightFree = max(side - (settings.showBattery ? 118 : 66), 0)
        let count = settings.visibleWidgets.count
        let selected = settings.visibleWidgets.firstIndex(of: tab) ?? 0
        return HeaderLayout.make(count: count, selected: selected, start: tabPageStart, left: side, right: rightFree)
    }

    /// Actions: "tab.<widget>", "customize", "settings", "tabs.prev", "tabs.next".
    func performHeaderAction(_ action: String) {
        switch action {
        case "customize":
            isEditing.toggle()
        case "settings":
            openSettings()
        case "tabs.prev", "tabs.next":
            let layout = headerLayout
            let page = max(layout.left + layout.right, 1)
            let count = settings.visibleWidgets.count
            tabPageStart = min(max(layout.start + (action == "tabs.next" ? page : -page), 0), max(count - page, 0))
            // The selected tab stays on screen, so moving a page selects its first tab.
            if settings.visibleWidgets.indices.contains(tabPageStart) { tab = settings.visibleWidgets[tabPageStart] }
        default:
            if action.hasPrefix("tab."), let widget = WidgetKind(rawValue: String(action.dropFirst(4))) {
                tab = widget
            }
        }
    }

    private func ensureVisibleTab() {
        if !settings.isVisible(tab) {
            tab = settings.visibleWidgets.first ?? .media
        }
    }
}

/// How the header's tabs are laid out: how many left of the notch, how many right of it,
/// and from which tab, when they're paged.
struct HeaderLayout: Equatable {
    static let tab: CGFloat = 28
    static let spacing: CGFloat = 4
    static let chevron: CGFloat = 18
    static var slot: CGFloat { tab + spacing }

    var start: Int
    var left: Int
    var right: Int
    var paged: Bool

    static func make(count: Int, selected: Int, start: Int, left leftSpace: CGFloat, right rightSpace: CGFloat) -> HeaderLayout {
        let leftFits = Int((leftSpace + spacing) / slot)
        let rightFits = Int((rightSpace + spacing) / slot)
        if count <= leftFits + rightFits {
            let left = min(count, leftFits)
            return HeaderLayout(start: 0, left: left, right: count - left, paged: false)
        }
        // Room for an arrow on each side.
        let leftCap = max(Int((leftSpace - chevron) / slot), 1)
        let rightCap = max(Int((rightSpace - chevron) / slot), 0)
        let page = leftCap + rightCap
        var first = min(max(start, 0), max(count - page, 0))
        // Keep the selected tab on the page.
        if selected < first { first = selected }
        if selected >= first + page { first = selected - page + 1 }
        let shown = min(page, count - first)
        let left = min(leftCap, shown)
        return HeaderLayout(start: first, left: left, right: shown - left, paged: true)
    }
}
