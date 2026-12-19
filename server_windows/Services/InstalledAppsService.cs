using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using PcControlServer.Models;

namespace PcControlServer.Services;

public sealed class InstalledAppsService
{
    private enum AppLaunchKind
    {
        ShortcutOrExe,
        ShellAppsFolder
    }

    private sealed class IndexedAppEntry
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public required string Category { get; init; }
        public required AppLaunchKind LaunchKind { get; init; }
        public required string LaunchTarget { get; init; }
        public required string IconParsingName { get; init; }
        public string? FallbackIconFilePath { get; init; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;

        public SIZE(int cx, int cy)
        {
            this.cx = cx;
            this.cy = cy;
        }
    }

    [Flags]
    private enum SIIGBF : int
    {
        SIIGBF_RESIZETOFIT = 0x00,
        SIIGBF_BIGGERSIZEOK = 0x01,
        SIIGBF_MEMORYONLY = 0x02,
        SIIGBF_ICONONLY = 0x04,
        SIIGBF_THUMBNAILONLY = 0x08,
        SIIGBF_INCACHEONLY = 0x10
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage([In, MarshalAs(UnmanagedType.Struct)] SIZE size, [In] SIIGBF flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? ppv);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetObject(IntPtr hObject, int nCount, ref BITMAP lpObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbmp,
        uint uStartScan,
        uint cScanLines,
        [Out] byte[] lpvBits,
        ref BITMAPINFO lpbi,
        uint uUsage);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    private static readonly string[] NoiseKeywords =
    [
        "uninstall", "desinstalar", "uninst", "quitar ",
        "readme", "leeme", "léeme", "read me",
        "documentation", "documentación", "documentacion",
        "release notes", "changelog", "license", "licencia",
        "manual", "help", "ayuda", "website", "web site",
        "visit ", "visitar ", "faq", "support", "soporte"
    ];

    private static readonly string[] ExcludedTargetExtensions =
    [
        ".url", ".htm", ".html", ".txt", ".rtf", ".md", ".pdf", ".chm", ".hlp", ".ini", ".log"
    ];

    private readonly SemaphoreSlim _catalogLock = new(1, 1);
    private Dictionary<string, IndexedAppEntry> _entriesById = new(StringComparer.OrdinalIgnoreCase);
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

            var scanned = await RunOnStaAsync(ScanAllAppsOnSta);
            var newMap = new Dictionary<string, IndexedAppEntry>(scanned.Count, StringComparer.OrdinalIgnoreCase);
            var newDtos = new List<InstalledAppDto>(scanned.Count);

