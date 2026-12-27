package io.github.notchisland.ui

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.ScrollableTabRow
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import coil.compose.AsyncImage
import io.github.notchisland.BuildConfig
import io.github.notchisland.core.IslandShortcut
import io.github.notchisland.core.IslandSize
import io.github.notchisland.core.IslandTheme
import io.github.notchisland.core.LyricsStyle
import io.github.notchisland.core.LyricsTextSize
import io.github.notchisland.core.TemperatureUnit
import io.github.notchisland.core.WallpaperCatalog
import io.github.notchisland.core.WallpaperItem
import io.github.notchisland.core.WeatherLocation
import io.github.notchisland.core.WidgetKind
import io.github.notchisland.core.errorMessage
import io.github.notchisland.data.AppSettings
import io.github.notchisland.data.NotchGraph
import io.github.notchisland.overlay.IslandAccessibilityService
import io.github.notchisland.overlay.OverlayService
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** Setup and settings. The island itself lives in the overlay. */
class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        val graph = NotchGraph.from(this)
        setContent {
            MaterialTheme(colorScheme = darkColorScheme(primary = Color(0xFF0A84FF), onPrimary = Color.White, background = Color.Black, surface = Color(0xFF111114))) {
                val settings by graph.settings.flow.collectAsStateWithLifecycle()
                if (settings.tourSeen) {
                    Box(Modifier.fillMaxSize().systemBarsPadding()) { SettingsScreen(graph) }
                } else {
                    Tour(graph)
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleTestIntent(intent)
    }

    override fun onPostCreate(savedInstanceState: Bundle?) {
        super.onPostCreate(savedInstanceState)
        handleTestIntent(intent)
    }

    /**
     * Debug builds only, for screenshots and tests:
     * `am start -n io.github.notchisland/.ui.MainActivity --es openIsland weather [--ez edit true]`
     * opens the island on that tab over the home screen.
     */
    private fun handleTestIntent(intent: Intent?) {
        if (!BuildConfig.DEBUG) return
        // --ez tour true: shows the first-run tour again.
        if (intent?.getBooleanExtra("tour", false) == true) NotchGraph.from(this).settings.update { it.copy(tourSeen = false) }
        val tab = intent?.getStringExtra("openIsland") ?: return
        val island = io.github.notchisland.overlay.OverlayManager.active?.island ?: return
        val kind = WidgetKind.entries.firstOrNull { it.name.equals(tab, ignoreCase = true) }
        // Widgets that start hidden are shown when asked for by name.
        if (kind != null) NotchGraph.from(this).settings.update { it.withVisible(kind, true) }
        island.open(kind)
        if (intent.getBooleanExtra("startTimer", false)) {
            NotchGraph.from(this).timer.startPause()
            island.close()
        }
        if (intent.getBooleanExtra("edit", false)) island.setEditing(true)
        startActivity(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    override fun onResume() {
        super.onResume()
        val graph = NotchGraph.from(this)
        graph.media.start()
        graph.calendar.reload()
        OverlayService.startIfNeeded(this)
    }
}

private enum class Page(val title: String) {
    Setup("Setup"), General("General"), Layout("Layout"), Weather("Weather"), Sports("Sports"),
    Lyrics("Lyrics & Glow"), LockScreen("Lock Screen"), Calendar("Calendar"), Drop("Drop Zone"), Tools("Tools"), Claude("Claude"),
    Wallpaper("Wallpaper"),
}

@Composable
private fun SettingsScreen(graph: NotchGraph) {
    var page by remember { mutableStateOf(Page.Setup) }
    // Bumped when returning to the app, to re-check permissions.
    var resumes by remember { mutableIntStateOf(0) }
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { resumes++ }
    val settings by graph.settings.flow.collectAsStateWithLifecycle()

    Column(Modifier.fillMaxSize()) {
        Text("NotchIsland", fontSize = 26.sp, fontWeight = FontWeight.Bold, color = Color.White, modifier = Modifier.padding(start = 20.dp, top = 16.dp))
        ScrollableTabRow(selectedTabIndex = page.ordinal, edgePadding = 12.dp, containerColor = Color.Black) {
            Page.entries.forEach { p -> Tab(selected = page == p, onClick = { page = p }, text = { Text(p.title) }) }
        }
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            when (page) {
                Page.Setup -> SetupPage(graph, resumes)
                Page.General -> GeneralPage(graph, settings)
                Page.Layout -> LayoutPage(graph, settings)
                Page.Weather -> WeatherPage(graph, settings)
                Page.Sports -> SportsPage(graph, settings)
                Page.Lyrics -> LyricsPage(graph, settings, resumes)
                Page.LockScreen -> LockScreenPage(graph, settings)
                Page.Calendar -> CalendarPage(graph, settings)
                Page.Drop -> DropPage(graph, settings)
                Page.Tools -> ToolsPage(graph, settings)
                Page.Claude -> ClaudePage(graph, settings)
                Page.Wallpaper -> WallpaperPage(graph, settings)
            }
        }
    }
}

// MARK: - Building blocks

@Composable
private fun Section(title: String, content: @Composable () -> Unit) {
    Card(colors = CardDefaults.cardColors(containerColor = Color(0xFF16161A)), shape = RoundedCornerShape(18.dp)) {
        Column(Modifier.fillMaxWidth().padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(title, fontWeight = FontWeight.SemiBold, fontSize = 16.sp, color = Color.White)
            content()
        }
    }
}

@Composable
private fun Hint(text: String) = Text(text, fontSize = 13.sp, color = Color.White.copy(0.6f))

@Composable
private fun SwitchRow(title: String, checked: Boolean, enabled: Boolean = true, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().clickable(enabled = enabled) { onChange(!checked) }, verticalAlignment = Alignment.CenterVertically) {
        Text(title, color = Color.White.copy(if (enabled) 1f else 0.4f), modifier = Modifier.weight(1f))
        Switch(checked, onChange, enabled = enabled)
    }
}

@Composable
private fun <T> Choices(options: List<T>, selected: T, label: (T) -> String, onSelect: (T) -> Unit) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        options.forEach { option ->
            FilterChip(selected = option == selected, onClick = { onSelect(option) }, label = { Text(label(option), fontSize = 12.sp) })
        }
    }
}

