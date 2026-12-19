package com.example.windows.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.example.windows.ui.theme.AmberWarn
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.SlateBorder
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary

private data class PcKeySpec(
    val label: String,
    val shiftLabel: String? = null,
    val vkCode: String,
    val weight: Float = 1f,
    val isAccent: Boolean = false
)

private val FunctionStripKeys = listOf(
    PcKeySpec("Esc", vkCode = "ESC", isAccent = true),
    PcKeySpec("F1", vkCode = "F1"),
    PcKeySpec("F2", vkCode = "F2"),
    PcKeySpec("F3", vkCode = "F3"),
    PcKeySpec("F4", vkCode = "F4"),
    PcKeySpec("F5", vkCode = "F5"),
    PcKeySpec("F6", vkCode = "F6"),
    PcKeySpec("F7", vkCode = "F7"),
    PcKeySpec("F8", vkCode = "F8"),
    PcKeySpec("F9", vkCode = "F9"),
    PcKeySpec("F10", vkCode = "F10"),
    PcKeySpec("F11", vkCode = "F11"),
    PcKeySpec("F12", vkCode = "F12"),
    PcKeySpec("PrtSc", vkCode = "PRTSC"),
    PcKeySpec("Ins", vkCode = "INSERT"),
    PcKeySpec("Del", vkCode = "DELETE", isAccent = true),
    PcKeySpec("Home", vkCode = "HOME"),
    PcKeySpec("End", vkCode = "END"),
    PcKeySpec("PgUp", vkCode = "PGUP"),
    PcKeySpec("PgDn", vkCode = "PGDN")
)

private val NumberRowKeys = listOf(
    PcKeySpec("`", "~", "GRAVE"),
    PcKeySpec("1", "!", "1"),
    PcKeySpec("2", "@", "2"),
    PcKeySpec("3", "#", "3"),
    PcKeySpec("4", "$", "4"),
    PcKeySpec("5", "%", "5"),
    PcKeySpec("6", "^", "6"),
    PcKeySpec("7", "&", "7"),
    PcKeySpec("8", "*", "8"),
    PcKeySpec("9", "(", "9"),
    PcKeySpec("0", ")", "0"),
    PcKeySpec("-", "_", "MINUS"),
    PcKeySpec("=", "+", "EQUALS"),
    PcKeySpec("⌫", vkCode = "BACKSPACE", weight = 1.35f, isAccent = true)
)

private val TopAlphaRowKeys = listOf(
    PcKeySpec("Tab", vkCode = "TAB", weight = 1.25f, isAccent = true),
    PcKeySpec("q", "Q", "Q"),
    PcKeySpec("w", "W", "W"),
    PcKeySpec("e", "E", "E"),
    PcKeySpec("r", "R", "R"),
    PcKeySpec("t", "T", "T"),
    PcKeySpec("y", "Y", "Y"),
    PcKeySpec("u", "U", "U"),
    PcKeySpec("i", "I", "I"),
    PcKeySpec("o", "O", "O"),
    PcKeySpec("p", "P", "P"),
    PcKeySpec("[", "{", "LBRACKET"),
    PcKeySpec("]", "}", "RBRACKET"),
    PcKeySpec("\\", "|", "BACKSLASH")
)

private val HomeAlphaRowKeys = listOf(
    PcKeySpec("a", "A", "A"),
    PcKeySpec("s", "S", "S"),
    PcKeySpec("d", "D", "D"),
    PcKeySpec("f", "F", "F"),
    PcKeySpec("g", "G", "G"),
    PcKeySpec("h", "H", "H"),
    PcKeySpec("j", "J", "J"),
    PcKeySpec("k", "K", "K"),
    PcKeySpec("l", "L", "L"),
    PcKeySpec(";", ":", "SEMICOLON"),
    PcKeySpec("'", "\"", "QUOTE"),
    PcKeySpec("Enter", vkCode = "ENTER", weight = 1.55f, isAccent = true)
)

private val BottomAlphaRowKeys = listOf(
    PcKeySpec("z", "Z", "Z"),
    PcKeySpec("x", "X", "X"),
    PcKeySpec("c", "C", "C"),
    PcKeySpec("v", "V", "V"),
    PcKeySpec("b", "B", "B"),
    PcKeySpec("n", "N", "N"),
    PcKeySpec("m", "M", "M"),
    PcKeySpec(",", "<", "COMMA"),
    PcKeySpec(".", ">", "PERIOD"),
    PcKeySpec("/", "?", "SLASH"),
    PcKeySpec("↑", vkCode = "UP", weight = 1.15f, isAccent = true)
)

