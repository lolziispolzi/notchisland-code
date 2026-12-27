package io.github.notchisland.data

import android.app.WallpaperManager
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.BlurMaskFilter
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.Rect
import android.graphics.Shader
import android.media.audiofx.Visualizer
import android.net.Uri
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import io.github.notchisland.core.AudioMath
import io.github.notchisland.core.HexColor
import io.github.notchisland.core.SeededRandom
import io.github.notchisland.core.WallpaperCatalog
import io.github.notchisland.core.WallpaperDesigner
import io.github.notchisland.core.WallpaperDesignerException
import io.github.notchisland.core.WallpaperItem
import io.github.notchisland.core.WallpaperRecipe
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.security.KeyStore
import java.util.UUID
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import kotlin.math.PI
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin
import kotlin.math.sqrt

data class WallpaperState(val items: List<WallpaperItem> = emptyList(), val working: Boolean = false, val message: String? = null)

/**
 * The wallpaper library: the built-in collection (shared with the Mac and Windows apps),
 * your own images, and wallpapers Claude designs from a description.
 */
class WallpaperRepository(private val context: Context, private val scope: CoroutineScope, private val settings: SettingsStore) {
    private val customFolder = File(context.filesDir, "wallpapers").apply { mkdirs() }
    private val customCatalog = File(customFolder, "library.json")
    private val state = MutableStateFlow(WallpaperState())
    val flow: StateFlow<WallpaperState> = state.asStateFlow()

    init {
        scope.launch { reload() }
    }

    private suspend fun reload() {
        val items = withContext(Dispatchers.IO) {
            val builtIn = runCatching {
                WallpaperCatalog.parse(context.assets.open("wallpapers/catalog.json").bufferedReader().use { it.readText() })
            }.getOrDefault(emptyList())
            builtIn + loadCustom()
        }
        state.value = state.value.copy(items = items)
    }

    private fun loadCustom(): List<WallpaperItem> =
        runCatching { WallpaperCatalog.parse(customCatalog.readText()) }.getOrDefault(emptyList())

    private fun saveCustom(items: List<WallpaperItem>) = customCatalog.writeText(WallpaperCatalog.serialize(items))

    /** Loads an image, sampled down to roughly [width] pixels wide. */
    fun loadBitmap(item: WallpaperItem, thumbnail: Boolean): Bitmap? = runCatching {
        val path = if (thumbnail) item.thumb ?: item.file else item.file
        val options = BitmapFactory.Options().apply { inSampleSize = if (thumbnail && item.thumb == null) 4 else 1 }
        if (item.custom) BitmapFactory.decodeFile(File(customFolder, path).path, options)
        else context.assets.open("wallpapers/$path").use { BitmapFactory.decodeStream(it, null, options) }
    }.getOrNull()

    /** Sets the wallpaper, cropped to fill the screen, on the home screen, lock screen or both. */
    fun apply(item: WallpaperItem) {
        scope.launch {
            state.value = state.value.copy(working = true, message = null)
            val ok = withContext(Dispatchers.IO) {
                runCatching {
                    val bitmap = loadBitmap(item, thumbnail = false) ?: return@runCatching false
                    val manager = WallpaperManager.getInstance(context)
                    val metrics = context.resources.displayMetrics
                    val crop = centerCrop(bitmap.width, bitmap.height, metrics.widthPixels, metrics.heightPixels)
                    val flags = when (settings.value.wallpaperTarget) {
                        "home" -> WallpaperManager.FLAG_SYSTEM
                        "lock" -> WallpaperManager.FLAG_LOCK
                        else -> WallpaperManager.FLAG_SYSTEM or WallpaperManager.FLAG_LOCK
                    }
                    manager.setBitmap(bitmap, crop, true, flags)
                    true
                }.getOrDefault(false)
            }
            if (ok) settings.update { it.copy(currentWallpaperId = item.id) }
            state.value = state.value.copy(working = false, message = if (ok) null else "Android didn't accept the wallpaper.")
        }
    }

    /** The largest centred rectangle with the screen's shape. */
    private fun centerCrop(width: Int, height: Int, screenWidth: Int, screenHeight: Int): Rect {
        val target = screenWidth.toFloat() / screenHeight
        return if (width.toFloat() / height > target) {
            val w = (height * target).toInt()
            Rect((width - w) / 2, 0, (width + w) / 2, height)
        } else {
            val h = (width / target).toInt()
            Rect(0, (height - h) / 2, width, (height + h) / 2)
        }
    }