@Composable
private fun StatusRow(title: String, detail: String, done: Boolean, action: String, onAction: () -> Unit) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text(if (done) "✅" else "⚪", fontSize = 18.sp)
        Column(Modifier.weight(1f).padding(horizontal = 10.dp)) {
            Text(title, color = Color.White, fontWeight = FontWeight.SemiBold)
            Text(detail, color = Color.White.copy(0.6f), fontSize = 12.sp)
        }
        if (!done) OutlinedButton(onClick = onAction) { Text(action) }
    }
}

private fun granted(context: Context, permission: String) =
    ContextCompat.checkSelfPermission(context, permission) == PackageManager.PERMISSION_GRANTED

private fun Context.open(intent: Intent) = runCatching { startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }

// MARK: - Setup

@Composable
private fun SetupPage(graph: NotchGraph, resumes: Int) {
    Section("Set up NotchIsland") {
        Hint("Each step turns on part of the island. You can skip any of them.")
        PermissionRows(graph, resumes)
    }
    Section("Using it") {
        Hint("Tap the pill around your camera to open the island. Tap anywhere else, or press Back, to close it.")
        Hint("Share any file to NotchIsland to put it in the drop zone.")
        Hint("The tune button in the island shows, hides and reorders widgets.")
    }
}

/** What NotchIsland asks for, with the reason for each. Shown in Setup and in the first-run tour. */
@Composable
internal fun PermissionRows(graph: NotchGraph, resumes: Int) {
    val context = LocalContext.current
    var refresh by remember { mutableIntStateOf(0) }
    val request = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { refresh++ }
    val key = resumes + refresh
    val accessibility = remember(key) { IslandAccessibilityService.isEnabled(context) }
    val overlay = remember(key) { Settings.canDrawOverlays(context) }
    val media = remember(key) { graph.media.hasAccess }
    val location = remember(key) { granted(context, Manifest.permission.ACCESS_COARSE_LOCATION) }
    val calendar = remember(key) { granted(context, Manifest.permission.READ_CALENDAR) }
    val notifications = remember(key) { Build.VERSION.SDK_INT < 33 || granted(context, Manifest.permission.POST_NOTIFICATIONS) }

    StatusRow("Island around the camera", "Turn on NotchIsland in Accessibility. It draws the island above the status bar and on the lock screen. It doesn't read your screen.",
        accessibility, "Open") { context.open(Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)) }
    if (!accessibility) {
        Hint("Android 13 and newer: if the switch is greyed out, open App info for NotchIsland, tap ⋮ › Allow restricted settings, then try again.")
        TextButton(onClick = {
            context.open(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${context.packageName}")))
        }) { Text("Open App info") }
        StatusRow("Or: island below the status bar", "Without accessibility, NotchIsland can show the island just under the camera instead.",
            overlay, "Allow") {
            context.open(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:${context.packageName}")))
        }
    }
    HorizontalDivider()
    StatusRow("Now playing", "Notification access lets NotchIsland see what Spotify or any music app is playing. Notifications themselves aren't read.",
        media, "Open") { context.open(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) }
    StatusRow("Local weather", "Your approximate location, for the forecast.", location, "Allow") {
        request.launch(arrayOf(Manifest.permission.ACCESS_COARSE_LOCATION))
    }
    StatusRow("Calendar", "Shows your upcoming events from every calendar on the phone.", calendar, "Allow") {
        request.launch(arrayOf(Manifest.permission.READ_CALENDAR))
    }
    if (!accessibility && Build.VERSION.SDK_INT >= 33) {
        StatusRow("Notifications", "Needed to keep the island running without the accessibility service.", notifications, "Allow") {
            request.launch(arrayOf(Manifest.permission.POST_NOTIFICATIONS))
        }
    }
    LaunchedEffect(key) {
        graph.media.start()
        graph.calendar.reload()
        OverlayService.startIfNeeded(context)
    }
}

// MARK: - Pages

@Composable
private fun GeneralPage(graph: NotchGraph, settings: AppSettings) {
    Section("While closed") {
        SwitchRow("Show live activities (music, live scores, events, charging)", settings.showLiveActivities) { v -> graph.settings.update { it.copy(showLiveActivities = v) } }
        SwitchRow("Show battery", settings.showBattery) { v -> graph.settings.update { it.copy(showBattery = v) } }
    }
    Section("Updates") {
        val updates by graph.updates.flow.collectAsStateWithLifecycle()
        Text(updates.status, color = Color.White)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(enabled = !updates.working && io.github.notchisland.data.UpdateRepository.isReleaseBuild,
                onClick = { graph.updates.check(manual = true) }) { Text("Check for Updates") }
            if (updates.available != null) {
                Button(enabled = !updates.working, onClick = { graph.updates.install() }) { Text("Update Now") }
            }
        }
        SwitchRow("Download updates automatically", settings.autoUpdate) { v -> graph.settings.update { it.copy(autoUpdate = v) } }
        Hint("NotchIsland checks the downloads page every few hours. Android asks you to confirm each install: tap the notification, then Update.")
    }
    Section("About") {
        Text("NotchIsland for Android ${BuildConfig.VERSION_NAME}", color = Color.White)
        Hint("Free to use. Modifying or redistributing it isn't allowed (see the license). Settings, notes and the drop zone stay on this phone.")
        OutlinedButton(onClick = { graph.settings.update { it.copy(tourSeen = false) } }) { Text("Show the Tour Again") }
    }
}

