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
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Speed
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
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
import com.example.windows.model.SavedComputerProfile
import com.example.windows.model.TelemetryState
import com.example.windows.ui.components.QrScannerDialog
import com.example.windows.ui.theme.AmberWarn
import com.example.windows.ui.theme.CoralDanger
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.SlateBorder
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary
import java.util.Locale

@Composable
fun MonitorScreen(
    telemetry: TelemetryState,
    isPairing: Boolean,
    settings: ConnectionSettings,
    onQrCodeScanned: (String) -> Unit,
    onRequestManualApproval: (ip: String, port: String, useTls: Boolean) -> Unit,
    onSaveAndConnect: (
        ip: String,
        port: String,
        token: String,
        useTls: Boolean,
        sensitivity: Float,
        profileName: String?
    ) -> Unit,
    onSelectProfile: (SavedComputerProfile) -> Unit,
    onDeleteProfile: (SavedComputerProfile) -> Unit,
    onSensitivityChanged: (Float) -> Unit
) {
    var profileNameInput by remember { mutableStateOf("") }
    var ipInput by remember { mutableStateOf(settings.serverIp) }
    var portInput by remember { mutableStateOf(settings.serverPort.toString()) }
    var tokenInput by remember { mutableStateOf(settings.authToken) }
    var sensitivityInput by remember { mutableFloatStateOf(settings.trackpadSensitivity) }
    var showToken by remember { mutableStateOf(false) }
    var showQrScanner by remember { mutableStateOf(false) }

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

    if (showQrScanner) {
        QrScannerDialog(
            onQrCodeScanned = { rawQrJson ->
                showQrScanner = false
                onQrCodeScanned(rawQrJson)
            },
            onDismiss = { showQrScanner = false }
        )
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp)
    ) {
        // Tarjeta Principal: Emparejamiento Instantáneo con Código QR
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.5.dp, CyanAccent.copy(alpha = 0.65f))
        ) {
            Column(
                modifier = Modifier.padding(16.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Icon(
                        imageVector = Icons.Default.QrCodeScanner,
                        contentDescription = null,
                        tint = CyanAccent
                    )
                    Text(
                        text = "Vinculación Rápida por QR",
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.Bold
                    )
                }

                Text(
                    text = "Haz doble clic en el ícono de PC Control Hub junto al reloj de Windows (o mira la Terminal en Mac) y escanea el código QR.",
                    style = MaterialTheme.typography.labelMedium,
                    color = TextSecondary
                )

                Button(
                    onClick = { showQrScanner = true },
                    enabled = !isPairing,
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(52.dp),
                    shape = RoundedCornerShape(14.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = CyanAccent,
                        contentColor = Color(0xFF04181E)
                    )
                ) {
                    if (isPairing) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(20.dp),
                            strokeWidth = 2.5.dp,
                            color = Color(0xFF04181E)
                        )
                        Spacer(modifier = Modifier.width(10.dp))
                        Text("Esperando 'Permitir' en tu PC...", fontWeight = FontWeight.ExtraBold)
                    } else {
                        Icon(
                            imageVector = Icons.Default.QrCodeScanner,
                            contentDescription = null
                        )
                        Spacer(modifier = Modifier.width(8.dp))
                        Text("Escanear Código QR del PC", fontWeight = FontWeight.ExtraBold)
                    }
                }
            }
        }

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
                        text = "Mis Equipos Vinculados (Windows / Mac)",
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
                    progress = (telemetry.ramPercent.toFloat() / 100f).coerceIn(0f, 1f),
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

        // Configuración Manual LAN y Sensibilidad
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
                    text = "Configuración LAN y Sensibilidad",
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold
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

                OutlinedTextField(
                    value = profileNameInput,
                    onValueChange = { profileNameInput = it },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("Nombre del equipo (opcional)") },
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
                        label = { Text("IP Local") },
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

                OutlinedButton(
                    onClick = {
                        onRequestManualApproval(ipInput, portInput, settings.useTls)
                    },
                    enabled = ipInput.isNotBlank() && !isPairing,
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(14.dp),
                    border = BorderStroke(1.dp, CyanAccent)
                ) {
                    Icon(
                        imageVector = Icons.Default.VerifiedUser,
                        contentDescription = null,
                        tint = CyanAccent
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = "Solicitar Permiso en el PC (Sin QR)",
                        color = CyanAccent,
                        fontWeight = FontWeight.Bold
                    )
                }

                OutlinedTextField(
                    value = tokenInput,
                    onValueChange = { tokenInput = it },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("Token de Dispositivo (se llena solo con QR)") },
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

                Button(
                    onClick = {
                        onSaveAndConnect(
                            ipInput,
                            portInput,
                            tokenInput,
                            settings.useTls,
                            sensitivityInput,
                            profileNameInput.takeIf { it.isNotBlank() }
                        )
                    },
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(50.dp),
                    shape = RoundedCornerShape(14.dp)
                ) {
                    Icon(
                        imageVector = Icons.Default.Link,
                        contentDescription = null
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = "Guardar y Conectar",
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