            foreach (IndexedAppEntry entry in scanned)
            {
                newMap[entry.Id] = entry;
                newDtos.Add(new InstalledAppDto
                {
                    Id = entry.Id,
                    Name = entry.Name,
                    Category = entry.Category,
                    HasIcon = true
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
        if (_iconCache.TryGetValue(cleanId, out byte[]? cachedBytes))
        {
            return cachedBytes;
        }

        if (!_entriesById.TryGetValue(cleanId, out IndexedAppEntry? entry))
        {
            return null;
        }

        byte[]? extracted = await RunOnStaAsync(() => ExtractIconPngOnSta(entry));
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

        if (!_entriesById.TryGetValue(appId.Trim(), out IndexedAppEntry? entry))
        {
            return (false, new AppLaunchResponse
            {
                Success = false,
                Message = "La aplicación solicitada no existe en el catálogo del servidor."
            });
        }

        try
        {
            if (entry.LaunchKind == AppLaunchKind.ShellAppsFolder)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"shell:AppsFolder\\{entry.LaunchTarget}",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = entry.LaunchTarget,
                    UseShellExecute = true
                });
            }

            return (true, new AppLaunchResponse
            {
                Success = true,
                Message = $"Abriendo '{entry.Name}' en Windows."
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

    private static List<IndexedAppEntry> ScanAllAppsOnSta()
    {
        var byNormalizedName = new Dictionary<string, IndexedAppEntry>(StringComparer.OrdinalIgnoreCase);

        // 1. Escanear accesos directos (.lnk) en Start Menu global y del usuario
        string[] startMenuRoots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
        ];

        dynamic? wshShell = null;
        try
        {
            Type? wshType = Type.GetTypeFromProgID("WScript.Shell");
            if (wshType is not null)
            {
                wshShell = Activator.CreateInstance(wshType);
            }
        }
        catch
        {
            wshShell = null;
        }

        var visitedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in startMenuRoots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root) || !visitedDirs.Add(root))
            {
                continue;
            }

            SearchOption opt = root.EndsWith("Programs", StringComparison.OrdinalIgnoreCase)
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            IEnumerable<string> lnkFiles;
            try
            {
                lnkFiles = Directory.EnumerateFiles(root, "*.lnk", opt);
            }
            catch
            {
                continue;
            }

            foreach (string lnkPath in lnkFiles)
            {
                try
                {
                    string displayName = Path.GetFileNameWithoutExtension(lnkPath).Trim();
                    if (string.IsNullOrWhiteSpace(displayName) || IsNoisyName(displayName))
                    {
                        continue;
                    }

                    string? parentDirName = Path.GetFileName(Path.GetDirectoryName(lnkPath));
                    if (!string.IsNullOrEmpty(parentDirName) && IsNoisyFolder(parentDirName))
                    {
                        continue;
                    }

                    string? resolvedTarget = null;
                    if (wshShell is not null)
                    {
                        try
                        {
                            dynamic shortcut = wshShell.CreateShortcut(lnkPath);
                            string? targetPath = shortcut.TargetPath as string;
                            string? arguments = shortcut.Arguments as string;

                            if (!string.IsNullOrWhiteSpace(targetPath))
                            {
                                string expandedTarget = Environment.ExpandEnvironmentVariables(targetPath.Trim());
                                string targetExt = Path.GetExtension(expandedTarget).ToLowerInvariant();
                                string targetFileName = Path.GetFileName(expandedTarget);

                                if (ExcludedTargetExtensions.Contains(targetExt) || IsNoisyExecutable(targetFileName))
                                {
                                    continue;
                                }

                                if (Path.IsPathRooted(expandedTarget) &&
                                    !File.Exists(expandedTarget) &&
                                    !Directory.Exists(expandedTarget) &&
                                    string.IsNullOrWhiteSpace(arguments))
                                {
                                    // Acceso directo roto
                                    continue;
                                }

                                resolvedTarget = expandedTarget;
                            }
                        }
                        catch
                        {
                            // Conservar .lnk anunciado (ej. apps MSI como Office)
                        }
                    }

                    string normKey = NormalizeNameKey(displayName);
                    if (byNormalizedName.ContainsKey(normKey))
                    {
                        continue;
                    }

                    string category = string.IsNullOrWhiteSpace(parentDirName) ||
                                      parentDirName.Equals("Programs", StringComparison.OrdinalIgnoreCase) ||
                                      parentDirName.Equals("Start Menu", StringComparison.OrdinalIgnoreCase)
                        ? "Escritorio"
                        : parentDirName.Trim();

                    string id = ComputeDeterministicId($"lnk:{lnkPath.ToLowerInvariant()}");
                    byNormalizedName[normKey] = new IndexedAppEntry
                    {
                        Id = id,
                        Name = displayName,
                        Category = category,
                        LaunchKind = AppLaunchKind.ShortcutOrExe,
                        LaunchTarget = lnkPath,
                        IconParsingName = lnkPath,
                        FallbackIconFilePath = resolvedTarget ?? lnkPath
                    };
                }
                catch
                {
                    // Ignorar archivo individual ilegible
                }
            }
        }

        if (wshShell is not null && Marshal.IsComObject(wshShell))
        {
            Marshal.FinalReleaseComObject(wshShell);
        }

