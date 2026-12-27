package io.github.notchisland.data

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.media.MediaMetadata
import android.media.session.MediaController
import android.media.session.MediaSessionManager
import android.media.session.PlaybackState
import android.os.SystemClock
import android.provider.Settings
import android.service.notification.NotificationListenerService
import io.github.notchisland.core.ArtworkPalette
import io.github.notchisland.core.Track
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * Lets NotchIsland read media sessions (what's playing in Spotify, YouTube Music and any
 * other player). Android requires notification access for that; notifications themselves
 * are never read.
 */
class MediaListenerService : NotificationListenerService() {
    override fun onListenerConnected() {
        super.onListenerConnected()
        NotchGraph.from(this).media.start()
    }
}

data class NowPlaying(
    val track: Track? = null,
    val isPlaying: Boolean = false,
    val artwork: Bitmap? = null,
    /** ARGB accent color from the artwork. */
    val accent: Int = 0xFF30D158.toInt(),
    val appName: String = "",
    val packageName: String = "",
    /** Position in seconds when [positionTime] (elapsedRealtime) was measured. */
    val position: Double = 0.0,
    val positionTime: Long = 0,
    val speed: Float = 1f,
    val shuffle: Boolean = false,
    val repeating: Boolean = false,
    val canSeek: Boolean = false,
    /** Android's media sessions only expose shuffle and repeat on some devices. */
    val canShuffle: Boolean = false,
) {
    /** Elapsed seconds now, estimated between player updates. */
    fun elapsed(now: Long = SystemClock.elapsedRealtime()): Double {
        val running = if (isPlaying) (now - positionTime) / 1000.0 * speed else 0.0
        val elapsed = position + running
        val duration = track?.duration ?: 0.0
        return if (duration > 0) elapsed.coerceIn(0.0, duration) else elapsed.coerceAtLeast(0.0)
    }
}

/** What's playing, from Android's media sessions. Works with any player that shows media controls. */
class MediaRepository(private val context: Context) {
    private val state = MutableStateFlow(NowPlaying())
    val flow: StateFlow<NowPlaying> = state.asStateFlow()
    val value: NowPlaying get() = state.value

    private val sessionManager = context.getSystemService(MediaSessionManager::class.java)
    private val listener = ComponentName(context, MediaListenerService::class.java)
    private var controller: MediaController? = null
    private var started = false
    private var artworkKey: String? = null

    private val sessionsListener = MediaSessionManager.OnActiveSessionsChangedListener { controllers ->
        select(controllers ?: emptyList())
    }

    private val callback = object : MediaController.Callback() {
        override fun onMetadataChanged(metadata: MediaMetadata?) = refresh()
        override fun onPlaybackStateChanged(state: PlaybackState?) = refresh()
        override fun onSessionDestroyed() = refreshSessions()
    }

    /** True when the user allowed notification access, which media sessions need. */
    val hasAccess: Boolean
        get() = Settings.Secure.getString(context.contentResolver, "enabled_notification_listeners")
            ?.contains(context.packageName) == true

    fun start() {
        if (!hasAccess) return
        try {
            if (!started) {
                sessionManager.addOnActiveSessionsChangedListener(sessionsListener, listener)
                started = true
            }
            refreshSessions()
        } catch (e: SecurityException) {
            started = false
        }
    }

    private fun refreshSessions() {
        try {
            select(sessionManager.getActiveSessions(listener))
        } catch (e: SecurityException) {
            select(emptyList())
        }
    }

    private fun select(controllers: List<MediaController>) {
        // Prefer a playing session; otherwise the most recent one.
        val next = controllers.firstOrNull { it.playbackState?.state == PlaybackState.STATE_PLAYING } ?: controllers.firstOrNull()
        if (next?.sessionToken != controller?.sessionToken) {
            controller?.unregisterCallback(callback)
            controller = next
            next?.registerCallback(callback)
        }
        refresh()
    }