    fun import(uris: List<Uri>) {
        scope.launch {
            withContext(Dispatchers.IO) {
                val custom = loadCustom().toMutableList()
                for (uri in uris) runCatching {
                    val id = "custom-" + UUID.randomUUID().toString().take(10)
                    val file = "$id.jpg"
                    context.contentResolver.openInputStream(uri)?.use { input -> File(customFolder, file).outputStream().use { input.copyTo(it) } }
                    custom += WallpaperItem(id = id, name = "My wallpaper", theme = settings.value.wallpaperTheme, file = file, custom = true)
                }
                saveCustom(custom)
            }
            reload()
        }
    }

    fun remove(item: WallpaperItem) {
        if (!item.custom) return
        scope.launch {
            withContext(Dispatchers.IO) {
                File(customFolder, item.file).delete()
                saveCustom(loadCustom().filterNot { it.id == item.id })
            }
            reload()
        }
    }

    val hasApiKey: Boolean get() = ApiKeyStore.load(context) != null
    fun saveApiKey(key: String) = ApiKeyStore.save(context, key)
    fun forgetApiKey() = ApiKeyStore.delete(context)

    /** Asks Claude for a design, paints it at the screen's size, adds it and applies it. */
    fun generate(prompt: String) {
        val text = prompt.trim()
        if (text.isEmpty() || state.value.working) return
        val key = ApiKeyStore.load(context)
        if (key == null) {
            state.value = state.value.copy(message = "Add your Anthropic API key first.")
            return
        }
        state.value = state.value.copy(working = true, message = "Designing…")
        scope.launch {
            try {
                val (status, body) = Http.postJson(
                    WallpaperDesigner.ENDPOINT,
                    WallpaperDesigner.requestBody(text).toString(),
                    mapOf(
                        "x-api-key" to key,
                        "anthropic-version" to WallpaperDesigner.API_VERSION,
                        "anthropic-beta" to WallpaperDesigner.FALLBACK_BETA,
                    ),
                )
                if (status != 200) throw WallpaperDesignerException("The Claude API returned $status: ${WallpaperDesigner.errorMessage(body)}")
                val recipe = WallpaperDesigner.parseResponse(body)
                val item = withContext(Dispatchers.Default) {
                    val metrics = context.resources.displayMetrics
                    val bitmap = WallpaperPainter.render(recipe, metrics.widthPixels.coerceAtLeast(1080), metrics.heightPixels.coerceAtLeast(1920))
                    val id = "claude-" + UUID.randomUUID().toString().take(10)
                    val file = "$id.jpg"
                    File(customFolder, file).outputStream().use { bitmap.compress(Bitmap.CompressFormat.JPEG, 92, it) }
                    WallpaperItem(id = id, name = recipe.name, theme = recipe.theme, file = file,
                        credit = "Designed by Claude: ${recipe.description}", custom = true, generated = true)
                }
                withContext(Dispatchers.IO) { saveCustom(listOf(item) + loadCustom()) }
                reload()
                apply(item)
                state.value = state.value.copy(working = false, message = "“${recipe.name}”: ${recipe.description}")
            } catch (e: WallpaperDesignerException) {
                state.value = state.value.copy(working = false, message = e.message)
            } catch (e: Exception) {
                state.value = state.value.copy(working = false, message = "Couldn't reach Claude. Check your connection and try again.")
            }
        }
    }
}

/** Paints a recipe with Android's Canvas, in the same styles as the Mac and Windows painters. */
object WallpaperPainter {
    fun render(recipe: WallpaperRecipe, width: Int, height: Int): Bitmap {
        val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        val w = width.toFloat()
        val h = height.toFloat()
        val random = SeededRandom(SeededRandom.stableHash(recipe.name + recipe.style))
        val dark = recipe.theme == "dark"

        val background = Paint().apply {
            shader = LinearGradient(0f, 0f, 0f, h, color(recipe.background[0]), color(recipe.background.last()), Shader.TileMode.CLAMP)
        }
        canvas.drawRect(0f, 0f, w, h, background)
        when (recipe.style) {
            "waves" -> bands(canvas, recipe.colors, w, h, 0.42f, 0.03f, 1.1f, if (dark) 0.35f else 0.14f, random)
            "hills" -> bands(canvas, recipe.colors, w, h, 0.55f, 0.045f, 0.6f, if (dark) 0.3f else 0.1f, random)
            "ribbons" -> ribbons(canvas, recipe.colors, w, h, random)
            "arcs" -> arcs(canvas, recipe.colors, w, h, random)
            else -> mesh(canvas, recipe.colors, w, h, dark, random)
        }
        return bitmap
    }

