using System.Text.Json;
using System.Text.Json.Serialization;

namespace MacControlServer.Models;

public sealed class AppConfig
{
    [JsonPropertyName("port")]
    public int Port { get; set; } = 5050;

    [JsonPropertyName("useTls")]
    public bool UseTls { get; set; } = true;

    [JsonPropertyName("requireDeviceApproval")]
    public bool RequireDeviceApproval { get; set; } = true;

    [JsonPropertyName("authToken")]
    public string AuthToken { get; set; } = string.Empty;

    [JsonPropertyName("uploadDirectory")]
    public string UploadDirectory { get; set; } = string.Empty;

    [JsonPropertyName("maxUploadBytes")]
    public long MaxUploadBytes { get; set; } = 524_288_000L;

    [JsonPropertyName("allowAllDrives")]
    public bool AllowAllDrives { get; set; } = true;

    [JsonPropertyName("allowedBrowseRoots")]
    public List<string> AllowedBrowseRoots { get; set; } = [];

    [JsonPropertyName("mapCtrlShortcutsToCommand")]
    public bool MapCtrlShortcutsToCommand { get; set; } = true;
}

public sealed class ConfigProvider : IDisposable
{
    private const string LegacyInsecureToken = "pccontrol-s21-secret-2026";

    private readonly string _configPath;
    private readonly object _lock = new();
    private readonly FileSystemWatcher? _watcher;
    private AppConfig _current;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public ConfigProvider()
    {
        string baseDir = AppContext.BaseDirectory;
        _configPath = Path.Combine(baseDir, "config.json");
        _current = LoadOrCreate(_configPath);

        try
        {
            _watcher = new FileSystemWatcher(baseDir, "config.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            _watcher.Changed += OnConfigFileChanged;
            _watcher.Created += OnConfigFileChanged;
        }
        catch
        {
            _watcher = null;
        }
    }

    public string ConfigFilePath => _configPath;

    public AppConfig Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    public string GetResolvedUploadDirectory()
    {
        AppConfig cfg = Current;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string dir;

        if (string.IsNullOrWhiteSpace(cfg.UploadDirectory))
        {
            dir = Path.Combine(home, "Downloads", "PCControlHub");
        }
        else
        {
            string raw = cfg.UploadDirectory.Trim();
            if (raw.StartsWith("~/", StringComparison.Ordinal))
            {
                raw = Path.Combine(home, raw[2..]);
            }
            dir = Environment.ExpandEnvironmentVariables(raw);
        }

        if (!Path.IsPathRooted(dir))
        {
            dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, dir));
        }

        Directory.CreateDirectory(dir);
        return dir;
    }

    private void OnConfigFileChanged(object sender, FileSystemEventArgs e)
    {
        try
        {
            Thread.Sleep(80);
            if (!File.Exists(_configPath))
            {
                return;
            }

            string json = File.ReadAllText(_configPath);
            AppConfig? parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            if (parsed is not null)
            {
                Sanitize(parsed);
                lock (_lock)
                {
                    _current = parsed;
                }
            }
        }
        catch
        {
            // Ignore transient lock during editor save
        }
    }

    private static AppConfig LoadOrCreate(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                string json = File.ReadAllText(path);
                AppConfig? loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (loaded is not null)
                {
                    Sanitize(loaded);
                    return loaded;
                }
            }
            catch
            {
                // Fallback below
            }
        }

        var fallback = new AppConfig();
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(fallback, JsonOptions));
        }
        catch
        {
            // Read-only path
        }
        return fallback;
    }

    private static void Sanitize(AppConfig cfg)
    {
        if (cfg.Port is <= 0 or > 65535)
        {
            cfg.Port = 5050;
        }

        if (string.Equals(cfg.AuthToken?.Trim(), LegacyInsecureToken, StringComparison.Ordinal))
        {
            cfg.AuthToken = string.Empty;
        }

        if (cfg.MaxUploadBytes <= 0)
        {
            cfg.MaxUploadBytes = 524_288_000L;
        }

        cfg.AllowedBrowseRoots ??= [];
    }

    public void Dispose()
    {
        _watcher?.Dispose();
    }
}
