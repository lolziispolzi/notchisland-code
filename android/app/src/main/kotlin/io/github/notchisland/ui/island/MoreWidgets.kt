package io.github.notchisland.ui.island

import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Apps
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Language
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.Remove
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.notchisland.core.FocusPhase
import io.github.notchisland.core.IslandShortcut
import io.github.notchisland.core.TimerMode
import io.github.notchisland.core.WidgetKind
import io.github.notchisland.data.NotchGraph
import io.github.notchisland.overlay.IslandController
import io.github.notchisland.ui.MirrorActivity
import io.github.notchisland.ui.UnlockActivity

// MARK: - Timer

/** Timer, stopwatch and focus sessions (25 minutes of work, then a 5 minute break). */
@Composable
fun TimerWidget(graph: NotchGraph) {
    val timer by graph.timer.flow.collectAsStateWithLifecycle()
    // Reading the ticker recomposes four times a second.
    val tick by rememberNow(250)
    val now = System.currentTimeMillis().also { tick.hashCode() }
    Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.padding(end = 12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            TimerMode.entries.forEach { mode ->
                Box(
                    Modifier.clip(RoundedCornerShape(10.dp)).background(if (timer.mode == mode) Color.White.copy(0.18f) else Color.Transparent)
                        .clickable { graph.timer.setMode(mode) }.padding(horizontal = 12.dp, vertical = 5.dp),
                ) { Text(mode.name, color = Color.White, fontSize = 12.sp, fontWeight = FontWeight.SemiBold) }
            }
        }
        Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
            val label = when (timer.mode) {
                TimerMode.Focus -> (if (timer.phase == FocusPhase.Work) "FOCUS" else "BREAK") + if (timer.sessions > 0) " · ${timer.sessions} DONE" else ""
                TimerMode.Stopwatch -> "STOPWATCH"
                TimerMode.Timer -> "TIMER"
            }
            Text(label, color = Tertiary, fontSize = 9.sp, fontWeight = FontWeight.Bold)
            Row(verticalAlignment = Alignment.CenterVertically) {
                val adjustable = timer.mode == TimerMode.Timer && timer.isIdle
                if (adjustable) ControlButton(Icons.Rounded.Remove, 18) { graph.timer.addMinutes(-1) }
                Text(timer.display(now), color = Color.White, fontSize = 38.sp, fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.padding(horizontal = 8.dp))
                if (adjustable) ControlButton(Icons.Rounded.Add, 18) { graph.timer.addMinutes(1) }
            }
            if (timer.countsDown) {
                Box(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp).height(4.dp).clip(RoundedCornerShape(2.dp)).background(Color.White.copy(0.15f))) {
                    Box(Modifier.fillMaxHeight().fillMaxWidth(timer.progress(now).toFloat())
                        .background(if (timer.phase == FocusPhase.Break) Color(0xFF30D158) else Color(0xFFFF9F0A)))
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Pill(if (timer.running) "Pause" else if (timer.isIdle) "Start" else "Resume") { graph.timer.startPause() }
                Pill("Reset") { graph.timer.reset() }
            }
        }
    }
}

// MARK: - Shortcuts

/** One-tap buttons for websites, links and apps. Add them in NotchIsland's settings. */
@Composable
fun ShortcutsWidget(graph: NotchGraph, controller: IslandController, onOpenSettings: () -> Unit) {
    val settings by graph.settings.flow.collectAsStateWithLifecycle()
    var adding by remember { mutableStateOf("") }
    Column(Modifier.fillMaxSize()) {
        if (settings.shortcuts.isEmpty()) {
            Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) {
                Text("Add websites and apps you open often.", color = Secondary, fontSize = 12.sp)
            }
        } else {
            LazyRow(Modifier.weight(1f), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                items(settings.shortcuts, key = { it.id }) { shortcut ->
                    Column(
                        Modifier.width(72.dp).clip(RoundedCornerShape(14.dp)).background(Color.White.copy(0.08f))
                            .clickable { launch(graph, shortcut); controller.close() }.padding(vertical = 10.dp),
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        Icon(if (shortcut.isApp) Icons.Rounded.Apps else Icons.Rounded.Language, null, tint = Color.White, modifier = Modifier.size(22.dp))
                        Text(shortcut.name, color = Color.White, fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.padding(top = 5.dp, start = 4.dp, end = 4.dp))
                    }
                }
            }
        }
        Row(Modifier.fillMaxWidth().padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            BasicTextField(
                adding, { adding = it },
                singleLine = true,
                textStyle = TextStyle(color = Color.White, fontSize = 13.sp),
                cursorBrush = SolidColor(Color.White),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
                keyboardActions = KeyboardActions(onDone = { add(graph, adding); adding = "" }),
                decorationBox = { inner ->
                    Box { if (adding.isEmpty()) Text("Website, e.g. github.com", color = Tertiary, fontSize = 13.sp); inner() }
                },
                modifier = Modifier.weight(1f).clip(RoundedCornerShape(10.dp)).background(Color.White.copy(0.08f)).padding(horizontal = 10.dp, vertical = 7.dp),
            )
            Pill("Add", Modifier.padding(start = 6.dp)) { if (adding.isBlank()) onOpenSettings() else { add(graph, adding); adding = "" } }
        }
    }
}