    private fun color(hex: String, alpha: Float = 1f): Int {
        val c = HexColor.parse(hex) ?: 0xFF808080.toInt()
        return Color.argb((alpha * 255).toInt(), Color.red(c), Color.green(c), Color.blue(c))
    }

    private fun mesh(canvas: Canvas, colors: List<String>, w: Float, h: Float, dark: Boolean, random: SeededRandom) {
        colors.forEachIndexed { i, hex ->
            val cx = w * random.next(0.1, 0.9).toFloat()
            val cy = h * (if (i % 2 == 0) random.next(0.1, 0.5) else random.next(0.5, 0.95)).toFloat()
            val radius = max(w, h) * random.next(0.28, 0.42).toFloat()
            val strength = if (dark) 0.75f else 0.9f
            val paint = Paint().apply {
                shader = RadialGradient(cx, cy, radius,
                    intArrayOf(color(hex, strength), color(hex, strength * 0.45f), color(hex, 0f)),
                    floatArrayOf(0f, 0.45f, 1f), Shader.TileMode.CLAMP)
            }
            canvas.drawCircle(cx, cy, radius, paint)
        }
    }

    private fun bands(canvas: Canvas, colors: List<String>, w: Float, h: Float, start: Float, amplitude: Float,
                      frequency: Float, shadow: Float, random: SeededRandom) {
        val spread = (0.92f - start) / max(colors.size, 1)
        colors.forEachIndexed { i, hex ->
            val phase = random.next(0.0, PI * 2).toFloat()
            val y0 = h * (start + i * spread)
            val path = Path()
            val steps = 240
            for (step in 0..steps) {
                val u = step / steps.toFloat()
                val y = y0 + h * amplitude * sin(u * PI * 2 * frequency + phase).toFloat() +
                    h * amplitude * 0.45f * sin(u * PI * 2 * frequency * 2.3 + phase * 1.7).toFloat()
                if (step == 0) path.moveTo(0f, y) else path.lineTo(w * u, y)
            }
            path.lineTo(w, h)
            path.lineTo(0f, h)
            path.close()
            // Shadow cast onto the band behind gives a paper-cut depth.
            val shadowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                color = Color.argb((shadow * 255).toInt(), 0, 0, 0)
                maskFilter = BlurMaskFilter(h * 0.01f, BlurMaskFilter.Blur.NORMAL)
            }
            canvas.save()
            canvas.translate(0f, -h * 0.003f)
            canvas.drawPath(path, shadowPaint)
            canvas.restore()
            canvas.drawPath(path, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = color(hex) })
        }
    }

    private fun ribbons(canvas: Canvas, colors: List<String>, w: Float, h: Float, random: SeededRandom) {
        colors.take(3).forEachIndexed { i, hex ->
            val phase = random.next(0.0, PI * 2).toFloat()
            val y0 = h * (0.38f + i * 0.12f)
            val amplitude = h * random.next(0.05, 0.09).toFloat()
            val path = Path()
            for (step in 0..200) {
                val u = step / 200f
                val y = y0 + amplitude * sin(u * PI * 1.6 + phase).toFloat() + amplitude * 0.3f * sin(u * PI * 3.8).toFloat()
                if (step == 0) path.moveTo(0f, y) else path.lineTo(w * u, y)
            }
            val width = w * (0.08f - i * 0.018f)
            val glow = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND; strokeWidth = width * 2.2f
                color = color(hex, 0.35f); maskFilter = BlurMaskFilter(width, BlurMaskFilter.Blur.NORMAL)
            }
            canvas.drawPath(path, glow)
            canvas.drawPath(path, Paint(Paint.ANTI_ALIAS_FLAG).apply {
                style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND; strokeWidth = width; color = color(hex)
            })
            canvas.save()
            canvas.translate(0f, -width * 0.2f)
            canvas.drawPath(path, Paint(Paint.ANTI_ALIAS_FLAG).apply {
                style = Paint.Style.STROKE; strokeWidth = width * 0.25f; color = Color.argb(71, 255, 255, 255)
            })
            canvas.restore()
        }
    }

    private fun arcs(canvas: Canvas, colors: List<String>, w: Float, h: Float, random: SeededRandom) {
        val fromBottomLeft = random.next(0.0, 1.0) < 0.5
        val cx = if (fromBottomLeft) -w * 0.05f else w * 1.05f
        val cy = if (fromBottomLeft) h * 1.05f else -h * 0.05f
        val rings = 9
        val maxRadius = hypot(w, h) * 1.05f
        for (ring in rings downTo 1) {
            val t = (ring - 1) / (rings - 1).toDouble()
            val position = t * (colors.size - 1)
            val index = min(position.toInt(), colors.size - 2)
            val fill = HexColor.mix(colors[index], colors[index + 1], position - index)
            val radius = maxRadius * ring / rings
            canvas.drawCircle(cx, cy, radius + h * 0.003f, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.argb(30, 0, 0, 0) })
            canvas.drawCircle(cx, cy, radius, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = fill })
        }
    }
}

