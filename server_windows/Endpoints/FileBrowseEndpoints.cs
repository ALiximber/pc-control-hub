using Microsoft.AspNetCore.StaticFiles;
using PcControlServer.Models;
using PcControlServer.Services;

namespace PcControlServer.Endpoints;

public static class FileBrowseEndpoints
{
    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = new();

    public static void MapFileBrowseEndpoints(this WebApplication app)
    {
        app.MapGet("/api/files/roots", (FileBrowseService browseService) =>
            Results.Ok(browseService.GetRoots()));

        app.MapGet("/api/files/list", (string? path, FileBrowseService browseService) =>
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

        app.MapGet("/api/files/download", (string? path, FileBrowseService browseService) =>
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
}
