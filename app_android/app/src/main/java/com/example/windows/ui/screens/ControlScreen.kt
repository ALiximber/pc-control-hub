package com.example.windows.ui.screens

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Backspace
import androidx.compose.material.icons.automirrored.filled.KeyboardReturn
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.filled.Fullscreen
import androidx.compose.material.icons.filled.Keyboard
import androidx.compose.material.icons.filled.KeyboardHide
import androidx.compose.material.icons.filled.PanToolAlt
import androidx.compose.material.icons.filled.TouchApp
import androidx.compose.material.icons.filled.Videocam
import androidx.compose.material3.AssistChip
import androidx.compose.material3.AssistChipDefaults
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import com.example.windows.ui.components.FullKeyboardPanel
import com.example.windows.ui.theme.AmberWarn
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.SlateBorder
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary
import kotlin.math.hypot

private data class QuickShortcut(
    val label: String,
    val keys: List<String>
)

private val DefaultShortcuts = listOf(
    QuickShortcut("Esc", listOf("ESC")),
    QuickShortcut("Alt+Tab", listOf("ALT", "TAB")),
    QuickShortcut("Win+D", listOf("WIN", "D")),
    QuickShortcut("Ctrl+C", listOf("CTRL", "C")),
    QuickShortcut("Ctrl+V", listOf("CTRL", "V")),
    QuickShortcut("Ctrl+Z", listOf("CTRL", "Z")),
    QuickShortcut("Ctrl+Shift+Esc", listOf("CTRL", "SHIFT", "ESC")),
    QuickShortcut("Enter", listOf("ENTER")),
    QuickShortcut("←", listOf("LEFT")),
    QuickShortcut("↑", listOf("UP")),
    QuickShortcut("↓", listOf("DOWN")),
    QuickShortcut("→", listOf("RIGHT"))
)

