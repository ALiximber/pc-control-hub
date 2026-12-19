package com.example.windows.ui.screens

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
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
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDownward
import androidx.compose.material.icons.filled.ArrowUpward
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Computer
import androidx.compose.material.icons.filled.Link
import androidx.compose.material.icons.filled.Memory
import androidx.compose.material.icons.filled.NetworkCheck
import androidx.compose.material.icons.filled.Speed
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import com.example.windows.model.ConnectionSettings
import com.example.windows.model.ConnectionStatus
import com.example.windows.model.SavedComputerProfile
import com.example.windows.model.TelemetryState
import com.example.windows.ui.theme.AmberWarn
import com.example.windows.ui.theme.CoralDanger
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.EmeraldOnline
import com.example.windows.ui.theme.SlateBorder
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary
import java.util.Locale

@Composable
fun MonitorScreen(
    telemetry: TelemetryState,
    connectionStatus: ConnectionStatus,
    statusDetail: String,
    connectedHostname: String,
    settings: ConnectionSettings,
    onSaveAndConnect: (ip: String, port: String, token: String, sensitivity: Float, profileName: String?) -> Unit,
    onSelectProfile: (SavedComputerProfile) -> Unit,
    onDeleteProfile: (SavedComputerProfile) -> Unit,
    onSensitivityChanged: (Float) -> Unit,
    onVerifyHealth: () -> Unit
) {
    var profileNameInput by remember { mutableStateOf("") }
    var ipInput by remember { mutableStateOf(settings.serverIp) }
    var portInput by remember { mutableStateOf(settings.serverPort.toString()) }
    var tokenInput by remember { mutableStateOf(settings.authToken) }
    var sensitivityInput by remember { mutableFloatStateOf(settings.trackpadSensitivity) }
    var showToken by remember { mutableStateOf(false) }

    LaunchedEffect(settings.serverIp, settings.serverPort, settings.authToken) {
        ipInput = settings.serverIp
        portInput = settings.serverPort.toString()
        tokenInput = settings.authToken

        val matchingProfile = settings.savedProfiles.firstOrNull {
            it.ip == settings.serverIp && it.port == settings.serverPort
        }
        if (matchingProfile != null) {
            profileNameInput = matchingProfile.name
        }
    }

    LaunchedEffect(settings.trackpadSensitivity) {
        sensitivityInput = settings.trackpadSensitivity
    }

    val statusColor = when (connectionStatus) {
        ConnectionStatus.CONNECTED -> EmeraldOnline
        ConnectionStatus.CONNECTING, ConnectionStatus.RECONNECTING -> AmberWarn
        ConnectionStatus.AUTH_ERROR -> CoralDanger
        ConnectionStatus.DISCONNECTED -> TextSecondary
    }

    val statusLabel = when (connectionStatus) {
        ConnectionStatus.CONNECTED -> "CONECTADO"
        ConnectionStatus.CONNECTING -> "CONECTANDO..."
        ConnectionStatus.RECONNECTING -> "RECONECTANDO..."
        ConnectionStatus.AUTH_ERROR -> "ERROR 401 TOKEN"
        ConnectionStatus.DISCONNECTED -> "DESCONECTADO"
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp)
    ) {
        // Selector rápido 1-Toque entre PC Windows y Mac (si hay equipos guardados)
        if (settings.savedProfiles.isNotEmpty()) {
            Card(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(20.dp),
                colors = CardDefaults.cardColors(containerColor = SlateSurface),
                border = BorderStroke(1.dp, SlateBorder)
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Text(
                        text = "Mis Equipos Guardados (Windows / Mac)",
                        style = MaterialTheme.typography.labelMedium,
                        color = CyanAccent,
                        fontWeight = FontWeight.Bold
                    )

                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .horizontalScroll(rememberScrollState()),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        settings.savedProfiles.forEach { profile ->
                            val isSelected = profile.ip == settings.serverIp &&
                                profile.port == settings.serverPort

                            FilterChip(
                                selected = isSelected,
                                onClick = { onSelectProfile(profile) },
                                label = {
                                    Text(
                                        text = "${profile.name} (${profile.ip})",
                                        fontWeight = if (isSelected) FontWeight.Bold else FontWeight.Medium
                                    )
                                },
                                leadingIcon = {
                                    Icon(
                                        imageVector = Icons.Default.Computer,
                                        contentDescription = null,
                                        modifier = Modifier.size(16.dp)
                                    )
                                },
                                trailingIcon = {
                                    IconButton(
                                        onClick = { onDeleteProfile(profile) },
                                        modifier = Modifier.size(18.dp)
                                    ) {
                                        Icon(
                                            imageVector = Icons.Default.Close,
                                            contentDescription = "Eliminar equipo",
                                            modifier = Modifier.size(14.dp)
                                        )
                                    }
                                },
                                colors = FilterChipDefaults.filterChipColors(
                                    selectedContainerColor = CyanDim,
                                    selectedLabelColor = CyanAccent
                                )
                            )
                        }
                    }
                }
            }
        }

        // Estado de conexión WebSocket
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, statusColor.copy(alpha = 0.5f))
        ) {
            Column(
                modifier = Modifier.padding(16.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(
                            modifier = Modifier
                                .size(11.dp)
                                .clip(CircleShape)
                                .background(statusColor)
                        )
                        Spacer(modifier = Modifier.width(8.dp))
                        Text(
                            text = statusLabel,
                            color = statusColor,
                            fontWeight = FontWeight.Bold
                        )
                    }

                    if (connectedHostname.isNotBlank()) {
                        Text(
                            text = connectedHostname,
                            style = MaterialTheme.typography.labelMedium,
                            color = CyanAccent,
                            fontWeight = FontWeight.SemiBold
                        )
                    }
                }

                Text(
                    text = statusDetail,
                    style = MaterialTheme.typography.labelMedium,
                    color = TextSecondary
                )

                FilledTonalButton(
                    onClick = onVerifyHealth,
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(12.dp)
                ) {
                    Icon(
                        imageVector = Icons.Default.NetworkCheck,
                        contentDescription = null,
                        modifier = Modifier.size(18.dp)
                    )
                    Spacer(modifier = Modifier.width(6.dp))
                    Text("Probar /api/health")
                }
            }
        }

        // Telemetría en Tiempo Real: CPU + RAM + Red
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, SlateBorder)
        ) {
            Column(
                modifier = Modifier.padding(18.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp)
            ) {
                Text(
                    text = "Telemetría en Tiempo Real (1 Hz)",
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold
                )

                MetricGaugeBlock(
                    title = "CPU Total",
                    valueText = String.format(Locale.US, "%.1f%%", telemetry.cpuPercent),
                    progress = (telemetry.cpuPercent.toFloat() / 100f).coerceIn(0f, 1f),
                    accent = if (telemetry.cpuPercent > 85.0) CoralDanger else CyanAccent,
                    leadingIcon = {
                        Icon(
                            imageVector = Icons.Default.Speed,
                            contentDescription = null,
                            tint = CyanAccent,
                            modifier = Modifier.size(20.dp)
                        )
                    }
                )

                MetricGaugeBlock(
                    title = "Memoria RAM",
                    valueText = String.format(
                        Locale.US,
                        "%.2f / %.2f GB (%.1f%%)",
                        telemetry.ramUsedGb,
                        telemetry.ramTotalGb,
                        telemetry.ramPercent
                    ),
                    progress = (telemetry.ramPercent.toFloat() / 100f).coerceIn(0f, 100f),
                    accent = if (telemetry.ramPercent > 88.0) AmberWarn else Color(0xFF69F0AE),
                    leadingIcon = {
                        Icon(
                            imageVector = Icons.Default.Memory,
                            contentDescription = null,
                            tint = Color(0xFF69F0AE),
                            modifier = Modifier.size(20.dp)
                        )
                    }
                )

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    NetworkSpeedTile(
                        modifier = Modifier.weight(1f),
                        label = "Bajada",
                        kbps = telemetry.netDownKbps,
                        isDownload = true
                    )
                    NetworkSpeedTile(
                        modifier = Modifier.weight(1f),
                        label = "Subida",
                        kbps = telemetry.netUpKbps,
                        isDownload = false
                    )
                }
            }
        }

        // Formulario de Configuración del Servidor LAN (Windows o Mac)
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, SlateBorder)
        ) {
            Column(
                modifier = Modifier.padding(18.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                Text(
                    text = "Configuración LAN (PC Windows / Mac)",
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold
                )

                OutlinedTextField(
                    value = profileNameInput,
                    onValueChange = { profileNameInput = it },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("Nombre del equipo (opcional para guardar)") },
                    placeholder = { Text("Ej: PC Windows o Mi Mac") },
                    singleLine = true,
                    shape = RoundedCornerShape(14.dp)
                )

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    OutlinedTextField(
                        value = ipInput,
                        onValueChange = { ipInput = it },
                        modifier = Modifier.weight(1.9f),
                        label = { Text("IP Local (Windows / Mac)") },
                        placeholder = { Text("192.168.1.46") },
                        singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                        shape = RoundedCornerShape(14.dp)
                    )

                    OutlinedTextField(
                        value = portInput,
                        onValueChange = { portInput = it.filter { ch -> ch.isDigit() } },
                        modifier = Modifier.weight(1f),
                        label = { Text("Puerto") },
                        singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        shape = RoundedCornerShape(14.dp)
                    )
                }

                OutlinedTextField(
                    value = tokenInput,
                    onValueChange = { tokenInput = it },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("Token Secreto (Bearer)") },
                    singleLine = true,
                    visualTransformation = if (showToken) {
                        VisualTransformation.None
                    } else {
                        PasswordVisualTransformation()
                    },
                    trailingIcon = {
                        IconButton(onClick = { showToken = !showToken }) {
                            Icon(
                                imageVector = if (showToken) {
                                    Icons.Default.VisibilityOff
                                } else {
                                    Icons.Default.Visibility
                                },
                                contentDescription = "Mostrar/Ocultar token"
                            )
                        }
                    },
                    shape = RoundedCornerShape(14.dp)
                )

                Column {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text(
                            text = "Sensibilidad del Trackpad",
                            style = MaterialTheme.typography.bodyMedium
                        )
                        Text(
                            text = String.format(Locale.US, "%.1fx", sensitivityInput),
                            color = CyanAccent,
                            fontWeight = FontWeight.Bold
                        )
                    }
                    Slider(
                        value = sensitivityInput,
                        onValueChange = {
                            sensitivityInput = it
                            onSensitivityChanged(it)
                        },
                        valueRange = 0.5f..4.0f
                    )
                }

                Button(
                    onClick = {
                        onSaveAndConnect(
                            ipInput,
                            portInput,
                            tokenInput,
                            sensitivityInput,
                            profileNameInput.takeIf { it.isNotBlank() }
                        )
                    },
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(52.dp),
                    shape = RoundedCornerShape(14.dp)
                ) {
                    Icon(
                        imageVector = Icons.Default.Link,
                        contentDescription = null
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = if (profileNameInput.isNotBlank()) {
                            "Guardar Equipo y Conectar"
                        } else if (connectionStatus == ConnectionStatus.CONNECTED) {
                            "Guardar y Reconectar"
                        } else {
                            "Guardar y Conectar"
                        },
                        fontWeight = FontWeight.Bold
                    )
                }
            }
        }
    }
}