/** Keeps the Anthropic API key encrypted with a key from Android's hardware-backed keystore. */
object ApiKeyStore {
    private const val ALIAS = "notchisland-anthropic"
    private fun file(context: Context) = File(context.filesDir, "anthropic-key.bin")

    private fun secretKey(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getEntry(ALIAS, null) as? KeyStore.SecretKeyEntry)?.let { return it.secretKey }
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        generator.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .build(),
        )
        return generator.generateKey()
    }

    fun save(context: Context, key: String) {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, secretKey()) }
        val encrypted = cipher.doFinal(key.trim().toByteArray())
        file(context).writeText(Base64.encodeToString(cipher.iv, Base64.NO_WRAP) + ":" + Base64.encodeToString(encrypted, Base64.NO_WRAP))
    }

    fun load(context: Context): String? = runCatching {
        val (iv, data) = file(context).readText().split(":").map { Base64.decode(it, Base64.NO_WRAP) }
        val cipher = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.DECRYPT_MODE, secretKey(), GCMParameterSpec(128, iv)) }
        String(cipher.doFinal(data))
    }.getOrNull()

    fun delete(context: Context) {
        file(context).delete()
    }
}

/**
 * Measures how loud the phone's sound output is, so the edge glow can pulse with the music.
 * Uses Android's Visualizer on the output mix: it measures levels only, never records.
 * Needs the microphone permission because Android groups all audio analysis under it.
 */
class AudioLevelMonitor {
    /** Loudness from 0 (silent) to 1, smoothed. Read per frame. */
    @Volatile var level: Double = 0.0
        private set
    @Volatile var lastBeat: Long = 0
        private set
    var error: String? = null
        private set
    val isRunning: Boolean get() = visualizer != null

    private val users = HashSet<String>()
    private var visualizer: Visualizer? = null
    private var raw = 0.0
    private var average = 0.0

    fun use(user: String, needed: Boolean) {
        if (needed) users += user else users -= user
        if (users.isEmpty()) stop() else start()
    }

    /** Called each frame to smooth the level: rise fast, fall slowly. */
    fun update() {
        val value = raw
        level = if (value > level) value else level * 0.82 + value * 0.18
    }

    private fun start() {
        if (visualizer != null) return
        try {
            val v = Visualizer(0)
            v.captureSize = Visualizer.getCaptureSizeRange()[0].coerceAtLeast(128)
            v.setDataCaptureListener(object : Visualizer.OnDataCaptureListener {
                override fun onWaveFormDataCapture(visualizer: Visualizer, waveform: ByteArray, samplingRate: Int) {
                    var sum = 0.0
                    for (b in waveform) {
                        val s = ((b.toInt() and 0xff) - 128) / 128.0
                        sum += s * s
                    }
                    val value = AudioMath.normalized(sqrt(sum / waveform.size.coerceAtLeast(1)))
                    raw = value
                    average = average * 0.95 + value * 0.05
                    val now = System.currentTimeMillis()
                    if (AudioMath.isBeat(value, average, (now - lastBeat) / 1000.0)) lastBeat = now
                }

                override fun onFftDataCapture(visualizer: Visualizer, fft: ByteArray, samplingRate: Int) {}
            }, Visualizer.getMaxCaptureRate().coerceAtMost(30_000), true, false)
            v.enabled = true
            visualizer = v
            error = null
        } catch (e: Exception) {
            error = "Couldn't measure the sound: allow the microphone permission in Settings."
            stop()
        }
    }

    private fun stop() {
        runCatching { visualizer?.enabled = false; visualizer?.release() }
        visualizer = null
        raw = 0.0
        level = 0.0
    }
}
