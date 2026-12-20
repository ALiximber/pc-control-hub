using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PcControlServer.Models;
using QRCoder;

namespace PcControlServer.Services;

public sealed class PairingService
{
    private sealed class LocalSecretFile
    {
        [JsonPropertyName("masterToken")]
        public string MasterToken { get; set; } = string.Empty;

        [JsonPropertyName("pfxPassword")]
        public string PfxPassword { get; set; } = string.Empty;
    }

    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false
    };

    private readonly ConfigProvider _configProvider;
    private readonly string _secretFilePath;
    private readonly string _trustedDevicesPath;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _approvalGate = new(1, 1);

    private readonly LocalSecretFile _secrets;
    private readonly List<TrustedDeviceRecord> _trustedDevices;
    private string _activePairCode;
    private string _certFingerprint = string.Empty;

    public Func<string, string, Task<bool>>? ApprovalPromptHandler { get; set; }
    public event Action? TrustedDevicesChanged;

    public string MasterToken =>
        !string.IsNullOrWhiteSpace(_configProvider.Current.AuthToken)
            ? _configProvider.Current.AuthToken
            : _secrets.MasterToken;

    public string PfxPassword => _secrets.PfxPassword;

    public string ActivePairCode
    {
        get
        {
            lock (_lock)
            {
                return _activePairCode;
            }
        }
    }

    public PairingService(ConfigProvider configProvider)
    {
        _configProvider = configProvider;
        string baseDir = AppContext.BaseDirectory;
        _secretFilePath = Path.Combine(baseDir, "server_secret.json");
        _trustedDevicesPath = Path.Combine(baseDir, "trusted_devices.json");

        _secrets = LoadOrCreateSecrets(_secretFilePath);
        _trustedDevices = LoadTrustedDevices(_trustedDevicesPath);
        _activePairCode = GenerateUrlSafeCode(18);
    }

    public void SetCertificateFingerprint(string sha256Hex)
    {
        _certFingerprint = sha256Hex ?? string.Empty;
    }

    public string RotatePairCode()
    {
        lock (_lock)
        {
            _activePairCode = GenerateUrlSafeCode(18);
            return _activePairCode;
        }
    }

    public QrPairingPayload BuildQrPayload()
    {
        IReadOnlyList<string> ips = TlsCertificateManager.GetLocalIPv4Addresses()
            .Select(ip => ip.ToString())
            .ToList();

        AppConfig cfg = _configProvider.Current;
        return new QrPairingPayload
        {
            Version = 2,
            Name = Environment.MachineName,
            Ips = ips,
            Port = cfg.Port,
            Tls = cfg.UseTls,
            Fingerprint = cfg.UseTls ? _certFingerprint : string.Empty,
            Code = ActivePairCode
        };
    }

    public byte[] GenerateQrCodePngBytes(int pixelsPerModule = 10)
    {
        QrPairingPayload payload = BuildQrPayload();
        string jsonPayload = JsonSerializer.Serialize(payload, CompactJsonOptions);

        using var generator = new QRCodeGenerator();
        using QRCodeData qrData = generator.CreateQrCode(jsonPayload, QRCodeGenerator.ECCLevel.M);
        using var pngQr = new PngByteQRCode(qrData);
        return pngQr.GetGraphic(
            pixelsPerModule,
            darkColorRgba: [0, 0, 0, 255],
            lightColorRgba: [255, 255, 255, 255],
            drawQuietZones: true);
    }

    public bool IsTokenAuthorized(string? candidateToken)
    {
        if (string.IsNullOrWhiteSpace(candidateToken))
        {
            return false;
        }

        string trimmed = candidateToken.Trim();
        if (FixedTimeStringEquals(trimmed, MasterToken))
        {
            return true;
        }

        lock (_lock)
        {
            foreach (TrustedDeviceRecord dev in _trustedDevices)
            {
                if (!string.IsNullOrEmpty(dev.Token) && FixedTimeStringEquals(trimmed, dev.Token))
                {
                    dev.LastSeenUtc = DateTime.UtcNow;
                    return true;
                }
            }
        }

        return false;
    }

    public IReadOnlyList<TrustedDeviceRecord> GetTrustedDevices()
    {
        lock (_lock)
        {
            return _trustedDevices
                .Select(d => new TrustedDeviceRecord
                {
                    DeviceId = d.DeviceId,
                    DeviceName = d.DeviceName,
                    Token = d.Token,
                    ApprovedAtUtc = d.ApprovedAtUtc,
                    LastSeenUtc = d.LastSeenUtc
                })
                .ToList();
        }
    }

    public bool RevokeDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        bool removed;
        lock (_lock)
        {
            removed = _trustedDevices.RemoveAll(d =>
                string.Equals(d.DeviceId, deviceId.Trim(), StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                SaveTrustedDevicesUnsafe();
            }
        }

        if (removed)
        {
            TrustedDevicesChanged?.Invoke();
        }

        return removed;
    }

    public async Task<(int StatusCode, PairResponseDto Response)> HandlePairRequestAsync(
        PairRequestDto request,
        string remoteIp,
        CancellationToken ct)
    {
        string deviceId = (request.DeviceId ?? string.Empty).Trim();
        string deviceName = string.IsNullOrWhiteSpace(request.DeviceName)
            ? $"Android ({remoteIp})"
            : request.DeviceName.Trim();
        string candidateCode = (request.PairCode ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(deviceId) || deviceId.Length > 128)
        {
            return (StatusCodes.Status400BadRequest, new PairResponseDto
            {
                Approved = false,
                Message = "Identificador de dispositivo inválido."
            });
        }

        if (deviceName.Length > 80)
        {
            deviceName = deviceName[..80];
        }

        bool validQrCode = !string.IsNullOrEmpty(candidateCode) &&
                           FixedTimeStringEquals(candidateCode, ActivePairCode);

        // If already trusted AND scanned valid current QR code, refresh/return token without nagging
        lock (_lock)
        {
            TrustedDeviceRecord? existing = _trustedDevices.FirstOrDefault(d =>
                string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));

            if (existing is not null && validQrCode)
            {
                existing.DeviceName = deviceName;
                existing.LastSeenUtc = DateTime.UtcNow;
                SaveTrustedDevicesUnsafe();
                return (StatusCodes.Status200OK, new PairResponseDto
                {
                    Approved = true,
                    Hostname = Environment.MachineName,
                    AuthToken = existing.Token,
                    CertFingerprint = _configProvider.Current.UseTls ? _certFingerprint : string.Empty,
                    Message = $"Reconectado con {Environment.MachineName}."
                });
            }
        }

        // If neither valid QR code nor manual approval allowed, reject
        if (!validQrCode && !_configProvider.Current.RequireDeviceApproval)
        {
            return (StatusCodes.Status403Forbidden, new PairResponseDto
            {
                Approved = false,
                Message = "Código QR expirado o inválido. Vuelve a escanear el QR del PC."
            });
        }

        await _approvalGate.WaitAsync(ct);
        try
        {
            bool approved = false;
            if (!_configProvider.Current.RequireDeviceApproval && validQrCode)
            {
                approved = true;
            }
            else if (ApprovalPromptHandler is not null)
            {
                string labelWithIp = $"{deviceName} (IP: {remoteIp})" +
                    (validQrCode ? " [Código QR verificado]" : " [Solicitud manual en red local]");
                approved = await ApprovalPromptHandler(deviceId, labelWithIp);
            }

            if (!approved)
            {
                return (StatusCodes.Status403Forbidden, new PairResponseDto
                {
                    Approved = false,
                    Message = "Solicitud rechazada o expirada en el PC."
                });
            }

            string issuedToken = GenerateUrlSafeCode(36);
            lock (_lock)
            {
                _trustedDevices.RemoveAll(d =>
                    string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));

                _trustedDevices.Add(new TrustedDeviceRecord
                {
                    DeviceId = deviceId,
                    DeviceName = deviceName,
                    Token = issuedToken,
                    ApprovedAtUtc = DateTime.UtcNow,
                    LastSeenUtc = DateTime.UtcNow
                });
                SaveTrustedDevicesUnsafe();
            }

            TrustedDevicesChanged?.Invoke();

            return (StatusCodes.Status200OK, new PairResponseDto
            {
                Approved = true,
                Hostname = Environment.MachineName,
                AuthToken = issuedToken,
                CertFingerprint = _configProvider.Current.UseTls ? _certFingerprint : string.Empty,
                Message = $"Vinculado con {Environment.MachineName}."
            });
        }
        finally
        {
            _approvalGate.Release();
        }
    }

    private static LocalSecretFile LoadOrCreateSecrets(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                LocalSecretFile? parsed = JsonSerializer.Deserialize<LocalSecretFile>(
                    File.ReadAllText(path),
                    JsonWriteOptions);

                if (parsed is not null &&
                    !string.IsNullOrWhiteSpace(parsed.MasterToken) &&
                    !string.IsNullOrWhiteSpace(parsed.PfxPassword))
                {
                    return parsed;
                }
            }
            catch
            {
                // Regenerate below
            }
        }

        var created = new LocalSecretFile
        {
            MasterToken = GenerateUrlSafeCode(36),
            PfxPassword = GenerateUrlSafeCode(24)
        };

        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(created, JsonWriteOptions));
        }
        catch
        {
            // Keep in memory if read-only dir
        }

        return created;
    }

    private static List<TrustedDeviceRecord> LoadTrustedDevices(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            List<TrustedDeviceRecord>? list = JsonSerializer.Deserialize<List<TrustedDeviceRecord>>(
                File.ReadAllText(path),
                JsonWriteOptions);
            return list ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void SaveTrustedDevicesUnsafe()
    {
        try
        {
            File.WriteAllText(
                _trustedDevicesPath,
                JsonSerializer.Serialize(_trustedDevices, JsonWriteOptions));
        }
        catch
        {
            // Ignore IO errors
        }
    }

    public static string GenerateUrlSafeCode(int length)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        Span<byte> randomBytes = stackalloc byte[length];
        RandomNumberGenerator.Fill(randomBytes);

        char[] chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = alphabet[randomBytes[i] % alphabet.Length];
        }
        return new string(chars);
    }

    private static bool FixedTimeStringEquals(string a, string b)
    {
        byte[] bytesA = Encoding.UTF8.GetBytes(a);
        byte[] bytesB = Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
    }
}