@Composable
private fun LayoutPage(graph: NotchGraph, settings: AppSettings) {
    Section("Island size") {
        Choices(IslandSize.entries, settings.islandSize, { it.title }) { v -> graph.settings.update { it.copy(islandSize = v) } }
        SwitchRow("Glossy island", settings.glossyIsland) { v -> graph.settings.update { it.copy(glossyIsland = v) } }
    }
    Section("Theme") {
        Choices(IslandTheme.entries, settings.theme, { it.title }) { v -> graph.settings.update { it.copy(theme = v) } }
        Hint("Album color tints the island with the colors of the song that's playing.")
    }
    Section("Position") {
        Hint("Fine-tune where the island sits around your camera.")
        Text("Left / right: ${settings.islandOffsetX} dp", color = Color.White)
        Slider(settings.islandOffsetX.toFloat(), { v -> graph.settings.update { it.copy(islandOffsetX = v.toInt()) } }, valueRange = -40f..40f)
        Text("Up / down: ${settings.islandOffsetY} dp", color = Color.White)
        Slider(settings.islandOffsetY.toFloat(), { v -> graph.settings.update { it.copy(islandOffsetY = v.toInt()) } }, valueRange = -10f..30f)
    }
    Section("Widgets") {
        settings.widgetOrder.forEachIndexed { index, widget ->
            val context = LocalContext.current
            Row(verticalAlignment = Alignment.CenterVertically) {
                Switch(settings.isVisible(widget), { v -> graph.settings.update { it.withVisible(widget, v) } })
                Text(widget.title, color = Color.White, modifier = Modifier.weight(1f).padding(start = 10.dp))
                val locked = widget in settings.lockedWidgets
                TextButton(onClick = {
                    if (!locked && !context.getSystemService(android.app.KeyguardManager::class.java).isDeviceSecure) {
                        android.widget.Toast.makeText(context, "Set a screen lock (PIN, pattern or password) first.", android.widget.Toast.LENGTH_LONG).show()
                    } else {
                        graph.settings.update { it.copy(lockedWidgets = if (locked) it.lockedWidgets - widget else it.lockedWidgets + widget) }
                    }
                }) { Text(if (locked) "🔒" else "🔓") }
                TextButton(enabled = index > 0, onClick = { graph.settings.update { it.moved(widget, -1) } }) { Text("▲") }
                TextButton(enabled = index < settings.widgetOrder.size - 1, onClick = { graph.settings.update { it.moved(widget, 1) } }) { Text("▼") }
            }
        }
        Hint("The first visible widget opens by default. 🔒 locks a widget: it asks for your fingerprint, face or screen lock each time the island opens, and never shows on the closed island.")
    }
}