    private fun refresh() {
        val c = controller
        if (c == null) {
            state.value = NowPlaying()
            return
        }
        val metadata = c.metadata
        val playback = c.playbackState
        val title = metadata?.getString(MediaMetadata.METADATA_KEY_TITLE).orEmpty()
        val artist = metadata?.getString(MediaMetadata.METADATA_KEY_ARTIST)
            ?: metadata?.getString(MediaMetadata.METADATA_KEY_ALBUM_ARTIST).orEmpty()
        val album = metadata?.getString(MediaMetadata.METADATA_KEY_ALBUM).orEmpty()
        val duration = (metadata?.getLong(MediaMetadata.METADATA_KEY_DURATION) ?: 0L) / 1000.0
        val track = if (title.isEmpty()) null else Track(title, artist, album, duration.coerceAtLeast(0.0))

        val previous = state.value
        var artwork = previous.artwork
        var accent = previous.accent
        val key = "$title|$artist|$album"
        if (key != artworkKey) {
            artworkKey = key
            artwork = metadata?.getBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART)
                ?: metadata?.getBitmap(MediaMetadata.METADATA_KEY_ART)
                ?: metadata?.getBitmap(MediaMetadata.METADATA_KEY_DISPLAY_ICON)
            accent = artwork?.let(::accentOf) ?: 0xFF30D158.toInt()
        }

        val actions = playback?.actions ?: 0L
        state.value = NowPlaying(
            track = track,
            isPlaying = playback?.state == PlaybackState.STATE_PLAYING,
            artwork = artwork,
            accent = accent,
            appName = appName(c.packageName),
            packageName = c.packageName,
            position = (playback?.position ?: 0L) / 1000.0,
            positionTime = playback?.lastPositionUpdateTime?.takeIf { it > 0 } ?: SystemClock.elapsedRealtime(),
            speed = playback?.playbackSpeed?.takeIf { it > 0f } ?: 1f,
            canSeek = actions and PlaybackState.ACTION_SEEK_TO != 0L,
        )
    }


    private fun accentOf(bitmap: Bitmap): Int? = runCatching {
        val small = Bitmap.createScaledBitmap(bitmap, 24, 24, true)
        val pixels = IntArray(24 * 24)
        small.getPixels(pixels, 0, 24, 0, 0, 24, 24)
        ArtworkPalette.accent(pixels)
    }.getOrNull()

    private fun appName(packageName: String): String = runCatching {
        val pm = context.packageManager
        pm.getApplicationLabel(pm.getApplicationInfo(packageName, 0)).toString()
    }.getOrDefault(packageName)

    fun playPause() {
        val controls = controller?.transportControls ?: return
        if (value.isPlaying) controls.pause() else controls.play()
    }

    fun next() = controller?.transportControls?.skipToNext()
    fun previous() = controller?.transportControls?.skipToPrevious()

    fun seek(seconds: Double) {
        controller?.transportControls?.seekTo((seconds * 1000).toLong())
        state.value = value.copy(position = seconds, positionTime = SystemClock.elapsedRealtime())
    }

    // Android's built-in media sessions don't expose shuffle or repeat to other apps.
    fun toggleShuffle() = Unit
    fun toggleRepeat() = Unit

    /** Opens the playing app, or Spotify (or its store page) when nothing plays. */
    fun openPlayer() {
        val pm = context.packageManager
        val target = value.packageName.ifEmpty { SPOTIFY }
        val intent = pm.getLaunchIntentForPackage(target)
            ?: Intent(Intent.ACTION_VIEW, android.net.Uri.parse("https://open.spotify.com"))
        context.startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    companion object {
        const val SPOTIFY = "com.spotify.music"

        fun isInstalled(context: Context, packageName: String) = try {
            context.packageManager.getPackageInfo(packageName, 0); true
        } catch (e: PackageManager.NameNotFoundException) {
            false
        }
    }
}
