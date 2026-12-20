package com.example.windows.model

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

enum class ConnectionStatus {
    DISCONNECTED,
    CONNECTING,
    CONNECTED,
    RECONNECTING,
    AUTH_ERROR
}

enum class ActiveStreamMode {
    NONE,
    H264,
    JPEG
}

enum class StreamQualityPreset(
    val label: String,
    val fps: Int,
    val bitrateKbps: Int,
    val quality: Int,
    val maxWidth: Int
) {
    LOW("720p • 45fps", fps = 45, bitrateKbps = 2600, quality = 45, maxWidth = 1280),
    MEDIUM("HD • 60fps", fps = 60, bitrateKbps = 5500, quality = 62, maxWidth = 1600),
    HIGH("Nativo • 60fps", fps = 60, bitrateKbps = 8500, quality = 78, maxWidth = 1920)
}

@Serializable
data class ScreenStreamInitDto(
    val type: String = "stream_init",
    val codec: String = "h264",
    val width: Int = 1920,
    val height: Int = 1080,
    val fps: Int = 60,
    val encoder: String = ""
)

@Serializable
data class AudioStreamInitDto(
    val type: String = "audio_init",
    val sampleRate: Int = 48000,
    val channels: Int = 2,
    val bitsPerSample: Int = 16,
    val encoding: String = "pcm_s16le",
    val supported: Boolean = true,
    val message: String = ""
)

data class ConnectionSettings(
    val deviceId: String = "",
    val serverIp: String = "",
    val serverPort: Int = 5050,
    val authToken: String = "",
    val useTls: Boolean = true,
    val certFingerprint: String = "",
    val trackpadSensitivity: Float = 1.8f,
    val biometricLockEnabled: Boolean = false,
    val hardwareVolumeControlEnabled: Boolean = true,
    val savedProfiles: List<SavedComputerProfile> = emptyList()
)

@Serializable
data class SavedComputerProfile(
    val name: String,
    val ip: String,
    val port: Int = 5050,
    val token: String = "",
    val useTls: Boolean = true,
    val certFingerprint: String = ""
)

@Serializable
data class QrPairingPayloadDto(
    val v: Int = 2,
    val name: String = "",
    val ips: List<String> = emptyList(),
    val port: Int = 5050,
    val tls: Boolean = true,
    @SerialName("fp")
    val fingerprint: String = "",
    val code: String = ""
)

@Serializable
data class PairRequestDto(
    val deviceId: String,
    val deviceName: String,
    val pairCode: String
)

@Serializable
data class PairResponseDto(
    val approved: Boolean = false,
    val hostname: String = "",
    val authToken: String = "",
    val certFingerprint: String = "",
    val message: String = ""
)

@Serializable
data class QuickActionRequestDto(
    val action: String
)

@Serializable
data class QuickActionResponseDto(
    val success: Boolean = false,
    val action: String = "",
    val volumeLevel: Int = 50,
    val isMuted: Boolean = false,
    val message: String = ""
)

@Serializable
data class OpenUrlRequestDto(
    val url: String
)

@Serializable
data class OpenUrlResponseDto(
    val success: Boolean = false,
    val message: String = ""
)

@Serializable
data class MouseMovePayload(
    val type: String = "mouse_move",
    val dx: Double,
    val dy: Double
)

@Serializable
data class MouseClickPayload(
    val type: String = "mouse_click",
    val button: String,
    val action: String
)

@Serializable
data class MouseScrollPayload(
    val type: String = "mouse_scroll",
    val dx: Double,
    val dy: Double
)

@Serializable
data class KeyTextPayload(
    val type: String = "key_text",
    val text: String
)

@Serializable
data class KeyComboPayload(
    val type: String = "key_combo",
    val keys: List<String>
)

@Serializable
data class KeyEventPayload(
    val type: String = "key_event",
    val key: String,
    val action: String = "press"
)

@Serializable
data class CameraInitPayload(
    val type: String = "camera_init",
    val width: Int,
    val height: Int,
    val fps: Int = 30,
    val facing: String = "back",
    val rotation: Int = 0
)

