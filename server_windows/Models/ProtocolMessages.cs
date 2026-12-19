using System.Text.Json.Serialization;

namespace PcControlServer.Models;

public sealed class TelemetryMessage
{
    [JsonPropertyName("type")]
    public string Type => "telemetry";

    [JsonPropertyName("cpuPercent")]
    public double CpuPercent { get; init; }

    [JsonPropertyName("ramUsedGb")]
    public double RamUsedGb { get; init; }

    [JsonPropertyName("ramTotalGb")]
    public double RamTotalGb { get; init; }

    [JsonPropertyName("ramPercent")]
    public double RamPercent { get; init; }

    [JsonPropertyName("netDownKbps")]
    public double NetDownKbps { get; init; }

    [JsonPropertyName("netUpKbps")]
    public double NetUpKbps { get; init; }
}

public sealed class VolumeStateMessage
{
    [JsonPropertyName("type")]
    public string Type => "volume_state";

    [JsonPropertyName("level")]
    public int Level { get; init; }

    [JsonPropertyName("isMuted")]
    public bool IsMuted { get; init; }
}

public sealed class ClipboardUpdateMessage
{
    [JsonPropertyName("type")]
    public string Type => "clipboard_update";

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;
}

public sealed class WsErrorMessage
{
    [JsonPropertyName("type")]
    public string Type => "error";

    [JsonPropertyName("code")]
    public string Code { get; init; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}

public sealed class HealthResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "ok";

    [JsonPropertyName("hostname")]
    public string Hostname { get; init; } = Environment.MachineName;

    [JsonPropertyName("version")]
    public string Version { get; init; } = "2.0.0";

    [JsonPropertyName("uptimeSeconds")]
    public long UptimeSeconds { get; init; }

    [JsonPropertyName("tlsEnabled")]
    public bool TlsEnabled { get; init; }
}

public sealed class QrPairingPayload
{
    [JsonPropertyName("v")]
    public int Version { get; init; } = 2;

    [JsonPropertyName("name")]
    public string Name { get; init; } = Environment.MachineName;

    [JsonPropertyName("ips")]
    public IReadOnlyList<string> Ips { get; init; } = [];

    [JsonPropertyName("port")]
    public int Port { get; init; }

    [JsonPropertyName("tls")]
    public bool Tls { get; init; }

    [JsonPropertyName("fp")]
    public string Fingerprint { get; init; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; init; } = string.Empty;
}

public sealed class PairRequestDto
{
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("deviceName")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("pairCode")]
    public string PairCode { get; set; } = string.Empty;
}

public sealed class PairResponseDto
{
    [JsonPropertyName("approved")]
    public bool Approved { get; init; }

    [JsonPropertyName("hostname")]
    public string Hostname { get; init; } = Environment.MachineName;

    [JsonPropertyName("authToken")]
    public string AuthToken { get; init; } = string.Empty;

    [JsonPropertyName("certFingerprint")]
    public string CertFingerprint { get; init; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}

public sealed class TrustedDeviceRecord
{
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("deviceName")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("token")]
    public string Token { get; set; } = string.Empty;

    [JsonPropertyName("approvedAtUtc")]
    public DateTime ApprovedAtUtc { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("lastSeenUtc")]
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
}

public sealed class QuickActionRequest
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;
}

public sealed class QuickActionResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("action")]
    public string Action { get; init; } = string.Empty;

    [JsonPropertyName("volumeLevel")]
    public int VolumeLevel { get; init; }

    [JsonPropertyName("isMuted")]
    public bool IsMuted { get; init; }

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}

public sealed class OpenUrlRequest
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}

public sealed class OpenUrlResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}

public sealed class AudioStreamInitMessage
{
    [JsonPropertyName("type")]
    public string Type => "audio_init";

    [JsonPropertyName("sampleRate")]
    public int SampleRate { get; init; }

    [JsonPropertyName("channels")]
    public int Channels { get; init; }

    [JsonPropertyName("bitsPerSample")]
    public int BitsPerSample { get; init; } = 16;

    [JsonPropertyName("encoding")]
    public string Encoding { get; init; } = "pcm_s16le";

    [JsonPropertyName("supported")]
    public bool Supported { get; init; } = true;

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}

public sealed class ClipboardPayload
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;
}

public sealed class ClipboardSetResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;
}

public sealed class FileUploadResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("fileName")]
    public string FileName { get; init; } = string.Empty;

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; init; }

    [JsonPropertyName("savedPath")]
    public string SavedPath { get; init; } = string.Empty;
}

public sealed class HttpErrorResponse
{
    [JsonPropertyName("error")]
    public string Error { get; init; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}

public sealed class InstalledAppDto
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; init; } = string.Empty;

    [JsonPropertyName("hasIcon")]
    public bool HasIcon { get; init; }
}

public sealed class AppLaunchRequest
{
    [JsonPropertyName("appId")]
    public string AppId { get; set; } = string.Empty;
}

public sealed class AppLaunchResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}

public sealed class MonitorInfoDto
{
    [JsonPropertyName("index")]
    public int Index { get; init; }

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("width")]
    public int Width { get; init; }

    [JsonPropertyName("height")]
    public int Height { get; init; }

    [JsonPropertyName("isPrimary")]
    public bool IsPrimary { get; init; }
}

public sealed class ScreenStreamInitMessage
{
    [JsonPropertyName("type")]
    public string Type => "stream_init";

    [JsonPropertyName("codec")]
    public string Codec { get; init; } = "h264";

    [JsonPropertyName("width")]
    public int Width { get; init; }

    [JsonPropertyName("height")]
    public int Height { get; init; }

    [JsonPropertyName("fps")]
    public int Fps { get; init; }

    [JsonPropertyName("encoder")]
    public string Encoder { get; init; } = string.Empty;
}

public sealed class BrowseRootDto
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("fullPath")]
    public string FullPath { get; init; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; init; } = "folder";

    [JsonPropertyName("freeBytes")]
    public long FreeBytes { get; init; }

    [JsonPropertyName("totalBytes")]
    public long TotalBytes { get; init; }
}

public sealed class FileEntryDto
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("fullPath")]
    public string FullPath { get; init; } = string.Empty;

    [JsonPropertyName("isDirectory")]
    public bool IsDirectory { get; init; }

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; init; }

    [JsonPropertyName("lastModifiedUtc")]
    public DateTime LastModifiedUtc { get; init; }

    [JsonPropertyName("extension")]
    public string Extension { get; init; } = string.Empty;
}

public sealed class DirectoryListingDto
{
    [JsonPropertyName("currentPath")]
    public string CurrentPath { get; init; } = string.Empty;

    [JsonPropertyName("parentPath")]
    public string? ParentPath { get; init; }

    [JsonPropertyName("entries")]
    public IReadOnlyList<FileEntryDto> Entries { get; init; } = [];
}
