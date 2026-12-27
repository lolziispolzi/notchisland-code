package io.github.notchisland.ui

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import io.github.notchisland.data.NotchGraph

/** Receives files shared to NotchIsland and puts them in the drop zone. */
class ShareToDropZoneActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val uris = when (intent?.action) {
            Intent.ACTION_SEND -> listOfNotNull(intent.streamExtra())
            Intent.ACTION_SEND_MULTIPLE -> intent.streamExtras()
            else -> emptyList()
        }
        if (uris.isEmpty() && intent?.getStringExtra(Intent.EXTRA_TEXT) != null) {
            // Shared text or a link: keep it as a small text file.
            val text = intent.getStringExtra(Intent.EXTRA_TEXT).orEmpty()
            val file = java.io.File(cacheDir, "Shared text ${System.currentTimeMillis() % 100000}.txt").apply { writeText(text) }
            NotchGraph.from(this).shelf.add(listOf(Uri.fromFile(file)))
        } else {
            NotchGraph.from(this).shelf.add(uris)
        }
        Toast.makeText(this, "Added to the NotchIsland drop zone", Toast.LENGTH_SHORT).show()
        finish()
    }

    @Suppress("DEPRECATION")
    private fun Intent.streamExtra(): Uri? =
        if (Build.VERSION.SDK_INT >= 33) getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java) else getParcelableExtra(Intent.EXTRA_STREAM)

    @Suppress("DEPRECATION")
    private fun Intent.streamExtras(): List<Uri> =
        (if (Build.VERSION.SDK_INT >= 33) getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java) else getParcelableArrayListExtra(Intent.EXTRA_STREAM))
            ?: emptyList()
}

/** Opens a system file or photo picker for the island (overlays can't show pickers themselves). */
class PickerActivity : Activity() {
    enum class Kind { DropZone, Wallpaper }

    private lateinit var kind: Kind

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        kind = Kind.valueOf(intent.getStringExtra(EXTRA_KIND) ?: Kind.DropZone.name)
        if (savedInstanceState != null) return
        val picker = Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
            .setType(if (kind == Kind.Wallpaper) "image/*" else "*/*")
            .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
        @Suppress("DEPRECATION")
        startActivityForResult(picker, 1)
    }

    @Deprecated("Activity result API is not needed for a one-shot picker")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        val uris = mutableListOf<Uri>()
        if (resultCode == RESULT_OK && data != null) {
            data.clipData?.let { clip -> for (i in 0 until clip.itemCount) uris += clip.getItemAt(i).uri }
            if (uris.isEmpty()) data.data?.let { uris += it }
        }
        val graph = NotchGraph.from(this)
        when (kind) {
            Kind.DropZone -> graph.shelf.add(uris)
            Kind.Wallpaper -> graph.wallpapers.import(uris)
        }
        finish()
    }

    companion object {
        private const val EXTRA_KIND = "kind"

        fun intent(context: Context, kind: Kind): Intent =
            Intent(context, PickerActivity::class.java).putExtra(EXTRA_KIND, kind.name).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}
