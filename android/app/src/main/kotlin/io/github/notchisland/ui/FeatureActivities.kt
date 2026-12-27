package io.github.notchisland.ui

import android.Manifest
import android.app.Activity
import android.app.KeyguardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.hardware.biometrics.BiometricManager
import android.hardware.biometrics.BiometricPrompt
import android.os.Build
import android.os.Bundle
import android.os.CancellationSignal
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.core.content.ContextCompat
import io.github.notchisland.core.WidgetKind
import io.github.notchisland.overlay.OverlayManager

/**
 * Asks for your fingerprint, face or screen lock, then reopens the island on the locked
 * widget. Overlays can't show the system prompt themselves, so this invisible activity does.
 */
class UnlockActivity : Activity() {
    private lateinit var widget: WidgetKind

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        widget = WidgetKind.entries.firstOrNull { it.name == intent.getStringExtra(EXTRA_WIDGET) } ?: WidgetKind.Media
        if (savedInstanceState != null) return
        val keyguard = getSystemService(KeyguardManager::class.java)
        if (!keyguard.isDeviceSecure) {
            Toast.makeText(this, "Set a screen lock (PIN, pattern or password) first.", Toast.LENGTH_LONG).show()
            finish()
            return
        }
        if (Build.VERSION.SDK_INT >= 29) prompt() else confirmCredential()
    }

    private fun prompt() {
        val builder = BiometricPrompt.Builder(this)
            .setTitle("Unlock ${widget.title}")
            .setSubtitle("NotchIsland")
        if (Build.VERSION.SDK_INT >= 30) {
            builder.setAllowedAuthenticators(BiometricManager.Authenticators.BIOMETRIC_WEAK or BiometricManager.Authenticators.DEVICE_CREDENTIAL)
        } else {
            @Suppress("DEPRECATION") builder.setDeviceCredentialAllowed(true)
        }
        builder.build().authenticate(CancellationSignal(), mainExecutor, object : BiometricPrompt.AuthenticationCallback() {
            override fun onAuthenticationSucceeded(result: BiometricPrompt.AuthenticationResult) = done(true)
            override fun onAuthenticationError(errorCode: Int, errString: CharSequence) = done(false)
        })
    }

    @Suppress("DEPRECATION")
    private fun confirmCredential() {
        val intent = getSystemService(KeyguardManager::class.java).createConfirmDeviceCredentialIntent("Unlock ${widget.title}", "NotchIsland")
        if (intent == null) done(true) else startActivityForResult(intent, 1)
    }

    @Deprecated("Activity result API is not needed for a one-shot prompt")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        done(resultCode == RESULT_OK)
    }

    private fun done(success: Boolean) {
        if (success) OverlayManager.active?.island?.unlocked(widget)
        finish()
    }

    companion object {
        private const val EXTRA_WIDGET = "widget"

        fun intent(context: Context, widget: WidgetKind): Intent =
            Intent(context, UnlockActivity::class.java).putExtra(EXTRA_WIDGET, widget.name).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}

/** The front camera, full screen and mirrored. Tap anywhere to close. */
class MirrorActivity : ComponentActivity() {
    private lateinit var preview: PreviewView

    private val permission = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) startCamera() else {
            Toast.makeText(this, "NotchIsland needs the camera for the mirror.", Toast.LENGTH_LONG).show()
            finish()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        preview = PreviewView(this).apply {
            // The front camera preview is already mirrored, like a real mirror.
            scaleType = PreviewView.ScaleType.FILL_CENTER
            setOnClickListener { finish() }
        }
        setContentView(FrameLayout(this).apply {
            setBackgroundColor(android.graphics.Color.BLACK)
            addView(preview, ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        })
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) startCamera()
        else permission.launch(Manifest.permission.CAMERA)
    }

    private fun startCamera() {
        val future = ProcessCameraProvider.getInstance(this)
        future.addListener({
            runCatching {
                val provider = future.get()
                val usecase = Preview.Builder().build().also { it.setSurfaceProvider(preview.surfaceProvider) }
                provider.unbindAll()
                // The front camera, or any camera on devices without one.
                val selector = if (provider.hasCamera(CameraSelector.DEFAULT_FRONT_CAMERA)) CameraSelector.DEFAULT_FRONT_CAMERA
                else CameraSelector.DEFAULT_BACK_CAMERA
                provider.bindToLifecycle(this, selector, usecase)
            }.onFailure {
                Toast.makeText(this, "Couldn't open the front camera.", Toast.LENGTH_LONG).show()
                finish()
            }
        }, ContextCompat.getMainExecutor(this))
    }
}

/**
 * Installs a downloaded update: asks once for permission to install apps, then opens
 * Android's install screen, where you tap Update.
 */
class InstallUpdateActivity : Activity() {
    override fun onResume() {
        super.onResume()
        val updates = io.github.notchisland.data.NotchGraph.from(this).updates
        if (updates.flow.value.downloaded == null) {
            updates.download(thenInstall = true)
            Toast.makeText(this, "Downloading the update…", Toast.LENGTH_SHORT).show()
            finish()
            return
        }
        if (!packageManager.canRequestPackageInstalls()) {
            Toast.makeText(this, "Allow NotchIsland to install updates, then go back.", Toast.LENGTH_LONG).show()
            startActivity(Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, android.net.Uri.parse("package:$packageName")))
            return
        }
        updates.verifiedApk().onSuccess { file ->
            val uri = androidx.core.content.FileProvider.getUriForFile(this, "$packageName.files", file)
            startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
        }.onFailure { e ->
            val message = if (e is io.github.notchisland.data.UpdateRepository.SignatureMismatch)
                "This update is signed differently from your copy. Uninstall NotchIsland, then install the new version from the downloads page."
            else "The update couldn't be read. Try again later."
            Toast.makeText(this, message, Toast.LENGTH_LONG).show()
        }
        finish()
    }
}
