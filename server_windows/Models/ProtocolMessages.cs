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

public sealed class MacroResultMessage
{
    [JsonPropertyName("type")]
    public string Type => "macro_result";

    [JsonPropertyName("macroId")]
    public string MacroId { get; init; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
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
    public string Version { get; init; } = "1.2.0";

    [JsonPropertyName("uptimeSeconds")]
    public long UptimeSeconds { get; init; }
}

public sealed class MacroDefinition
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "bolt";

    [JsonPropertyName("colorHex")]
    public string ColorHex { get; set; } = "#00E5FF";

    [JsonPropertyName("command")]
    public string Command { get; set; } = string.Empty;

    [JsonPropertyName("arguments")]
    public string Arguments { get; set; } = string.Empty;

    [JsonPropertyName("workingDirectory")]
    public string WorkingDirectory { get; set; } = string.Empty;
}

public sealed class MacroPublicDto
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; init; } = string.Empty;

    [JsonPropertyName("icon")]
    public string Icon { get; init; } = string.Empty;

    [JsonPropertyName("colorHex")]
    public string ColorHex { get; init; } = string.Empty;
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