@Composable
fun ControlScreen(
    sensitivity: Float,
    onOpenFullScreenMirror: () -> Unit,
    onOpenPhoneWebcam: () -> Unit,
    onMove: (Float, Float) -> Unit,
    onClick: (button: String, action: String) -> Unit,
    onScroll: (Float, Float) -> Unit,
    onSendText: (String) -> Unit,
    onSendKeyCombo: (List<String>) -> Unit
) {
    val haptics = LocalHapticFeedback.current
    var textBuffer by remember { mutableStateOf("") }
    var isDraggingLocked by remember { mutableStateOf(false) }
    var showFullPcKeyboard by rememberSaveable { mutableStateOf(false) }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 14.dp, vertical = 10.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
        // Fila superior: Pantalla Completa (60 FPS Touch) + Modo Joystick / Control
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            Button(
                onClick = {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    onOpenFullScreenMirror()
                },
                modifier = Modifier
                    .weight(1.15f)
                    .height(46.dp),
                shape = RoundedCornerShape(14.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = CyanDim,
                    contentColor = CyanAccent
                ),
                border = BorderStroke(1.dp, CyanAccent.copy(alpha = 0.65f)),
                contentPadding = PaddingValues(horizontal = 10.dp)
            ) {
                Icon(
                    imageVector = Icons.Default.Fullscreen,
                    contentDescription = null,
                    modifier = Modifier.size(20.dp)
                )
                Spacer(modifier = Modifier.width(6.dp))
                Text(
                    text = "Pantalla Touch",
                    fontWeight = FontWeight.Bold
                )
            }

            Button(
                onClick = {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    onOpenPhoneWebcam()
                },
                modifier = Modifier
                    .weight(1f)
                    .height(46.dp),
                shape = RoundedCornerShape(14.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = AmberWarn.copy(alpha = 0.16f),
                    contentColor = AmberWarn
                ),
                border = BorderStroke(1.dp, AmberWarn.copy(alpha = 0.65f)),
                contentPadding = PaddingValues(horizontal = 10.dp)
            ) {
                Icon(
                    imageVector = Icons.Default.Videocam,
                    contentDescription = null,
                    modifier = Modifier.size(20.dp)
                )
                Spacer(modifier = Modifier.width(6.dp))
                Text(
                    text = "Webcam + Mic",
                    fontWeight = FontWeight.Bold
                )
            }
        }

        // Superficie Trackpad multitáctil
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .weight(1f)
                .clip(RoundedCornerShape(20.dp))
                .background(SlateSurface)
                .border(
                    width = 1.5.dp,
                    color = if (isDraggingLocked) CyanAccent else SlateBorder,
                    shape = RoundedCornerShape(20.dp)
                )
                .pointerInput(Unit) {
                    awaitEachGesture {
                        val firstDown = awaitPointerEvent()
                        val gestureStartTime = System.currentTimeMillis()
                        var maxPointersSeen = firstDown.changes.count { it.pressed }.coerceAtLeast(1)
                        var totalTravel = 0f
                        var prevCentroid: Offset? = centroidOfPressed(firstDown.changes.mapNotNull {
                            if (it.pressed) it.position else null
                        })
                        var prevPointerCount = maxPointersSeen

                        while (true) {
                            val event = awaitPointerEvent()
                            val activePositions = event.changes.mapNotNull { change ->
                                if (change.pressed) change.position else null
                            }

                            event.changes.forEach { it.consume() }

                            if (activePositions.isEmpty()) {
                                break
                            }

                            val pointerCount = activePositions.size
                            if (pointerCount > maxPointersSeen) {
                                maxPointersSeen = pointerCount
                            }

                            val currentCentroid = centroidOfPressed(activePositions)
                            if (currentCentroid != null && prevCentroid != null && pointerCount == prevPointerCount) {
                                val delta = currentCentroid - prevCentroid!!
                                val dist = hypot(delta.x, delta.y)
                                totalTravel += dist

                                if (pointerCount == 1) {
                                    if (dist > 0.35f) {
                                        onMove(delta.x, delta.y)
                                    }
                                } else if (pointerCount >= 2) {
                                    if (dist > 0.6f) {
                                        onScroll(-delta.x, delta.y)
                                    }
                                }
                            }

                            prevCentroid = currentCentroid
                            prevPointerCount = pointerCount
                        }

                        val elapsed = System.currentTimeMillis() - gestureStartTime
                        if (maxPointersSeen == 1 && elapsed < 240L && totalTravel < 20f) {
                            haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                            onClick("left", "click")
                        } else if (maxPointersSeen == 2 && elapsed < 290L && totalTravel < 28f) {
                            haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                            onClick("right", "click")
                        }
                    }
                }
        ) {
            Column(
                modifier = Modifier
                    .align(Alignment.Center)
                    .padding(12.dp),
                horizontalAlignment = Alignment.CenterHorizontally
            ) {
                Icon(
                    imageVector = Icons.Default.TouchApp,
                    contentDescription = null,
                    tint = CyanAccent.copy(alpha = 0.35f),
                    modifier = Modifier.size(if (showFullPcKeyboard) 28.dp else 44.dp)
                )
                if (!showFullPcKeyboard) {
                    Spacer(modifier = Modifier.height(6.dp))
                    Text(
                        text = if (isDraggingLocked) "MODO ARRASTRAR ACTIVO" else "TRACKPAD MULTITÁCTIL",
                        style = MaterialTheme.typography.labelMedium,
                        color = if (isDraggingLocked) CyanAccent else TextSecondary,
                        fontWeight = FontWeight.Bold
                    )
                    Spacer(modifier = Modifier.height(4.dp))
                    Text(
                        text = "1 dedo: mover / clic izq • 2 dedos: scroll / clic der (${String.format("%.1fx", sensitivity)})",
                        style = MaterialTheme.typography.labelSmall,
                        color = TextSecondary.copy(alpha = 0.68f)
                    )
                }
            }
        }

        // Botones físicos Izq / Arrastrar / Der + Toggle Teclado PC Completo
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            FilledTonalButton(
                onClick = {
                    haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                    onClick("left", "click")
                },
                modifier = Modifier
                    .weight(1f)
                    .height(44.dp),
                shape = RoundedCornerShape(12.dp),
                colors = ButtonDefaults.filledTonalButtonColors(
                    containerColor = SlateSurfaceHigh
                ),
                contentPadding = PaddingValues(horizontal = 8.dp)
            ) {
                Text("Clic Izq", fontWeight = FontWeight.SemiBold)
            }

            OutlinedButton(
                onClick = {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    isDraggingLocked = !isDraggingLocked
                    onClick("left", if (isDraggingLocked) "down" else "up")
                },
                modifier = Modifier.height(44.dp),
                shape = RoundedCornerShape(12.dp),
                border = BorderStroke(1.dp, if (isDraggingLocked) CyanAccent else SlateBorder),
                contentPadding = PaddingValues(horizontal = 10.dp)
            ) {
                Icon(
                    imageVector = Icons.Default.PanToolAlt,
                    contentDescription = "Arrastrar",
                    tint = if (isDraggingLocked) CyanAccent else TextSecondary,
                    modifier = Modifier.size(16.dp)
                )
                Spacer(modifier = Modifier.width(4.dp))
                Text(
                    text = if (isDraggingLocked) "Soltar" else "Arrastrar",
                    color = if (isDraggingLocked) CyanAccent else TextSecondary
                )
            }

            FilledTonalButton(
                onClick = {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    onClick("right", "click")
                },
                modifier = Modifier
                    .weight(1f)
                    .height(44.dp),
                shape = RoundedCornerShape(12.dp),
                colors = ButtonDefaults.filledTonalButtonColors(
                    containerColor = SlateSurfaceHigh
                ),
                contentPadding = PaddingValues(horizontal = 8.dp)
            ) {
                Text("Clic Der", fontWeight = FontWeight.SemiBold)
            }

            OutlinedButton(
                onClick = {
                    haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                    showFullPcKeyboard = !showFullPcKeyboard
                },
                modifier = Modifier.height(44.dp),
                shape = RoundedCornerShape(12.dp),
                border = BorderStroke(1.dp, if (showFullPcKeyboard) CyanAccent else SlateBorder),
                contentPadding = PaddingValues(horizontal = 10.dp)
            ) {
                Icon(
                    imageVector = if (showFullPcKeyboard) Icons.Default.KeyboardHide else Icons.Default.Keyboard,
                    contentDescription = "Teclado PC Completo",
                    tint = if (showFullPcKeyboard) CyanAccent else TextSecondary,
                    modifier = Modifier.size(18.dp)
                )
            }
        }

        // Panel desplegable: Teclado PC Completo (F1-F12, Ctrl/Win/Alt/Shift adherentes, Símbolos, Flechas)
        AnimatedVisibility(visible = showFullPcKeyboard) {
            FullKeyboardPanel(onSendKeyCombo = onSendKeyCombo)
        }

        if (!showFullPcKeyboard) {
            // Campo para enviar texto Unicode desde teclado Android (con voz/emojis/acentos)
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                OutlinedTextField(
                    value = textBuffer,
                    onValueChange = { textBuffer = it },
                    modifier = Modifier.weight(1f),
                    singleLine = true,
                    placeholder = { Text("Escribir texto o tocar ⌨️ para Teclado PC...") },
                    shape = RoundedCornerShape(14.dp),
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                    keyboardActions = KeyboardActions(
                        onSend = {
                            if (textBuffer.isNotEmpty()) {
                                onSendText(textBuffer)
                                textBuffer = ""
                            }
                        }
                    ),
                    trailingIcon = {
                        Row {
                            IconButton(onClick = { onSendKeyCombo(listOf("BACKSPACE")) }) {
                                Icon(
                                    imageVector = Icons.AutoMirrored.Filled.Backspace,
                                    contentDescription = "Borrar en PC",
                                    tint = TextSecondary
                                )
                            }
                            IconButton(onClick = { onSendKeyCombo(listOf("ENTER")) }) {
                                Icon(
                                    imageVector = Icons.AutoMirrored.Filled.KeyboardReturn,
                                    contentDescription = "Enter en PC",
                                    tint = TextSecondary
                                )
                            }
                        }
                    }
                )

                Button(
                    onClick = {
                        if (textBuffer.isNotEmpty()) {
                            onSendText(textBuffer)
                            textBuffer = ""
                        }
                    },
                    enabled = textBuffer.isNotEmpty(),
                    modifier = Modifier.height(54.dp),
                    shape = RoundedCornerShape(14.dp)
                ) {
                    Icon(
                        imageVector = Icons.AutoMirrored.Filled.Send,
                        contentDescription = "Enviar texto"
                    )
                }
            }

            // Fila de atajos rápidos
            LazyRow(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                contentPadding = PaddingValues(horizontal = 2.dp)
            ) {
                items(DefaultShortcuts) { shortcut ->
                    AssistChip(
                        onClick = {
                            haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                            onSendKeyCombo(shortcut.keys)
                        },
                        label = {
                            Text(
                                text = shortcut.label,
                                fontWeight = FontWeight.SemiBold
                            )
                        },
                        colors = AssistChipDefaults.assistChipColors(
                            containerColor = SlateSurfaceHigh
                        ),
                        border = BorderStroke(1.dp, SlateBorder)
                    )
                }
            }
        }
    }
}

private fun centroidOfPressed(points: List<Offset>): Offset? {
    if (points.isEmpty()) return null
    var sumX = 0f
    var sumY = 0f
    for (pt in points) {
        sumX += pt.x
        sumY += pt.y
    }
    return Offset(sumX / points.size, sumY / points.size)
}