/**
 * Teclado PC completo interactivo con modificadores adherentes (Ctrl, Win/Cmd, Alt, Shift, Caps),
 * fila F1-F12, navegación (Home/End/PgUp/PgDn/Del/Ins), símbolos y cruceta de flechas.
 */
@Composable
fun FullKeyboardPanel(
    onSendKeyCombo: (List<String>) -> Unit,
    modifier: Modifier = Modifier
) {
    val haptics = LocalHapticFeedback.current

    var ctrlActive by remember { mutableStateOf(false) }
    var altActive by remember { mutableStateOf(false) }
    var winActive by remember { mutableStateOf(false) }
    var shiftActive by remember { mutableStateOf(false) }
    var capsLocked by remember { mutableStateOf(false) }

    fun fireKey(vk: String) {
        haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
        val combo = mutableListOf<String>()
        if (ctrlActive) combo.add("LCTRL")
        if (winActive) combo.add("LWIN")
        if (altActive) combo.add("LALT")
        if (shiftActive) combo.add("LSHIFT")
        combo.add(vk)

        onSendKeyCombo(combo)

        // One-shot sticky modifiers auto-clear after sending combination
        ctrlActive = false
        altActive = false
        winActive = false
        shiftActive = false
    }

    val showUpper = shiftActive xor capsLocked

    Card(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(18.dp),
        colors = CardDefaults.cardColors(containerColor = SlateSurface),
        border = BorderStroke(1.dp, SlateBorder)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 6.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(5.dp)
        ) {
            // Fila 1: Esc + F1..F12 + Del/Ins/Home/End/PgUp/PgDn (deslizable horizontalmente)
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(4.dp)
            ) {
                FunctionStripKeys.forEach { keySpec ->
                    CompactKeyCap(
                        text = keySpec.label,
                        isHighlighted = false,
                        isSpecial = keySpec.isAccent,
                        minWidth = 42.dp,
                        height = 32.dp,
                        onClick = { fireKey(keySpec.vkCode) }
                    )
                }
            }

            // Fila 2: ` 1 2 3 4 5 6 7 8 9 0 - = Backspace
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(3.dp)
            ) {
                NumberRowKeys.forEach { k ->
                    val display = if (shiftActive && k.shiftLabel != null) k.shiftLabel else k.label
                    WeightedKeyCap(
                        modifier = Modifier.weight(k.weight),
                        text = display,
                        isSpecial = k.isAccent,
                        onClick = { fireKey(k.vkCode) }
                    )
                }
            }

            // Fila 3: Tab Q W E R T Y U I O P [ ] \
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(3.dp)
            ) {
                TopAlphaRowKeys.forEach { k ->
                    val isLetter = k.vkCode.length == 1 && k.vkCode[0].isLetter()
                    val display = when {
                        isLetter && showUpper -> k.shiftLabel ?: k.label.uppercase()
                        !isLetter && shiftActive && k.shiftLabel != null -> k.shiftLabel
                        else -> k.label
                    }
                    WeightedKeyCap(
                        modifier = Modifier.weight(k.weight),
                        text = display,
                        isSpecial = k.isAccent,
                        onClick = { fireKey(k.vkCode) }
                    )
                }
            }

            // Fila 4: Caps A S D F G H J K L ; ' Enter
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(3.dp)
            ) {
                WeightedKeyCap(
                    modifier = Modifier.weight(1.3f),
                    text = "Caps",
                    isHighlighted = capsLocked,
                    isSpecial = true,
                    onClick = {
                        haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        capsLocked = !capsLocked
                        onSendKeyCombo(listOf("CAPSLOCK"))
                    }
                )

                HomeAlphaRowKeys.forEach { k ->
                    val isLetter = k.vkCode.length == 1 && k.vkCode[0].isLetter()
                    val display = when {
                        isLetter && showUpper -> k.shiftLabel ?: k.label.uppercase()
                        !isLetter && shiftActive && k.shiftLabel != null -> k.shiftLabel
                        else -> k.label
                    }
                    WeightedKeyCap(
                        modifier = Modifier.weight(k.weight),
                        text = display,
                        isSpecial = k.isAccent,
                        onClick = { fireKey(k.vkCode) }
                    )
                }
            }

            // Fila 5: Shift Z X C V B N M , . / ↑
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(3.dp)
            ) {
                WeightedKeyCap(
                    modifier = Modifier.weight(1.45f),
                    text = "⇧ Shift",
                    isHighlighted = shiftActive,
                    isSpecial = true,
                    onClick = {
                        haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        shiftActive = !shiftActive
                    }
                )

                BottomAlphaRowKeys.forEach { k ->
                    val isLetter = k.vkCode.length == 1 && k.vkCode[0].isLetter()
                    val display = when {
                        isLetter && showUpper -> k.shiftLabel ?: k.label.uppercase()
                        !isLetter && shiftActive && k.shiftLabel != null -> k.shiftLabel
                        else -> k.label
                    }
                    WeightedKeyCap(
                        modifier = Modifier.weight(k.weight),
                        text = display,
                        isSpecial = k.isAccent,
                        onClick = { fireKey(k.vkCode) }
                    )
                }
            }

            // Fila 6: Ctrl | Win | Alt | Espacio | ← | ↓ | →
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(4.dp)
            ) {
                WeightedKeyCap(
                    modifier = Modifier.weight(1.15f),
                    text = "Ctrl",
                    isHighlighted = ctrlActive,
                    isSpecial = true,
                    onClick = {
                        haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        ctrlActive = !ctrlActive
                    }
                )
                WeightedKeyCap(
                    modifier = Modifier.weight(1.1f),
                    text = "Win",
                    isHighlighted = winActive,
                    isSpecial = true,
                    onClick = {
                        haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        winActive = !winActive
                    }
                )
                WeightedKeyCap(
                    modifier = Modifier.weight(1.1f),
                    text = "Alt",
                    isHighlighted = altActive,
                    isSpecial = true,
                    onClick = {
                        haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        altActive = !altActive
                    }
                )
                WeightedKeyCap(
                    modifier = Modifier.weight(3.2f),
                    text = "Espacio",
                    isSpecial = false,
                    onClick = { fireKey("SPACE") }
                )
                WeightedKeyCap(
                    modifier = Modifier.weight(1.0f),
                    text = "←",
                    isSpecial = true,
                    onClick = { fireKey("LEFT") }
                )
                WeightedKeyCap(
                    modifier = Modifier.weight(1.0f),
                    text = "↓",
                    isSpecial = true,
                    onClick = { fireKey("DOWN") }
                )
                WeightedKeyCap(
                    modifier = Modifier.weight(1.0f),
                    text = "→",
                    isSpecial = true,
                    onClick = { fireKey("RIGHT") }
                )
            }
        }
    }
}

