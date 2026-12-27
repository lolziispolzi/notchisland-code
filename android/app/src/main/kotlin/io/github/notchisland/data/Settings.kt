package io.github.notchisland.data

import io.github.notchisland.core.IslandShortcut
import io.github.notchisland.core.IslandSize
import io.github.notchisland.core.IslandTheme
import io.github.notchisland.core.LockScreenMode
import io.github.notchisland.core.LyricsStyle
import io.github.notchisland.core.LyricsTextSize
import io.github.notchisland.core.SavedTeam
import io.github.notchisland.core.TemperatureUnit
import io.github.notchisland.core.WeatherLocation
import io.github.notchisland.core.WidgetKind
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import java.io.File
import java.util.Locale

/** User preferences. Mirrors the Mac and Windows apps so all three behave the same. */
@Serializable
data class AppSettings(
    val showLiveActivities: Boolean = true,
    val showBattery: Boolean = true,
    val glossyIsland: Boolean = true,
    val islandSize: IslandSize = IslandSize.Compact,
    val widgetOrder: List<WidgetKind> = WidgetKind.entries.toList(),
    val hiddenWidgets: Set<WidgetKind> = WidgetKind.hiddenByDefault,
    /** Widgets that ask for your fingerprint, face or screen lock first. */
    val lockedWidgets: Set<WidgetKind> = emptySet(),
    val theme: IslandTheme = IslandTheme.Black,
    val shortcuts: List<IslandShortcut> = emptyList(),
    val focusMinutes: Int = 25,
    val breakMinutes: Int = 5,
    val timerMinutes: Int = 5,
    val scoreAlerts: Boolean = true,
    /** Download new versions on their own and offer to install them. */
    val autoUpdate: Boolean = true,
    val translateLyrics: Boolean = false,
    val translationLanguage: String = Locale.getDefault().getDisplayLanguage(Locale.ENGLISH).ifEmpty { "English" },
    /** Fine-tunes the island's position around the camera, in dp. */
    val islandOffsetX: Int = 0,
    val islandOffsetY: Int = 0,
    val vibrate: Boolean = true,

    val temperatureUnit: TemperatureUnit = TemperatureUnit.localeDefault(Locale.getDefault().country),
    val useCurrentLocation: Boolean = true,
    val manualLocation: WeatherLocation? = null,

    val favoriteTeam: SavedTeam? = null,

    val eventHeadsUpMinutes: Int = 10,

    val lyricsEnabled: Boolean = true,
    val lyricsUnderIsland: Boolean = true,
    val lyricsOffset: Double = 0.0,
    val floatingLyricsStyle: LyricsStyle = LyricsStyle.CoverAndLyrics,
    val floatingLyricsTint: Boolean = true,
    val floatingLyricsSize: LyricsTextSize = LyricsTextSize.Medium,
    /** Floating lyrics only on the home screen, like desktop lyrics on a computer. */
    val floatingLyricsHomeOnly: Boolean = true,

    val edgeGlowEnabled: Boolean = false,
    val edgeGlowReactsToAudio: Boolean = false,

    val lockScreenEnabled: Boolean = true,
    val lockScreenMode: LockScreenMode = LockScreenMode.Compact,
    val lockScreenLyricsStyle: LyricsStyle = LyricsStyle.Stars,

    val removeAfterSaving: Boolean = false,

    /** The first-run tour was finished or skipped. */
    val tourSeen: Boolean = false,

    val wallpaperTheme: String = "light",
    val currentWallpaperId: String? = null,
    /** "home", "lock" or "both". */
    val wallpaperTarget: String = "both",
) {
    val visibleWidgets: List<WidgetKind> get() = widgetOrder.filter { it !in hiddenWidgets }
    fun isVisible(widget: WidgetKind) = widget !in hiddenWidgets

    /** Shows or hides a widget. The last visible widget can't be hidden. */
    fun withVisible(widget: WidgetKind, visible: Boolean): AppSettings = when {
        visible -> copy(hiddenWidgets = hiddenWidgets - widget)
        visibleWidgets.size <= 1 && isVisible(widget) -> this
        else -> copy(hiddenWidgets = hiddenWidgets + widget)
    }

    /** Moves a widget left (-1) or right (+1). */
    fun moved(widget: WidgetKind, offset: Int): AppSettings {
        val order = widgetOrder.toMutableList()
        val index = order.indexOf(widget)
        val target = index + offset
        if (index < 0 || target !in order.indices) return this
        order.removeAt(index)
        order.add(target, widget)
        return copy(widgetOrder = order)
    }

    /** Adds widgets missing from an older file and drops unknown ones. */
    fun repaired(): AppSettings {
        val order = widgetOrder.distinct().toMutableList()
        val added = WidgetKind.entries.filter { it !in order }
        order += added
        // Widgets new to this file: the optional ones start hidden.
        var hidden = hiddenWidgets + added.filter { it in WidgetKind.hiddenByDefault }
        if (hidden.size >= WidgetKind.entries.size) hidden = emptySet()
        return copy(widgetOrder = order, hiddenWidgets = hidden)
    }
}

/** Saves settings as JSON in the app's private files whenever they change. */
class SettingsStore(private val file: File) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true; prettyPrint = true }
    private val state = MutableStateFlow(load())
    val flow: StateFlow<AppSettings> = state.asStateFlow()
    val value: AppSettings get() = state.value

    private fun load(): AppSettings = runCatching {
        if (!file.exists()) return@runCatching AppSettings()
        val text = file.readText()
        val saved = json.decodeFromString(AppSettings.serializer(), text)
        // Someone who used NotchIsland before the tour existed doesn't need it.
        if ("\"tourSeen\"" in text) saved else saved.copy(tourSeen = true)
    }.getOrElse { AppSettings(tourSeen = true) }.repaired()

    fun update(change: (AppSettings) -> AppSettings) {
        state.update(change)
        runCatching {
            val temp = File(file.parentFile, file.name + ".tmp")
            temp.writeText(json.encodeToString(AppSettings.serializer(), state.value))
            temp.renameTo(file)
        }
    }
}
