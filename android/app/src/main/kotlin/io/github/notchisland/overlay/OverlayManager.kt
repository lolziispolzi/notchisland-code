package io.github.notchisland.overlay

import android.app.KeyguardManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.graphics.PixelFormat
import android.graphics.Rect
import android.os.Build
import android.os.Bundle
import android.view.Gravity
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.FrameLayout
import androidx.compose.runtime.Composable
import androidx.compose.ui.platform.ComposeView
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import androidx.lifecycle.ViewModelStore
import androidx.lifecycle.ViewModelStoreOwner
import androidx.lifecycle.setViewTreeLifecycleOwner
import androidx.lifecycle.setViewTreeViewModelStoreOwner
import androidx.savedstate.SavedStateRegistry
import androidx.savedstate.SavedStateRegistryController
import androidx.savedstate.SavedStateRegistryOwner
import androidx.savedstate.setViewTreeSavedStateRegistryOwner
import io.github.notchisland.core.ClosedActivity
import io.github.notchisland.core.LyricsStyle
import io.github.notchisland.data.NotchGraph
import io.github.notchisland.ui.overlays.EdgeGlow
import io.github.notchisland.ui.overlays.FloatingLyrics
import io.github.notchisland.ui.overlays.LockScreenPlayer
import io.github.notchisland.ui.island.Island
import io.github.notchisland.ui.island.IslandMetrics
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch

/**
 * Hosts every NotchIsland window: the island around the camera, floating lyrics, the edge
 * glow and the lock-screen player. Used by the accessibility service (windows above the
 * status bar and lock screen) or, without it, by the overlay service (app overlays).
 */