@Composable
private fun WeightedKeyCap(
    modifier: Modifier = Modifier,
    text: String,
    isHighlighted: Boolean = false,
    isSpecial: Boolean = false,
    onClick: () -> Unit
) {
    val bg = when {
        isHighlighted -> CyanAccent
        isSpecial -> SlateSurfaceHigh.copy(alpha = 0.95f)
        else -> Color(0xFF1F2634)
    }
    val fg = when {
        isHighlighted -> Color(0xFF061318)
        isSpecial -> CyanAccent
        else -> Color(0xFFF0F4FA)
    }
    val borderColor = when {
        isHighlighted -> AmberWarn
        isSpecial -> CyanDim
        else -> SlateBorder
    }

    Surface(
        onClick = onClick,
        modifier = modifier.height(38.dp),
        shape = RoundedCornerShape(7.dp),
        color = bg,
        border = BorderStroke(1.dp, borderColor)
    ) {
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.Center,
            modifier = Modifier.padding(horizontal = 1.dp)
        ) {
            Text(
                text = text,
                color = fg,
                fontSize = if (text.length > 3) 10.sp else 12.5.sp,
                fontWeight = if (isHighlighted || isSpecial) FontWeight.Bold else FontWeight.SemiBold,
                textAlign = TextAlign.Center,
                maxLines = 1
            )
        }
    }
}

@Composable
private fun CompactKeyCap(
    text: String,
    isHighlighted: Boolean,
    isSpecial: Boolean,
    minWidth: Dp,
    height: Dp,
    onClick: () -> Unit
) {
    Surface(
        onClick = onClick,
        modifier = Modifier
            .widthIn(min = minWidth)
            .height(height),
        shape = RoundedCornerShape(7.dp),
        color = if (isHighlighted) CyanAccent else SlateSurfaceHigh,
        border = BorderStroke(1.dp, if (isSpecial) CyanAccent.copy(alpha = 0.45f) else SlateBorder)
    ) {
        Row(
            modifier = Modifier.padding(PaddingValues(horizontal = 7.dp)),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.Center
        ) {
            Text(
                text = text,
                style = MaterialTheme.typography.labelSmall,
                color = if (isSpecial) CyanAccent else TextSecondary,
                fontWeight = FontWeight.Bold
            )
        }
    }
}
