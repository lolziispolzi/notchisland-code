package io.github.notchisland.core

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonArray
import kotlinx.serialization.json.putJsonObject
import kotlinx.serialization.json.add

enum class WallpaperCategory(val title: String) {
    Mine("Your wallpapers"), Art("Wall art"), Places("Places"), Graphic("Graphic designs")
}

/** One entry of the built-in library (catalog.json, shared with the Mac and Windows apps) or your own. */
@Serializable
data class WallpaperItem(
    val id: String,
    val name: String,
    /** "light" or "dark". */
    val theme: String = "light",
    val category: String? = null,
    /** Path relative to the library folder. */
    val file: String,
    val thumb: String? = null,
    val credit: String? = null,
    val source: String? = null,
    /** True for wallpapers you imported or designed with Claude. */
    val custom: Boolean = false,
    val generated: Boolean = false,
) {
    val kind: WallpaperCategory
        get() = if (custom) WallpaperCategory.Mine else when (category) {
            "art" -> WallpaperCategory.Art
            "places" -> WallpaperCategory.Places
            else -> WallpaperCategory.Graphic
        }
}

object WallpaperCatalog {
    private val json = Json { ignoreUnknownKeys = true; prettyPrint = true }

    fun parse(text: String): List<WallpaperItem> = json.decodeFromString(text)
    fun serialize(items: List<WallpaperItem>): String = json.encodeToString(kotlinx.serialization.builtins.ListSerializer(WallpaperItem.serializer()), items)

    /** Items of one theme grouped by category: yours first, then art, places and graphics. */
    fun sections(items: List<WallpaperItem>, theme: String): List<Pair<WallpaperCategory, List<WallpaperItem>>> =
        items.filter { it.custom || it.theme == theme }
            .groupBy { it.kind }
            .toSortedMap(compareBy { it.ordinal })
            .map { it.key to it.value }
}

/** A wallpaper design: Claude picks the style and colors, the app paints it. */
@Serializable
data class WallpaperRecipe(
    val name: String = "",
    val theme: String = "light",
    /** "mesh", "waves", "ribbons", "hills" or "arcs". */
    val style: String = "mesh",
    /** Two hex colors: top, then bottom. */
    val background: List<String> = emptyList(),
    /** Three to five hex colors, back to front. */
    val colors: List<String> = emptyList(),
    val description: String = "",
)

class WallpaperDesignerException(message: String) : Exception(message)

/**
 * Asks Claude to design a wallpaper from a description, over the Messages API with
 * structured outputs, so the reply always matches the recipe schema. Same request as the Mac app.
 */
object WallpaperDesigner {
    const val ENDPOINT = "https://api.anthropic.com/v1/messages"
    const val MODEL = "claude-opus-5-5"
    const val API_VERSION = "2026-10-21"
    /** Lets the API retry on another model if a safety check declines the request. */
    const val FALLBACK_BETA = "server-side-fallback-2026-07-01"
    val styles = listOf("mesh", "waves", "ribbons", "hills", "arcs")
    private val json = Json { ignoreUnknownKeys = true }

    val systemPrompt = """
        You design phone wallpapers. The app paints your design in one of five styles:
        - mesh: large, soft, blended color glows over the background
        - waves: stacked wavy bands from the middle of the screen down
        - ribbons: two or three smooth glowing ribbons across the screen
        - hills: layered hill silhouettes in the lower half, like a calm landscape
        - arcs: concentric rings spreading from a corner
        Pick the style and colors that best fit the request. Colors are #RRGGBB.
        background: exactly two colors, top then bottom. colors: three to five colors, from back to front.
        Light wallpapers keep the background light and soft. Dark wallpapers keep it deep but not pure black,
        so icons and text stay readable. Favor harmonious, calm palettes over loud ones.
        name: two or three words. description: one short sentence about the mood.
    """.trimIndent()

