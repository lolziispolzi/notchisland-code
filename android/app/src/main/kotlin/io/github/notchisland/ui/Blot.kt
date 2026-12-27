package io.github.notchisland.ui

import android.animation.ValueAnimator
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Matrix
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.vector.PathParser

/** Blot, the island's pet: a drop of the island itself. Drawn on a 300 × 145 grid, the same on Mac and Windows. */
@Composable
fun Blot(happy: Boolean, modifier: Modifier = Modifier) {
    val island = remember { path("M52 0C60 0 62 4 62 10V20C62 30 68 34 78 34H222C232 34 238 30 238 20V10C238 4 240 0 248 0Z") }
    val drop = remember { path("M92 33C120 34 128 44 124 62C116 74 112 86 114 98C117 121 132 130 150 130C168 130 183 121 186 98C188 86 184 74 176 62C172 44 180 34 208 33Z") }
    val shine = remember { path("M124 92Q125 82 130 75") }
    val smile = remember { path("M145 108Q151 114 157 108") }
    val laugh = remember { path("M131 95Q138 85 145 95M157 95Q164 85 171 95") }

    // Stands still when animations are turned off in Android's settings.
    val moves = remember { ValueAnimator.areAnimatorsEnabled() }
    val transition = rememberInfiniteTransition(label = "blot")
    val sway by transition.animateFloat(-0.07f, 0.07f, infiniteRepeatable(tween(if (happy) 700 else 2200), RepeatMode.Reverse), label = "sway")
    val clock by transition.animateFloat(0f, 1f, infiniteRepeatable(tween(4500, easing = LinearEasing)), label = "blink")

    Canvas(modifier.aspectRatio(300f / 145f)) {
        scale(size.width / 300f, size.width / 300f, Offset.Zero) {
            // Leans instead of turning, so the drop stays joined to the island.
            val lean = if (moves) sway else 0f
            withTransform({ transform(Matrix().apply { this[1, 0] = lean; this[3, 0] = -34f * lean }) }) {
                drawPath(drop, Color.Black)
                line(shine, Color.White.copy(alpha = 0.35f), 5f)
                line(smile, Color.White, 3.5f)
                if (happy) line(laugh, Color.White, 4f) else eyes(closed = moves && clock > 0.96f)
            }
            drawPath(island, Color.Black)
        }
    }
}

private fun path(data: String): Path = PathParser().parsePathString(data).toPath()

private fun DrawScope.line(path: Path, color: Color, width: Float) = drawPath(path, color, style = Stroke(width, cap = StrokeCap.Round))

private fun DrawScope.eyes(closed: Boolean) = withTransform({ scale(1f, if (closed) 0.1f else 1f, Offset(151f, 91f)) }) {
    for ((x, pupil) in listOf(138f to 140f, 164f to 162f)) {
        drawOval(Color.White, Offset(x - 8f, 81f), Size(16f, 20f))
        drawCircle(Color.Black, 4f, Offset(pupil, 93f))
    }
}
