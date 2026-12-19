using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using MacControlServer.Endpoints;
using MacControlServer.Middleware;
using MacControlServer.Models;
using MacControlServer.Services;

namespace MacControlServer;

internal static class Program
{
    private static readonly Stopwatch UptimeWatch = Stopwatch.StartNew();

    public static async Task Main(string[] args)
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("[AVISO] MacControlServer está diseñado para ejecutarse en macOS (Apple Silicon / Intel).");
            Console.ResetColor();
        }

        var configProvider = new ConfigProvider();
        int port = configProvider.Current.Port;
        long maxUploadBytes = configProvider.Current.MaxUploadBytes;

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o =>
        {
            o.SingleLine = true;
            o.TimestampFormat = "HH:mm:ss ";
        });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.ListenAnyIP(port);
            kestrel.Limits.MaxRequestBodySize = maxUploadBytes;
        });

        builder.Services.AddSingleton(configProvider);
        builder.Services.AddSingleton<WebSocketConnectionManager>();
        builder.Services.AddSingleton<MacInputService>();
        builder.Services.AddSingleton<MacAudioService>();
        builder.Services.AddSingleton<MacPowerService>();
        builder.Services.AddSingleton<MacMacroService>();
        builder.Services.AddSingleton<MacClipboardService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<MacClipboardService>());
        builder.Services.AddSingleton<MacInstalledAppsService>();
        builder.Services.AddSingleton<MacScreenStreamService>();
        builder.Services.AddSingleton<MacFileBrowseService>();
        builder.Services.AddSingleton<WebSocketDispatcher>();
        builder.Services.AddHostedService<MacTelemetryService>();

        WebApplication app = builder.Build();

        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(25)
        });

        app.UseMiddleware<BearerAuthMiddleware>();

        app.Map("/ws", async (
            HttpContext context,
            WebSocketDispatcher dispatcher,
            IHostApplicationLifetime lifetime) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new HttpErrorResponse
                {
                    Error = "WEBSOCKET_REQUIRED",
                    Message = "Este endpoint requiere una conexión WebSocket."
                });
                return;
            }

            using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
            await dispatcher.HandleConnectionAsync(ws, lifetime.ApplicationStopping);
        });

        app.Map("/ws/screen", async (
            HttpContext context,
            MacScreenStreamService screenService,
            IHostApplicationLifetime lifetime) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new HttpErrorResponse
                {
                    Error = "WEBSOCKET_REQUIRED",
                    Message = "Este endpoint requiere una conexión WebSocket binaria."
                });
                return;
            }

            int monitor = ParseQueryInt(context.Request.Query, "monitor", 0);
            int fps = ParseQueryInt(context.Request.Query, "fps", 20);
            int quality = ParseQueryInt(context.Request.Query, "quality", 60);
            int maxWidth = ParseQueryInt(context.Request.Query, "maxWidth", 1280);

            using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
            await screenService.StreamScreenAsync(ws, monitor, fps, quality, maxWidth, lifetime.ApplicationStopping);
        });

        app.MapGet("/api/health", () => Results.Ok(new HealthResponse
        {
            Status = "ok",
            Hostname = Environment.MachineName,
            Version = "1.1.0-mac",
            UptimeSeconds = (long)UptimeWatch.Elapsed.TotalSeconds
        }));

        app.MapGet("/api/macros", (MacMacroService macroService) =>
            Results.Ok(macroService.GetPublicMacros()));

        app.MapGet("/api/monitors", (MacScreenStreamService screenService) =>
            Results.Ok(screenService.GetMonitors()));

        app.MapGet("/api/apps", async (bool? refresh, MacInstalledAppsService appsService, CancellationToken ct) =>
        {
            IReadOnlyList<InstalledAppDto> apps = await appsService.GetAppsAsync(refresh == true, ct);
            return Results.Ok(apps);
        });

        app.MapGet("/api/apps/{id}/icon", async (
            string id,
            HttpContext httpContext,
            MacInstalledAppsService appsService,
            CancellationToken ct) =>
        {
            byte[]? pngBytes = await appsService.GetAppIconPngAsync(id, ct);
            if (pngBytes is null || pngBytes.Length == 0)
            {
                return Results.NotFound();
            }

            httpContext.Response.Headers.CacheControl = "public, max-age=86400";
            return Results.File(pngBytes, "image/png");
        });

        app.MapPost("/api/apps/launch", async (
            AppLaunchRequest payload,
            MacInstalledAppsService appsService,
            CancellationToken ct) =>
        {
            var (found, response) = await appsService.LaunchAppAsync(payload?.AppId ?? string.Empty, ct);
            return found ? Results.Ok(response) : Results.NotFound(response);
        });

        app.MapGet("/api/clipboard", async (MacClipboardService clipboardService) =>
        {
            string text = await clipboardService.GetTextAsync();
            return Results.Ok(new ClipboardPayload { Text = text });
        });

        app.MapPost("/api/clipboard", async (ClipboardPayload payload, MacClipboardService clipboardService) =>
        {
            string safeText = payload?.Text ?? string.Empty;
            bool ok = await clipboardService.SetTextAsync(safeText);
            if (!ok)
            {
                return Results.Json(
                    new HttpErrorResponse
                    {
                        Error = "CLIPBOARD_WRITE_FAILED",
                        Message = "No fue posible escribir en el portapapeles de macOS."
                    },
                    statusCode: StatusCodes.Status500InternalServerError);
            }

            return Results.Ok(new ClipboardSetResponse
            {
                Success = true,
                Text = safeText
            });
        });

        app.MapMacFileEndpoints();

        // Check macOS Accessibility permission & pre-warm app catalog
        bool accessibilityGranted = MacInputService.PromptAccessibilityIfNeeded();
        var appsSvc = app.Services.GetRequiredService<MacInstalledAppsService>();
        _ = Task.Run(() => appsSvc.GetAppsAsync(forceRefresh: false));

        PrintStartupBanner(configProvider, accessibilityGranted);

        await app.RunAsync();
    }

    private static void PrintStartupBanner(ConfigProvider configProvider, bool accessibilityGranted)
    {
        IReadOnlyList<string> ips = GetLocalIPv4Addresses();
        string ipSummary = ips.Count > 0 ? string.Join(", ", ips) : "Sin red LAN detectada";

        Console.WriteLine("==========================================================");
        Console.WriteLine("   PC Control Hub — Servidor macOS (v1.1.0-mac)");
        Console.WriteLine("==========================================================");
        Console.WriteLine($" Host           : {Environment.MachineName}");
        Console.WriteLine($" IP Local (LAN) : {ipSummary}");
        Console.WriteLine($" Puerto         : {configProvider.Current.Port}");
        Console.WriteLine($" Token Bearer   : {configProvider.Current.AuthToken}");
        Console.WriteLine($" Carpeta Uploads: {configProvider.GetResolvedUploadDirectory()}");
        Console.WriteLine($" Accesibilidad  : {(accessibilityGranted ? "CONCEDIDA" : "PENDIENTE (Actívala en Ajustes del Sistema -> Privacidad -> Accesibilidad)")}");
        Console.WriteLine("==========================================================");
        Console.WriteLine(" Escuchando conexiones desde tu Galaxy S25+... (Ctrl+C para salir)");
    }

    private static IReadOnlyList<string> GetLocalIPv4Addresses()
    {
        List<string> results = [];
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                if (nic.Name.StartsWith("utun", StringComparison.OrdinalIgnoreCase)) continue;

                foreach (UnicastIPAddressInformation ip in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        string addr = ip.Address.ToString();
                        if (!addr.StartsWith("169.254.", StringComparison.Ordinal))
                        {
                            results.Add(addr);
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore
        }
        return results;
    }

    private static int ParseQueryInt(IQueryCollection query, string key, int defaultValue)
    {
        if (query.TryGetValue(key, out var val) && int.TryParse(val.ToString(), out int parsed))
        {
            return parsed;
        }
        return defaultValue;
    }
}
