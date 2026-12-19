using PcControlServer.Models;

namespace PcControlServer.Services;

public enum BrowseResultStatus
{
    Ok,
    BadRequest,
    Forbidden,
    NotFound,
    Error
}

public sealed class FileBrowseService
{
    private static readonly HashSet<string> ExcludedSystemEntries = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN",
        "$WinREAgent",
        "System Volume Information",
        "Config.Msi",
        "Recovery",
        "hiberfil.sys",
        "pagefile.sys",
        "swapfile.sys",
        "DumpStack.log.tmp"
    };

    private readonly ConfigProvider _configProvider;

    public FileBrowseService(ConfigProvider configProvider)
    {
        _configProvider = configProvider;
    }

    public IReadOnlyList<BrowseRootDto> GetRoots()
    {
        AppConfig cfg = _configProvider.Current;
        var roots = new List<BrowseRootDto>();

        if (!cfg.AllowAllDrives)
        {
            foreach (string rawRoot in cfg.AllowedBrowseRoots)
            {
                if (string.IsNullOrWhiteSpace(rawRoot))
                {
                    continue;
                }

                try
                {
                    string expanded = Environment.ExpandEnvironmentVariables(rawRoot.Trim());
                    string full = Path.GetFullPath(expanded);
                    if (Directory.Exists(full))
                    {
                        string label = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar));
                        if (string.IsNullOrWhiteSpace(label))
                        {
                            label = full;
                        }

                        roots.Add(new BrowseRootDto
                        {
                            Name = label,
                            FullPath = full,
                            Kind = "folder"
                        });
                    }
                }
                catch
                {
                    // Ignorar raíz mal formada en config.json
                }
            }

            return roots;
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        (string Label, string Path)[] specialFolders =
        [
            ("Escritorio", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            ("Descargas", Path.Combine(userProfile, "Downloads")),
            ("Documentos", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("Imágenes", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            ("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos))
        ];

        var addedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (label, folderPath) in specialFolders)
        {
            if (!string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath) && addedPaths.Add(folderPath))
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
                if (!drive.IsReady)
                {
                    continue;
                }

                string driveLetter = drive.Name.TrimEnd('\\');
                string vol = drive.VolumeLabel?.Trim() ?? string.Empty;
                string displayName = string.IsNullOrEmpty(vol)
                    ? $"Disco local ({driveLetter})"
                    : $"{vol} ({driveLetter})";

                roots.Add(new BrowseRootDto
                {
                    Name = displayName,
                    FullPath = drive.RootDirectory.FullName,
                    Kind = "drive",
                    FreeBytes = drive.AvailableFreeSpace,
                    TotalBytes = drive.TotalSize
                });
            }
            catch
            {
                // Ignorar unidades inaccesibles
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
            return (BrowseResultStatus.NotFound, null, "La carpeta especificada no existe.");
        }

        var dirInfo = new DirectoryInfo(fullPath);
        List<FileEntryDto> entries = [];

        try
        {
            foreach (FileSystemInfo fsi in dirInfo.EnumerateFileSystemInfos())
            {
                try
                {
                    if (ExcludedSystemEntries.Contains(fsi.Name))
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
                    // Omitir archivo o junction individual protegido por el sistema
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            return (BrowseResultStatus.Forbidden, null, "Acceso denegado: Windows protege el contenido de esta carpeta.");
        }
        catch (Exception ex)
        {
            return (BrowseResultStatus.Error, null, $"No se pudo leer la carpeta: {ex.Message}");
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
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 65536,
                useAsync: true);

            return (BrowseResultStatus.Ok, info, stream, string.Empty);
        }
        catch (UnauthorizedAccessException)
        {
            return (BrowseResultStatus.Forbidden, null, null, "Permiso denegado al intentar leer el archivo.");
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

        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(rawPath.Trim());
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
        if (allowedRoots.Count == 0)
        {
            return false;
        }

        string candidateClean = candidateFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        foreach (string rawRoot in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(rawRoot))
            {
                continue;
            }

            try
            {
                string rootFull = Path.GetFullPath(Environment.ExpandEnvironmentVariables(rawRoot.Trim()))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                if (string.Equals(candidateClean, rootFull, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                string rootPrefix = rootFull + Path.DirectorySeparatorChar;
                if (candidateFullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
                // Ignorar raíz mal formada
            }
        }

        return false;
    }
}
