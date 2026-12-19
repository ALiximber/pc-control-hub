package com.example.windows.ui

import android.app.Application
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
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
import com.example.windows.model.MacroItem
import com.example.windows.model.MonitorInfoItem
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

class PcControlViewModel(application: Application) : AndroidViewModel(application) {

    private val settingsStore = SettingsStore(application.applicationContext)
    private val repository = PcControlRepository(viewModelScope)

    val settings: StateFlow<ConnectionSettings> = settingsStore.settingsFlow.stateIn(
        scope = viewModelScope,
        started = SharingStarted.Eagerly,
        initialValue = ConnectionSettings()
    )

    val connectionStatus: StateFlow<ConnectionStatus> = repository.connectionStatus
    val statusDetail: StateFlow<String> = repository.statusDetail
    val connectedHostname: StateFlow<String> = repository.connectedHostname
    val telemetry: StateFlow<TelemetryState> = repository.telemetry
    val volumeState: StateFlow<VolumeState> = repository.volumeState
    val remoteClipboard: StateFlow<String> = repository.remoteClipboard
    val macros: StateFlow<List<MacroItem>> = repository.macros
    val isLoadingMacros: StateFlow<Boolean> = repository.isLoadingMacros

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
            settingsStore.settingsFlow
                .map { Triple(it.serverIp, it.serverPort, it.authToken) }
                .distinctUntilChanged()
                .collect { (ip, port, token) ->
                    if (ip.isNotBlank()) {
                        repository.connect(
                            ConnectionSettings(
                                serverIp = ip,
                                serverPort = port,
                                authToken = token,
                                trackpadSensitivity = settings.value.trackpadSensitivity
                            ),
                            forceReconnect = false
                        )
                    }
                }
        }
    }

    fun saveAndConnect(
        ip: String,
        portText: String,
        token: String,
        sensitivity: Float,
        profileName: String? = null
    ) {
        val cleanIp = ip.trim()
        val port = portText.trim().toIntOrNull()?.coerceIn(1, 65535) ?: 5050
        val cleanToken = token.trim()

        viewModelScope.launch {
            settingsStore.saveConnectionSettings(
                ip = cleanIp,
                port = port,
                token = cleanToken,
                sensitivity = sensitivity,
                profileName = profileName
            )
            repository.connect(
                ConnectionSettings(
                    serverIp = cleanIp,
                    serverPort = port,
                    authToken = cleanToken,
                    trackpadSensitivity = sensitivity
                ),
                forceReconnect = true
            )
        }
    }

    fun selectSavedProfile(profile: SavedComputerProfile) {
        val currentSens = settings.value.trackpadSensitivity
        viewModelScope.launch {
            settingsStore.saveConnectionSettings(
                ip = profile.ip,
                port = profile.port,
                token = profile.token,
                sensitivity = currentSens
            )
            repository.connect(
                ConnectionSettings(
                    serverIp = profile.ip,
                    serverPort = profile.port,
                    authToken = profile.token,
                    trackpadSensitivity = currentSens
                ),
                forceReconnect = true
            )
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

    fun reconnectNow() {
        repository.connect(settings.value, forceReconnect = true)
    }

    fun verifyHealth() {
        viewModelScope.launch {
            val result = repository.checkHealthExplicit()
            result.fold(
                onSuccess = { dto ->
                    repository.emitEvent("Servidor activo: ${dto.hostname} (v${dto.version})")
                },
                onFailure = { err ->
                    repository.emitEvent("Fallo de verificación: ${err.message ?: "Inaccesible"}")
                }
            )
        }
    }

    // --- Trackpad & Keyboard ---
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

    fun sendMediaAction(action: String) {
        repository.sendMediaControl(action)
    }

    fun executePowerAction(action: String) {
        repository.sendPowerAction(action)
    }

    // --- Macros & Installed Windows Apps ---
    fun reloadMacros() {
        viewModelScope.launch {
            repository.refreshMacros(silent = false)
        }
    }

    fun triggerMacro(macroId: String) {
        repository.runMacro(macroId)
    }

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

    // --- Clipboard & Upload ---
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