    fun requestBody(prompt: String): JsonObject = buildJsonObject {
        put("model", MODEL)
        put("max_tokens", 16000)
        put("system", systemPrompt)
        putJsonArray("messages") {
            add(buildJsonObject { put("role", "user"); put("content", prompt) })
        }
        putJsonObject("output_config") {
            put("effort", "low")
            putJsonObject("format") {
                put("type", "json_schema")
                putJsonObject("schema") {
                    put("type", "object")
                    putJsonObject("properties") {
                        putJsonObject("name") { put("type", "string") }
                        putJsonObject("theme") { put("type", "string"); putJsonArray("enum") { add("light"); add("dark") } }
                        putJsonObject("style") { put("type", "string"); put("enum", JsonArray(styles.map { JsonPrimitive(it) })) }
                        putJsonObject("background") { put("type", "array"); putJsonObject("items") { put("type", "string") } }
                        putJsonObject("colors") { put("type", "array"); putJsonObject("items") { put("type", "string") } }
                        putJsonObject("description") { put("type", "string") }
                    }
                    put("required", buildJsonArray { listOf("name", "theme", "style", "background", "colors", "description").forEach { add(it) } })
                    put("additionalProperties", false)
                }
            }
        }
        put("fallbacks", "default")
    }

    /** Reads an error message from a failed API response. */
    fun errorMessage(body: String): String =
        runCatching { json.parseToJsonElement(body).obj?.get("error").obj?.str("message") }.getOrNull() ?: "Unknown error"

    /** Reads the recipe from a Messages API response. */
    fun parseResponse(body: String): WallpaperRecipe {
        val root = runCatching { json.parseToJsonElement(body).obj }.getOrNull()
            ?: throw WallpaperDesignerException("Claude's reply couldn't be read. Try again.")
        if (root.str("stop_reason") == "refusal") {
            throw WallpaperDesignerException("Claude declined to design that one. Try describing it differently.")
        }
        // Thinking blocks may come first; the recipe is in the text block.
        val text = root["content"].arr?.mapNotNull { it.obj }?.firstOrNull { it.str("type") == "text" }?.str("text")
        val recipe = text?.let { runCatching { json.decodeFromString(WallpaperRecipe.serializer(), it) }.getOrNull() }
            ?: throw WallpaperDesignerException("Claude's reply couldn't be read. Try again.")
        return sanitized(recipe)
    }

    /** Repairs anything the painter can't use: unknown style, bad hex, wrong color counts. */
    fun sanitized(recipe: WallpaperRecipe): WallpaperRecipe {
        val dark = recipe.theme == "dark"
        val background = recipe.background.filter { HexColor.parse(it) != null }.toMutableList()
        if (background.isEmpty()) background += if (dark) listOf("#141a33", "#1f2547") else listOf("#f6f2ff", "#eef4ff")
        if (background.size == 1) background += background[0]
        val colors = recipe.colors.filter { HexColor.parse(it) != null }.toMutableList()
        if (colors.size < 2) colors += if (dark) listOf("#3b4ba8", "#7a4fd8") else listOf("#c8d8ff", "#e6c8ff")
        return recipe.copy(
            theme = if (dark) "dark" else "light",
            style = if (recipe.style in styles) recipe.style else "mesh",
            background = background.take(2),
            colors = colors.take(6),
            name = recipe.name.ifBlank { "My Wallpaper" },
        )
    }
}

object HexColor {
    /** "#RRGGBB" (or without "#") to an opaque ARGB int. */
    fun parse(hex: String): Int? {
        val text = hex.trim().removePrefix("#")
        if (text.length != 6) return null
        val value = text.toIntOrNull(16) ?: return null
        return (0xFF shl 24) or value
    }

    fun mix(a: String, b: String, t: Double): Int {
        val x = parse(a) ?: 0xFF808080.toInt()
        val y = parse(b) ?: 0xFF808080.toInt()
        fun channel(c: Int, shift: Int) = c shr shift and 0xff
        fun lerp(shift: Int) = (channel(x, shift) + (channel(y, shift) - channel(x, shift)) * t).toInt().coerceIn(0, 255)
        return (0xFF shl 24) or (lerp(16) shl 16) or (lerp(8) shl 8) or lerp(0)
    }
}

/** Deterministic random numbers, so a recipe always paints the same picture. */
class SeededRandom(seed: ULong) {
    private var state = seed or 1UL

    fun next(low: Double, high: Double): Double {
        state = state * 6_364_136_223_846_793_005UL + 1_442_695_040_888_963_407UL
        val unit = (state shr 11).toDouble() / (1UL shl 53).toDouble()
        return low + (high - low) * unit
    }

    companion object {
        /** FNV-1a: stable across launches, unlike hashCode. */
        fun stableHash(text: String): ULong {
            var hash = 0xcbf29ce484222325UL
            for (byte in text.toByteArray(Charsets.UTF_8)) {
                hash = hash xor byte.toUByte().toULong()
                hash *= 0x100000001b3UL
            }
            return hash
        }
    }
}
