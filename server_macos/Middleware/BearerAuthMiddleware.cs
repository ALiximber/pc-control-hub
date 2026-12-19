using System.Security.Cryptography;
using System.Text;
using MacControlServer.Models;

namespace MacControlServer.Middleware;

public sealed class BearerAuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ConfigProvider _configProvider;

    public BearerAuthMiddleware(RequestDelegate next, ConfigProvider configProvider)
    {
        _next = next;
        _configProvider = configProvider;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        PathString path = context.Request.Path;
        bool requiresAuth = path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                         || path.StartsWithSegments("/ws", StringComparison.OrdinalIgnoreCase);

        if (!requiresAuth)
        {
            await _next(context);
            return;
        }

        string expectedToken = _configProvider.Current.AuthToken;
        string? candidateToken = ExtractToken(context);

        if (string.IsNullOrEmpty(candidateToken) || !TokensEqual(candidateToken, expectedToken))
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

    private static bool TokensEqual(string candidate, string expected)
    {
        byte[] a = Encoding.UTF8.GetBytes(candidate);
        byte[] b = Encoding.UTF8.GetBytes(expected);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
