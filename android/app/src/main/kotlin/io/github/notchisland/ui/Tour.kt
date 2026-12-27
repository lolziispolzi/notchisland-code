package io.github.notchisland.ui

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.notchisland.data.NotchGraph
import io.github.notchisland.overlay.OverlayManager

private const val STEPS = 4

/** What someone sees the first time they open NotchIsland. Four short steps, and any of them can be skipped. */
@Composable
internal fun Tour(graph: NotchGraph) {
    var step by rememberSaveable { mutableIntStateOf(0) }
    // Bumped when returning from Android's settings, to re-check permissions.
    var resumes by remember { mutableIntStateOf(0) }
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { resumes++ }
    BackHandler(enabled = step > 0) { step-- }
    val finish = { graph.settings.update { it.copy(tourSeen = true) } }

    Column(Modifier.fillMaxSize().background(Color.Black)) {
        Box(Modifier.fillMaxWidth().background(Color(0xFFFF8D78)).statusBarsPadding(), contentAlignment = Alignment.TopCenter) {
            Blot(happy = step == STEPS - 1, modifier = Modifier.widthIn(max = 380.dp).fillMaxWidth())
        }
        // A fresh scroll position for each step.
        key(step) {
            Column(
                Modifier.weight(1f).align(Alignment.CenterHorizontally).widthIn(max = 560.dp).fillMaxWidth()
                    .verticalScroll(rememberScrollState()).padding(20.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                when (step) {
                    0 -> Welcome()
                    1 -> PickWidgets(graph)
                    2 -> {
                        Heading("Turn on what you want")
                        Body("Android asks you about each one. Skip any of them, and find them later in Setup.")
                        PermissionRows(graph, resumes)
                    }
                    else -> OnYourComputer()
                }
            }
        }
        Row(
            Modifier.align(Alignment.CenterHorizontally).widthIn(max = 560.dp).fillMaxWidth().navigationBarsPadding().padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (step == 0) TextButton(onClick = finish) { Text("Skip") } else TextButton(onClick = { step-- }) { Text("Back") }
            Spacer(Modifier.weight(1f))
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                repeat(STEPS) { Box(Modifier.size(8.dp).background(Color.White.copy(if (it == step) 1f else 0.3f), CircleShape)) }
            }
            Spacer(Modifier.weight(1f))
            if (step < STEPS - 1) {
                Button(onClick = { step++ }) { Text("Next") }
            } else {
                Button(onClick = {
                    finish()
                    OverlayManager.active?.island?.open()
                }) { Text("Done") }
            }
        }
    }
}

@Composable
private fun Heading(text: String) = Text(text, color = Color.White, fontSize = 28.sp, lineHeight = 32.sp, fontWeight = FontWeight.Bold)

@Composable
private fun Body(text: String) = Text(text, color = Color.White.copy(0.75f), fontSize = 16.sp, lineHeight = 22.sp)

@Composable
private fun Welcome() {
    Heading("Hi, I'm Blot")
    Body("I live in your island, the pill around the front camera.")
    Body("Tap the pill to open it. Tap anywhere else, or press Back, to close it.")
    Body("While it's closed, it shows what's happening: music, a live score, your next event or a timer.")
}

@Composable
private fun PickWidgets(graph: NotchGraph) {
    val settings by graph.settings.flow.collectAsStateWithLifecycle()
    Heading("Pick your widgets")
    Body("Each one is a tab in the island. You can change this any time in Layout.")
    settings.widgetOrder.forEach { widget ->
        val shown = settings.isVisible(widget)
        val change = { on: Boolean -> graph.settings.update { it.withVisible(widget, on) } }
        Row(Modifier.fillMaxWidth().clickable { change(!shown) }, verticalAlignment = Alignment.CenterVertically) {
            Text(widget.title, color = Color.White, fontSize = 16.sp, modifier = Modifier.weight(1f))
            Switch(shown, change)
        }
    }
}

@Composable
private fun OnYourComputer() {
    Heading("On your computer too")
    Body("NotchIsland also runs on Mac and Windows. Download it on your computer from:")
    Text("github.com/lolziispolzi/notchisland-releases", color = Color.White, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
    Body("Then open its Settings › Remote Access, called Remote on a Mac, and pair this phone. You can see and control the computer from here, and move files both ways.")
}
