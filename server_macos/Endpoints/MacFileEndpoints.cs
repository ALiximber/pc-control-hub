using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using MacControlServer.Models;
using MacControlServer.Services;

namespace MacControlServer.Endpoints;

public static class MacFileEndpoints
{
    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = new();

    public static void MapMacFileEndpoints(this WebApplication app)
    {
        app.MapPost("/api/files/upload", HandleUploadAsync)
           .DisableAntiforgery();

        app.MapGet("/api/files/roots", (MacFileBrowseService browseService) =>
            Results.Ok(browseService.GetRoots()));

        app.MapGet("/api/files/list", (string? path, MacFileBrowseService browseService) =>
        {
            var (status, data, error) = browseService.ListDirectory(path);
            return status switch
            {
                BrowseResultStatus.Ok => Results.Ok(data),
                BrowseResultStatus.BadRequest => Results.BadRequest(new HttpErrorResponse
                {
                    Error = "INVALID_PATH",
                    Message = error
                }),
                BrowseResultStatus.Forbidden => Results.Json(
                    new HttpErrorResponse
                    {
                        Error = "ACCESS_DENIED",
                        Message = error
                    },
                    statusCode: StatusCodes.Status403Forbidden),
                BrowseResultStatus.NotFound => Results.NotFound(new HttpErrorResponse
                {
                    Error = "DIRECTORY_NOT_FOUND",
                    Message = error
                }),
                _ => Results.Json(
                    new HttpErrorResponse
                    {
                        Error = "BROWSE_ERROR",
                        Message = error
                    },
                    statusCode: StatusCodes.Status500InternalServerError)
            };
        });

        app.MapGet("/api/files/download", (string? path, MacFileBrowseService browseService) =>
        {
            var (status, fileInfo, stream, error) = browseService.OpenFileForDownload(path);
            if (status != BrowseResultStatus.Ok || fileInfo is null || stream is null)
            {
                return status switch
                {
                    BrowseResultStatus.BadRequest => Results.BadRequest(new HttpErrorResponse
                    {
                        Error = "INVALID_PATH",
                        Message = error
                    }),
                    BrowseResultStatus.Forbidden => Results.Json(
                        new HttpErrorResponse
                        {
                            Error = "ACCESS_DENIED",
                            Message = error
                        },
                        statusCode: StatusCodes.Status403Forbidden),
                    BrowseResultStatus.NotFound => Results.NotFound(new HttpErrorResponse
                    {
                        Error = "FILE_NOT_FOUND",
                        Message = error
                    }),
                    _ => Results.Json(
                        new HttpErrorResponse
                        {
                            Error = "DOWNLOAD_ERROR",
                            Message = error
                        },
                        statusCode: StatusCodes.Status500InternalServerError)
                };
            }

            if (!ContentTypeProvider.TryGetContentType(fileInfo.Name, out string? contentType))
            {
                contentType = "application/octet-stream";
            }

            return Results.File(
                fileStream: stream,
                contentType: contentType,
                fileDownloadName: fileInfo.Name,
                lastModified: fileInfo.LastWriteTimeUtc,
                enableRangeProcessing: true);
        });
    }

    private static async Task<IResult> HandleUploadAsync(
        HttpContext context,
        ConfigProvider configProvider,
        CancellationToken ct)
    {
        long maxBytes = configProvider.Current.MaxUploadBytes;
        var bodySizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodySizeFeature is { IsReadOnly: false })
        {
            bodySizeFeature.MaxRequestBodySize = maxBytes;
        }

        if (context.Request.ContentLength.HasValue && context.Request.ContentLength.Value > maxBytes)
        {
            return Results.Json(
                new HttpErrorResponse
                {
                    Error = "PAYLOAD_TOO_LARGE",
                    Message = $"El archivo supera el límite máximo permitido ({maxBytes / (1024 * 1024)} MB)."
                },
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        if (string.IsNullOrWhiteSpace(context.Request.ContentType) ||
            !MediaTypeHeaderValue.TryParse(context.Request.ContentType, out MediaTypeHeaderValue? mediaType) ||
            !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new HttpErrorResponse
            {
                Error = "INVALID_CONTENT_TYPE",
                Message = "Se requiere Content-Type: multipart/form-data."
            });
        }

        string boundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(boundary))
        {
            return Results.BadRequest(new HttpErrorResponse
            {
                Error = "MISSING_BOUNDARY",
                Message = "Boundary multipart ausente."
            });
        }