@Composable
private fun WeatherPage(graph: NotchGraph, settings: AppSettings) {
    val scope = rememberCoroutineScope()
    var query by remember { mutableStateOf("") }
    var results by remember { mutableStateOf<List<WeatherLocation>>(emptyList()) }
    var status by remember { mutableStateOf<String?>(null) }
    Section("Units and location") {
        Choices(TemperatureUnit.entries, settings.temperatureUnit, { if (it == TemperatureUnit.Celsius) "°C" else "°F" }) { v ->
            graph.settings.update { it.copy(temperatureUnit = v) }
        }
        SwitchRow("Use my current location", settings.useCurrentLocation) { v -> graph.settings.update { it.copy(useCurrentLocation = v) } }
    }
    Section("City") {
        Text(settings.manualLocation?.let { "City: ${it.label}" } ?: "No city set.", color = Color.White)
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(query, { query = it }, label = { Text("Search for a city") }, singleLine = true, modifier = Modifier.weight(1f))
            Button(onClick = {
                scope.launch {
                    status = null
                    results = runCatching { graph.weather.search(query) }.getOrElse { status = "Couldn't search."; emptyList() }
                    if (results.isEmpty() && status == null) status = "No matching places."
                }
            }, modifier = Modifier.padding(start = 8.dp)) { Text("Search") }
        }
        status?.let { Hint(it) }
        results.forEach { place ->
            Text(place.label, color = Color.White, modifier = Modifier.fillMaxWidth().clickable {
                graph.settings.update { it.copy(manualLocation = place) }
                results = emptyList(); query = ""
            }.padding(vertical = 8.dp))
        }
        Hint("Used when current location is off or unavailable.")
    }
}

