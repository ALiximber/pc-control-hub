package com.example.windows.ui.screens

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.Bedtime
import androidx.compose.material.icons.filled.Headphones
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.PowerSettingsNew
import androidx.compose.material.icons.filled.RestartAlt
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material.icons.filled.StopCircle
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.example.windows.model.VolumeState
import com.example.windows.ui.theme.AmberWarn
import com.example.windows.ui.theme.CoralDanger
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.EmeraldOnline
import com.example.windows.ui.theme.SlateBorder
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary
import kotlin.math.roundToInt

private data class PendingPowerConfirmation(
    val action: String,
    val title: String,
    val description: String,
    val accent: Color
)

@Composable
fun MediaScreen(
    volumeState: VolumeState,
    isPcAudioStreaming: Boolean,
    pcAudioStatus: String,
    onTogglePcAudioStream: () -> Unit,
    onVolumeChange: (Int) -> Unit,
    onMediaAction: (String) -> Unit,
    onPowerAction: (String) -> Unit
) {
    val haptics = LocalHapticFeedback.current
    var sliderValue by remember { mutableFloatStateOf(volumeState.level.toFloat()) }
    var isUserDraggingSlider by remember { mutableStateOf(false) }
    var pendingPower by remember { mutableStateOf<PendingPowerConfirmation?>(null) }

    LaunchedEffect(volumeState.level, isUserDraggingSlider) {
        if (!isUserDraggingSlider) {
            sliderValue = volumeState.level.toFloat()
        }
    }

    pendingPower?.let { dialogData ->
        AlertDialog(
            onDismissRequest = { pendingPower = null },
            title = {
                Text(
                    text = dialogData.title,
                    fontWeight = FontWeight.Bold
                )
            },
            text = {
                Text(text = dialogData.description)
            },
            confirmButton = {
                Button(
                    onClick = {
                        haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        onPowerAction(dialogData.action)
                        pendingPower = null
                    },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = dialogData.accent,
                        contentColor = Color.Black
                    )
                ) {
                    Text("Confirmar", fontWeight = FontWeight.Bold)
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingPower = null }) {
                    Text("Cancelar")
                }
            }
        )
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp)
    ) {
        // Tarjeta Nueva: Escuchar el Audio del PC en el Celular (WASAPI Loopback -> Android AudioTrack)
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(
                1.5.dp,
                if (isPcAudioStreaming) EmeraldOnline else CyanAccent.copy(alpha = 0.45f)
            )
        ) {
            Column(
                modifier = Modifier.padding(18.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(
                            imageVector = Icons.Default.Headphones,
                            contentDescription = null,
                            tint = if (isPcAudioStreaming) EmeraldOnline else CyanAccent,
                            modifier = Modifier.size(28.dp)
                        )
                        Column {
                            Text(
                                text = "Audio del PC en tu Celular",
                                style = MaterialTheme.typography.titleMedium,
                                fontWeight = FontWeight.Bold
                            )
                            Text(
                                text = pcAudioStatus,
                                style = MaterialTheme.typography.labelMedium,
                                color = if (isPcAudioStreaming) EmeraldOnline else TextSecondary
                            )
                        }
                    }
                }

                Button(
                    onClick = {
                        haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        onTogglePcAudioStream()
                    },
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(48.dp),
                    shape = RoundedCornerShape(14.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = if (isPcAudioStreaming) {
                            CoralDanger.copy(alpha = 0.2f)
                        } else {
                            CyanDim
                        },
                        contentColor = if (isPcAudioStreaming) CoralDanger else CyanAccent
                    ),
                    border = BorderStroke(
                        1.dp,
                        if (isPcAudioStreaming) CoralDanger else CyanAccent
                    )
                ) {
                    Icon(
                        imageVector = if (isPcAudioStreaming) {
                            Icons.Default.StopCircle
                        } else {
                            Icons.Default.Headphones
                        },
                        contentDescription = null
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = if (isPcAudioStreaming) {
                            "Detener Audio en el Celular"
                        } else {
                            "Escuchar Audio del PC Aquí"
                        },
                        fontWeight = FontWeight.Bold
                    )
                }
            }
        }

        // Tarjeta de Volumen Maestro de Windows / Mac
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, SlateBorder)
        ) {
            Column(modifier = Modifier.padding(18.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Column {
                        Text(
                            text = "Volumen Maestro del PC",
                            style = MaterialTheme.typography.titleMedium,
                            fontWeight = FontWeight.Bold
                        )
                        Text(
                            text = if (volumeState.isMuted) "Silenciado" else "También puedes usar los botones físicos de volumen",
                            style = MaterialTheme.typography.labelMedium,
                            color = if (volumeState.isMuted) CoralDanger else TextSecondary
                        )
                    }

                    Text(
                        text = if (volumeState.isMuted) "MUTE" else "${sliderValue.roundToInt()}%",
                        style = MaterialTheme.typography.headlineSmall,
                        color = if (volumeState.isMuted) CoralDanger else CyanAccent,
                        fontWeight = FontWeight.Bold
                    )
                }

                Spacer(modifier = Modifier.height(12.dp))

                Slider(
                    value = sliderValue,
                    onValueChange = { newVal ->
                        isUserDraggingSlider = true
                        sliderValue = newVal
                        onVolumeChange(newVal.roundToInt())
                    },
                    onValueChangeFinished = {
                        isUserDraggingSlider = false
                    },
                    valueRange = 0f..100f
                )

                Spacer(modifier = Modifier.height(8.dp))

                FilledTonalButton(
                    onClick = {
                        haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                        onMediaAction("mute")
                    },
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(14.dp),
                    colors = ButtonDefaults.filledTonalButtonColors(
                        containerColor = if (volumeState.isMuted) CoralDanger.copy(alpha = 0.22f) else SlateSurfaceHigh
                    )
                ) {
                    Icon(
                        imageVector = if (volumeState.isMuted) {
                            Icons.AutoMirrored.Filled.VolumeOff
                        } else {
                            Icons.AutoMirrored.Filled.VolumeUp
                        },
                        contentDescription = null,
                        tint = if (volumeState.isMuted) CoralDanger else CyanAccent
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = if (volumeState.isMuted) "Quitar Silencio (Unmute)" else "Silenciar PC (Mute)",
                        color = if (volumeState.isMuted) CoralDanger else Color.White,
                        fontWeight = FontWeight.SemiBold
                    )
                }
            }
        }

        // Tarjeta de Controles Multimedia
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, SlateBorder)
        ) {
            Column(
                modifier = Modifier.padding(18.dp),
                horizontalAlignment = Alignment.CenterHorizontally
            ) {
                Text(
                    text = "Reproducción Multimedia",
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.align(Alignment.Start)
                )
                Spacer(modifier = Modifier.height(16.dp))

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceEvenly,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    FilledIconButton(
                        onClick = {
                            haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                            onMediaAction("prev")
                        },
                        modifier = Modifier.size(62.dp),
                        colors = IconButtonDefaults.filledIconButtonColors(
                            containerColor = SlateSurfaceHigh
                        )
                    ) {
                        Icon(
                            imageVector = Icons.Default.SkipPrevious,
                            contentDescription = "Anterior",
                            modifier = Modifier.size(30.dp)
                        )
                    }

                    FilledIconButton(
                        onClick = {
                            haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                            onMediaAction("play_pause")
                        },
                        modifier = Modifier.size(76.dp),
                        colors = IconButtonDefaults.filledIconButtonColors(
                            containerColor = CyanAccent,
                            contentColor = Color(0xFF001F24)
                        )
                    ) {
                        Icon(
                            imageVector = Icons.Default.PlayArrow,
                            contentDescription = "Play / Pause",
                            modifier = Modifier.size(38.dp)
                        )
                    }

                    FilledIconButton(
                        onClick = {
                            haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                            onMediaAction("next")
                        },
                        modifier = Modifier.size(62.dp),
                        colors = IconButtonDefaults.filledIconButtonColors(
                            containerColor = SlateSurfaceHigh
                        )
                    ) {
                        Icon(
                            imageVector = Icons.Default.SkipNext,
                            contentDescription = "Siguiente",
                            modifier = Modifier.size(30.dp)
                        )
                    }
                }
            }
        }

        // Tarjetas de Energía y Sesión
        Text(
            text = "Sesión y Energía",
            style = MaterialTheme.typography.titleMedium,
            fontWeight = FontWeight.Bold
        )

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            PowerActionCard(
                modifier = Modifier.weight(1f),
                title = "Bloquear",
                subtitle = "Bloqueo inmediato",
                icon = Icons.Default.Lock,
                accentColor = CyanAccent,
                onClick = {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    onPowerAction("lock")
                }
            )

            PowerActionCard(
                modifier = Modifier.weight(1f),
                title = "Suspender",
                subtitle = "Modo reposo",
                icon = Icons.Default.Bedtime,
                accentColor = AmberWarn,
                onClick = {
                    pendingPower = PendingPowerConfirmation(
                        action = "sleep",
                        title = "¿Suspender el PC?",
                        description = "El equipo entrará inmediatamente en estado de suspensión.",
                        accent = AmberWarn
                    )
                }
            )
        }

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            PowerActionCard(
                modifier = Modifier.weight(1f),
                title = "Reiniciar",
                subtitle = "Reinicio completo",
                icon = Icons.Default.RestartAlt,
                accentColor = AmberWarn,
                onClick = {
                    pendingPower = PendingPowerConfirmation(
                        action = "restart",
                        title = "¿Reiniciar el PC?",
                        description = "Cerrará las aplicaciones abiertas y reiniciará el sistema.",
                        accent = AmberWarn
                    )
                }
            )

            PowerActionCard(
                modifier = Modifier.weight(1f),
                title = "Apagar",
                subtitle = "Apagado total",
                icon = Icons.Default.PowerSettingsNew,
                accentColor = CoralDanger,
                onClick = {
                    pendingPower = PendingPowerConfirmation(
                        action = "shutdown",
                        title = "¿Apagar el PC?",
                        description = "Se ejecutará el apagado inmediato del sistema. Asegúrate de haber guardado tu trabajo.",
                        accent = CoralDanger
                    )
                }
            )
        }
    }
}

@Composable
private fun PowerActionCard(
    modifier: Modifier = Modifier,
    title: String,
    subtitle: String,
    icon: ImageVector,
    accentColor: Color,
    onClick: () -> Unit
) {
    OutlinedCard(
        onClick = onClick,
        modifier = modifier,
        shape = RoundedCornerShape(18.dp),
        colors = CardDefaults.outlinedCardColors(containerColor = SlateSurface),
        border = BorderStroke(1.dp, accentColor.copy(alpha = 0.4f))
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            Icon(
                imageVector = icon,
                contentDescription = title,
                tint = accentColor,
                modifier = Modifier.size(28.dp)
            )
            Text(
                text = title,
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.Bold
            )
            Text(
                text = subtitle,
                style = MaterialTheme.typography.labelMedium,
                color = TextSecondary
            )
        }
    }
}
