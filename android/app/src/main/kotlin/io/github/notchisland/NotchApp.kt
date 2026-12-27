package io.github.notchisland

import android.app.Application
import android.util.Log
import io.github.notchisland.data.NotchGraph
import java.io.File

class NotchApp : Application() {
    lateinit var graph: NotchGraph
        private set

    override fun onCreate() {
        super.onCreate()
        // Keep a record of crashes so they can be attached to bug reports.
        val previous = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            runCatching { File(filesDir, "error.log").appendText("[${java.time.Instant.now()}] ${Log.getStackTraceString(error)}\n\n") }
            previous?.uncaughtException(thread, error)
        }
        graph = NotchGraph(this)
        graph.media.start()
        graph.updates.start()
    }
}