        string targetDirectory = configProvider.GetResolvedUploadDirectory();
        var reader = new MultipartReader(boundary, context.Request.Body);

        MultipartSection? section;
        while ((section = await reader.ReadNextSectionAsync(ct)) is not null)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out ContentDispositionHeaderValue? disposition))
            {
                continue;
            }

            bool isFileSection = disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase)
                && (!string.IsNullOrEmpty(disposition.FileName.Value) || !string.IsNullOrEmpty(disposition.FileNameStar.Value));

            if (!isFileSection)
            {
                continue;
            }

            string rawFileName = disposition.FileNameStar.HasValue
                ? disposition.FileNameStar.Value!
                : (disposition.FileName.Value ?? string.Empty);

            rawFileName = HeaderUtilities.RemoveQuotes(rawFileName).Value ?? string.Empty;
            string safeFileName = SanitizeFileName(rawFileName);
            string destinationPath = ResolveUniqueFilePath(targetDirectory, safeFileName);
            string finalFileName = Path.GetFileName(destinationPath);

            long totalWritten = 0;
            byte[] buffer = new byte[81920];
            bool exceededLimit = false;

            try
            {
                await using (var fileStream = new FileStream(
                    destinationPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true))
                {
                    int read;
                    while ((read = await section.Body.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
                    {
                        totalWritten += read;
                        if (totalWritten > maxBytes)
                        {
                            exceededLimit = true;
                            break;
                        }

                        await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                    }

                    await fileStream.FlushAsync(ct);
                }

                if (exceededLimit)
                {
                    TryDeletePartialFile(destinationPath);
                    return Results.Json(
                        new HttpErrorResponse
                        {
                            Error = "PAYLOAD_TOO_LARGE",
                            Message = $"El archivo supera el límite máximo permitido ({maxBytes / (1024 * 1024)} MB)."
                        },
                        statusCode: StatusCodes.Status413PayloadTooLarge);
                }

                return Results.Ok(new FileUploadResponse
                {
                    Success = true,
                    FileName = finalFileName,
                    SizeBytes = totalWritten,
                    SavedPath = destinationPath
                });
            }
            catch (OperationCanceledException)
            {
                TryDeletePartialFile(destinationPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDeletePartialFile(destinationPath);
                return Results.Json(
                    new HttpErrorResponse
                    {
                        Error = "UPLOAD_IO_ERROR",
                        Message = $"Error al guardar archivo en macOS: {ex.Message}"
                    },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        }

        return Results.BadRequest(new HttpErrorResponse
        {
            Error = "MISSING_FILE_FIELD",
            Message = "No se encontró ningún archivo adjunto."
        });
    }

    private static string SanitizeFileName(string rawName)
    {
        string nameOnly = Path.GetFileName(rawName.Replace('\\', '/')).Trim();
        char[] invalidChars = Path.GetInvalidFileNameChars();

        var chars = nameOnly
            .Select(ch => invalidChars.Contains(ch) || char.IsControl(ch) || ch == ':' ? '_' : ch)
            .ToArray();

        string cleaned = new string(chars).Trim(' ', '.');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = $"archivo_{DateTime.Now:yyyyMMdd_HHmmss}.bin";
        }

        if (cleaned.Length > 200)
        {
            string stem = Path.GetFileNameWithoutExtension(cleaned);
            string ext = Path.GetExtension(cleaned);
            string safeExt = ext.Length <= 20 ? ext : ext[..20];
            cleaned = stem[..Math.Min(stem.Length, 180)] + safeExt;
        }

        return cleaned;
    }

    private static string ResolveUniqueFilePath(string directory, string fileName)
    {
        string fullDirectory = Path.GetFullPath(directory);
        string candidate = Path.GetFullPath(Path.Combine(fullDirectory, fileName));

        if (!candidate.StartsWith(fullDirectory, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Ruta de destino inválida.");
        }

        if (!File.Exists(candidate))
        {
            return candidate;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);

        for (int counter = 1; counter < 10_000; counter++)
        {
            string nextCandidate = Path.GetFullPath(Path.Combine(fullDirectory, $"{stem} ({counter}){ext}"));
            if (!File.Exists(nextCandidate))
            {
                return nextCandidate;
            }
        }

        return Path.GetFullPath(Path.Combine(fullDirectory, $"{stem}_{Guid.NewGuid():N}{ext}"));
    }

    private static void TryDeletePartialFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore
        }
    }
}