@Composable
private fun SportsPage(graph: NotchGraph, settings: AppSettings) {
    val sports by graph.sports.flow.collectAsStateWithLifecycle()
    var query by remember { mutableStateOf("") }
    LaunchedEffect(Unit) { graph.sports.loadAllTeams() }
    Section("Your team") {
        val team = settings.favoriteTeam
        Row(verticalAlignment = Alignment.CenterVertically) {
            AsyncImage(team?.logoUrl, null, modifier = Modifier.size(32.dp))
            Column(Modifier.weight(1f).padding(start = 10.dp)) {
                Text(team?.name ?: "No team yet", color = Color.White, fontWeight = FontWeight.SemiBold)
                Text(team?.league?.title ?: "Search below and pick your team.", color = Color.White.copy(0.6f), fontSize = 12.sp)
            }
            if (team != null) TextButton(onClick = { graph.settings.update { it.copy(favoriteTeam = null) } }) { Text("Remove") }
        }
        Hint("Follows every game of your team: league, cups and European competitions. Scores come from ESPN.")
        OutlinedTextField(query, { query = it }, label = { Text("Search for a team, e.g. Arsenal, Lakers") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        Hint(when {
            sports.teamsLoad == io.github.notchisland.core.LoadState.Loading -> "Loading teams from 21 leagues…"
            sports.teamsLoad.errorMessage != null -> sports.teamsLoad.errorMessage!!
            else -> "${sports.allTeams.size} teams."
        })
        graph.sports.search(query).forEach { result ->
            Row(Modifier.fillMaxWidth().clickable {
                graph.settings.update { it.copy(favoriteTeam = result) }
                query = ""
            }.padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                AsyncImage(result.logoUrl, null, modifier = Modifier.size(26.dp))
                Column(Modifier.padding(start = 10.dp)) {
                    Text(result.name, color = Color.White)
                    Text(result.league?.title ?: "", color = Color.White.copy(0.6f), fontSize = 12.sp)
                }
            }
        }
    }
}

@Composable
private fun LyricsPage(graph: NotchGraph, settings: AppSettings, resumes: Int) {
    val context = LocalContext.current
    var refresh by remember { mutableIntStateOf(0) }
    val mic = remember(resumes, refresh) { granted(context, Manifest.permission.RECORD_AUDIO) }
    val request = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { refresh++ }
    Section("Lyrics") {
        SwitchRow("Show synced lyrics", settings.lyricsEnabled) { v -> graph.settings.update { it.copy(lyricsEnabled = v) } }
        SwitchRow("Show the sung line under the island", settings.lyricsUnderIsland) { v -> graph.settings.update { it.copy(lyricsUnderIsland = v) } }
        Text("Timing: %+.2fs".format(settings.lyricsOffset), color = Color.White)
        Slider(settings.lyricsOffset.toFloat(), { v -> graph.settings.update { it.copy(lyricsOffset = (v * 10).toInt() / 10.0) } }, valueRange = -2f..2f)
        Hint("Move lyrics earlier (+) or later (−) if they run behind or ahead of the song. Lyrics come from LRCLIB.net.")
    }
    Section("Floating lyrics") {
        Choices(LyricsStyle.entries.take(3), settings.floatingLyricsStyle, { it.title }) { v -> graph.settings.update { it.copy(floatingLyricsStyle = v) } }
        Choices(LyricsStyle.entries.drop(3), settings.floatingLyricsStyle, { it.title }) { v -> graph.settings.update { it.copy(floatingLyricsStyle = v) } }
        SwitchRow("Only on the home screen", settings.floatingLyricsHomeOnly) { v -> graph.settings.update { it.copy(floatingLyricsHomeOnly = v) } }
        SwitchRow("Tint with the album's color", settings.floatingLyricsTint) { v -> graph.settings.update { it.copy(floatingLyricsTint = v) } }
        Choices(LyricsTextSize.entries, settings.floatingLyricsSize, { it.title }) { v -> graph.settings.update { it.copy(floatingLyricsSize = v) } }
        Hint("Floating lyrics don't take touches: everything under them keeps working.")
    }
    Section("Edge glow") {
        SwitchRow("Glow around the screen edge while music plays", settings.edgeGlowEnabled) { v -> graph.settings.update { it.copy(edgeGlowEnabled = v) } }
        SwitchRow("Pulse with the sound", settings.edgeGlowReactsToAudio, enabled = settings.edgeGlowEnabled) { v ->
            if (v && !mic) request.launch(Manifest.permission.RECORD_AUDIO)
            graph.settings.update { it.copy(edgeGlowReactsToAudio = v) }
        }
        Hint("The glow takes the album's color and flashes as each lyric line starts. To pulse with the sound, Android asks for the microphone permission: NotchIsland only measures how loud the phone's own sound is and never records anything.")
    }
}

@Composable
private fun LockScreenPage(graph: NotchGraph, settings: AppSettings) {
    Section("Lock-screen player") {
        SwitchRow("Show the player on the lock screen", settings.lockScreenEnabled) { v -> graph.settings.update { it.copy(lockScreenEnabled = v) } }
        Hint("Tap the cover to switch between compact, big cover and lyrics. Needs the accessibility service: Android keeps other overlays off the lock screen.")
        Text("Lyrics on the lock screen", color = Color.White)
        Choices(listOf(LyricsStyle.BigLyrics, LyricsStyle.BottomLine, LyricsStyle.Stars), settings.lockScreenLyricsStyle, { it.title }) { v ->
            graph.settings.update { it.copy(lockScreenLyricsStyle = v) }
        }
    }
}

@Composable
private fun CalendarPage(graph: NotchGraph, settings: AppSettings) {
    Section("Heads-up") {
        Text("Show the next event on the island", color = Color.White)
        Choices(listOf(0, 5, 10, 15, 30), settings.eventHeadsUpMinutes, { if (it == 0) "Off" else "${it}m" }) { v ->
            graph.settings.update { it.copy(eventHeadsUpMinutes = v) }
        }
        Hint("Events come from every calendar on your phone (Google, Outlook, Samsung and others). New events open in your calendar app, which also handles alerts.")
    }
}

@Composable
private fun DropPage(graph: NotchGraph, settings: AppSettings) {
    Section("Drop Zone") {
        SwitchRow("Remove files after saving them to Downloads", settings.removeAfterSaving) { v -> graph.settings.update { it.copy(removeAfterSaving = v) } }
        Hint("Share any file, photo or link to NotchIsland and it waits in the drop zone. From the island you can share it again, open it or save everything to Downloads/NotchIsland.")
    }
}

@Composable
private fun WallpaperPage(graph: NotchGraph, settings: AppSettings) {
    val context = LocalContext.current
    val library by graph.wallpapers.flow.collectAsStateWithLifecycle()
    var prompt by remember { mutableStateOf("") }
    val hasKey = remember { graph.wallpapers.hasApiKey }

    Section("Wallpaper") {
        Choices(listOf("light", "dark"), settings.wallpaperTheme, { it.replaceFirstChar(Char::uppercase) }) { v -> graph.settings.update { it.copy(wallpaperTheme = v) } }
        Choices(listOf("both", "home", "lock"), settings.wallpaperTarget, {
            when (it) { "home" -> "Home screen"; "lock" -> "Lock screen"; else -> "Both" }
        }) { v -> graph.settings.update { it.copy(wallpaperTarget = v) } }
        OutlinedButton(onClick = { context.startActivity(PickerActivity.intent(context, PickerActivity.Kind.Wallpaper)) }) { Text("Add Your Own…") }
        library.message?.let { Hint(it) }
    }
    WallpaperCatalog.sections(library.items, settings.wallpaperTheme).forEach { (category, items) ->
        Text(category.title, color = Color.White, fontWeight = FontWeight.SemiBold, fontSize = 16.sp)
        items.chunked(3).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                row.forEach { item -> WallpaperTile(graph, item, item.id == settings.currentWallpaperId, Modifier.weight(1f)) }
                repeat(3 - row.size) { Spacer(Modifier.weight(1f)) }
            }
        }
    }
    Section("✨ Design one with Claude") {
        Hint("Describe a wallpaper and Claude designs it: the style, colors and mood. NotchIsland paints it at your screen's resolution and adds it to your library.")
        OutlinedTextField(prompt, { prompt = it }, label = { Text("e.g. calm sunrise over misty hills") }, modifier = Modifier.fillMaxWidth())
        Button(enabled = hasKey && !library.working && prompt.isNotBlank(), onClick = { graph.wallpapers.generate(prompt) }) {
            Text(if (library.working) "Designing…" else "Design")
        }
        if (!hasKey) Hint("Add your Anthropic API key on the Claude page first.")
        else Hint("Each design is one request to Claude, billed to your account.")
    }
    Hint("Wall art: public-domain works from the Art Institute of Chicago (CC0). Places: NASA photographs (public domain). Graphic designs: originals made for NotchIsland.")
}

