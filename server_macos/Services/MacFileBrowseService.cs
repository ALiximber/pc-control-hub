using MacControlServer.Models;

namespace MacControlServer.Services;

public enum BrowseResultStatus
{
    Ok,
    BadRequest,
    Forbidden,
    NotFound,
    Error
}

public sealed class MacFileBrowseService
{
    private static readonly HashSet<string> ExcludedEntries = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store",
        ".localized",
        ".Spotlight-V100",
        ".Trashes",
        ".fseventsd",
        ".TemporaryItems"
    };

    private readonly ConfigProvider _configProvider;

    public MacFileBrowseService(ConfigProvider configProvider)
    {
        _configProvider = configProvider;
    }

    public IReadOnlyList<BrowseRootDto> GetRoots()
    {
        AppConfig cfg = _configProvider.Current;
        var roots = new List<BrowseRootDto>();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (!cfg.AllowAllDrives)
        {
            foreach (string rawRoot in cfg.AllowedBrowseRoots)
            {
                if (string.IsNullOrWhiteSpace(rawRoot)) continue;
                try
                {
                    string expanded = ExpandHome(rawRoot.Trim(), home);
                    string full = Path.GetFullPath(expanded);
                    if (Directory.Exists(full))
                    {
                        string label = Path.GetFileName(full.TrimEnd('/'));
                        roots.Add(new BrowseRootDto
                        {
                            Name = string.IsNullOrWhiteSpace(label) ? full : label,
                            FullPath = full,
                            Kind = "folder"
                        });
                    }
                }
                catch
                {
                    // Skip invalid entry
                }
            }
            return roots;
        }

        (string Label, string Path)[] macFolders =
        [
            ("Escritorio", Path.Combine(home, "Desktop")),
            ("Descargas", Path.Combine(home, "Downloads")),
            ("Documentos", Path.Combine(home, "Documents")),
            ("Imágenes", Path.Combine(home, "Pictures")),
            ("Películas", Path.Combine(home, "Movies")),
            ("Inicio (~)", home)
        ];

        foreach (var (label, folderPath) in macFolders)
        {
            if (Directory.Exists(folderPath))
            {
                roots.Add(new BrowseRootDto
                {
                    Name = label,
                    FullPath = folderPath,
                    Kind = "folder"
                });
            }
        }

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;

                string mountPath = drive.RootDirectory.FullName;
                if (mountPath.StartsWith("/System/Volumes/", StringComparison.Ordinal) &&
                    !mountPath.Equals("/System/Volumes/Data", StringComparison.Ordinal))
                {
                    continue;
                }

                if (mountPath.Equals("/System/Volumes/Data", StringComparison.Ordinal))
                {
                    continue;
                }

                string displayName = mountPath == "/"
                    ? "Macintosh HD (/)"
                    : Path.GetFileName(mountPath.TrimEnd('/'));

                roots.Add(new BrowseRootDto
                {
                    Name = displayName,
                    FullPath = mountPath,
                    Kind = "drive",
                    FreeBytes = drive.AvailableFreeSpace,
                    TotalBytes = drive.TotalSize
                });
            }
            catch
            {
                // Ignore pseudo-mounts
            }
        }

        return roots;
    }

    public (BrowseResultStatus Status, DirectoryListingDto? Data, string ErrorMessage) ListDirectory(string? rawPath)
    {
        var validation = ValidateAndNormalizePath(rawPath, out string fullPath);
        if (validation.Status != BrowseResultStatus.Ok)
        {
            return (validation.Status, null, validation.Message);
        }

        if (!Directory.Exists(fullPath))
        {
            return (BrowseResultStatus.NotFound, null, "La carpeta especificada no existe en macOS.");
        }

        var dirInfo = new DirectoryInfo(fullPath);
        List<FileEntryDto> entries = [];

        try
        {
            foreach (FileSystemInfo fsi in dirInfo.EnumerateFileSystemInfos())
            {
                try
                {
                    if (ExcludedEntries.Contains(fsi.Name))
                    {
                        continue;
                    }

                    bool isDir = (fsi.Attributes & FileAttributes.Directory) != 0;
                    long size = 0;
                    string ext = string.Empty;

                    if (!isDir && fsi is FileInfo fi)
                    {
                        size = fi.Length;
                        ext = fi.Extension.ToLowerInvariant();
                    }

                    entries.Add(new FileEntryDto
                    {
                        Name = fsi.Name,
                        FullPath = fsi.FullName,
                        IsDirectory = isDir,
                        SizeBytes = size,
                        LastModifiedUtc = fsi.LastWriteTimeUtc,
                        Extension = ext
                    });
                }
                catch
                {
                    // Skip unreadable entry
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            return (BrowseResultStatus.Forbidden, null, "Permiso denegado por macOS TCC para esta carpeta (concede Acceso a archivos/Disco completo si es necesario).");
        }
        catch (Exception ex)
        {
            return (BrowseResultStatus.Error, null, $"Error al listar carpeta: {ex.Message}");
        }

        List<FileEntryDto> sorted = entries
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        string? parentPath = dirInfo.Parent?.FullName;
        if (parentPath is not null && !_configProvider.Current.AllowAllDrives)
        {
            if (!IsPathAllowed(parentPath, _configProvider.Current.AllowedBrowseRoots))
            {
                parentPath = null;
            }
        }

        return (BrowseResultStatus.Ok, new DirectoryListingDto
        {
            CurrentPath = dirInfo.FullName,
            ParentPath = parentPath,
            Entries = sorted
        }, string.Empty);
    }

    public (BrowseResultStatus Status, FileInfo? FileInfo, FileStream? Stream, string ErrorMessage) OpenFileForDownload(string? rawPath)
    {
        var validation = ValidateAndNormalizePath(rawPath, out string fullPath);
        if (validation.Status != BrowseResultStatus.Ok)
        {
            return (validation.Status, null, null, validation.Message);
        }

        if (!File.Exists(fullPath))
        {
            return (BrowseResultStatus.NotFound, null, null, "El archivo solicitado no existe.");
        }

        try
        {
            var info = new FileInfo(fullPath);
            var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 65536,
                useAsync: true);

            return (BrowseResultStatus.Ok, info, stream, string.Empty);
        }
        catch (UnauthorizedAccessException)
        {
            return (BrowseResultStatus.Forbidden, null, null, "Permiso denegado al leer el archivo en macOS.");
        }
        catch (Exception ex)
        {
            return (BrowseResultStatus.Error, null, null, $"Error al abrir el archivo: {ex.Message}");
        }
    }

    private (BrowseResultStatus Status, string Message) ValidateAndNormalizePath(string? rawPath, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return (BrowseResultStatus.BadRequest, "El parámetro 'path' es obligatorio.");
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        try
        {
            string expanded = ExpandHome(rawPath.Trim(), home);
            normalizedPath = Path.GetFullPath(expanded);
        }
        catch
        {
            return (BrowseResultStatus.BadRequest, "Formato de ruta inválido.");
        }

        AppConfig cfg = _configProvider.Current;
        if (!cfg.AllowAllDrives && !IsPathAllowed(normalizedPath, cfg.AllowedBrowseRoots))
        {
            return (BrowseResultStatus.Forbidden, "Ruta fuera de las carpetas permitidas en config.json.");
        }

        return (BrowseResultStatus.Ok, string.Empty);
    }

    private static bool IsPathAllowed(string candidateFullPath, IReadOnlyList<string> allowedRoots)
    {
        if (allowedRoots.Count == 0) return false;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string candidateClean = candidateFullPath.TrimEnd('/');

        foreach (string rawRoot in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(rawRoot)) continue;
            try
            {
                string rootFull = Path.GetFullPath(ExpandHome(rawRoot.Trim(), home)).TrimEnd('/');
                if (string.Equals(candidateClean, rootFull, StringComparison.Ordinal))
                {
                    return true;
                }
                if (candidateFullPath.StartsWith(rootFull + "/", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore invalid root
            }
        }
        return false;
    }

    private static string ExpandHome(string path, string home)
    {
        if (path == "~") return home;
        if (path.StartsWith("~/", StringComparison.Ordinal))
        {
            return Path.Combine(home, path[2..]);
        }
        return Environment.ExpandEnvironmentVariables(path);
    }
}