class OverlayManager(
    private val context: Context,
    private val windowType: Int,
    /** Accessibility overlays sit above the status bar and the lock screen; app overlays don't. */
    val aboveSystemUi: Boolean,
) {
    private val graph = NotchGraph.from(context)
    val island = IslandController(graph)
    private val windowManager = context.getSystemService(WindowManager::class.java)
    private val lifecycle = OverlayLifecycle()
    private val jobs = mutableListOf<Job>()

    /** Package of the app in front, from the accessibility service (null when unknown). */
    val foregroundPackage = MutableStateFlow<String?>(null)
    private val locked = MutableStateFlow(isLocked())
    private val homePackages: Set<String> = homePackages()

    private var islandView: FrameLayout? = null
    private var islandParams: WindowManager.LayoutParams? = null
    private var lyricsView: View? = null
    private var glowView: View? = null
    private var lockView: View? = null
    private var shrinkJob: Job? = null

    private val screenReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            locked.value = isLocked()
            if (intent.action == Intent.ACTION_SCREEN_OFF) island.close()
        }
    }

    fun start() {
        active = this
        lifecycle.start()
        addIsland()
        ContextCompat.registerReceiver(context, screenReceiver, IntentFilter().apply {
            addAction(Intent.ACTION_SCREEN_OFF)
            addAction(Intent.ACTION_SCREEN_ON)
            addAction(Intent.ACTION_USER_PRESENT)
        }, ContextCompat.RECEIVER_NOT_EXPORTED)

        // Resize and refocus the island window as it opens, closes and changes.
        jobs += graph.scope.launch {
            combine(island.flow, island.closedActivity, graph.settings.flow, graph.lyrics.flow) { ui, activity, settings, lyrics ->
                IslandMetrics.windowSize(context, ui, activity, settings, lyrics.lyrics?.isSynced == true)
            }.collect { applyIslandSize(it) }
        }
        // Show or hide the other windows.
        jobs += graph.scope.launch {
            combine(graph.settings.flow, graph.media.flow, graph.lyrics.flow, locked, foregroundPackage) { settings, media, lyrics, isLocked, front ->
                val playing = media.isPlaying && media.track != null
                val onHome = front == null || front in homePackages
                Triple(
                    // Floating lyrics
                    settings.floatingLyricsStyle != LyricsStyle.Off && settings.lyricsEnabled && playing &&
                        lyrics.lyrics?.isSynced == true && !isLocked && (!settings.floatingLyricsHomeOnly || !aboveSystemUi || onHome),
                    // Edge glow
                    settings.edgeGlowEnabled && playing && !isLocked,
                    // Lock-screen player
                    aboveSystemUi && settings.lockScreenEnabled && isLocked && media.track != null,
                ) to (settings.edgeGlowEnabled && settings.edgeGlowReactsToAudio && playing)
            }.collect { (windows, audio) ->
                setLyricsWindow(windows.first)
                setGlowWindow(windows.second)
                setLockWindow(windows.third)
                graph.audio.use("glow", audio)
            }
        }
    }

    fun stop() {
        if (active === this) active = null
        jobs.forEach { it.cancel() }
        jobs.clear()
        runCatching { context.unregisterReceiver(screenReceiver) }
        listOfNotNull(islandView, lyricsView, glowView, lockView).forEach { runCatching { windowManager.removeView(it) } }
        islandView = null; lyricsView = null; glowView = null; lockView = null
        graph.audio.use("glow", false)
        lifecycle.stop()
    }

    companion object {
        /** The running overlay host, for opening the island from the app (and from tests). */
        @Volatile var active: OverlayManager? = null
            private set
    }

    /** Called when the screen rotates or the display changes. */
    fun onConfigurationChanged() {
        islandParams?.let { params ->
            val size = IslandMetrics.windowSize(context, island.value, island.closedActivity.value, graph.settings.value,
                graph.lyrics.flow.value.lyrics?.isSynced == true)
            applyIslandSize(size, force = true)
            params.x = 0
        }
    }

    // MARK: - Island window

    private fun addIsland() {
        val container = object : FrameLayout(context) {
            override fun dispatchTouchEvent(event: MotionEvent): Boolean {
                // A tap anywhere else on the screen closes the island.
                if (event.action == MotionEvent.ACTION_OUTSIDE) {
                    if (island.value.isOpen) island.close()
                    return true
                }
                return super.dispatchTouchEvent(event)
            }

            override fun dispatchKeyEvent(event: KeyEvent): Boolean {
                if (event.keyCode == KeyEvent.KEYCODE_BACK && island.value.isOpen) {
                    if (event.action == KeyEvent.ACTION_UP) island.close()
                    return true
                }
                return super.dispatchKeyEvent(event)
            }
        }
        // Compose looks for these on the window's root view.
        container.setViewTreeLifecycleOwner(lifecycle)
        container.setViewTreeSavedStateRegistryOwner(lifecycle)
        container.setViewTreeViewModelStoreOwner(lifecycle)
        container.addView(composeView { Island(graph, island, onOpenSettings = ::openSettings) })
        val params = baseParams(touchable = true).apply {
            gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
            flags = flags or WindowManager.LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL
            width = 1
            height = 1
        }
        windowManager.addView(container, params)
        islandView = container
        islandParams = params
    }

    private var shownSize: IslandMetrics.WindowSize? = null

    private fun applyIslandSize(size: IslandMetrics.WindowSize, force: Boolean = false) {
        val view = islandView ?: return
        val params = islandParams ?: return
        if (size == shownSize && !force) return
        val previous = shownSize
        shownSize = size
        shrinkJob?.cancel()
        val update = {
            params.width = size.width
            params.height = size.height
            params.x = size.x
            params.y = size.y
            // Open: take focus so the keyboard works in notes and Back closes the island.
            params.flags = if (size.focusable) params.flags and WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE.inv()
            else params.flags or WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
            runCatching { windowManager.updateViewLayout(view, params) }
        }
        val shrinking = previous != null && (size.width < previous.width || size.height < previous.height)
        if (shrinking && !force) {
            // Let the close animation play inside the larger window, then shrink it.
            shrinkJob = graph.scope.launch {
                delay(320)
                update()
            }
        } else {
            update()
        }
    }

    private fun openSettings() {
        island.close()
        context.startActivity(Intent(context, io.github.notchisland.ui.MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    // MARK: - Other windows

    private fun setLyricsWindow(show: Boolean) {
        if (show && lyricsView == null) {
            lyricsView = composeView { FloatingLyrics(graph) }.also {
                windowManager.addView(it, fullScreenParams())
            }
        } else if (!show && lyricsView != null) {
            runCatching { windowManager.removeView(lyricsView) }
            lyricsView = null
        }
    }

    private fun setGlowWindow(show: Boolean) {
        if (show && glowView == null) {
            glowView = composeView { EdgeGlow(graph) }.also { windowManager.addView(it, fullScreenParams()) }
        } else if (!show && glowView != null) {
            runCatching { windowManager.removeView(glowView) }
            glowView = null
        }
    }

    private fun setLockWindow(show: Boolean) {
        if (show && lockView == null) {
            val params = baseParams(touchable = true).apply {
                gravity = Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL
                width = WindowManager.LayoutParams.MATCH_PARENT
                height = WindowManager.LayoutParams.WRAP_CONTENT
                y = (context.resources.displayMetrics.density * 140).toInt()
            }
            lockView = composeView { LockScreenPlayer(graph) }.also { windowManager.addView(it, params) }
        } else if (!show && lockView != null) {
            runCatching { windowManager.removeView(lockView) }
            lockView = null
        }
    }

    private fun fullScreenParams() = baseParams(touchable = false).apply {
        width = WindowManager.LayoutParams.MATCH_PARENT
        height = WindowManager.LayoutParams.MATCH_PARENT
    }

    private fun baseParams(touchable: Boolean) = WindowManager.LayoutParams(
        WindowManager.LayoutParams.WRAP_CONTENT,
        WindowManager.LayoutParams.WRAP_CONTENT,
        windowType,
        WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
            WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or
            WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS or
            WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED or
            (if (touchable) 0 else WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE),
        PixelFormat.TRANSLUCENT,
    ).apply {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            // Draw into the camera cutout area.
            layoutInDisplayCutoutMode = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R)
                WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
            else WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
        }
        if (!touchable && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            // Android 12+ blocks touches through overlays unless they are see-through enough.
            alpha = 0.8f
        }
    }

    private fun composeView(content: @Composable () -> Unit): ComposeView = ComposeView(context).apply {
        setViewTreeLifecycleOwner(lifecycle)
        setViewTreeSavedStateRegistryOwner(lifecycle)
        setViewTreeViewModelStoreOwner(lifecycle)
        setContent(content)
    }

    private fun isLocked(): Boolean = context.getSystemService(KeyguardManager::class.java)?.isKeyguardLocked == true

    fun isHome(packageName: String) = packageName in homePackages

    private fun homePackages(): Set<String> {
        val intent = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME)
        return context.packageManager.queryIntentActivities(intent, 0).map { it.activityInfo.packageName }.toSet()
    }

    /** Lets Compose run outside an activity. */
    private class OverlayLifecycle : LifecycleOwner, SavedStateRegistryOwner, ViewModelStoreOwner {
        private val registry = LifecycleRegistry(this)
        private val savedState = SavedStateRegistryController.create(this)
        private val store = ViewModelStore()
        override val lifecycle: Lifecycle get() = registry
        override val savedStateRegistry: SavedStateRegistry get() = savedState.savedStateRegistry
        override val viewModelStore: ViewModelStore get() = store

        fun start() {
            savedState.performRestore(Bundle())
            registry.currentState = Lifecycle.State.RESUMED
        }

        fun stop() {
            registry.currentState = Lifecycle.State.DESTROYED
            store.clear()
        }
    }
}

/** Where the camera is, for placing the island. */
object CameraCutout {
    /** The top cutout in screen pixels, or null on screens without one. */
    fun rect(context: Context): Rect? {
        val windowManager = context.getSystemService(WindowManager::class.java) ?: return null
        val cutout = when {
            Build.VERSION.SDK_INT >= Build.VERSION_CODES.R -> windowManager.currentWindowMetrics.windowInsets.displayCutout
            Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q -> @Suppress("DEPRECATION") windowManager.defaultDisplay.cutout
            else -> null
        } ?: return null
        return cutout.boundingRects.filter { it.top <= 0 || it.top < it.height() }.minByOrNull { it.top }
    }
}