@Composable
private fun MetricGaugeBlock(
    title: String,
    valueText: String,
    progress: Float,
    accent: Color,
    leadingIcon: @Composable () -> Unit
) {
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                leadingIcon()
                Spacer(modifier = Modifier.width(8.dp))
                Text(
                    text = title,
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold
                )
            }

            Text(
                text = valueText,
                style = MaterialTheme.typography.bodyMedium,
                color = accent,
                fontWeight = FontWeight.Bold
            )
        }

        LinearProgressIndicator(
            progress = { progress.coerceIn(0f, 1f) },
            modifier = Modifier
                .fillMaxWidth()
                .height(8.dp)
                .clip(RoundedCornerShape(4.dp)),
            color = accent,
            trackColor = SlateSurfaceHigh
        )
    }
}

@Composable
private fun NetworkSpeedTile(
    modifier: Modifier = Modifier,
    label: String,
    kbps: Double,
    isDownload: Boolean
) {
    val accent = if (isDownload) CyanAccent else Color(0xFFB388FF)
    Box(
        modifier = modifier
            .clip(RoundedCornerShape(14.dp))
            .background(SlateSurfaceHigh)
            .padding(14.dp)
    ) {
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(
                    imageVector = if (isDownload) Icons.Default.ArrowDownward else Icons.Default.ArrowUpward,
                    contentDescription = label,
                    tint = accent,
                    modifier = Modifier.size(16.dp)
                )
                Spacer(modifier = Modifier.width(4.dp))
                Text(
                    text = "Red $label",
                    style = MaterialTheme.typography.labelMedium,
                    color = TextSecondary
                )
            }
            Text(
                text = String.format(Locale.US, "%.1f KB/s", kbps),
                style = MaterialTheme.typography.titleMedium,
                color = accent,
                fontWeight = FontWeight.Bold
            )
        }
    }
}
