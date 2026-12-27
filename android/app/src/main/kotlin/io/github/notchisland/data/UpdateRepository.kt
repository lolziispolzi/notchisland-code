package io.github.notchisland.data

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import io.github.notchisland.BuildConfig
import io.github.notchisland.core.AvailableUpdate
import io.github.notchisland.core.Updates
import io.github.notchisland.ui.InstallUpdateActivity
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.net.HttpURLConnection
import java.net.URL

data class UpdateState(
    val available: AvailableUpdate? = null,
    /** The downloaded APK, ready to install. */
    val downloaded: File? = null,
    val working: Boolean = false,
    val status: String = "",
)

/**
 * Keeps NotchIsland up to date from the public downloads page. Android doesn't let apps
 * installed from an APK update themselves silently, so it downloads the new version and
 * posts a notification; tapping it opens Android's install screen.
 */
class UpdateRepository(private val context: Context, private val scope: CoroutineScope, private val settings: SettingsStore) {
    private val state = MutableStateFlow(UpdateState(status = "You have NotchIsland $currentVersion."))
    val flow: StateFlow<UpdateState> = state.asStateFlow()
    private var loop: Job? = null
    private var notified: String? = null

    companion object {
        val currentVersion: String get() = BuildConfig.VERSION_NAME
        /** Builds made outside a release never update themselves. */
        val isReleaseBuild: Boolean get() = !BuildConfig.DEBUG && Updates.isNewer(currentVersion, "0.1.0")
        private const val NOTIFICATION_ID = 4202
    }

    fun start() {
        if (!isReleaseBuild || loop != null) return
        loop = scope.launch {
            delay(30_000)
            while (true) {
                check(manual = false)
                delay(Updates.CHECK_INTERVAL_MILLIS)
            }
        }
    }

    fun check(manual: Boolean) {
        if (state.value.working) return
        state.value = state.value.copy(working = true, status = if (manual) "Checking for updates…" else state.value.status)
        scope.launch {
            val update = runCatching {
                withContext(Dispatchers.IO) {
                    Http.get(Updates.LATEST_URL, mapOf("Accept" to "application/vnd.github+json"))?.let(Updates::parse)
                }
            }.getOrNull()
            if (update == null) {
                state.value = state.value.copy(working = false, status = if (manual) "Couldn't check for updates. Check your connection." else state.value.status)
                return@launch
            }
            if (!Updates.isNewer(update.version, currentVersion) || update.apkUrl == null) {
                state.value = UpdateState(status = "NotchIsland $currentVersion is the newest version.")
                return@launch
            }
            state.value = state.value.copy(available = update, working = false, status = "NotchIsland ${update.version} is available.")
            if (settings.value.autoUpdate) download() else notifyOnce(update, ready = false)
        }
    }

    /** Downloads the new APK, then tells you it's ready. */
    fun download(thenInstall: Boolean = false) {
        val update = state.value.available ?: return
        val url = update.apkUrl ?: return
        state.value.downloaded?.takeIf { it.exists() }?.let {
            if (thenInstall) install() else notifyOnce(update, ready = true)
            return
        }
        if (state.value.working) return
        state.value = state.value.copy(working = true, status = "Downloading NotchIsland ${update.version}…")
        scope.launch {
            val file = runCatching { withContext(Dispatchers.IO) { fetch(url, update.apkName) } }.getOrNull()
            if (file == null) {
                state.value = state.value.copy(working = false, status = "The update couldn't be downloaded. Try again later.")
                return@launch
            }
            state.value = state.value.copy(downloaded = file, working = false, status = "NotchIsland ${update.version} is ready to install.")
            if (thenInstall) install() else notifyOnce(update, ready = true)
        }
    }

    private fun fetch(url: String, name: String): File {
        val folder = File(context.cacheDir, "updates").apply { deleteRecursively(); mkdirs() }
        val file = File(folder, name)
        var connection = URL(url).openConnection() as HttpURLConnection
        // GitHub sends downloads through a redirect.
        repeat(5) {
            connection.instanceFollowRedirects = true
            connection.connectTimeout = 15_000
            connection.readTimeout = 60_000
            connection.setRequestProperty("User-Agent", "NotchIsland-Updater (Android)")
            val code = connection.responseCode
            if (code in 300..399) {
                val next = connection.getHeaderField("Location")
                connection.disconnect()
                connection = URL(next).openConnection() as HttpURLConnection
            } else {
                if (code !in 200..299) error("HTTP $code")
                connection.inputStream.use { input -> file.outputStream().use { input.copyTo(it) } }
                connection.disconnect()
                return file
            }
        }
        error("Too many redirects")
    }

    /** Opens the install screen for the downloaded update. */
    fun install() {
        if (state.value.downloaded == null) {
            download(thenInstall = true)
            return
        }
        context.startActivity(Intent(context, InstallUpdateActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    /** The downloaded APK, if it's signed like this app; otherwise Android would refuse it. */
    fun verifiedApk(): Result<File> {
        val file = state.value.downloaded ?: return Result.failure(IllegalStateException("Nothing downloaded"))
        val pm = context.packageManager
        @Suppress("DEPRECATION")
        val flags = if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES else PackageManager.GET_SIGNATURES
        val archive = pm.getPackageArchiveInfo(file.path, flags) ?: return Result.failure(IllegalStateException("Not an app"))
        val installed = pm.getPackageInfo(context.packageName, flags)
        @Suppress("DEPRECATION")
        fun certs(info: android.content.pm.PackageInfo) =
            if (Build.VERSION.SDK_INT >= 28) info.signingInfo?.apkContentsSigners?.map { it.toCharsString() }?.toSet()
            else info.signatures?.map { it.toCharsString() }?.toSet()
        if (archive.packageName != context.packageName) return Result.failure(IllegalStateException("Not NotchIsland"))
        if (certs(archive) != certs(installed)) return Result.failure(SignatureMismatch())
        return Result.success(file)
    }

    class SignatureMismatch : Exception()

    private fun notifyOnce(update: AvailableUpdate, ready: Boolean) {
        val key = update.version + ready
        if (notified == key) return
        notified = key
        runCatching {
            val manager = context.getSystemService(NotificationManager::class.java)
            manager.createNotificationChannel(NotificationChannel("updates", "Updates", NotificationManager.IMPORTANCE_DEFAULT))
            val tap = PendingIntent.getActivity(
                context, 0, Intent(context, InstallUpdateActivity::class.java),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
            val notification = NotificationCompat.Builder(context, "updates")
                .setSmallIcon(android.R.drawable.stat_sys_download_done)
                .setContentTitle(if (ready) "NotchIsland ${update.version} is ready" else "NotchIsland ${update.version} is available")
                .setContentText("Tap to update.")
                .setContentIntent(tap)
                .setAutoCancel(true)
                .build()
            manager.notify(NOTIFICATION_ID, notification)
        }
    }
}
