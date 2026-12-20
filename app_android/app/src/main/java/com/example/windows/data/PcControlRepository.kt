package com.example.windows.data

import android.content.ContentResolver
import android.content.ContentValues
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.os.Environment
import android.provider.MediaStore
import android.provider.OpenableColumns
import android.util.LruCache
import android.view.Surface
import android.webkit.MimeTypeMap
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.unit.IntSize
import com.example.windows.model.ActiveStreamMode
import com.example.windows.model.AppLaunchRequestDto
import com.example.windows.model.AppLaunchResponseDto
import com.example.windows.model.AudioStreamInitDto
import com.example.windows.model.BrowseRootItem
import com.example.windows.model.CameraInitPayload
import com.example.windows.model.ClipboardGetPayload
import com.example.windows.model.ClipboardSetPayload
import com.example.windows.model.ClipboardTextDto
import com.example.windows.model.ConnectionSettings
import com.example.windows.model.ConnectionStatus
import com.example.windows.model.DirectoryListingResponse
import com.example.windows.model.DownloadTaskState
import com.example.windows.model.FileUploadResponseDto
import com.example.windows.model.HealthResponseDto
import com.example.windows.model.InstalledAppItem
import com.example.windows.model.KeyComboPayload
import com.example.windows.model.KeyEventPayload
import com.example.windows.model.KeyTextPayload
import com.example.windows.model.MediaControlPayload
import com.example.windows.model.MicInitPayload
import com.example.windows.model.MonitorInfoItem
import com.example.windows.model.MouseClickPayload
import com.example.windows.model.MouseMovePayload
import com.example.windows.model.MouseScrollPayload
import com.example.windows.model.OpenUrlRequestDto
import com.example.windows.model.OpenUrlResponseDto
import com.example.windows.model.PairRequestDto
import com.example.windows.model.PairResponseDto
import com.example.windows.model.PowerActionPayload
import com.example.windows.model.QrPairingPayloadDto
import com.example.windows.model.QuickActionRequestDto
import com.example.windows.model.QuickActionResponseDto
import com.example.windows.model.RemoteFileEntry
import com.example.windows.model.ScreenStreamInitDto
import com.example.windows.model.StreamQualityPreset
import com.example.windows.model.TelemetryState
import com.example.windows.model.TouchDownPayload
import com.example.windows.model.TouchMovePayload
import com.example.windows.model.TouchScrollPayload
import com.example.windows.model.TouchTapPayload
import com.example.windows.model.TouchUpPayload
import com.example.windows.model.VolumeSetPayload
import com.example.windows.model.VolumeState
import com.example.windows.ui.audio.PcAudioPlayer
import com.example.windows.ui.video.H264SurfaceDecoder
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.Call
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import kotlin.math.min