@Serializable
data class MicInitPayload(
    val type: String = "mic_init",
    val sampleRate: Int = 48000,
    val channels: Int = 1,
    val bitsPerSample: Int = 16,
    val encoding: String = "pcm_s16le"
)

@Serializable
data class MediaControlPayload(
    val type: String = "media_control",
    val action: String
)

@Serializable
data class VolumeSetPayload(
    val type: String = "volume_set",
    val level: Int
)

@Serializable
data class PowerActionPayload(
    val type: String = "power_action",
    val action: String
)

@Serializable
data class ClipboardSetPayload(
    val type: String = "clipboard_set",
    val text: String
)

@Serializable
data class ClipboardGetPayload(
    val type: String = "clipboard_get"
)

@Serializable
data class TouchTapPayload(
    val type: String = "touch_tap",
    val x: Double,
    val y: Double,
    val monitorIndex: Int = 0,
    val button: String = "left",
    val doubleTap: Boolean = false
)

@Serializable
data class TouchDownPayload(
    val type: String = "touch_down",
    val x: Double,
    val y: Double,
    val monitorIndex: Int = 0,
    val button: String = "left"
)

@Serializable
data class TouchMovePayload(
    val type: String = "touch_move",
    val x: Double,
    val y: Double,
    val monitorIndex: Int = 0,
    val button: String = "left"
)

@Serializable
data class TouchUpPayload(
    val type: String = "touch_up",
    val x: Double,
    val y: Double,
    val monitorIndex: Int = 0,
    val button: String = "left"
)

@Serializable
data class TouchScrollPayload(
    val type: String = "touch_scroll",
    val x: Double,
    val y: Double,
    val monitorIndex: Int = 0,
    val dx: Double,
    val dy: Double
)

@Serializable
data class TelemetryState(
    val cpuPercent: Double = 0.0,
    val ramUsedGb: Double = 0.0,
    val ramTotalGb: Double = 0.0,
    val ramPercent: Double = 0.0,
    val netDownKbps: Double = 0.0,
    val netUpKbps: Double = 0.0
)

@Serializable
data class VolumeState(
    val level: Int = 50,
    val isMuted: Boolean = false
)

@Serializable
data class HealthResponseDto(
    val status: String = "",
    val hostname: String = "",
    val version: String = "",
    val uptimeSeconds: Long = 0L,
    val tlsEnabled: Boolean = false
)

@Serializable
data class ClipboardTextDto(
    val text: String = ""
)

@Serializable
data class FileUploadResponseDto(
    val success: Boolean = false,
    val fileName: String = "",
    val sizeBytes: Long = 0L,
    val savedPath: String = ""
)

@Serializable
data class InstalledAppItem(
    val id: String,
    val name: String,
    val category: String = "",
    val hasIcon: Boolean = true
)

@Serializable
data class AppLaunchRequestDto(
    val appId: String
)

@Serializable
data class AppLaunchResponseDto(
    val success: Boolean = false,
    val message: String = ""
)

@Serializable
data class MonitorInfoItem(
    val index: Int = 0,
    val name: String = "Pantalla 1",
    val width: Int = 1920,
    val height: Int = 1080,
    val isPrimary: Boolean = true
)

@Serializable
data class BrowseRootItem(
    val name: String,
    val fullPath: String,
    val kind: String = "folder",
    val freeBytes: Long = 0L,
    val totalBytes: Long = 0L
)

@Serializable
data class RemoteFileEntry(
    val name: String,
    val fullPath: String,
    val isDirectory: Boolean,
    val sizeBytes: Long = 0L,
    val lastModifiedUtc: String = "",
    val extension: String = ""
)

@Serializable
data class DirectoryListingResponse(
    val currentPath: String = "",
    val parentPath: String? = null,
    val entries: List<RemoteFileEntry> = emptyList()
)

data class DownloadTaskState(
    val fileName: String,
    val downloadedBytes: Long,
    val totalBytes: Long,
    val isInProgress: Boolean,
    val isCompleted: Boolean = false,
    val savedUriString: String? = null,
    val mimeType: String = "*/*"
) {
    val progressFraction: Float?
        get() = if (totalBytes > 0L) {
            (downloadedBytes.toFloat() / totalBytes.toFloat()).coerceIn(0f, 1f)
        } else {
            null
        }
}