private fun add(graph: NotchGraph, text: String) {
    val target = IslandShortcut.normalizeTarget(text)
    if (target.isEmpty()) return
    graph.settings.update { it.copy(shortcuts = it.shortcuts + IslandShortcut(name = IslandShortcut.defaultName(target), target = target)) }
}

fun launch(graph: NotchGraph, shortcut: IslandShortcut) {
    val context = graph.app
    val intent = if (shortcut.isApp) context.packageManager.getLaunchIntentForPackage(shortcut.target.removePrefix("app:"))
    else Intent(Intent.ACTION_VIEW, Uri.parse(shortcut.target))
    runCatching { context.startActivity((intent ?: return).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
}

// MARK: - Ask Claude

/** A short conversation with Claude, right from the island. */
@Composable
fun AskWidget(graph: NotchGraph) {
    val ask by graph.ask.flow.collectAsStateWithLifecycle()
    var question by remember { mutableStateOf("") }
    val list = rememberLazyListState()
    LaunchedEffect(ask.turns.size, ask.busy) { if (ask.turns.isNotEmpty()) list.animateScrollToItem(ask.turns.size) }
    Column(Modifier.fillMaxSize()) {
        if (ask.turns.isEmpty() && !ask.busy && ask.error == null) {
            Box(Modifier.weight(1f).fillMaxWidth()) {
                WidgetMessage("✳️", "Ask Claude anything", "Uses your Anthropic API key from NotchIsland's Claude settings.")
            }
        } else {
            LazyColumn(Modifier.weight(1f).fillMaxWidth(), state = list, verticalArrangement = Arrangement.spacedBy(5.dp)) {
                items(ask.turns) { turn ->
                    Box(Modifier.fillMaxWidth(), contentAlignment = if (turn.fromUser) Alignment.CenterEnd else Alignment.CenterStart) {
                        Text(
                            turn.text, color = Color.White, fontSize = 12.5.sp,
                            modifier = Modifier.widthIn(max = 280.dp).clip(RoundedCornerShape(12.dp))
                                .background(if (turn.fromUser) Color(0xCC0A84FF) else Color.White.copy(0.1f)).padding(horizontal = 10.dp, vertical = 6.dp),
                        )
                    }
                }
                item {
                    if (ask.busy) Text("Claude is thinking…", color = Secondary, fontSize = 11.sp)
                    ask.error?.let { Text(it, color = Color(0xFFFF9F0A), fontSize = 11.sp) }
                }
            }
        }
        Row(Modifier.fillMaxWidth().padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            BasicTextField(
                question, { question = it },
                singleLine = true,
                textStyle = TextStyle(color = Color.White, fontSize = 13.sp),
                cursorBrush = SolidColor(Color.White),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                keyboardActions = KeyboardActions(onSend = { graph.ask.ask(question); question = "" }),
                decorationBox = { inner -> Box { if (question.isEmpty()) Text("Ask Claude…", color = Tertiary, fontSize = 13.sp); inner() } },
                modifier = Modifier.weight(1f).clip(RoundedCornerShape(10.dp)).background(Color.White.copy(0.08f)).padding(horizontal = 10.dp, vertical = 7.dp),
            )
            ControlButton(Icons.Rounded.Delete, 16) { graph.ask.clear() }
            ControlButton(Icons.AutoMirrored.Rounded.Send, 18) { graph.ask.ask(question); question = "" }
        }
    }
}

// MARK: - Mirror

/** Opens the front camera full screen, mirrored, to check how you look. */
@Composable
fun MirrorWidget(graph: NotchGraph, controller: IslandController) {
    WidgetMessage("🪞", "Mirror", "Check your hair before a call with the front camera.", "Open Mirror") {
        controller.close()
        graph.app.startActivity(Intent(graph.app, MirrorActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }
}

// MARK: - Lock

/** Shown instead of a locked widget until you unlock with your fingerprint, face or screen lock. */
@Composable
fun LockedWidget(graph: NotchGraph, controller: IslandController, widget: WidgetKind) {
    Column(Modifier.fillMaxSize(), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
        Icon(Icons.Rounded.Lock, null, tint = Color.White, modifier = Modifier.size(26.dp))
        Text("${widget.title} is locked", color = Color.White, fontSize = 14.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 6.dp))
        Spacer(Modifier.height(8.dp))
        Pill("Unlock") {
            controller.close()
            graph.app.startActivity(UnlockActivity.intent(graph.app, widget))
        }
        Text("Fingerprint, face or your screen lock.", color = Tertiary, fontSize = 11.sp, textAlign = TextAlign.Center, modifier = Modifier.padding(top = 6.dp))
    }
}
