package io.github.notchisland.data

import android.content.Context
import io.github.notchisland.NotchApp
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import java.io.File

/** Everything the app shares: settings and the data behind each widget. One per process. */
class NotchGraph(context: Context) {
    val app: Context = context.applicationContext
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    val settings = SettingsStore(File(app.filesDir, "settings.json"))
    val media = MediaRepository(app)
    val lyrics = LyricsRepository(app, scope, settings, media)
    val weather = WeatherRepository(app, scope, settings)
    val sports = SportsRepository(scope, settings)
    val calendar = CalendarRepository(app, scope, settings)
    val notes = NotesRepository(File(app.filesDir, "notes.json"))
    val battery = BatteryRepository(app)
    val shelf = ShelfRepository(app, scope, settings)
    val wallpapers = WallpaperRepository(app, scope, settings)
    val audio = AudioLevelMonitor()
    val timer = TimerRepository(app, scope, settings)
    val ask = AskRepository(app, scope)
    val updates = UpdateRepository(app, scope, settings)

    companion object {
        fun from(context: Context): NotchGraph = (context.applicationContext as NotchApp).graph
    }
}