        // 2. Enumerar shell:AppsFolder (captura todas las apps UWP / Microsoft Store y apps modernas)
        try
        {
            Type? shellAppType = Type.GetTypeFromProgID("Shell.Application");
            if (shellAppType is not null)
            {
                dynamic? shellApp = Activator.CreateInstance(shellAppType);
                if (shellApp is not null)
                {
                    try
                    {
                        dynamic? appsFolder = shellApp.NameSpace("shell:AppsFolder");
                        if (appsFolder is not null)
                        {
                            dynamic items = appsFolder.Items();
                            int count = (int)items.Count;
                            for (int i = 0; i < count; i++)
                            {
                                try
                                {
                                    dynamic item = items.Item(i);
                                    string? name = (item.Name as string)?.Trim();
                                    string? aumid = (item.Path as string)?.Trim();

                                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(aumid))
                                    {
                                        continue;
                                    }

                                    if (IsNoisyName(name) || IsNoisyExecutable(aumid))
                                    {
                                        continue;
                                    }

                                    string ext = Path.GetExtension(aumid).ToLowerInvariant();
                                    if (ExcludedTargetExtensions.Contains(ext))
                                    {
                                        continue;
                                    }

                                    string normKey = NormalizeNameKey(name);
                                    if (byNormalizedName.ContainsKey(normKey))
                                    {
                                        continue;
                                    }

                                    bool isModernApp = aumid.Contains('!') || !aumid.Contains('\\');
                                    string category = isModernApp ? "Windows / Store" : "Aplicaciones";
                                    string id = ComputeDeterministicId($"aumid:{aumid.ToLowerInvariant()}");

                                    byNormalizedName[normKey] = new IndexedAppEntry
                                    {
                                        Id = id,
                                        Name = name,
                                        Category = category,
                                        LaunchKind = AppLaunchKind.ShellAppsFolder,
                                        LaunchTarget = aumid,
                                        IconParsingName = $"shell:AppsFolder\\{aumid}",
                                        FallbackIconFilePath = File.Exists(aumid) ? aumid : null
                                    };
                                }
                                catch
                                {
                                    // Ignorar entrada individual de Shell
                                }
                            }
                        }
                    }
                    finally
                    {
                        if (Marshal.IsComObject(shellApp))
                        {
                            Marshal.FinalReleaseComObject(shellApp);
                        }
                    }
                }
            }
        }
        catch
        {
            // Continuar con lo recolectado del menú Inicio si Shell COM fallara
        }

        return byNormalizedName.Values
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static byte[]? ExtractIconPngOnSta(IndexedAppEntry entry)
    {
        // Intento 1: IShellItemImageFactory (soporta .lnk, .exe y shell:AppsFolder\<AUMID> UWP con transparencia alfa)
        byte[]? shellPng = TryExtractViaShellImageFactory(entry.IconParsingName);
        if (shellPng is { Length: > 0 })
        {
            return shellPng;
        }

        if (!string.IsNullOrWhiteSpace(entry.FallbackIconFilePath) &&
            !string.Equals(entry.FallbackIconFilePath, entry.IconParsingName, StringComparison.OrdinalIgnoreCase))
        {
            shellPng = TryExtractViaShellImageFactory(entry.FallbackIconFilePath);
            if (shellPng is { Length: > 0 })
            {
                return shellPng;
            }
        }

        // Intento 2: Icon.ExtractAssociatedIcon sobre archivo físico
        string? candidatePath = File.Exists(entry.FallbackIconFilePath)
            ? entry.FallbackIconFilePath
            : (File.Exists(entry.LaunchTarget) ? entry.LaunchTarget : null);

        if (!string.IsNullOrWhiteSpace(candidatePath))
        {
            try
            {
                using Icon? icon = Icon.ExtractAssociatedIcon(candidatePath);
                if (icon is not null)
                {
                    using Bitmap rawBmp = icon.ToBitmap();
                    return EncodeResizedPng(rawBmp, 64);
                }
            }
            catch
            {
                // Ignorar y devolver null (404 controlado)
            }
        }

        return null;
    }

    private static byte[]? TryExtractViaShellImageFactory(string parsingName)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            int hr = SHCreateItemFromParsingName(
                parsingName,
                IntPtr.Zero,
                typeof(IShellItemImageFactory).GUID,
                out factory);

            if (hr != 0 || factory is null)
            {
                return null;
            }