class PcControlRepository(
    private val scope: CoroutineScope,
    private val onTrustOnFirstUseFingerprint: ((String) -> Unit)? = null
) {
    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
    }

    @Volatile
    private var currentPinnedFp: String = "__UNINITIALIZED__"

    @Volatile
    private var wsHttpClient: OkHttpClient = buildWsClient("")

    @Volatile
    private var restHttpClient: OkHttpClient = buildRestClient("")

    private val sessionCounter = AtomicInteger(0)
    private val screenSessionCounter = AtomicInteger(0)
    private val audioSessionCounter = AtomicInteger(0)
    private val cameraSessionCounter = AtomicInteger(0)
    private val micSessionCounter = AtomicInteger(0)

    @Volatile
    private var activeSettings: ConnectionSettings = ConnectionSettings()

    @Volatile
    private var webSocket: WebSocket? = null

    @Volatile
    private var manualStop: Boolean = false

    private var reconnectJob: Job? = null
    private var reconnectAttempt: Int = 0

    // --- Screen stream state ---
    @Volatile
    private var screenWebSocket: WebSocket? = null

    @Volatile
    private var screenDesiredActive: Boolean = false

    @Volatile
    private var currentStreamMonitor: Int = 0

    @Volatile
    private var currentStreamPreset: StreamQualityPreset = StreamQualityPreset.HIGH

    private var screenDecodeJob: Job? = null
    private var screenReconnectJob: Job? = null
    private var h264FpsWindowStartMs: Long = 0L
    private val h264FramesInSecond = AtomicInteger(0)

    val h264Decoder = H264SurfaceDecoder(
        onFrameRendered = {
            val count = h264FramesInSecond.incrementAndGet()
            val now = System.currentTimeMillis()
            val elapsed = now - h264FpsWindowStartMs
            if (elapsed >= 1000L) {
                _screenFps.value = count
                h264FramesInSecond.set(0)
                h264FpsWindowStartMs = now
            }
        },
        onRequestKeyframe = {
            requestScreenKeyframe()
        }
    )

    // --- Live PC Audio Stream (/ws/audio) ---
    @Volatile
    private var audioWebSocket: WebSocket? = null

    @Volatile
    private var audioDesiredActive: Boolean = false

    private val pcAudioPlayer = PcAudioPlayer(scope)

    // --- Phone Webcam & Mic Upload (/ws/camera, /ws/mic) ---
    @Volatile
    private var cameraWebSocket: WebSocket? = null

    @Volatile
    private var micWebSocket: WebSocket? = null

    // --- App icon cache ---
    private val appIconCache = LruCache<String, ImageBitmap>(220)
    private val missingAppIcons = ConcurrentHashMap.newKeySet<String>()

    // --- Active download cancellation ---
    @Volatile
    private var activeDownloadCall: Call? = null
    private var activeDownloadJob: Job? = null

    // --- Flows ---
    private val _connectionStatus = MutableStateFlow(ConnectionStatus.DISCONNECTED)
    val connectionStatus: StateFlow<ConnectionStatus> = _connectionStatus.asStateFlow()

    private val _statusDetail = MutableStateFlow("Escanea el código QR del PC en la pestaña Monitor")
    val statusDetail: StateFlow<String> = _statusDetail.asStateFlow()

    private val _connectedHostname = MutableStateFlow("")
    val connectedHostname: StateFlow<String> = _connectedHostname.asStateFlow()

    private val _isPairing = MutableStateFlow(false)
    val isPairing: StateFlow<Boolean> = _isPairing.asStateFlow()

    private val _telemetry = MutableStateFlow(TelemetryState())
    val telemetry: StateFlow<TelemetryState> = _telemetry.asStateFlow()

    private val _volumeState = MutableStateFlow(VolumeState())
    val volumeState: StateFlow<VolumeState> = _volumeState.asStateFlow()

    private val _remoteClipboard = MutableStateFlow("")
    val remoteClipboard: StateFlow<String> = _remoteClipboard.asStateFlow()

    private val _installedApps = MutableStateFlow<List<InstalledAppItem>>(emptyList())
    val installedApps: StateFlow<List<InstalledAppItem>> = _installedApps.asStateFlow()

    private val _isLoadingApps = MutableStateFlow(false)
    val isLoadingApps: StateFlow<Boolean> = _isLoadingApps.asStateFlow()

    private val _monitors = MutableStateFlow<List<MonitorInfoItem>>(emptyList())
    val monitors: StateFlow<List<MonitorInfoItem>> = _monitors.asStateFlow()

    private val _screenFrame = MutableStateFlow<ImageBitmap?>(null)
    val screenFrame: StateFlow<ImageBitmap?> = _screenFrame.asStateFlow()

    private val _streamMode = MutableStateFlow(ActiveStreamMode.NONE)
    val streamMode: StateFlow<ActiveStreamMode> = _streamMode.asStateFlow()

    private val _streamVideoSize = MutableStateFlow(IntSize(1920, 1080))
    val streamVideoSize: StateFlow<IntSize> = _streamVideoSize.asStateFlow()

    private val _streamEncoderLabel = MutableStateFlow("")
    val streamEncoderLabel: StateFlow<String> = _streamEncoderLabel.asStateFlow()

    private val _isScreenStreaming = MutableStateFlow(false)
    val isScreenStreaming: StateFlow<Boolean> = _isScreenStreaming.asStateFlow()

    private val _screenFps = MutableStateFlow(0)
    val screenFps: StateFlow<Int> = _screenFps.asStateFlow()

    private val _isPcAudioStreaming = MutableStateFlow(false)
    val isPcAudioStreaming: StateFlow<Boolean> = _isPcAudioStreaming.asStateFlow()

    private val _pcAudioStatus = MutableStateFlow("Desactivado")
    val pcAudioStatus: StateFlow<String> = _pcAudioStatus.asStateFlow()

    private val _isPhoneCameraStreaming = MutableStateFlow(false)
    val isPhoneCameraStreaming: StateFlow<Boolean> = _isPhoneCameraStreaming.asStateFlow()

    private val _isPhoneMicStreaming = MutableStateFlow(false)
    val isPhoneMicStreaming: StateFlow<Boolean> = _isPhoneMicStreaming.asStateFlow()

    private val _phoneCameraMjpegUrl = MutableStateFlow("")
    val phoneCameraMjpegUrl: StateFlow<String> = _phoneCameraMjpegUrl.asStateFlow()

    private val _uploadProgress = MutableStateFlow<Float?>(null)
    val uploadProgress: StateFlow<Float?> = _uploadProgress.asStateFlow()

    private val _uploadingFileName = MutableStateFlow("")
    val uploadingFileName: StateFlow<String> = _uploadingFileName.asStateFlow()

    private val _browseRoots = MutableStateFlow<List<BrowseRootItem>>(emptyList())
    val browseRoots: StateFlow<List<BrowseRootItem>> = _browseRoots.asStateFlow()

    private val _currentDirectory = MutableStateFlow<DirectoryListingResponse?>(null)
    val currentDirectory: StateFlow<DirectoryListingResponse?> = _currentDirectory.asStateFlow()

    private val _isLoadingDirectory = MutableStateFlow(false)
    val isLoadingDirectory: StateFlow<Boolean> = _isLoadingDirectory.asStateFlow()

    private val _downloadState = MutableStateFlow<DownloadTaskState?>(null)
    val downloadState: StateFlow<DownloadTaskState?> = _downloadState.asStateFlow()

    private val _events = MutableSharedFlow<String>(extraBufferCapacity = 24)
    val events: SharedFlow<String> = _events.asSharedFlow()

    private fun buildWsClient(pinnedFp: String): OkHttpClient =
        PinnedTlsClientFactory.createClient(
            expectedSha256Fingerprint = pinnedFp,
            connectTimeoutSeconds = 5L,
            readTimeoutMillis = 0L,
            pingIntervalSeconds = 20L,
            onTrustOnFirstUse = { actualFp ->
                if (activeSettings.certFingerprint.isBlank()) {
                    onTrustOnFirstUseFingerprint?.invoke(actualFp)
                }
            }
        )

    private fun buildRestClient(pinnedFp: String): OkHttpClient =
        PinnedTlsClientFactory.createClient(
            expectedSha256Fingerprint = pinnedFp,
            connectTimeoutSeconds = 6L,
            readTimeoutMillis = 300_000L,
            writeTimeoutSeconds = 300L,
            onTrustOnFirstUse = { actualFp ->
                if (activeSettings.certFingerprint.isBlank()) {
                    onTrustOnFirstUseFingerprint?.invoke(actualFp)
                }
            }
        )

    private fun ensureTlsClients(fingerprint: String) {
        val norm = PinnedTlsClientFactory.normalizeFingerprint(fingerprint)
        if (norm != currentPinnedFp) {
            currentPinnedFp = norm
            wsHttpClient = buildWsClient(norm)
            restHttpClient = buildRestClient(norm)
        }
    }

    private fun wsScheme(): String = if (activeSettings.useTls) "wss" else "ws"
    private fun httpScheme(): String = if (activeSettings.useTls) "https" else "http"

    fun connect(settings: ConnectionSettings, forceReconnect: Boolean = true) {
        val cleanIp = settings.serverIp.trim()
        val prev = activeSettings
        activeSettings = settings.copy(serverIp = cleanIp)
        ensureTlsClients(settings.certFingerprint)

        if (cleanIp.isEmpty()) {
            disconnect("Escanea el código QR del PC o introduce su IP en Monitor")
            return
        }

        if (settings.authToken.isBlank()) {
            disconnect("Equipo sin vincular: escanea el QR del PC o pulsa Solicitar Acceso")
            return
        }

        val endpointChanged = prev.serverIp != cleanIp ||
            prev.serverPort != settings.serverPort ||
            prev.authToken != settings.authToken ||
            prev.useTls != settings.useTls ||
            prev.certFingerprint != settings.certFingerprint

        if (endpointChanged) {
            appIconCache.evictAll()
            missingAppIcons.clear()
            _connectedHostname.value = ""
            _installedApps.value = emptyList()
            _monitors.value = emptyList()
            _browseRoots.value = emptyList()
            _currentDirectory.value = null
            _telemetry.value = TelemetryState()
        }

        if (!forceReconnect && !endpointChanged &&
            (_connectionStatus.value == ConnectionStatus.CONNECTED ||
                _connectionStatus.value == ConnectionStatus.CONNECTING)
        ) {
            return
        }

        manualStop = false
        reconnectJob?.cancel()
        reconnectAttempt = 0
        openSocketInternal(isRetry = false)
    }

    fun disconnect(reason: String = "Desconectado") {
        manualStop = true
        stopScreenStream()
        stopPcAudioStream()
        stopPhoneCameraUpload()
        stopPhoneMicUpload()
        reconnectJob?.cancel()
        sessionCounter.incrementAndGet()
        webSocket?.close(1000, "Client closed")
        webSocket = null
        _connectionStatus.value = ConnectionStatus.DISCONNECTED
        _statusDetail.value = reason
    }

    // --- QR Pairing & Device Approval ---
    suspend fun pairWithQrPayload(
        qrPayload: QrPairingPayloadDto,
        deviceId: String,
        deviceName: String
    ): Result<Pair<String, PairResponseDto>> = withContext(Dispatchers.IO) {
        val candidates = qrPayload.ips.map { it.trim() }.filter { it.isNotEmpty() }
        if (candidates.isEmpty()) {
            return@withContext Result.failure(IllegalArgumentException("El código QR no contiene una IP local válida."))
        }

        _isPairing.value = true
        _statusDetail.value = "Esperando confirmación en la pantalla del PC (${qrPayload.name})..."
        try {
            val pairClient = PinnedTlsClientFactory.createClient(
                expectedSha256Fingerprint = if (qrPayload.tls) qrPayload.fingerprint else "",
                connectTimeoutSeconds = 4L,
                readTimeoutMillis = 52_000L, // Allows up to 45s user approval dialog on PC
                writeTimeoutSeconds = 10L
            )

            val scheme = if (qrPayload.tls) "https" else "http"
            val reqBody = json.encodeToString(
                PairRequestDto(
                    deviceId = deviceId,
                    deviceName = deviceName,
                    pairCode = qrPayload.code
                )
            ).toRequestBody("application/json; charset=utf-8".toMediaType())

            var lastError: Throwable? = null
            for (ip in candidates) {
                try {
                    val req = Request.Builder()
                        .url("$scheme://$ip:${qrPayload.port}/api/pair/request")
                        .post(reqBody)
                        .build()

                    pairClient.newCall(req).execute().use { resp ->
                        val raw = resp.body?.string().orEmpty()
                        val dto = runCatching { json.decodeFromString<PairResponseDto>(raw) }.getOrNull()
                        if (resp.isSuccessful && dto != null && dto.approved && dto.authToken.isNotBlank()) {
                            return@withContext Result.success(ip to dto)
                        }
                        val msg = dto?.message?.takeIf { it.isNotBlank() }
                            ?: "Vinculación rechazada por el PC (HTTP ${resp.code})"
                        return@withContext Result.failure(SecurityException(msg))
                    }
                } catch (e: Exception) {
                    lastError = e
                }
            }

            Result.failure(lastError ?: IllegalStateException("No se pudo conectar a las IPs del código QR"))
        } finally {
            _isPairing.value = false
        }
    }

    suspend fun requestManualDeviceApproval(
        ip: String,
        port: Int,
        useTls: Boolean,
        deviceId: String,
        deviceName: String
    ): Result<PairResponseDto> = withContext(Dispatchers.IO) {
        val cleanIp = ip.trim()
        if (cleanIp.isEmpty()) {
            return@withContext Result.failure(IllegalArgumentException("Introduce la IP local del PC primero"))
        }

        _isPairing.value = true
        _statusDetail.value = "Pulsa 'Permitir Acceso' en la ventana que apareció en tu PC..."
        try {
            var tofuFp = ""
            val pairClient = PinnedTlsClientFactory.createClient(
                expectedSha256Fingerprint = "",
                connectTimeoutSeconds = 5L,
                readTimeoutMillis = 52_000L,
                writeTimeoutSeconds = 10L,
                onTrustOnFirstUse = { fp -> tofuFp = fp }
            )

            val scheme = if (useTls) "https" else "http"
            val reqBody = json.encodeToString(
                PairRequestDto(
                    deviceId = deviceId,
                    deviceName = deviceName,
                    pairCode = ""
                )
            ).toRequestBody("application/json; charset=utf-8".toMediaType())

            val req = Request.Builder()
                .url("$scheme://$cleanIp:$port/api/pair/request")
                .post(reqBody)
                .build()

            pairClient.newCall(req).execute().use { resp ->
                val raw = resp.body?.string().orEmpty()
                val dto = runCatching { json.decodeFromString<PairResponseDto>(raw) }.getOrNull()
                if (resp.isSuccessful && dto != null && dto.approved && dto.authToken.isNotBlank()) {
                    val resolvedFp = dto.certFingerprint.ifBlank { tofuFp }
                    return@withContext Result.success(dto.copy(certFingerprint = resolvedFp))
                }
                val msg = dto?.message?.takeIf { it.isNotBlank() }
                    ?: "Solicitud rechazada en el PC (HTTP ${resp.code})"
                Result.failure(SecurityException(msg))
            }
        } catch (e: Exception) {
            Result.failure(e)
        } finally {
            _isPairing.value = false
        }
    }

    private fun openSocketInternal(isRetry: Boolean) {
        val cfg = activeSettings
        if (cfg.serverIp.isBlank() || cfg.authToken.isBlank()) return

        val sessionId = sessionCounter.incrementAndGet()
        webSocket?.cancel()
        webSocket = null

        _connectionStatus.value = if (isRetry) {
            ConnectionStatus.RECONNECTING
        } else {
            ConnectionStatus.CONNECTING
        }
        val modeTag = if (cfg.useTls) "WSS TLS" else "WS"
        _statusDetail.value = if (isRetry) {
            "Reconectando ($modeTag) a ${cfg.serverIp}:${cfg.serverPort} (intento ${reconnectAttempt + 1})..."
        } else {
            "Conectando ($modeTag) a ${cfg.serverIp}:${cfg.serverPort}..."
        }

        val wsUrl = "${wsScheme()}://${cfg.serverIp}:${cfg.serverPort}/ws"
        val request = try {
            Request.Builder()
                .url(wsUrl)
                .header("Authorization", "Bearer ${cfg.authToken}")
                .build()
        } catch (_: IllegalArgumentException) {
            _connectionStatus.value = ConnectionStatus.DISCONNECTED
            _statusDetail.value = "Dirección IP o puerto inválido"
            emitEvent("Dirección inválida: $wsUrl")
            return
        }

        webSocket = wsHttpClient.newWebSocket(request, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                if (sessionId != sessionCounter.get()) return
                reconnectAttempt = 0
                _connectionStatus.value = ConnectionStatus.CONNECTED
                val secLabel = if (cfg.useTls) "Cifrado TLS" else "LAN"
                _statusDetail.value = "Conectado ($secLabel) a ${cfg.serverIp}:${cfg.serverPort}"

                scope.launch {
                    fetchHealthQuietly()
                    fetchMonitors(silent = true)
                    if (_installedApps.value.isEmpty()) {
                        refreshInstalledApps(forceRefresh = false, silent = true)
                    }
                    if (_browseRoots.value.isEmpty()) {
                        fetchBrowseRoots(autoOpenFirst = true, silent = true)
                    }
                }
            }

            override fun onMessage(webSocket: WebSocket, text: String) {
                if (sessionId != sessionCounter.get()) return
                handleIncomingJson(text)
            }

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                webSocket.close(code, reason)
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                if (sessionId != sessionCounter.get()) return
                if (!manualStop) {
                    scheduleReconnect("Conexión cerrada por el servidor")
                }
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                if (sessionId != sessionCounter.get()) return
                if (response?.code == 401) {
                    _connectionStatus.value = ConnectionStatus.AUTH_ERROR
                    _statusDetail.value = "Error 401: Dispositivo no autorizado. Escanea el código QR del PC."
                    emitEvent("Acceso no autorizado (401). Vincula con el código QR.")
                    return
                }

                if (!manualStop) {
                    scheduleReconnect(t.localizedMessage ?: "Sin respuesta del servidor")
                }
            }
        })
    }

    private fun scheduleReconnect(errorSummary: String) {
        reconnectJob?.cancel()
        val delayMs = min(15_000L, 1_000L * (1L shl min(reconnectAttempt, 4)))
        reconnectAttempt++

        _connectionStatus.value = ConnectionStatus.RECONNECTING
        _statusDetail.value = "Reconectando en ${delayMs / 1000}s ($errorSummary)"

        reconnectJob = scope.launch {
            delay(delayMs)
            if (isActive && !manualStop) {
                openSocketInternal(isRetry = true)
            }
        }
    }

    private fun handleIncomingJson(rawJson: String) {
        try {
            val root = json.parseToJsonElement(rawJson).jsonObject
            val type = root["type"]?.jsonPrimitive?.contentOrNull ?: return

            when (type) {
                "telemetry" -> {
                    _telemetry.value = json.decodeFromString<TelemetryState>(rawJson)
                }

                "volume_state" -> {
                    _volumeState.value = json.decodeFromString<VolumeState>(rawJson)
                }

                "clipboard_update" -> {
                    val clip = json.decodeFromString<ClipboardTextDto>(rawJson)
                    _remoteClipboard.value = clip.text
                }

                "error" -> {
                    val msg = root["message"]?.jsonPrimitive?.contentOrNull ?: "Error en servidor"
                    emitEvent(msg)
                }
            }
        } catch (_: Exception) {
            // Ignore malformed frame
        }
    }

    private fun sendJsonFrame(encodedJson: String): Boolean {
        val ws = webSocket
        if (ws == null || _connectionStatus.value != ConnectionStatus.CONNECTED) {
            return false
        }
        return ws.send(encodedJson)
    }

    // --- Relative Trackpad, Full Keyboard & Virtual Gamepad WS ---
    fun sendMouseMove(dx: Double, dy: Double) {
        if (dx == 0.0 && dy == 0.0) return
        sendJsonFrame(json.encodeToString(MouseMovePayload(dx = dx, dy = dy)))
    }

    fun sendMouseClick(button: String, action: String = "click") {
        sendJsonFrame(json.encodeToString(MouseClickPayload(button = button, action = action)))
    }

    fun sendMouseScroll(dx: Double, dy: Double) {
        if (dx == 0.0 && dy == 0.0) return
        sendJsonFrame(json.encodeToString(MouseScrollPayload(dx = dx, dy = dy)))
    }

    fun sendKeyText(text: String) {
        if (text.isEmpty()) return
        if (!sendJsonFrame(json.encodeToString(KeyTextPayload(text = text)))) {
            emitEvent("No hay conexión activa con el PC")
        }
    }

    fun sendKeyCombo(keys: List<String>) {
        if (keys.isEmpty()) return
        if (!sendJsonFrame(json.encodeToString(KeyComboPayload(keys = keys)))) {
            emitEvent("No hay conexión activa con el PC")
        }
    }

    fun sendKeyEvent(key: String, action: String = "press") {
        if (key.isBlank()) return
        sendJsonFrame(json.encodeToString(KeyEventPayload(key = key, action = action)))
    }

    // --- Phone Webcam & Mic Upload (/ws/camera & /ws/mic) ---
    fun startPhoneCameraUpload(width: Int, height: Int, fps: Int, facing: String, rotation: Int = 0) {
        val cfg = activeSettings
        if (cfg.serverIp.isBlank() || cfg.authToken.isBlank()) {
            emitEvent("Vincula tu PC antes de iniciar la Webcam")
            return
        }

        val sessionId = cameraSessionCounter.incrementAndGet()
        cameraWebSocket?.close(1000, "Restarting camera")
        cameraWebSocket = null

        val url = "${wsScheme()}://${cfg.serverIp}:${cfg.serverPort}/ws/camera"
        val req = try {
            Request.Builder()
                .url(url)
                .header("Authorization", "Bearer ${cfg.authToken}")
                .build()
        } catch (_: Exception) {
            return
        }

        cameraWebSocket = wsHttpClient.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                if (sessionId != cameraSessionCounter.get()) return
                _isPhoneCameraStreaming.value = true
                webSocket.send(
                    json.encodeToString(
                        CameraInitPayload(
                            width = width,
                            height = height,
                            fps = fps,
                            facing = facing,
                            rotation = rotation
                        )
                    )
                )
            }

            override fun onMessage(webSocket: WebSocket, text: String) {
                if (sessionId != cameraSessionCounter.get()) return
                try {
                    val obj = json.parseToJsonElement(text).jsonObject
                    val mjpeg = obj["mjpegUrl"]?.jsonPrimitive?.contentOrNull
                    if (!mjpeg.isNullOrBlank()) {
                        _phoneCameraMjpegUrl.value = mjpeg
                    }
                } catch (_: Exception) {
                    // Ignore
                }
            }

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                webSocket.close(code, reason)
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                if (sessionId != cameraSessionCounter.get()) return
                _isPhoneCameraStreaming.value = false
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                if (sessionId != cameraSessionCounter.get()) return
                _isPhoneCameraStreaming.value = false
                emitEvent("Webcam desconectada: ${t.localizedMessage ?: "error de red"}")
            }
        })
    }

    fun updatePhoneCameraMetadata(width: Int, height: Int, facing: String, rotation: Int) {
        val ws = cameraWebSocket ?: return
        if (!_isPhoneCameraStreaming.value) return
        ws.send(
            json.encodeToString(
                CameraInitPayload(
                    width = width,
                    height = height,
                    fps = 30,
                    facing = facing,
                    rotation = rotation
                )
            )
        )
    }

    fun sendPhoneCameraFrame(jpegBytes: ByteArray) {
        val ws = cameraWebSocket ?: return
        if (!_isPhoneCameraStreaming.value) return
        // Tight 160 KB queue cap (~1-2 frames max) guarantees ultra-low latency with zero backlog
        if (ws.queueSize() > 160_000L) return
        ws.send(ByteString.of(*jpegBytes))
    }

    fun stopPhoneCameraUpload() {
        cameraSessionCounter.incrementAndGet()
        cameraWebSocket?.close(1000, "Camera stopped")
        cameraWebSocket = null
        _isPhoneCameraStreaming.value = false
        _phoneCameraMjpegUrl.value = ""
    }

    fun startPhoneMicUpload(sampleRate: Int = 48000, channels: Int = 1) {
        val cfg = activeSettings
        if (cfg.serverIp.isBlank() || cfg.authToken.isBlank()) return

        val sessionId = micSessionCounter.incrementAndGet()
        micWebSocket?.close(1000, "Restarting mic")
        micWebSocket = null

        val url = "${wsScheme()}://${cfg.serverIp}:${cfg.serverPort}/ws/mic"
        val req = try {
            Request.Builder()
                .url(url)
                .header("Authorization", "Bearer ${cfg.authToken}")
                .build()
        } catch (_: Exception) {
            return
        }

        micWebSocket = wsHttpClient.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                if (sessionId != micSessionCounter.get()) return
                _isPhoneMicStreaming.value = true
                webSocket.send(
                    json.encodeToString(
                        MicInitPayload(
                            sampleRate = sampleRate,
                            channels = channels
                        )
                    )
                )
            }

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                webSocket.close(code, reason)
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                if (sessionId != micSessionCounter.get()) return
                _isPhoneMicStreaming.value = false
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                if (sessionId != micSessionCounter.get()) return
                _isPhoneMicStreaming.value = false
            }
        })
    }

    fun sendPhoneMicChunk(pcmBytes: ByteArray) {
        val ws = micWebSocket ?: return
        if (!_isPhoneMicStreaming.value) return
        if (ws.queueSize() > 64_000L) return
        ws.send(ByteString.of(*pcmBytes))
    }

    fun stopPhoneMicUpload() {
        micSessionCounter.incrementAndGet()
        micWebSocket?.close(1000, "Mic stopped")
        micWebSocket = null
        _isPhoneMicStreaming.value = false
    }

    fun sendMediaControl(action: String) {
        if (!sendJsonFrame(json.encodeToString(MediaControlPayload(action = action)))) {
            emitEvent("No hay conexión activa con el PC")
        }
    }

    fun sendVolumeSet(level: Int) {
        val clamped = level.coerceIn(0, 100)
        _volumeState.value = _volumeState.value.copy(
            level = clamped,
            isMuted = if (clamped > 0) false else _volumeState.value.isMuted
        )
        sendJsonFrame(json.encodeToString(VolumeSetPayload(level = clamped)))
    }

    fun adjustVolumeByDelta(delta: Int) {
        val next = (_volumeState.value.level + delta).coerceIn(0, 100)
        sendVolumeSet(next)
    }

    fun sendPowerAction(action: String) {
        if (sendJsonFrame(json.encodeToString(PowerActionPayload(action = action)))) {
            emitEvent("Comando '$action' enviado al PC")
        } else {
            emitEvent("No hay conexión activa con el PC")
        }
    }

    fun requestClipboardViaWs() {
        sendJsonFrame(json.encodeToString(ClipboardGetPayload()))
    }

    fun pushClipboardViaWs(text: String) {
        sendJsonFrame(json.encodeToString(ClipboardSetPayload(text = text)))
    }

    // --- Absolute Touch WS (Fullscreen Mirror Mode) ---
    fun sendTouchTap(
        x: Double,
        y: Double,
        monitorIndex: Int,
        button: String = "left",
        doubleTap: Boolean = false
    ) {
        sendJsonFrame(
            json.encodeToString(
                TouchTapPayload(
                    x = x.coerceIn(0.0, 1.0),
                    y = y.coerceIn(0.0, 1.0),
                    monitorIndex = monitorIndex,
                    button = button,
                    doubleTap = doubleTap
                )
            )
        )
    }

    fun sendTouchDown(x: Double, y: Double, monitorIndex: Int, button: String = "left") {
        sendJsonFrame(
            json.encodeToString(
                TouchDownPayload(
                    x = x.coerceIn(0.0, 1.0),
                    y = y.coerceIn(0.0, 1.0),
                    monitorIndex = monitorIndex,
                    button = button
                )
            )
        )
    }

    fun sendTouchMove(x: Double, y: Double, monitorIndex: Int, button: String = "left") {
        sendJsonFrame(
            json.encodeToString(
                TouchMovePayload(
                    x = x.coerceIn(0.0, 1.0),
                    y = y.coerceIn(0.0, 1.0),
                    monitorIndex = monitorIndex,
                    button = button
                )
            )
        )
    }

    fun sendTouchUp(x: Double, y: Double, monitorIndex: Int, button: String = "left") {
        sendJsonFrame(
            json.encodeToString(
                TouchUpPayload(
                    x = x.coerceIn(0.0, 1.0),
                    y = y.coerceIn(0.0, 1.0),
                    monitorIndex = monitorIndex,
                    button = button
                )
            )
        )
    }

    fun sendTouchScroll(x: Double, y: Double, monitorIndex: Int, dx: Double, dy: Double) {
        if (dx == 0.0 && dy == 0.0) return
        sendJsonFrame(
            json.encodeToString(
                TouchScrollPayload(
                    x = x.coerceIn(0.0, 1.0),
                    y = y.coerceIn(0.0, 1.0),
                    monitorIndex = monitorIndex,
                    dx = dx,
                    dy = dy
                )
            )
        )
    }

    // --- Live PC Audio Stream (/ws/audio) ---
    fun togglePcAudioStream() {
        if (_isPcAudioStreaming.value || audioDesiredActive) {
            stopPcAudioStream()
        } else {
            startPcAudioStream()
        }
    }

    fun startPcAudioStream() {
        val cfg = activeSettings
        if (cfg.serverIp.isBlank() || cfg.authToken.isBlank()) {
            emitEvent("Conéctate primero al PC para escuchar su audio")
            return
        }

        audioDesiredActive = true
        val streamId = audioSessionCounter.incrementAndGet()
        audioWebSocket?.close(1000, "Restarting audio")
        audioWebSocket = null

        _pcAudioStatus.value = "Conectando audio..."
        val url = "${wsScheme()}://${cfg.serverIp}:${cfg.serverPort}/ws/audio"
        val req = try {
            Request.Builder()
                .url(url)
                .header("Authorization", "Bearer ${cfg.authToken}")
                .build()
        } catch (_: Exception) {
            audioDesiredActive = false
            _pcAudioStatus.value = "URL inválida"
            return
        }

        audioWebSocket = wsHttpClient.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                if (streamId != audioSessionCounter.get()) return
                _isPcAudioStreaming.value = true
                _pcAudioStatus.value = "Recibiendo audio del PC en vivo"
            }

            override fun onMessage(webSocket: WebSocket, text: String) {
                if (streamId != audioSessionCounter.get()) return
                try {
                    if (text.contains("audio_init")) {
                        val init = json.decodeFromString<AudioStreamInitDto>(text)
                        if (!init.supported) {
                            emitEvent(init.message.ifBlank { "Audio loopback no soportado en este servidor" })
                            stopPcAudioStream()
                            return
                        }
                        pcAudioPlayer.configureAndStart(init.sampleRate, init.channels)
                        _pcAudioStatus.value = "${init.sampleRate / 1000} kHz Estéreo Baja Latencia"
                    }
                } catch (_: Exception) {
                    // Ignore
                }
            }

            override fun onMessage(webSocket: WebSocket, bytes: ByteString) {
                if (streamId != audioSessionCounter.get()) return
                pcAudioPlayer.submitPcmChunk(bytes.toByteArray())
            }

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                webSocket.close(code, reason)
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                if (streamId != audioSessionCounter.get()) return
                pcAudioPlayer.stop()
                _isPcAudioStreaming.value = false
                _pcAudioStatus.value = "Desactivado"
                audioDesiredActive = false
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                if (streamId != audioSessionCounter.get()) return
                pcAudioPlayer.stop()
                _isPcAudioStreaming.value = false
                audioDesiredActive = false
                _pcAudioStatus.value = "Desconectado"
                emitEvent("Audio del PC desconectado: ${t.localizedMessage ?: "error de red"}")
            }
        })
    }

    fun stopPcAudioStream() {
        audioDesiredActive = false
        audioSessionCounter.incrementAndGet()
        audioWebSocket?.close(1000, "Audio stopped")
        audioWebSocket = null
        pcAudioPlayer.stop()
        _isPcAudioStreaming.value = false
        _pcAudioStatus.value = "Desactivado"
    }

    // --- Live Binary Screen Stream (/ws/screen: Hardware H.264 + JPEG fallback) ---
    fun startScreenStream(monitorIndex: Int, preset: StreamQualityPreset) {
        val cfg = activeSettings
        if (cfg.serverIp.isBlank() || cfg.authToken.isBlank()) {
            emitEvent("Vincula tu PC antes de abrir Pantalla Completa")
            return
        }

        screenDesiredActive = true
        currentStreamMonitor = monitorIndex
        currentStreamPreset = preset
        openScreenStreamInternal()
    }

    fun attachScreenDecodeSurface(surface: Surface) {
        h264Decoder.attachSurface(surface)
    }

    fun detachScreenDecodeSurface() {
        h264Decoder.detachSurface()
    }

    fun requestScreenKeyframe() {
        screenWebSocket?.send("{\"type\":\"request_idr\"}")
    }

    fun stopScreenStream() {
        screenDesiredActive = false
        screenReconnectJob?.cancel()
        screenReconnectJob = null
        screenSessionCounter.incrementAndGet()

        screenWebSocket?.close(1000, "Mirror closed")
        screenWebSocket = null

        screenDecodeJob?.cancel()
        screenDecodeJob = null
        h264Decoder.stopAndRelease()

        _isScreenStreaming.value = false
        _streamMode.value = ActiveStreamMode.NONE
        _streamEncoderLabel.value = ""
        _screenFps.value = 0
        _screenFrame.value = null
    }

    private fun openScreenStreamInternal() {
        val cfg = activeSettings
        if (!screenDesiredActive || cfg.serverIp.isBlank()) return

        screenReconnectJob?.cancel()
        val streamId = screenSessionCounter.incrementAndGet()

        screenWebSocket?.close(1000, "Reconfiguring stream")
        screenWebSocket = null
        screenDecodeJob?.cancel()

        _streamMode.value = ActiveStreamMode.NONE
        h264FpsWindowStartMs = System.currentTimeMillis()
        h264FramesInSecond.set(0)

        val jpegFrameChannel = Channel<ByteArray>(Channel.CONFLATED)

        screenDecodeJob = scope.launch(Dispatchers.Default) {
            val decodeOptions = BitmapFactory.Options().apply {
                inPreferredConfig = Bitmap.Config.RGB_565
            }
            var framesThisSecond = 0
            var windowStartMs = System.currentTimeMillis()

            for (jpegBytes in jpegFrameChannel) {
                if (!isActive || streamId != screenSessionCounter.get()) break
                try {
                    val bmp = BitmapFactory.decodeByteArray(jpegBytes, 0, jpegBytes.size, decodeOptions)
                    if (bmp != null) {
                        _streamVideoSize.value = IntSize(bmp.width, bmp.height)
                        _screenFrame.value = bmp.asImageBitmap()
                        framesThisSecond++
                        val now = System.currentTimeMillis()
                        if (now - windowStartMs >= 1000L) {
                            _screenFps.value = framesThisSecond
                            framesThisSecond = 0
                            windowStartMs = now
                        }
                    }
                } catch (_: Exception) {
                    // Skip corrupted partial JPEG frame
                }
            }
        }

        val preset = currentStreamPreset
        val mon = currentStreamMonitor
        val url = "${wsScheme()}://${cfg.serverIp}:${cfg.serverPort}/ws/screen" +
            "?codec=h264&monitor=$mon&fps=${preset.fps}&bitrateKbps=${preset.bitrateKbps}" +
            "&quality=${preset.quality}&maxWidth=${preset.maxWidth}"

        val request = try {
            Request.Builder()
                .url(url)
                .header("Authorization", "Bearer ${cfg.authToken}")
                .build()
        } catch (_: Exception) {
            return
        }

        screenWebSocket = wsHttpClient.newWebSocket(request, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                if (streamId != screenSessionCounter.get()) return
                _isScreenStreaming.value = true
            }

            override fun onMessage(webSocket: WebSocket, text: String) {
                if (streamId != screenSessionCounter.get()) return
                try {
                    if (text.contains("stream_init")) {
                        val initDto = json.decodeFromString<ScreenStreamInitDto>(text)
                        if (initDto.width > 0 && initDto.height > 0) {
                            _streamVideoSize.value = IntSize(initDto.width, initDto.height)
                        }
                        _streamEncoderLabel.value = initDto.encoder
                        if (initDto.codec.equals("h264", ignoreCase = true)) {
                            _streamMode.value = ActiveStreamMode.H264
                            h264Decoder.configureStreamDimensions(initDto.width, initDto.height)
                        } else {
                            _streamMode.value = ActiveStreamMode.JPEG
                        }
                    }
                } catch (_: Exception) {
                    // Ignore unknown control frame
                }
            }

            override fun onMessage(webSocket: WebSocket, bytes: ByteString) {
                if (streamId != screenSessionCounter.get()) return
                val payload = bytes.toByteArray()
                if (payload.size < 4) return

                val isJpegFrame = _streamMode.value == ActiveStreamMode.JPEG ||
                    (_streamMode.value == ActiveStreamMode.NONE &&
                        payload[0] == 0xFF.toByte() &&
                        payload[1] == 0xD8.toByte())

                if (isJpegFrame) {
                    if (_streamMode.value != ActiveStreamMode.JPEG) {
                        _streamMode.value = ActiveStreamMode.JPEG
                        _streamEncoderLabel.value = "JPEG"
                    }
                    jpegFrameChannel.trySend(payload)
                } else {
                    if (_streamMode.value != ActiveStreamMode.H264) {
                        _streamMode.value = ActiveStreamMode.H264
                        if (_streamEncoderLabel.value.isBlank()) {
                            _streamEncoderLabel.value = "H.264"
                        }
                    }
                    h264Decoder.submitPacket(payload)
                }
            }

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                webSocket.close(code, reason)
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                if (streamId != screenSessionCounter.get()) return
                jpegFrameChannel.close()
                _isScreenStreaming.value = false
                _screenFps.value = 0
                if (screenDesiredActive) {
                    scheduleScreenReconnect()
                }
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                if (streamId != screenSessionCounter.get()) return
                jpegFrameChannel.close()
                _isScreenStreaming.value = false
                _screenFps.value = 0
                if (response?.code == 401) {
                    emitEvent("Stream rechazado (401 Token inválido)")
                    return
                }
                if (screenDesiredActive) {
                    scheduleScreenReconnect()
                }
            }
        })
    }

    private fun scheduleScreenReconnect() {
        screenReconnectJob?.cancel()
        screenReconnectJob = scope.launch {
            delay(1200L)
            if (isActive && screenDesiredActive) {
                openScreenStreamInternal()
            }
        }
    }

    // --- REST Helpers ---
    private fun baseApiUrl(): String? {
        val cfg = activeSettings
        if (cfg.serverIp.isBlank()) return null
        return "${httpScheme()}://${cfg.serverIp}:${cfg.serverPort}/api"
    }

    private fun Request.Builder.withBearerAuth(): Request.Builder =
        header("Authorization", "Bearer ${activeSettings.authToken}")

    private suspend fun fetchHealthQuietly() = withContext(Dispatchers.IO) {
        val base = baseApiUrl() ?: return@withContext
        try {
            val req = Request.Builder()
                .url("$base/health")
                .withBearerAuth()
                .get()
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                if (resp.isSuccessful) {
                    val body = resp.body?.string().orEmpty()
                    val dto = json.decodeFromString<HealthResponseDto>(body)
                    if (dto.hostname.isNotBlank()) {
                        _connectedHostname.value = dto.hostname
                    }
                }
            }
        } catch (_: Exception) {
            // Optional metadata check
        }
    }

    suspend fun checkHealthExplicit(): Result<HealthResponseDto> = withContext(Dispatchers.IO) {
        val base = baseApiUrl()
            ?: return@withContext Result.failure(IllegalStateException("Vincula primero tu PC con el código QR"))

        try {
            val req = Request.Builder()
                .url("$base/health")
                .withBearerAuth()
                .get()
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                if (resp.code == 401) {
                    return@withContext Result.failure(SecurityException("401 Unauthorized: Token inválido"))
                }
                if (!resp.isSuccessful) {
                    return@withContext Result.failure(IllegalStateException("Error HTTP ${resp.code}"))
                }
                val dto = json.decodeFromString<HealthResponseDto>(resp.body?.string().orEmpty())
                _connectedHostname.value = dto.hostname
                Result.success(dto)
            }
        } catch (e: Exception) {
            Result.failure(e)
        }
    }

    suspend fun openUrlOnPc(url: String): Result<OpenUrlResponseDto> = withContext(Dispatchers.IO) {
        val base = baseApiUrl()
            ?: return@withContext Result.failure(IllegalStateException("Vincula primero tu PC"))

        try {
            val bodyJson = json.encodeToString(OpenUrlRequestDto(url = url.trim()))
            val req = Request.Builder()
                .url("$base/open-url")
                .withBearerAuth()
                .post(bodyJson.toRequestBody("application/json; charset=utf-8".toMediaType()))
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                val raw = resp.body?.string().orEmpty()
                val dto = runCatching { json.decodeFromString<OpenUrlResponseDto>(raw) }.getOrNull()
                if (resp.isSuccessful && dto != null && dto.success) {
                    Result.success(dto)
                } else {
                    Result.failure(IllegalStateException(dto?.message ?: "Error HTTP ${resp.code}"))
                }
            }
        } catch (e: Exception) {
            Result.failure(e)
        }
    }

    suspend fun fetchMonitors(silent: Boolean = true) = withContext(Dispatchers.IO) {
        val base = baseApiUrl() ?: return@withContext
        try {
            val req = Request.Builder()
                .url("$base/monitors")
                .withBearerAuth()
                .get()
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                if (resp.isSuccessful) {
                    val list = json.decodeFromString<List<MonitorInfoItem>>(resp.body?.string().orEmpty())
                    _monitors.value = list
                } else if (!silent) {
                    emitEvent("Error HTTP ${resp.code} al consultar monitores")
                }
            }
        } catch (e: Exception) {
            if (!silent) emitEvent("Error al consultar monitores: ${e.localizedMessage}")
        }
    }

    // --- Installed PC/Mac Apps ---
    suspend fun refreshInstalledApps(forceRefresh: Boolean = false, silent: Boolean = false) =
        withContext(Dispatchers.IO) {
            val base = baseApiUrl()
            if (base == null) {
                if (!silent) emitEvent("Vincula tu PC en la pestaña Monitor")
                return@withContext
            }

            if (forceRefresh) {
                appIconCache.evictAll()
                missingAppIcons.clear()
            }

            _isLoadingApps.value = true
            try {
                val req = Request.Builder()
                    .url("$base/apps?refresh=$forceRefresh")
                    .withBearerAuth()
                    .get()
                    .build()

                restHttpClient.newCall(req).execute().use { resp ->
                    when {
                        resp.code == 401 -> {
                            if (!silent) emitEvent("Token inválido al cargar aplicaciones (401)")
                        }
                        resp.isSuccessful -> {
                            val list = json.decodeFromString<List<InstalledAppItem>>(resp.body?.string().orEmpty())
                            _installedApps.value = list
                            if (!silent) emitEvent("${list.size} aplicaciones detectadas")
                        }
                        else -> {
                            if (!silent) emitEvent("Error HTTP ${resp.code} al obtener aplicaciones")
                        }
                    }
                }
            } catch (e: Exception) {
                if (!silent) emitEvent("No se pudieron cargar las apps: ${e.localizedMessage ?: "error de red"}")
            } finally {
                _isLoadingApps.value = false
            }
        }

    fun getCachedAppIcon(appId: String): ImageBitmap? = appIconCache.get(appId)

    suspend fun loadAppIcon(appId: String): ImageBitmap? = withContext(Dispatchers.IO) {
        appIconCache.get(appId)?.let { return@withContext it }
        if (missingAppIcons.contains(appId)) return@withContext null

        val base = baseApiUrl() ?: return@withContext null
        try {
            val req = Request.Builder()
                .url("$base/apps/$appId/icon")
                .withBearerAuth()
                .get()
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                if (resp.code == 404) {
                    missingAppIcons.add(appId)
                    return@withContext null
                }
                if (!resp.isSuccessful) {
                    return@withContext null
                }
                val bytes = resp.body?.bytes() ?: return@withContext null
                if (bytes.isEmpty()) {
                    missingAppIcons.add(appId)
                    return@withContext null
                }
                val bmp = BitmapFactory.decodeByteArray(bytes, 0, bytes.size) ?: return@withContext null
                val imageBmp = bmp.asImageBitmap()
                appIconCache.put(appId, imageBmp)
                imageBmp
            }
        } catch (_: Exception) {
            null
        }
    }

    suspend fun launchInstalledApp(appId: String) = withContext(Dispatchers.IO) {
        val base = baseApiUrl()
        if (base == null) {
            emitEvent("Vincula tu PC primero")
            return@withContext
        }

        try {
            val bodyJson = json.encodeToString(AppLaunchRequestDto(appId = appId))
            val req = Request.Builder()
                .url("$base/apps/launch")
                .withBearerAuth()
                .post(bodyJson.toRequestBody("application/json; charset=utf-8".toMediaType()))
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                val raw = resp.body?.string().orEmpty()
                if (raw.isNotBlank()) {
                    val dto = runCatching { json.decodeFromString<AppLaunchResponseDto>(raw) }.getOrNull()
                    if (dto != null) {
                        emitEvent(dto.message.ifBlank {
                            if (dto.success) "Aplicación iniciada" else "No se pudo iniciar la aplicación"
                        })
                        return@withContext
                    }
                }
                if (resp.isSuccessful) {
                    emitEvent("Aplicación iniciada en el PC")
                } else {
                    emitEvent("Error HTTP ${resp.code} al abrir aplicación")
                }
            }
        } catch (e: Exception) {
            emitEvent("Error al abrir aplicación: ${e.localizedMessage ?: "fallo de red"}")
        }
    }

    // --- Clipboard & Upload ---
    suspend fun fetchClipboardFromPc(): Result<String> = withContext(Dispatchers.IO) {
        val base = baseApiUrl()
            ?: return@withContext Result.failure(IllegalStateException("Vincula primero tu PC"))

        try {
            val req = Request.Builder()
                .url("$base/clipboard")
                .withBearerAuth()
                .get()
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) {
                    return@withContext Result.failure(IllegalStateException("HTTP ${resp.code}"))
                }
                val dto = json.decodeFromString<ClipboardTextDto>(resp.body?.string().orEmpty())
                _remoteClipboard.value = dto.text
                Result.success(dto.text)
            }
        } catch (e: Exception) {
            Result.failure(e)
        }
    }

    suspend fun sendClipboardToPc(text: String): Result<Unit> = withContext(Dispatchers.IO) {
        val base = baseApiUrl()
            ?: return@withContext Result.failure(IllegalStateException("Vincula primero tu PC"))

        try {
            val payload = json.encodeToString(ClipboardTextDto(text = text))
            val req = Request.Builder()
                .url("$base/clipboard")
                .withBearerAuth()
                .post(payload.toRequestBody("application/json; charset=utf-8".toMediaType()))
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) {
                    return@withContext Result.failure(IllegalStateException("HTTP ${resp.code}"))
                }
                _remoteClipboard.value = text
                Result.success(Unit)
            }
        } catch (e: Exception) {
            Result.failure(e)
        }
    }

    suspend fun uploadFileToPc(
        contentResolver: ContentResolver,
        uri: Uri
    ): Result<FileUploadResponseDto> = withContext(Dispatchers.IO) {
        val base = baseApiUrl()
            ?: return@withContext Result.failure(IllegalStateException("Vincula primero tu PC"))

        val (displayName, fileSize) = resolveFileMetadata(contentResolver, uri)
        val mimeType = contentResolver.getType(uri) ?: "application/octet-stream"

        _uploadingFileName.value = displayName
        _uploadProgress.value = 0f

        try {
            val progressBody = ProgressRequestBody(
                contentResolver = contentResolver,
                uri = uri,
                contentTypeString = mimeType,
                totalBytes = fileSize
            ) { fraction ->
                _uploadProgress.value = fraction
            }

            val multipartBody = MultipartBody.Builder()
                .setType(MultipartBody.FORM)
                .addFormDataPart("file", displayName, progressBody)
                .build()

            val request = Request.Builder()
                .url("$base/files/upload")
                .withBearerAuth()
                .post(multipartBody)
                .build()

            restHttpClient.newCall(request).execute().use { resp ->
                val rawBody = resp.body?.string().orEmpty()
                if (resp.code == 401) {
                    return@withContext Result.failure(SecurityException("Token inválido (401)"))
                }
                if (resp.code == 413) {
                    return@withContext Result.failure(IllegalStateException("El archivo supera el tamaño máximo permitido en el PC"))
                }
                if (!resp.isSuccessful) {
                    return@withContext Result.failure(IllegalStateException("Error HTTP ${resp.code}"))
                }

                val parsed = json.decodeFromString<FileUploadResponseDto>(rawBody)
                Result.success(parsed)
            }
        } catch (e: Exception) {
            Result.failure(e)
        } finally {
            delay(400)
            _uploadProgress.value = null
            _uploadingFileName.value = ""
        }
    }

    // --- PC File Explorer & Streaming Download (PC -> Phone MediaStore.Downloads) ---
    suspend fun fetchBrowseRoots(autoOpenFirst: Boolean = true, silent: Boolean = false) =
        withContext(Dispatchers.IO) {
            val base = baseApiUrl()
            if (base == null) {
                if (!silent) emitEvent("Vincula tu PC en la pestaña Monitor")
                return@withContext
            }

            try {
                val req = Request.Builder()
                    .url("$base/files/roots")
                    .withBearerAuth()
                    .get()
                    .build()

                restHttpClient.newCall(req).execute().use { resp ->
                    if (resp.isSuccessful) {
                        val roots = json.decodeFromString<List<BrowseRootItem>>(resp.body?.string().orEmpty())
                        _browseRoots.value = roots
                        if (autoOpenFirst && _currentDirectory.value == null && roots.isNotEmpty()) {
                            browseDirectory(roots.first().fullPath, silent = true)
                        }
                    } else if (!silent) {
                        emitEvent("Error HTTP ${resp.code} al cargar unidades del PC")
                    }
                }
            } catch (e: Exception) {
                if (!silent) emitEvent("No se pudieron cargar carpetas del PC: ${e.localizedMessage}")
            }
        }

    suspend fun browseDirectory(path: String, silent: Boolean = false) = withContext(Dispatchers.IO) {
        val base = baseApiUrl()
        if (base == null) {
            if (!silent) emitEvent("Vincula tu PC en Monitor")
            return@withContext
        }

        _isLoadingDirectory.value = true
        try {
            val encodedPath = Uri.encode(path)
            val req = Request.Builder()
                .url("$base/files/list?path=$encodedPath")
                .withBearerAuth()
                .get()
                .build()

            restHttpClient.newCall(req).execute().use { resp ->
                val raw = resp.body?.string().orEmpty()
                when {
                    resp.isSuccessful -> {
                        _currentDirectory.value = json.decodeFromString<DirectoryListingResponse>(raw)
                    }
                    resp.code == 403 -> {
                        emitEvent("Acceso denegado: carpeta protegida por el sistema")
                    }
                    resp.code == 404 -> {
                        emitEvent("La carpeta ya no existe en el PC")
                    }
                    else -> {
                        if (!silent) emitEvent("Error HTTP ${resp.code} al abrir carpeta")
                    }
                }
            }
        } catch (e: Exception) {
            if (!silent) emitEvent("Error al explorar carpeta: ${e.localizedMessage ?: "error de red"}")
        } finally {
            _isLoadingDirectory.value = false
        }
    }

    fun startDownloadFromPc(context: Context, entry: RemoteFileEntry) {
        if (entry.isDirectory) return
        if (_downloadState.value?.isInProgress == true) {
            emitEvent("Ya hay una descarga en curso")
            return
        }

        val base = baseApiUrl()
        if (base == null) {
            emitEvent("Vincula tu PC primero")
            return
        }

        val appContext = context.applicationContext
        activeDownloadJob?.cancel()
        activeDownloadJob = scope.launch(Dispatchers.IO) {
            val resolver = appContext.contentResolver
            val mimeType = resolveMimeTypeForName(entry.name)
            var pendingUri: Uri? = null

            _downloadState.value = DownloadTaskState(
                fileName = entry.name,
                downloadedBytes = 0L,
                totalBytes = entry.sizeBytes,
                isInProgress = true,
                isCompleted = false,
                mimeType = mimeType
            )

            try {
                val encodedPath = Uri.encode(entry.fullPath)
                val req = Request.Builder()
                    .url("$base/files/download?path=$encodedPath")
                    .withBearerAuth()
                    .get()
                    .build()

                val call = restHttpClient.newCall(req)
                activeDownloadCall = call

                call.execute().use { resp ->
                    if (!resp.isSuccessful) {
                        _downloadState.value = null
                        emitEvent("No se pudo descargar '${entry.name}' (HTTP ${resp.code})")
                        return@launch
                    }

                    val body = resp.body ?: run {
                        _downloadState.value = null
                        emitEvent("Respuesta vacía del servidor")
                        return@launch
                    }

                    val contentLength = body.contentLength().takeIf { it > 0L } ?: entry.sizeBytes

                    val values = ContentValues().apply {
                        put(MediaStore.Downloads.DISPLAY_NAME, entry.name)
                        put(MediaStore.Downloads.MIME_TYPE, mimeType)
                        put(
                            MediaStore.Downloads.RELATIVE_PATH,
                            Environment.DIRECTORY_DOWNLOADS + "/PCControlHub"
                        )
                        put(MediaStore.Downloads.IS_PENDING, 1)
                    }

                    val insertedUri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)
                        ?: throw IllegalStateException("MediaStore no permitió crear el archivo en Descargas")

                    pendingUri = insertedUri

                    resolver.openOutputStream(insertedUri)?.use { outStream ->
                        body.byteStream().use { inStream ->
                            val buffer = ByteArray(32 * 1024)
                            var downloaded = 0L
                            var lastUiEmitMs = 0L
                            var read: Int

                            while (inStream.read(buffer).also { read = it } != -1) {
                                if (!isActive) throw CancellationException("Descarga cancelada")
                                outStream.write(buffer, 0, read)
                                downloaded += read

                                val now = System.currentTimeMillis()
                                if (now - lastUiEmitMs >= 70L || downloaded == contentLength) {
                                    lastUiEmitMs = now
                                    _downloadState.value = DownloadTaskState(
                                        fileName = entry.name,
                                        downloadedBytes = downloaded,
                                        totalBytes = contentLength,
                                        isInProgress = true,
                                        isCompleted = false,
                                        mimeType = mimeType
                                    )
                                }
                            }
                            outStream.flush()

                            val completeValues = ContentValues().apply {
                                put(MediaStore.Downloads.IS_PENDING, 0)
                            }
                            resolver.update(insertedUri, completeValues, null, null)
                            pendingUri = null

                            _downloadState.value = DownloadTaskState(
                                fileName = entry.name,
                                downloadedBytes = downloaded,
                                totalBytes = if (contentLength > 0L) contentLength else downloaded,
                                isInProgress = false,
                                isCompleted = true,
                                savedUriString = insertedUri.toString(),
                                mimeType = mimeType
                            )
                            emitEvent("Guardado en Descargas/PCControlHub: ${entry.name}")
                        }
                    } ?: throw IllegalStateException("No se pudo abrir flujo de escritura en Descargas")
                }
            } catch (_: CancellationException) {
                pendingUri?.let { runCatching { resolver.delete(it, null, null) } }
                _downloadState.value = null
                emitEvent("Descarga cancelada")
            } catch (e: Exception) {
                pendingUri?.let { runCatching { resolver.delete(it, null, null) } }
                val wasCancelled = activeDownloadCall?.isCanceled() == true
                _downloadState.value = null
                if (wasCancelled) {
                    emitEvent("Descarga cancelada")
                } else {
                    emitEvent("Error en descarga: ${e.localizedMessage ?: "fallo de conexión"}")
                }
            } finally {
                activeDownloadCall = null
            }
        }
    }

    fun cancelActiveDownload() {
        activeDownloadCall?.cancel()
        activeDownloadJob?.cancel()
        activeDownloadCall = null
        activeDownloadJob = null
        _downloadState.value = null
    }

    fun dismissCompletedDownload() {
        if (_downloadState.value?.isInProgress != true) {
            _downloadState.value = null
        }
    }

    private fun resolveMimeTypeForName(fileName: String): String {
        val ext = fileName.substringAfterLast('.', "").lowercase()
        if (ext.isNotEmpty()) {
            MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext)?.let { return it }
        }
        return "application/octet-stream"
    }

    private fun resolveFileMetadata(contentResolver: ContentResolver, uri: Uri): Pair<String, Long> {
        var name = "archivo_${System.currentTimeMillis()}"
        var size = -1L

        contentResolver.query(uri, null, null, null, null)?.use { cursor ->
            val nameIndex = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
            val sizeIndex = cursor.getColumnIndex(OpenableColumns.SIZE)
            if (cursor.moveToFirst()) {
                if (nameIndex >= 0 && !cursor.isNull(nameIndex)) {
                    name = cursor.getString(nameIndex)
                }
                if (sizeIndex >= 0 && !cursor.isNull(sizeIndex)) {
                    size = cursor.getLong(sizeIndex)
                }
            }
        }

        if (size <= 0L) {
            try {
                contentResolver.openAssetFileDescriptor(uri, "r")?.use { afd ->
                    if (afd.length > 0L) {
                        size = afd.length
                    }
                }
            } catch (_: Exception) {
                // Keep -1L unknown length chunked streaming
            }
        }

        return name to size
    }

    fun emitEvent(message: String) {
        _events.tryEmit(message)
    }

    companion object {
        private val quickJson = Json {
            ignoreUnknownKeys = true
            encodeDefaults = true
        }

        /**
         * Ejecuta acciones instantáneas (< 40 ms) desde el Widget de Inicio o Quick Settings Tiles
         * usando la configuración guardada en DataStore.
         */
        suspend fun executeBackgroundQuickAction(
            context: Context,
            action: String
        ): Result<QuickActionResponseDto> = withContext(Dispatchers.IO) {
            val store = SettingsStore(context.applicationContext)
            val cfg = store.readSnapshot()
            if (cfg.serverIp.isBlank() || cfg.authToken.isBlank()) {
                return@withContext Result.failure(
                    IllegalStateException("Abre PC Control Hub y escanea el código QR primero")
                )
            }

            val client = PinnedTlsClientFactory.createClient(
                expectedSha256Fingerprint = if (cfg.useTls) cfg.certFingerprint else "",
                connectTimeoutSeconds = 3L,
                readTimeoutMillis = 4_000L,
                writeTimeoutSeconds = 4L
            )

            val scheme = if (cfg.useTls) "https" else "http"
            val bodyJson = quickJson.encodeToString(QuickActionRequestDto(action = action))
            val req = Request.Builder()
                .url("$scheme://${cfg.serverIp}:${cfg.serverPort}/api/quick-action")
                .header("Authorization", "Bearer ${cfg.authToken}")
                .post(bodyJson.toRequestBody("application/json; charset=utf-8".toMediaType()))
                .build()

            try {
                client.newCall(req).execute().use { resp ->
                    val raw = resp.body?.string().orEmpty()
                    if (!resp.isSuccessful) {
                        return@withContext Result.failure(IllegalStateException("HTTP ${resp.code}"))
                    }
                    val dto = quickJson.decodeFromString<QuickActionResponseDto>(raw)
                    Result.success(dto)
                }
            } catch (e: Exception) {
                Result.failure(e)
            }
        }
    }
}
