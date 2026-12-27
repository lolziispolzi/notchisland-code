package io.github.notchisland.core

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.intOrNull
import java.net.URLEncoder
import java.time.LocalDate
import java.util.Locale
import kotlin.math.roundToInt

@Serializable
data class WeatherLocation(val name: String, val detail: String? = null, val latitude: Double, val longitude: Double) {
    val label: String get() = if (detail == null) name else "$name, $detail"
}

data class WeatherDay(val date: LocalDate, val code: Int, val high: Double, val low: Double, val precipitationChance: Int?)

data class WeatherSnapshot(
    val locationName: String,
    val unit: TemperatureUnit,
    val temperature: Double,
    val feelsLike: Double,
    val code: Int,
    val isDay: Boolean,
    val humidity: Int,
    val windSpeed: Double,
    val days: List<WeatherDay>,
)

/** WMO weather interpretation codes, as returned by Open-Meteo. */
object WeatherCode {
    fun emoji(code: Int, isDay: Boolean = true): String = when (code) {
        0 -> if (isDay) "☀️" else "🌙"
        1, 2 -> if (isDay) "⛅" else "☁️"
        3 -> "☁️"
        45, 48 -> "🌫️"
        in 51..57 -> "🌦️"
        in 61..67, 80, 81, 82 -> "🌧️"
        in 71..77, 85, 86 -> "🌨️"
        in 95..99 -> "⛈️"
        else -> "☁️"
    }

    fun description(code: Int): String = when (code) {
        0 -> "Clear"
        1 -> "Mostly clear"
        2 -> "Partly cloudy"
        3 -> "Overcast"
        45, 48 -> "Fog"
        in 51..55 -> "Drizzle"
        56, 57 -> "Freezing drizzle"
        61, 63 -> "Rain"
        65 -> "Heavy rain"
        66, 67 -> "Freezing rain"
        in 71..75, 77 -> "Snow"
        in 80..82 -> "Showers"
        85, 86 -> "Snow showers"
        95 -> "Thunderstorm"
        96, 99 -> "Thunderstorm with hail"
        else -> "Unknown"
    }
}

object Temperature {
    /** "21°" */
    fun format(value: Double): String = "${value.roundToInt()}°"
}

/** Open-Meteo: free weather API, no key needed. https://open-meteo.com */
object OpenMeteo {
    private val json = Json { ignoreUnknownKeys = true }

    fun forecastUrl(latitude: Double, longitude: Double, unit: TemperatureUnit): String {
        fun f(v: Double) = String.format(Locale.ROOT, "%.4f", v)
        return "https://api.open-meteo.com/v1/forecast" +
            "?latitude=${f(latitude)}&longitude=${f(longitude)}" +
            "&current=temperature_2m,apparent_temperature,weather_code,is_day,wind_speed_10m,relative_humidity_2m" +
            "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max" +
            "&forecast_days=5&timezone=auto" +
            "&temperature_unit=${unit.apiValue}&wind_speed_unit=${unit.windUnit}"
    }

    fun geocodingUrl(query: String) =
        "https://geocoding-api.open-meteo.com/v1/search?name=" + URLEncoder.encode(query, "UTF-8").replace("+", "%20") +
            "&count=8&language=en&format=json"

    fun snapshot(text: String, locationName: String, unit: TemperatureUnit): WeatherSnapshot {
        val root = json.parseToJsonElement(text).obj ?: error("Not a forecast")
        val current = root["current"].obj ?: error("No current weather")
        val daily = root["daily"].obj ?: error("No daily forecast")
        fun nums(name: String) = daily[name].arr?.map { (it as? JsonPrimitive)?.doubleOrNull } ?: emptyList()
        val times = daily["time"].arr?.map { (it as JsonPrimitive).content } ?: emptyList()
        val codes = nums("weather_code")
        val highs = nums("temperature_2m_max")
        val lows = nums("temperature_2m_min")
        val chances = nums("precipitation_probability_max")
        val days = times.indices.mapNotNull { i ->
            val date = runCatching { LocalDate.parse(times[i]) }.getOrNull() ?: return@mapNotNull null
            val code = codes.getOrNull(i) ?: return@mapNotNull null
            val high = highs.getOrNull(i) ?: return@mapNotNull null
            val low = lows.getOrNull(i) ?: return@mapNotNull null
            WeatherDay(date, code.toInt(), high, low, chances.getOrNull(i)?.roundToInt())
        }
        fun cur(name: String) = (current[name] as? JsonPrimitive)?.doubleOrNull ?: error("Missing $name")
        return WeatherSnapshot(
            locationName = locationName,
            unit = unit,
            temperature = cur("temperature_2m"),
            feelsLike = cur("apparent_temperature"),
            code = (current["weather_code"] as JsonPrimitive).intOrNull ?: 3,
            isDay = cur("is_day") != 0.0,
            humidity = cur("relative_humidity_2m").roundToInt(),
            windSpeed = cur("wind_speed_10m"),
            days = days,
        )
    }

    fun locations(text: String): List<WeatherLocation> {
        val results = json.parseToJsonElement(text).obj?.get("results").arr ?: return emptyList()
        return results.mapNotNull { element ->
            val r = element.obj ?: return@mapNotNull null
            val detail = listOfNotNull(r.str("admin1"), r.str("country")).filter { it.isNotEmpty() }.joinToString(", ")
            WeatherLocation(
                name = r.str("name") ?: "?",
                detail = detail.ifEmpty { null },
                latitude = r.str("latitude")?.toDoubleOrNull() ?: return@mapNotNull null,
                longitude = r.str("longitude")?.toDoubleOrNull() ?: return@mapNotNull null,
            )
        }
    }
}
