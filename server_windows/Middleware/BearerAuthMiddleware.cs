using PcControlServer.Models;
using PcControlServer.Services;

namespace PcControlServer.Middleware;

public sealed class BearerAuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly PairingService _pairingService;

    public BearerAuthMiddleware(RequestDelegate next, PairingService pairingService)
    {
        _next = next;
        _pairingService = pairingService;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        PathString path = context.Request.Path;

        // Public pairing handshake endpoint (protected by QR pairCode + PC user approval prompt)
        if (path.Equals("/api/pair/request", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        // Localhost-only MJPEG feed for OBS Studio / VLC / local browser
        if (path.Equals("/camera.mjpg", StringComparison.OrdinalIgnoreCase) &&
            context.Connection.RemoteIpAddress is { } remoteIp &&
            System.Net.IPAddress.IsLoopback(remoteIp))
        {
            await _next(context);
            return;
        }

        bool requiresAuth = path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                         || path.StartsWithSegments("/ws", StringComparison.OrdinalIgnoreCase);

        if (!requiresAuth)
        {
            await _next(context);
            return;
        }

        string? candidateToken = ExtractToken(context);
        if (!_pairingService.IsTokenAuthorized(candidateToken))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new HttpErrorResponse
            {
                Error = "UNAUTHORIZED",
                Message = "Invalid or missing bearer token."
            });
            return;
        }

        await _next(context);
    }

    private static string? ExtractToken(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue("Authorization", out var authValues))
        {
            string header = authValues.ToString().Trim();
            const string prefix = "Bearer ";
            if (header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string bearerToken = header[prefix.Length..].Trim();
                if (!string.IsNullOrEmpty(bearerToken))
                {
                    return bearerToken;
                }
            }
        }

        if (context.Request.Path.StartsWithSegments("/ws", StringComparison.OrdinalIgnoreCase)
            && context.Request.Query.TryGetValue("token", out var queryToken))
        {
            string fallback = queryToken.ToString().Trim();
            if (!string.IsNullOrEmpty(fallback))
            {
                return fallback;
            }
        }

        return null;
    }
}
