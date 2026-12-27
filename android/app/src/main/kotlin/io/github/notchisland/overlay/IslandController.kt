package io.github.notchisland.overlay

import io.github.notchisland.core.ClosedActivity
import io.github.notchisland.core.GameState
import io.github.notchisland.core.WidgetKind
import io.github.notchisland.data.NotchGraph
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

/** The island's own state: open or closed, which tab, editing, and what shows while closed. */
data class IslandUiState(
    val isOpen: Boolean = false,
    val tab: WidgetKind = WidgetKind.Media,
    val isEditing: Boolean = false,
    val mediaShowsLyrics: Boolean = false,
    val transient: ClosedActivity? = null,
    /** Locked widgets were unlocked since the island opened. */
    val isUnlocked: Boolean = false,
    /** The text of a score alert or finished timer, shown on the closed island for a few seconds. */
    val message: String? = null,
)

class IslandController(private val graph: NotchGraph) {
    private val state = MutableStateFlow(IslandUiState(tab = graph.settings.value.visibleWidgets.firstOrNull() ?: WidgetKind.Media))
    val flow: StateFlow<IslandUiState> = state.asStateFlow()
    val value: IslandUiState get() = state.value
    private var transientJob: Job? = null

    /** What the closed island shows, in priority order. */
    val closedActivity: StateFlow<ClosedActivity> = combine(
        combine(state, graph.timer.flow) { island, timer -> island to timer.running },
        graph.settings.flow, graph.media.flow, graph.sports.flow, graph.calendar.flow,
    ) { (island, timerRunning), settings, media, sports, calendar ->
        // A locked widget never shows on the closed island.
        fun shows(widget: WidgetKind) = settings.isVisible(widget) && widget !in settings.lockedWidgets
        if (island.isOpen) ClosedActivity.None
        else ClosedActivity.pick(
            island.transient, settings.showLiveActivities,
            shows(WidgetKind.Sports), sports.snapshot?.featured?.state == GameState.Live,
            shows(WidgetKind.Calendar), calendar.headsUp != null,
            shows(WidgetKind.Media), media.isPlaying && media.track != null,
            timerRunning = shows(WidgetKind.Timer) && timerRunning,
        )
    }.stateIn(graph.scope, SharingStarted.Eagerly, ClosedActivity.None)

    init {
        graph.battery.onPluggedIn = {
            val settings = graph.settings.value
            if (settings.showLiveActivities && settings.showBattery) flash(ClosedActivity.Charging)
        }
        graph.sports.onAlert = { message ->
            if (!state.value.isOpen) flash(ClosedActivity.ScoreAlert, 6000, message)
        }
        graph.timer.onFinished = { message -> flash(ClosedActivity.Timer, 6000, message) }
    }

    /** The selected widget is locked: show the unlock screen instead. */
    fun isLocked(widget: WidgetKind) = widget in graph.settings.value.lockedWidgets && !state.value.isUnlocked

    /** Called by UnlockActivity after the fingerprint, face or screen lock was accepted. */
    fun unlocked(tab: WidgetKind) {
        open(tab)
        state.value = state.value.copy(isUnlocked = true)
    }

    fun open(tab: WidgetKind? = null) {
        val settings = graph.settings.value
        val target = tab ?: state.value.tab.takeIf { settings.isVisible(it) } ?: settings.visibleWidgets.firstOrNull() ?: WidgetKind.Media
        state.value = state.value.copy(isOpen = true, tab = target)
        // Refresh what's shown, if it's stale.
        if (settings.isVisible(WidgetKind.Weather)) graph.weather.refreshIfStale()
        if (settings.isVisible(WidgetKind.Sports)) graph.sports.refreshIfStale()
        if (settings.isVisible(WidgetKind.Calendar)) graph.calendar.reload()
    }

    fun close() {
        // Locked widgets lock again every time the island closes.
        state.value = state.value.copy(isOpen = false, isEditing = false, isUnlocked = false)
    }

    fun select(tab: WidgetKind) {
        state.value = state.value.copy(tab = tab)
    }

    fun setEditing(editing: Boolean) {
        state.value = state.value.copy(isEditing = editing)
    }

    fun setMediaShowsLyrics(show: Boolean) {
        state.value = state.value.copy(mediaShowsLyrics = show)
    }

    /** Shows a closed activity for a few seconds, e.g. "Charging". */
    fun flash(activity: ClosedActivity, millis: Long = 3000, message: String? = null) {
        transientJob?.cancel()
        state.value = state.value.copy(transient = activity, message = message)
        transientJob = graph.scope.launch {
            delay(millis)
            state.value = state.value.copy(transient = null, message = null)
        }
    }
}
