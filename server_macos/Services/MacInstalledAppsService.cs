using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MacControlServer.Models;

namespace MacControlServer.Services;

public sealed class MacInstalledAppsService
{
    private sealed class MacAppEntry
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public required string Category { get; init; }
        public required string BundlePath { get; init; }
        public string? IcnsPath { get; init; }
    }

    private readonly SemaphoreSlim _catalogLock = new(1, 1);
    private Dictionary<string, MacAppEntry> _entriesById = new(StringComparer.OrdinalIgnoreCase);
    private List<InstalledAppDto> _cachedDtos = [];
    private readonly ConcurrentDictionary<string, byte[]?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _isInitialized;

    public async Task<IReadOnlyList<InstalledAppDto>> GetAppsAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        if (_isInitialized && !forceRefresh)
        {
            return _cachedDtos;
        }

        await _catalogLock.WaitAsync(ct);
        try
        {
            if (_isInitialized && !forceRefresh)
            {
                return _cachedDtos;
            }

            if (forceRefresh)
            {
                _iconCache.Clear();
            }

            List<MacAppEntry> scanned = await Task.Run(ScanMacApplications, ct);
            var newMap = new Dictionary<string, MacAppEntry>(scanned.Count, StringComparer.OrdinalIgnoreCase);
            var newDtos = new List<InstalledAppDto>(scanned.Count);

            foreach (MacAppEntry entry in scanned)
            {
                newMap[entry.Id] = entry;
                newDtos.Add(new InstalledAppDto
                {
                    Id = entry.Id,
                    Name = entry.Name,
                    Category = entry.Category,
                    HasIcon = !string.IsNullOrEmpty(entry.IcnsPath)
                });
            }

            _entriesById = newMap;
            _cachedDtos = newDtos;
            _isInitialized = true;
            return _cachedDtos;
        }
        finally
        {
            _catalogLock.Release();
        }
    }

    public async Task<byte[]?> GetAppIconPngAsync(string appId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return null;
        }

        if (!_isInitialized)
        {
            await GetAppsAsync(forceRefresh: false, ct);
        }

        string cleanId = appId.Trim();
        if (_iconCache.TryGetValue(cleanId, out byte[]? cached))
        {
            return cached;
        }

        if (!_entriesById.TryGetValue(cleanId, out MacAppEntry? entry) || string.IsNullOrEmpty(entry.IcnsPath))
        {
            return null;
        }

        byte[]? extracted = await ConvertIcnsToPngBytesAsync(entry.IcnsPath, ct);
        _iconCache[cleanId] = extracted;
        return extracted;
    }

    public async Task<(bool Found, AppLaunchResponse Response)> LaunchAppAsync(string appId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return (false, new AppLaunchResponse
            {
                Success = false,
                Message = "Identificador de aplicación vacío."
            });
        }

        if (!_isInitialized)
        {
            await GetAppsAsync(forceRefresh: false, ct);
        }

        if (!_entriesById.TryGetValue(appId.Trim(), out MacAppEntry? entry))
        {
            return (false, new AppLaunchResponse
            {
                Success = false,
                Message = "La aplicación no se encuentra en el catálogo de macOS."
            });
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/open",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-a");
            psi.ArgumentList.Add(entry.BundlePath);

            Process.Start(psi);
            return (true, new AppLaunchResponse
            {
                Success = true,
                Message = $"Abriendo '{entry.Name}' en tu Mac."
            });
        }
        catch (Exception ex)
        {
            return (true, new AppLaunchResponse
            {
                Success = false,
                Message = $"Error al iniciar '{entry.Name}': {ex.Message}"
            });
        }
    }

    private static List<MacAppEntry> ScanMacApplications()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return [];
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        (string Path, string Category)[] roots =
        [
            ("/Applications", "Aplicaciones"),
            (Path.Combine(home, "Applications"), "Usuario"),
            ("/System/Applications", "macOS"),
            ("/System/Applications/Utilities", "Utilidades")
        ];

        var byNormName = new Dictionary<string, MacAppEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rootDir, defaultCategory) in roots)
        {
            if (!Directory.Exists(rootDir))
            {
                continue;
            }

            foreach (string bundlePath in EnumerateAppBundles(rootDir, maxDepth: 2))
            {
                try
                {
                    string fallbackName = Path.GetFileNameWithoutExtension(bundlePath).Trim();
                    if (string.IsNullOrWhiteSpace(fallbackName) || IsExcludedBundleName(fallbackName))
                    {
                        continue;
                    }

                    var (displayName, icnsPath) = InspectAppBundle(bundlePath, fallbackName);
                    string finalName = string.IsNullOrWhiteSpace(displayName) ? fallbackName : displayName.Trim();

                    string normKey = finalName.ToLowerInvariant();
                    if (byNormName.ContainsKey(normKey))
                    {
                        continue;
                    }

                    string id = ComputeDeterministicId($"macapp:{bundlePath.ToLowerInvariant()}");
                    byNormName[normKey] = new MacAppEntry
                    {
                        Id = id,
                        Name = finalName,
                        Category = defaultCategory,
                        BundlePath = bundlePath,
                        IcnsPath = icnsPath
                    };
                }
                catch
                {
                    // Skip unreadable bundle
                }
            }
        }

        return byNormName.Values
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static IEnumerable<string> EnumerateAppBundles(string directory, int maxDepth)
    {
        if (maxDepth < 0)
        {
            yield break;
        }

        string[] subDirs;
        try
        {
            subDirs = Directory.GetDirectories(directory);
        }
        catch
        {
            yield break;
        }

        foreach (string sub in subDirs)
        {
            if (sub.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            {
                yield return sub;
            }
            else if (maxDepth > 0 && !Path.GetFileName(sub).StartsWith('.'))
            {
                foreach (string nested in EnumerateAppBundles(sub, maxDepth - 1))
                {
                    yield return nested;
                }
            }
        }
    }

    private static (string DisplayName, string? IcnsPath) InspectAppBundle(string bundlePath, string fallbackName)
    {
        string contentsDir = Path.Combine(bundlePath, "Contents");
        string resourcesDir = Path.Combine(contentsDir, "Resources");
        string plistPath = Path.Combine(contentsDir, "Info.plist");

        string displayName = fallbackName;
        string? iconFileName = null;

        if (File.Exists(plistPath))
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "/usr/bin/plutil",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("-convert");
                psi.ArgumentList.Add("json");
                psi.ArgumentList.Add("-o");
                psi.ArgumentList.Add("-");
                psi.ArgumentList.Add(plistPath);

                using Process? p = Process.Start(psi);
                if (p is not null)
                {
                    string jsonOut = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(1200);
                    if (p.ExitCode == 0 && !string.IsNullOrWhiteSpace(jsonOut))
                    {
                        using JsonDocument doc = JsonDocument.Parse(jsonOut);
                        JsonElement root = doc.RootElement;

                        if (TryGetString(root, "CFBundleDisplayName", out string disp) && !string.IsNullOrWhiteSpace(disp))
                        {
                            displayName = disp;
                        }
                        else if (TryGetString(root, "CFBundleName", out string bName) && !string.IsNullOrWhiteSpace(bName))
                        {
                            displayName = bName;
                        }

                        if (TryGetString(root, "CFBundleIconFile", out string icf) && !string.IsNullOrWhiteSpace(icf))
                        {
                            iconFileName = icf;
                        }
                        else if (TryGetString(root, "CFBundleIconName", out string icn) && !string.IsNullOrWhiteSpace(icn))
                        {
                            iconFileName = icn;
                        }
                    }
                }
            }
            catch
            {
                // Fallback to filename & first .icns
            }
        }

        string? resolvedIcns = null;
        if (Directory.Exists(resourcesDir))
        {
            if (!string.IsNullOrWhiteSpace(iconFileName))
            {
                string withExt = iconFileName.EndsWith(".icns", StringComparison.OrdinalIgnoreCase)
                    ? iconFileName
                    : iconFileName + ".icns";
                string candidate = Path.Combine(resourcesDir, withExt);
                if (File.Exists(candidate))
                {
                    resolvedIcns = candidate;
                }
            }

            if (resolvedIcns is null)
            {
                try
                {
                    resolvedIcns = Directory.EnumerateFiles(resourcesDir, "*.icns", SearchOption.TopDirectoryOnly)
                        .FirstOrDefault();
                }
                catch
                {
                    resolvedIcns = null;
                }
            }
        }

        return (displayName, resolvedIcns);
    }

    private static async Task<byte[]?> ConvertIcnsToPngBytesAsync(string icnsPath, CancellationToken ct)
    {
        if (!OperatingSystem.IsMacOS() || !File.Exists(icnsPath))
        {
            return null;
        }

        string tempPng = Path.Combine(Path.GetTempPath(), $"pccontrol_icon_{Guid.NewGuid():N}.png");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/sips",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add("format");
            psi.ArgumentList.Add("png");
            psi.ArgumentList.Add("-z");
            psi.ArgumentList.Add("64");
            psi.ArgumentList.Add("64");
            psi.ArgumentList.Add(icnsPath);
            psi.ArgumentList.Add("--out");
            psi.ArgumentList.Add(tempPng);

            using Process? p = Process.Start(psi);
            if (p is null)
            {
                return null;
            }

            await p.WaitForExitAsync(ct);
            if (File.Exists(tempPng))
            {
                return await File.ReadAllBytesAsync(tempPng, ct);
            }
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(tempPng))
                {
                    File.Delete(tempPng);
                }
            }
            catch
            {
                // Ignore temp cleanup
            }
        }
    }

    private static bool IsExcludedBundleName(string name)
    {
        string lower = name.ToLowerInvariant();
        return lower.Contains("uninstall", StringComparison.Ordinal) ||
               lower.Contains("desinstalar", StringComparison.Ordinal) ||
               lower.Contains("updater", StringComparison.Ordinal) ||
               lower.Contains("helper", StringComparison.Ordinal);
    }

    private static bool TryGetString(JsonElement root, string prop, out string val)
    {
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty(prop, out JsonElement el) &&
            el.ValueKind == JsonValueKind.String)
        {
            val = el.GetString() ?? string.Empty;
            return true;
        }
        val = string.Empty;
        return false;
    }

    private static string ComputeDeterministicId(string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }
}