            int imgHr = factory.GetImage(
                new SIZE(64, 64),
                SIIGBF.SIIGBF_ICONONLY | SIIGBF.SIIGBF_BIGGERSIZEOK,
                out hBitmap);

            if (imgHr != 0 || hBitmap == IntPtr.Zero)
            {
                imgHr = factory.GetImage(
                    new SIZE(64, 64),
                    SIIGBF.SIIGBF_RESIZETOFIT,
                    out hBitmap);
            }

            if (imgHr != 0 || hBitmap == IntPtr.Zero)
            {
                return null;
            }

            using Bitmap? argb = ConvertHBitmapToArgbBitmap(hBitmap);
            if (argb is null)
            {
                return null;
            }

            return EncodeResizedPng(argb, 64);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
            {
                DeleteObject(hBitmap);
            }

            if (factory is not null && Marshal.IsComObject(factory))
            {
                Marshal.FinalReleaseComObject(factory);
            }
        }
    }

    private static Bitmap? ConvertHBitmapToArgbBitmap(IntPtr hBitmap)
    {
        var bmpInfo = new BITMAP();
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), ref bmpInfo) == 0 ||
            bmpInfo.bmWidth <= 0 || bmpInfo.bmHeight <= 0)
        {
            return null;
        }

        int width = bmpInfo.bmWidth;
        int height = Math.Abs(bmpInfo.bmHeight);

        if (bmpInfo.bmBitsPixel == 32)
        {
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // Top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            byte[] pixels = new byte[width * height * 4];
            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                int lines = GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref bmi, 0);
                if (lines > 0)
                {
                    var result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                    BitmapData data = result.LockBits(
                        new Rectangle(0, 0, width, height),
                        ImageLockMode.WriteOnly,
                        PixelFormat.Format32bppArgb);
                    try
                    {
                        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                    }
                    finally
                    {
                        result.UnlockBits(data);
                    }
                    return result;
                }
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }
        }

        return Image.FromHbitmap(hBitmap);
    }

    private static byte[] EncodeResizedPng(Bitmap source, int targetSize)
    {
        using var canvas = new Bitmap(targetSize, targetSize, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float scale = Math.Min((float)targetSize / source.Width, (float)targetSize / source.Height);
            int drawW = Math.Max(1, (int)Math.Round(source.Width * scale));
            int drawH = Math.Max(1, (int)Math.Round(source.Height * scale));
            int offsetX = (targetSize - drawW) / 2;
            int offsetY = (targetSize - drawH) / 2;

            g.DrawImage(source, new Rectangle(offsetX, offsetY, drawW, drawH));
        }

        using var ms = new MemoryStream();
        canvas.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static bool IsNoisyName(string name)
    {
        string lower = name.ToLowerInvariant();
        foreach (string kw in NoiseKeywords)
        {
            if (lower.Contains(kw, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsNoisyFolder(string folderName)
    {
        string lower = folderName.ToLowerInvariant();
        return lower.Contains("uninstall", StringComparison.Ordinal) ||
               lower.Contains("desinstalar", StringComparison.Ordinal) ||
               lower.Equals("startup", StringComparison.Ordinal) ||
               lower.Equals("inicio", StringComparison.Ordinal);
    }

    private static bool IsNoisyExecutable(string fileNameOrAumid)
    {
        string lower = fileNameOrAumid.ToLowerInvariant();
        return lower.Contains("unins0", StringComparison.Ordinal) ||
               lower.Contains("uninstall", StringComparison.Ordinal) ||
               lower.Contains("uninst.exe", StringComparison.Ordinal) ||
               lower.Contains("setup.exe", StringComparison.Ordinal) ||
               lower.Contains("updater.exe", StringComparison.Ordinal);
    }

    private static string NormalizeNameKey(string name)
    {
        var sb = new StringBuilder(name.Length);
        bool prevSpace = false;
        foreach (char ch in name.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevSpace = false;
            }
        }
        return sb.ToString();
    }

    private static string ComputeDeterministicId(string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private static Task<T> RunOnStaAsync<T>(Func<T> action)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                T result = action();
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "PCControlHub-ShellSTA"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