@Composable
private fun WallpaperTile(graph: NotchGraph, item: WallpaperItem, current: Boolean, modifier: Modifier) {
    val bitmap by produceState<Bitmap?>(null, item.id) {
        value = withContext(Dispatchers.IO) { graph.wallpapers.loadBitmap(item, thumbnail = true) }
    }
    Column(modifier.clickable { graph.wallpapers.apply(item) }) {
        Box(
            Modifier.fillMaxWidth().aspectRatio(1.6f).clip(RoundedCornerShape(10.dp))
                .then(if (current) Modifier.border(3.dp, Color(0xFF0A84FF), RoundedCornerShape(10.dp)) else Modifier),
        ) {
            bitmap?.let { Image(it.asImageBitmap(), null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize()) }
        }
        Text(item.name, color = Color.White, fontSize = 12.sp, maxLines = 1, modifier = Modifier.padding(top = 4.dp))
        if (item.custom) Text("Remove", color = Color.White.copy(0.5f), fontSize = 11.sp, modifier = Modifier.clickable { graph.wallpapers.remove(item) })
    }
}

@Composable
private fun ToolsPage(graph: NotchGraph, settings: AppSettings) {
    val context = LocalContext.current
    Section("Timer and focus") {
        Text("Focus session: ${settings.focusMinutes} min", color = Color.White)
        Slider(settings.focusMinutes.toFloat(), { v -> graph.settings.update { it.copy(focusMinutes = v.toInt()) } }, valueRange = 5f..90f, steps = 16)
        Text("Break: ${settings.breakMinutes} min", color = Color.White)
        Slider(settings.breakMinutes.toFloat(), { v -> graph.settings.update { it.copy(breakMinutes = v.toInt()) } }, valueRange = 1f..30f, steps = 28)
        Hint("While a timer runs, the closed island shows the time left. When it ends the phone buzzes and you get a notification.")
    }
    Section("Sports") {
        SwitchRow("Flash goals, kick-off and final scores of your team", settings.scoreAlerts) { v -> graph.settings.update { it.copy(scoreAlerts = v) } }
    }
    Section("Shortcuts") {
        Hint("One-tap buttons in the Shortcuts widget. Turn the widget on in Layout.")
        settings.shortcuts.forEach { shortcut ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(shortcut.name, color = Color.White)
                    Text(shortcut.target, color = Color.White.copy(0.5f), fontSize = 12.sp, maxLines = 1)
                }
                TextButton(onClick = { graph.settings.update { s -> s.copy(shortcuts = s.shortcuts.filter { it.id != shortcut.id }) } }) { Text("Remove") }
            }
        }
        var site by remember { mutableStateOf("") }
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(site, { site = it }, label = { Text("Website or link") }, singleLine = true, modifier = Modifier.weight(1f))
            TextButton(enabled = site.isNotBlank(), onClick = {
                val target = IslandShortcut.normalizeTarget(site)
                graph.settings.update { it.copy(shortcuts = it.shortcuts + IslandShortcut(name = IslandShortcut.defaultName(target), target = target)) }
                site = ""
            }) { Text("Add") }
        }
        var picking by remember { mutableStateOf(false) }
        OutlinedButton(onClick = { picking = !picking }) { Text(if (picking) "Hide Apps" else "Add an App…") }
        if (picking) {
            val apps = remember {
                val launcher = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
                context.packageManager.queryIntentActivities(launcher, 0)
                    .map { it.loadLabel(context.packageManager).toString() to it.activityInfo.packageName }
                    .distinctBy { it.second }.sortedBy { it.first.lowercase() }
            }
            apps.forEach { (label, pkg) ->
                Text(label, color = Color.White, modifier = Modifier.fillMaxWidth().clickable {
                    graph.settings.update { it.copy(shortcuts = it.shortcuts + IslandShortcut(name = label, target = "app:$pkg")) }
                    picking = false
                }.padding(vertical = 8.dp))
            }
        }
    }
}

