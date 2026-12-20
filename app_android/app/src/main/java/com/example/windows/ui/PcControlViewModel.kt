package com.example.windows.ui

import android.app.Application
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.util.Patterns
import android.view.Surface
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.unit.IntSize
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.example.windows.data.PcControlRepository
import com.example.windows.data.SettingsStore
import com.example.windows.model.ActiveStreamMode
import com.example.windows.model.BrowseRootItem
import com.example.windows.model.ConnectionSettings
import com.example.windows.model.ConnectionStatus
import com.example.windows.model.DirectoryListingResponse
import com.example.windows.model.DownloadTaskState
import com.example.windows.model.InstalledAppItem
import com.example.windows.model.MonitorInfoItem
import com.example.windows.model.QrPairingPayloadDto
import com.example.windows.model.RemoteFileEntry
import com.example.windows.model.SavedComputerProfile
import com.example.windows.model.StreamQualityPreset
import com.example.windows.model.TelemetryState
import com.example.windows.model.VolumeState
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.serialization.json.Json

class PcControlViewModel(application: Application) : AndroidViewModel(application) {

    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
    }

    private val settingsStore = SettingsStore(application.applicationContext)
    private val repository = PcControlRepository(
        scope = viewModelScope,
        onTrustOnFirstUseFingerprint = { fp ->
            viewModelScope.launch {
                settingsStore.updatePinnedFingerprint(fp)
            }
        }
    )

    val settings: StateFlow<ConnectionSettings> = settingsStore.settingsFlow.stateIn(
        scope = viewModelScope,
        started = SharingStarted.Eagerly,
        initialValue = ConnectionSettings()
    )

    val connectionStatus: StateFlow<ConnectionStatus> = repository.connectionStatus
    val statusDetail: StateFlow<String> = repository.statusDetail
    val connectedHostname: StateFlow<String> = repository.connectedHostname
    val isPairing: StateFlow<Boolean> = repository.isPairing
    val telemetry: StateFlow<TelemetryState> = repository.telemetry
    val volumeState: StateFlow<VolumeState> = repository.volumeState
    val remoteClipboard: StateFlow<String> = repository.remoteClipboard

    val installedApps: StateFlow<List<InstalledAppItem>> = repository.installedApps
    val isLoadingApps: StateFlow<Boolean> = repository.isLoadingApps

    val monitors: StateFlow<List<MonitorInfoItem>> = repository.monitors
    val screenFrame: StateFlow<ImageBitmap?> = repository.screenFrame
    val streamMode: StateFlow<ActiveStreamMode> = repository.streamMode
    val streamVideoSize: StateFlow<IntSize> = repository.streamVideoSize
    val streamEncoderLabel: StateFlow<String> = repository.streamEncoderLabel
    val isScreenStreaming: StateFlow<Boolean> = repository.isScreenStreaming
    val screenFps: StateFlow<Int> = repository.screenFps

    val uploadProgress: StateFlow<Float?> = repository.uploadProgress
    val uploadingFileName: StateFlow<String> = repository.uploadingFileName

    val browseRoots: StateFlow<List<BrowseRootItem>> = repository.browseRoots
    val currentDirectory: StateFlow<DirectoryListingResponse?> = repository.currentDirectory
    val isLoadingDirectory: StateFlow<Boolean> = repository.isLoadingDirectory
    val downloadState: StateFlow<DownloadTaskState?> = repository.downloadState

    val events: SharedFlow<String> = repository.events

    init {
        viewModelScope.launch {
            settingsStore.getOrCreateDeviceId()
        }

        viewModelScope.launch {
            settingsStore.settingsFlow
                .map {
                    listOf(
                        it.serverIp,
                        it.serverPort.toString(),
                        it.authToken,
                        it.useTls.toString(),
                        it.certFingerprint
                    )
                }
                .distinctUntilChanged()
                .collect {
                    val snap = settingsStore.readSnapshot()
                    if (snap.serverIp.isNotBlank() && snap.authToken.isNotBlank()) {
                        repository.connect(snap, forceReconnect = false)
                    }
                }
        }
    }

    private fun friendlyDeviceName(): String {
        val manufacturer = Build.MANUFACTURER?.trim().orEmpty()
        val model = Build.MODEL?.trim().orEmpty()
        return if (model.startsWith(manufacturer, ignoreCase = true)) {
            model.ifBlank { "Android" }
        } else {
            "$manufacturer $model".trim().ifBlank { "Android" }
        }
    }

    // --- QR Pairing & Manual Device Approval ---
    fun handleScannedQrCode(rawQrJson: String) {
        val qrDto = runCatching {
            json.decodeFromString<QrPairingPayloadDto>(rawQrJson)
        }.getOrNull()

        if (qrDto == null || qrDto.ips.isEmpty()) {
            repository.emitEvent("Código QR no reconocido como servidor PC Control Hub")
            return
        }

        viewModelScope.launch {
            val deviceId = settingsStore.getOrCreateDeviceId()
            val result = repository.pairWithQrPayload(
                qrPayload = qrDto,
                deviceId = deviceId,
                deviceName = friendlyDeviceName()
            )

            result.fold(
                onSuccess = { (reachableIp, pairResp) ->
                    val hostName = pairResp.hostname.ifBlank { qrDto.name.ifBlank { reachableIp } }
                    val pinnedFp = pairResp.certFingerprint.ifBlank { qrDto.fingerprint }
                    val currentSens = settings.value.trackpadSensitivity

                    settingsStore.saveConnectionSettings(
                        ip = reachableIp,
                        port = qrDto.port,
                        token = pairResp.authToken,
                        useTls = qrDto.tls,
                        certFingerprint = pinnedFp,
                        sensitivity = currentSens,
                        profileName = hostName
                    )

                    val snap = settingsStore.readSnapshot()
                    repository.connect(snap, forceReconnect = true)
                    repository.emitEvent("Vinculado con éxito a $hostName")
                },
                onFailure = { err ->
                    repository.emitEvent("Error al vincular QR: ${err.message ?: "fallo de red"}")
                }
            )
        }
    }

    fun requestManualApproval(ipText: String, portText: String, useTls: Boolean) {
        val cleanIp = ipText.trim()
        val port = portText.trim().toIntOrNull()?.coerceIn(1, 65535) ?: 5050

        viewModelScope.launch {
            val deviceId = settingsStore.getOrCreateDeviceId()
            val res = repository.requestManualDeviceApproval(
                ip = cleanIp,
                port = port,
                useTls = useTls,
                deviceId = deviceId,
                deviceName = friendlyDeviceName()
            )

            res.fold(
                onSuccess = { pairResp ->
                    val hostName = pairResp.hostname.ifBlank { cleanIp }
                    val currentSens = settings.value.trackpadSensitivity
                    settingsStore.saveConnectionSettings(
                        ip = cleanIp,
                        port = port,
                        token = pairResp.authToken,
                        useTls = useTls,
                        certFingerprint = pairResp.certFingerprint,
                        sensitivity = currentSens,
                        profileName = hostName
                    )
                    val snap = settingsStore.readSnapshot()
                    repository.connect(snap, forceReconnect = true)
                    repository.emitEvent("Acceso autorizado en $hostName")
                },
                onFailure = { err ->
                    repository.emitEvent("Solicitud no aprobada: ${err.message ?: "sin respuesta"}")
                }
            )
        }
    }

    fun saveAndConnect(
        ip: String,
        portText: String,
        token: String,
        useTls: Boolean,
        sensitivity: Float,
        profileName: String? = null
    ) {
        val cleanIp = ip.trim()
        val port = portText.trim().toIntOrNull()?.coerceIn(1, 65535) ?: 5050
        val cleanToken = token.trim()
        val keepFp = if (cleanIp == settings.value.serverIp && useTls == settings.value.useTls) {
            settings.value.certFingerprint
        } else {
            ""
        }

        viewModelScope.launch {
            settingsStore.saveConnectionSettings(
                ip = cleanIp,
                port = port,
                token = cleanToken,
                useTls = useTls,
                certFingerprint = keepFp,
                sensitivity = sensitivity,
                profileName = profileName
            )
            val snap = settingsStore.readSnapshot()
            repository.connect(snap, forceReconnect = true)
        }
    }

    fun selectSavedProfile(profile: SavedComputerProfile) {
        val currentSens = settings.value.trackpadSensitivity
        viewModelScope.launch {
            settingsStore.saveConnectionSettings(
                ip = profile.ip,
                port = profile.port,
                token = profile.token,
                useTls = profile.useTls,
                certFingerprint = profile.certFingerprint,
                sensitivity = currentSens
            )
            val snap = settingsStore.readSnapshot()
            repository.connect(snap, forceReconnect = true)
        }
    }

    fun deleteSavedProfile(profile: SavedComputerProfile) {
        viewModelScope.launch {
            settingsStore.deleteSavedProfile(profile)
            repository.emitEvent("Equipo '${profile.name}' eliminado de guardados")
        }
    }

    fun updateSensitivity(sensitivity: Float) {
        viewModelScope.launch {
            settingsStore.saveSensitivity(sensitivity)
        }
    }

    fun setBiometricLockEnabled(enabled: Boolean) {
        viewModelScope.launch {
            settingsStore.setBiometricLockEnabled(enabled)
            repository.emitEvent(
                if (enabled) "Bloqueo biométrico activado" else "Bloqueo biométrico desactivado"
            )
        }
    }

    fun setHardwareVolumeControlEnabled(enabled: Boolean) {
        viewModelScope.launch {
            settingsStore.setHardwareVolumeControlEnabled(enabled)
        }
    }

    fun reconnectNow() {
        repository.connect(settings.value, forceReconnect = true)
    }

    fun verifyHealth() {
        viewModelScope.launch {
            val result = repository.checkHealthExplicit()
            result.fold(
                onSuccess = { dto ->
                    val sec = if (dto.tlsEnabled) "HTTPS/TLS" else "HTTP"
                    repository.emitEvent("Servidor activo ($sec): ${dto.hostname} (v${dto.version})")
                },
                onFailure = { err ->
                    repository.emitEvent("Fallo de verificación: ${err.message ?: "Inaccesible"}")
                }
            )
        }
    }

    // --- Trackpad, Full Keyboard & Virtual Gamepad ---
    fun onTrackpadMove(rawDx: Float, rawDy: Float) {
        val mult = settings.value.trackpadSensitivity
        repository.sendMouseMove(
            dx = (rawDx * mult).toDouble(),
            dy = (rawDy * mult).toDouble()
        )
    }

    fun onMouseClick(button: String, action: String = "click") {
        repository.sendMouseClick(button = button, action = action)
    }

    fun onTrackpadScroll(rawDx: Float, rawDy: Float) {
        val scaledDx = (rawDx * 2.2f).toDouble()
        val scaledDy = (rawDy * 2.6f).toDouble()
        repository.sendMouseScroll(dx = scaledDx, dy = scaledDy)
    }

    fun sendText(text: String) {
        repository.sendKeyText(text)
    }

    fun sendKeyCombo(vararg keys: String) {
        repository.sendKeyCombo(keys.toList())
    }

    // --- Screen Mirror & Direct Touch ---
    fun refreshMonitorsAndStartStream(monitorIndex: Int, preset: StreamQualityPreset) {
        viewModelScope.launch {
            repository.fetchMonitors(silent = true)
        }
        repository.startScreenStream(monitorIndex, preset)
    }

    fun attachScreenSurface(surface: Surface) {
        repository.attachScreenDecodeSurface(surface)
    }

    fun detachScreenSurface() {
        repository.detachScreenDecodeSurface()
    }

    fun stopScreenStream() {
        repository.stopScreenStream()
    }

    fun onMirrorTouchTap(
        normX: Float,
        normY: Float,
        monitorIndex: Int,
        button: String = "left",
        doubleTap: Boolean = false
    ) {
        repository.sendTouchTap(
            x = normX.toDouble(),
            y = normY.toDouble(),
            monitorIndex = monitorIndex,
            button = button,
            doubleTap = doubleTap
        )
    }

    fun onMirrorTouchDown(normX: Float, normY: Float, monitorIndex: Int, button: String = "left") {
        repository.sendTouchDown(
            x = normX.toDouble(),
            y = normY.toDouble(),
            monitorIndex = monitorIndex,
            button = button
        )
    }

    fun onMirrorTouchMove(normX: Float, normY: Float, monitorIndex: Int, button: String = "left") {
        repository.sendTouchMove(
            x = normX.toDouble(),
            y = normY.toDouble(),
            monitorIndex = monitorIndex,
            button = button
        )
    }

    fun onMirrorTouchUp(normX: Float, normY: Float, monitorIndex: Int, button: String = "left") {
        repository.sendTouchUp(
            x = normX.toDouble(),
            y = normY.toDouble(),
            monitorIndex = monitorIndex,
            button = button
        )
    }

    fun onMirrorTouchScroll(
        normX: Float,
        normY: Float,
        monitorIndex: Int,
        rawDx: Float,
        rawDy: Float
    ) {
        repository.sendTouchScroll(
            x = normX.toDouble(),
            y = normY.toDouble(),
            monitorIndex = monitorIndex,
            dx = (rawDx * 2.2f).toDouble(),
            dy = (rawDy * 2.6f).toDouble()
        )
    }

    // --- Media & Power ---
    fun setVolume(level: Int) {
        repository.sendVolumeSet(level)
    }

    fun adjustPcVolumeFromHardwareButton(delta: Int): Boolean {
        if (connectionStatus.value != ConnectionStatus.CONNECTED) return false
        repository.adjustVolumeByDelta(delta)
        return true
    }

    fun sendMediaAction(action: String) {
        repository.sendMediaControl(action)
    }

    fun executePowerAction(action: String) {
        repository.sendPowerAction(action)
    }

    // --- Installed PC/Mac Apps ---
    fun loadInstalledAppsIfNeeded() {
        if (installedApps.value.isEmpty() && !isLoadingApps.value) {
            viewModelScope.launch {
                repository.refreshInstalledApps(forceRefresh = false, silent = true)
            }
        }
    }

    fun reloadInstalledApps(forceRefresh: Boolean = true) {
        viewModelScope.launch {
            repository.refreshInstalledApps(forceRefresh = forceRefresh, silent = false)
        }
    }

    fun getCachedAppIcon(appId: String): ImageBitmap? = repository.getCachedAppIcon(appId)

    suspend fun fetchAppIcon(appId: String): ImageBitmap? = repository.loadAppIcon(appId)

    fun launchWindowsApp(appId: String) {
        viewModelScope.launch {
            repository.launchInstalledApp(appId)
        }
    }

    // --- Clipboard, Open URL & Share Intent Handling ---
    fun openUrlOnPc(url: String) {
        viewModelScope.launch {
            val snap = settingsStore.readSnapshot()
            repository.ensureConfigured(snap)
            val res = repository.openUrlOnPc(url)
            res.fold(
                onSuccess = { dto -> repository.emitEvent(dto.message) },
                onFailure = { err -> repository.emitEvent("No se pudo abrir el enlace: ${err.message}") }
            )
        }
    }

    fun handleIncomingShareText(context: Context, sharedText: String) {
        val trimmed = sharedText.trim()
        if (trimmed.isEmpty()) return
        val appCtx = context.applicationContext

        val matcher = Patterns.WEB_URL.matcher(trimmed)
        var extractedUrl: String? = null
        while (matcher.find()) {
            val candidate = matcher.group()
            if (candidate.startsWith("http://", ignoreCase = true) ||
                candidate.startsWith("https://", ignoreCase = true)
            ) {
                extractedUrl = candidate
                break
            }
        }

        viewModelScope.launch {
            val snap = settingsStore.readSnapshot()
            if (snap.serverIp.isBlank() || snap.authToken.isBlank()) {
                android.widget.Toast.makeText(
                    appCtx,
                    "Vincula primero tu PC en Monitor",
                    android.widget.Toast.LENGTH_SHORT
                ).show()
                return@launch
            }
            repository.ensureConfigured(snap)

            if (extractedUrl != null) {
                val res = repository.openUrlOnPc(extractedUrl)
                res.fold(
                    onSuccess = { dto ->
                        repository.emitEvent(dto.message)
                        android.widget.Toast.makeText(appCtx, dto.message, android.widget.Toast.LENGTH_SHORT).show()
                    },
                    onFailure = { err ->
                        val msg = "Error al abrir enlace en PC: ${err.message ?: "sin conexión"}"
                        repository.emitEvent(msg)
                        android.widget.Toast.makeText(appCtx, msg, android.widget.Toast.LENGTH_LONG).show()
                    }
                )
            } else {
                val res = repository.sendClipboardToPc(trimmed)
                res.fold(
                    onSuccess = {
                        val msg = "Texto enviado al portapapeles del PC"
                        repository.emitEvent(msg)
                        android.widget.Toast.makeText(appCtx, msg, android.widget.Toast.LENGTH_SHORT).show()
                    },
                    onFailure = { err ->
                        val msg = "Error al enviar texto al PC: ${err.message ?: "sin conexión"}"
                        repository.emitEvent(msg)
                        android.widget.Toast.makeText(appCtx, msg, android.widget.Toast.LENGTH_LONG).show()
                    }
                )
            }
        }
    }

    fun handleIncomingShareFiles(context: Context, uris: List<Uri>) {
        if (uris.isEmpty()) return
        val appCtx = context.applicationContext
        viewModelScope.launch {
            val snap = settingsStore.readSnapshot()
            if (snap.serverIp.isBlank() || snap.authToken.isBlank()) {
                android.widget.Toast.makeText(
                    appCtx,
                    "Vincula primero tu PC en Monitor",
                    android.widget.Toast.LENGTH_SHORT
                ).show()
                return@launch
            }
            repository.ensureConfigured(snap)

            android.widget.Toast.makeText(
                appCtx,
                if (uris.size == 1) "Enviando archivo al PC..." else "Enviando ${uris.size} archivos al PC...",
                android.widget.Toast.LENGTH_SHORT
            ).show()

            var okCount = 0
            var lastError: String? = null
            for (uri in uris) {
                val res = repository.uploadFileToPc(appCtx.contentResolver, uri)
                if (res.isSuccess) {
                    okCount++
                } else {
                    lastError = res.exceptionOrNull()?.message
                }
            }
            val summary = if (okCount > 0) {
                if (uris.size == 1) "Archivo enviado a Downloads/PCControlHub"
                else "$okCount/${uris.size} archivos enviados al PC"
            } else {
                "Error al enviar archivo: ${lastError ?: "sin conexión al PC"}"
            }
            repository.emitEvent(summary)
            android.widget.Toast.makeText(appCtx, summary, android.widget.Toast.LENGTH_SHORT).show()
        }
    }

    fun sendPhoneClipboardToPc(context: Context) {
        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
        if (clipboard == null) {
            repository.emitEvent("Portapapeles de Android no disponible")
            return
        }

        val clip = clipboard.primaryClip
        val text = if (clip != null && clip.itemCount > 0) {
            clip.getItemAt(0).coerceToText(context)?.toString().orEmpty()
        } else {
            ""
        }

        if (text.isEmpty()) {
            repository.emitEvent("El portapapeles del teléfono está vacío (Android 11+ requiere app en primer plano)")
            return
        }

        viewModelScope.launch {
            val res = repository.sendClipboardToPc(text)
            res.fold(
                onSuccess = {
                    repository.emitEvent("Portapapeles enviado al PC (${text.length} caracteres)")
                },
                onFailure = {
                    repository.pushClipboardViaWs(text)
                    repository.emitEvent("Portapapeles enviado por canal WebSocket")
                }
            )
        }
    }

    fun sendCustomClipboardTextToPc(text: String) {
        viewModelScope.launch {
            val res = repository.sendClipboardToPc(text)
            res.fold(
                onSuccess = {
                    repository.emitEvent("Texto copiado en el portapapeles del PC")
                },
                onFailure = { err ->
                    repository.emitEvent("Error al enviar portapapeles: ${err.message}")
                }
            )
        }
    }

    fun pullPcClipboardToPhone(context: Context) {
        viewModelScope.launch {
            val res = repository.fetchClipboardFromPc()
            res.fold(
                onSuccess = { pcText ->
                    if (pcText.isEmpty()) {
                        repository.emitEvent("El portapapeles del PC no contiene texto")
                    } else {
                        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                        clipboard?.setPrimaryClip(ClipData.newPlainText("PC Control Hub", pcText))
                        repository.emitEvent("Portapapeles del PC copiado en tu teléfono")
                    }
                },
                onFailure = { err ->
                    repository.requestClipboardViaWs()
                    repository.emitEvent("No se pudo leer vía HTTP (${err.message}); solicitado por WS")
                }
            )
        }
    }

    fun uploadDocument(context: Context, uri: Uri) {
        viewModelScope.launch {
            val res = repository.uploadFileToPc(context.contentResolver, uri)
            res.fold(
                onSuccess = { dto ->
                    val sizeKb = dto.sizeBytes / 1024
                    repository.emitEvent("Subido: ${dto.fileName} (${sizeKb} KB)")
                },
                onFailure = { err ->
                    repository.emitEvent("Error al subir archivo: ${err.message ?: "fallo de red"}")
                }
            )
        }
    }

    // --- PC File Explorer & Download ---
    fun ensureBrowseInitialized() {
        viewModelScope.launch {
            if (browseRoots.value.isEmpty()) {
                repository.fetchBrowseRoots(autoOpenFirst = true, silent = true)
            } else if (currentDirectory.value == null) {
                repository.browseDirectory(browseRoots.value.first().fullPath, silent = true)
            }
        }
    }

    fun refreshBrowseRoots() {
        viewModelScope.launch {
            repository.fetchBrowseRoots(autoOpenFirst = currentDirectory.value == null, silent = false)
        }
    }

    fun openRemoteDirectory(path: String) {
        viewModelScope.launch {
            repository.browseDirectory(path, silent = false)
        }
    }

    fun reloadCurrentDirectory() {
        val current = currentDirectory.value?.currentPath
        if (!current.isNullOrBlank()) {
            openRemoteDirectory(current)
        } else {
            refreshBrowseRoots()
        }
    }

    fun downloadRemoteFile(context: Context, entry: RemoteFileEntry) {
        repository.startDownloadFromPc(context, entry)
    }

    fun cancelDownload() {
        repository.cancelActiveDownload()
    }

    fun dismissDownloadBanner() {
        repository.dismissCompletedDownload()
    }

    fun openDownloadedFile(context: Context, uriString: String, mimeType: String) {
        try {
            val uri = Uri.parse(uriString)
            val viewIntent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, mimeType.ifBlank { "*/*" })
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            context.startActivity(Intent.createChooser(viewIntent, "Abrir archivo").apply {
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            })
        } catch (_: Exception) {
            repository.emitEvent("Archivo en Descargas/PCControlHub (ninguna app asociada para abrirlo directo)")
        }
    }

    override fun onCleared() {
        repository.stopScreenStream()
        repository.disconnect("App cerrada")
        super.onCleared()
    }
}
