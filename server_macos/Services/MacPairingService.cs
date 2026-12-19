using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MacControlServer.Models;
using QRCoder;

namespace MacControlServer.Services;

public sealed class MacPairingService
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
    private readonly string _activePairCode;
    private string _certFingerprint = string.Empty;

    public string MasterToken =>
        !string.IsNullOrWhiteSpace(_configProvider.Current.AuthToken)
            ? _configProvider.Current.AuthToken
            : _secrets.MasterToken;

    public string PfxPassword => _secrets.PfxPassword;

    public MacPairingService(ConfigProvider configProvider)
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

    public string RenderTerminalAsciiQr()
    {
        IReadOnlyList<string> ips = MacTlsCertificateManager.GetLocalIPv4Addresses()
            .Select(ip => ip.ToString())
            .ToList();

        AppConfig cfg = _configProvider.Current;
        var payload = new QrPairingPayload
        {
            Version = 2,
            Name = Environment.MachineName,
            Ips = ips,
            Port = cfg.Port,
            Tls = cfg.UseTls,
            Fingerprint = cfg.UseTls ? _certFingerprint : string.Empty,
            Code = _activePairCode
        };

        string json = JsonSerializer.Serialize(payload, CompactJsonOptions);
        using var generator = new QRCodeGenerator();
        using QRCodeData qrData = generator.CreateQrCode(json, QRCodeGenerator.ECCLevel.M);
        using var asciiQr = new AsciiQRCode(qrData);
        return asciiQr.GetGraphic(1, "██", "  ");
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

        if (deviceName.Length > 80) deviceName = deviceName[..80];

        bool validQrCode = !string.IsNullOrEmpty(candidateCode) &&
                           FixedTimeStringEquals(candidateCode, _activePairCode);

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

        if (!validQrCode && !_configProvider.Current.RequireDeviceApproval)
        {
            return (StatusCodes.Status403Forbidden, new PairResponseDto
            {
                Approved = false,
                Message = "Código QR inválido."
            });
        }

        await _approvalGate.WaitAsync(ct);
        try
        {
            bool approved = !_configProvider.Current.RequireDeviceApproval && validQrCode;
            if (!approved)
            {
                approved = await PromptMacNativeDialogAsync(deviceName, remoteIp, ct);
            }

            if (!approved)
            {
                return (StatusCodes.Status403Forbidden, new PairResponseDto
                {
                    Approved = false,
                    Message = "Solicitud rechazada en el Mac."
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

            Console.WriteLine($"[SEGURIDAD] Dispositivo autorizado: {deviceName} ({remoteIp})");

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

    private static async Task<bool> PromptMacNativeDialogAsync(string deviceName, string remoteIp, CancellationToken ct)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        string safeName = deviceName.Replace("\"", "'").Replace("\\", "");
        string script =
            $"display dialog \"¿Permitir que '{safeName}' (IP: {remoteIp}) controle este Mac?\" " +
            "with title \"PC Control Hub — Nuevo Dispositivo\" " +
            "buttons {\"Bloquear\", \"Permitir\"} default button \"Permitir\" giving up after 45";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/osascript",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(script);

            using Process? proc = Process.Start(psi);
            if (proc is null) return false;

            string stdout = await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);

            return proc.ExitCode == 0 &&
                   stdout.Contains("button returned:Permitir", StringComparison.OrdinalIgnoreCase) &&
                   !stdout.Contains("gave up:true", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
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
                // Regenerate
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
            // Ignore
        }
        return created;
    }

    private static List<TrustedDeviceRecord> LoadTrustedDevices(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<TrustedDeviceRecord>>(
                File.ReadAllText(path),
                JsonWriteOptions) ?? [];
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
            File.WriteAllText(_trustedDevicesPath, JsonSerializer.Serialize(_trustedDevices, JsonWriteOptions));
        }
        catch
        {
            // Ignore
        }
    }

    private static string GenerateUrlSafeCode(int length)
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
