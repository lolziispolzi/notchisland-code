package io.github.notchisland.overlay

import android.accessibilityservice.AccessibilityService
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.content.res.Configuration
import android.os.Build
import android.os.IBinder
import android.provider.Settings
import android.view.WindowManager
import android.view.accessibility.AccessibilityEvent
import io.github.notchisland.R
import io.github.notchisland.ui.MainActivity

/**
 * The preferred way to show the island: accessibility overlays sit above the status bar
 * (so the island can surround the camera) and on the lock screen. It only listens for
 * which app is in front, to show floating lyrics on the home screen. It reads nothing else.
 */
class IslandAccessibilityService : AccessibilityService() {
    private var overlays: OverlayManager? = null

    override fun onServiceConnected() {
        super.onServiceConnected()
        // One island at a time: the app-overlay fallback steps aside.
        stopService(Intent(this, OverlayService::class.java))
        overlays = OverlayManager(this, WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY, aboveSystemUi = true).also { it.start() }
        running = true
    }

    override fun onAccessibilityEvent(event: AccessibilityEvent) {
        if (event.eventType == AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) {
            val name = event.packageName?.toString() ?: return
            // The keyboard and system UI don't count as switching apps.
            if (name == "com.android.systemui" || name.contains("inputmethod") || name == packageName) return
            // Only real apps do: keyboards, edge panels and other pop-ups (Samsung has many) don't.
            if (overlays?.isHome(name) != true && packageManager.getLaunchIntentForPackage(name) == null) return
            overlays?.foregroundPackage?.value = name
        }
    }

    override fun onInterrupt() {}

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        overlays?.onConfigurationChanged()
    }

    override fun onDestroy() {
        overlays?.stop()
        overlays = null
        running = false
        super.onDestroy()
    }

    companion object {
        @Volatile var running = false
            private set

        fun isEnabled(context: Context): Boolean {
            val enabled = Settings.Secure.getString(context.contentResolver, Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES) ?: return false
            val me = ComponentName(context, IslandAccessibilityService::class.java).flattenToString()
            return enabled.split(':').any { it.equals(me, ignoreCase = true) }
        }
    }
}

/**
 * Without the accessibility service: the island as a regular app overlay. Android keeps
 * these below the status bar and off the lock screen, so the island sits just under the camera.
 */
class OverlayService : Service() {
    private var overlays: OverlayManager? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (IslandAccessibilityService.running || !Settings.canDrawOverlays(this)) {
            stopSelf()
            return START_NOT_STICKY
        }
        startForegroundCompat()
        if (overlays == null) {
            overlays = OverlayManager(this, WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY, aboveSystemUi = false).also { it.start() }
        }
        return START_STICKY
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        overlays?.onConfigurationChanged()
    }

    override fun onDestroy() {
        overlays?.stop()
        overlays = null
        super.onDestroy()
    }

    private fun startForegroundCompat() {
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(CHANNEL, "Island", NotificationManager.IMPORTANCE_MIN).apply {
            description = "Keeps the island on screen. You can hide this notification in Android's settings."
            setShowBadge(false)
        })
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val notification = Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("NotchIsland is running")
            .setContentText("Turn on the accessibility service to put the island around your camera.")
            .setContentIntent(open)
            .setOngoing(true)
            .build()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startForeground(1, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(1, notification)
        }
    }

    companion object {
        private const val CHANNEL = "island"

        /** Starts the fallback overlay if it's allowed and the accessibility service isn't running. */
        fun startIfNeeded(context: Context) {
            if (IslandAccessibilityService.running || IslandAccessibilityService.isEnabled(context) || !Settings.canDrawOverlays(context)) return
            runCatching { context.startForegroundService(Intent(context, OverlayService::class.java)) }
        }
    }
}

/** Brings the island back after a restart (the accessibility service restarts on its own). */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action == Intent.ACTION_BOOT_COMPLETED) OverlayService.startIfNeeded(context)
    }
}