@Composable
private fun ClaudePage(graph: NotchGraph, settings: AppSettings) {
    var apiKey by remember { mutableStateOf("") }
    var hasKey by remember { mutableStateOf(graph.wallpapers.hasApiKey) }
    val lyrics by graph.lyrics.flow.collectAsStateWithLifecycle()
    Section("Anthropic API key") {
        if (hasKey) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("🔑 API key saved on this phone", color = Color.White, modifier = Modifier.weight(1f))
                TextButton(onClick = { graph.wallpapers.forgetApiKey(); hasKey = false }) { Text("Remove") }
            }
        } else {
            OutlinedTextField(apiKey, { apiKey = it }, label = { Text("Anthropic API key") }, singleLine = true,
                visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
            Button(enabled = apiKey.isNotBlank(), onClick = { graph.wallpapers.saveApiKey(apiKey); apiKey = ""; hasKey = true }) { Text("Save Key") }
        }
        Hint("Ask Claude, lyrics translation and wallpaper designs use your own key from console.anthropic.com, billed to your account. The key is encrypted with Android's keystore.")
    }
    Section("Translate lyrics") {
        SwitchRow("Show a translation under each lyric line", settings.translateLyrics) { v -> graph.settings.update { it.copy(translateLyrics = v) } }
        var language by remember { mutableStateOf(settings.translationLanguage) }
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(language, { language = it }, label = { Text("Into") }, singleLine = true, modifier = Modifier.weight(1f))
            TextButton(enabled = language.isNotBlank() && language != settings.translationLanguage,
                onClick = { graph.settings.update { it.copy(translationLanguage = language.trim()) } }) { Text("Save") }
        }
        Hint("One request to Claude per song; translations are kept until NotchIsland closes.")
        lyrics.translationError?.let { Text(it, color = Color(0xFFFF9F0A), fontSize = 13.sp) }
    }
}
