using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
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
        Console.OutputEncoding = Encoding.UTF8;

        if (!OperatingSystem.IsMacOS())
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("[AVISO] MacControlServer está diseñado para ejecutarse en macOS (Apple Silicon / Intel).");
            Console.ResetColor();
        }

        var configProvider = new ConfigProvider();
        var pairingService = new MacPairingService(configProvider);
        using var tlsManager = new MacTlsCertificateManager(pairingService.PfxPassword);
        pairingService.SetCertificateFingerprint(tlsManager.Sha256Fingerprint);

        int port = configProvider.Current.Port;
        bool useTls = configProvider.Current.UseTls;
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
            kestrel.ListenAnyIP(port, listenOptions =>
            {
                if (useTls)
                {
                    listenOptions.UseHttps(tlsManager.Certificate);
                }
            });
            kestrel.Limits.MaxRequestBodySize = maxUploadBytes;
        });

        builder.Services.AddSingleton(configProvider);
        builder.Services.AddSingleton(pairingService);
        builder.Services.AddSingleton<WebSocketConnectionManager>();
        builder.Services.AddSingleton<MacInputService>();
        builder.Services.AddSingleton<MacAudioService>();
        builder.Services.AddSingleton<MacPowerService>();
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

        app.MapPost("/api/pair/request", async (
            PairRequestDto payload,
            HttpContext httpContext,
            MacPairingService pairingSvc,
            CancellationToken ct) =>
        {
            string remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
            var (statusCode, response) = await pairingSvc.HandlePairRequestAsync(payload ?? new PairRequestDto(), remoteIp, ct);
            return Results.Json(response, statusCode: statusCode);
        });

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

        app.Map("/ws/audio", async (
            HttpContext context,
            IHostApplicationLifetime lifetime) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
            var initMsg = new AudioStreamInitMessage
            {
                Supported = false,
                Message = "Streaming loopback de audio disponible en Windows 10/11 (WASAPI)."
            };
            byte[] jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(initMsg));
            await ws.SendAsync(jsonBytes, WebSocketMessageType.Text, true, lifetime.ApplicationStopping);
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Unsupported on macOS without virtual driver", lifetime.ApplicationStopping);
        });

        app.MapGet("/api/health", () => Results.Ok(new HealthResponse
        {
            Status = "ok",
            Hostname = Environment.MachineName,
            Version = "2.0.0-mac",
            UptimeSeconds = (long)UptimeWatch.Elapsed.TotalSeconds,
            TlsEnabled = useTls
        }));

        app.MapPost("/api/quick-action", async (
            QuickActionRequest payload,
            MacAudioService audioService,
            MacPowerService powerService,
            WebSocketConnectionManager wsManager,
            CancellationToken ct) =>
        {
            string act = (payload?.Action ?? string.Empty).Trim().ToLowerInvariant();
            switch (act)
            {
                case "lock":
                    bool locked = powerService.ExecutePowerAction("lock", out string err);
                    VolumeStateMessage lockVol = audioService.GetVolumeState();
                    return locked
                        ? Results.Ok(new QuickActionResponse
                        {
                            Success = true,
                            Action = act,
                            VolumeLevel = lockVol.Level,
                            IsMuted = lockVol.IsMuted,
                            Message = "Mac bloqueado."
                        })
                        : Results.BadRequest(new QuickActionResponse { Success = false, Action = act, Message = err });

                case "mute":
                case "play_pause":
                case "next":
                case "prev":
                    bool mediaOk = audioService.HandleMediaAction(act);
                    VolumeStateMessage mVol = audioService.GetVolumeState(forceRefresh: true);
                    await wsManager.BroadcastAsync(mVol, ct);
                    return Results.Ok(new QuickActionResponse
                    {
                        Success = mediaOk,
                        Action = act,
                        VolumeLevel = mVol.Level,
                        IsMuted = mVol.IsMuted,
                        Message = $"Acción '{act}' ejecutada."
                    });

                case "vol_up":
                case "vol_down":
                    VolumeStateMessage cur = audioService.GetVolumeState();
                    int delta = act == "vol_up" ? 5 : -5;
                    VolumeStateMessage updated = audioService.SetMasterVolume(Math.Clamp(cur.Level + delta, 0, 100));
                    await wsManager.BroadcastAsync(updated, ct);
                    return Results.Ok(new QuickActionResponse
                    {
                        Success = true,
                        Action = act,
                        VolumeLevel = updated.Level,
                        IsMuted = updated.IsMuted,
                        Message = $"Volumen: {updated.Level}%"
                    });

                default:
                    return Results.BadRequest(new QuickActionResponse
                    {
                        Success = false,
                        Action = act,
                        Message = $"Acción rápida no soportada: '{act}'."
                    });
            }
        });

        app.MapPost("/api/open-url", (OpenUrlRequest payload) =>
        {
            string rawUrl = (payload?.Url ?? string.Empty).Trim();
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return Results.BadRequest(new OpenUrlResponse
                {
                    Success = false,
                    Message = "Solo se permiten enlaces válidos http:// o https://."
                });
            }

            try
            {
                if (OperatingSystem.IsMacOS())
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "/usr/bin/open",
                        UseShellExecute = false
                    };
                    psi.ArgumentList.Add(uri.AbsoluteUri);
                    Process.Start(psi);
                }

                return Results.Ok(new OpenUrlResponse
                {
                    Success = true,
                    Message = $"Abierto en tu Mac: {uri.Host}"
                });
            }
            catch (Exception ex)
            {
                return Results.Json(new OpenUrlResponse
                {
                    Success = false,
                    Message = $"No se pudo abrir el navegador: {ex.Message}"
                }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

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

        bool accessibilityGranted = MacInputService.PromptAccessibilityIfNeeded();
        var appsSvc = app.Services.GetRequiredService<MacInstalledAppsService>();
        _ = Task.Run(() => appsSvc.GetAppsAsync(forceRefresh: false));

        PrintStartupBanner(configProvider, pairingService, tlsManager, accessibilityGranted);

        await app.RunAsync();
    }

    private static void PrintStartupBanner(
        ConfigProvider configProvider,
        MacPairingService pairingService,
        MacTlsCertificateManager tlsManager,
        bool accessibilityGranted)
    {
        IReadOnlyList<string> ips = MacTlsCertificateManager.GetLocalIPv4Addresses()
            .Select(ip => ip.ToString())
            .ToList();
        string ipSummary = ips.Count > 0 ? string.Join(", ", ips) : "Sin red LAN detectada";
        bool tls = configProvider.Current.UseTls;

        Console.WriteLine("==========================================================");
        Console.WriteLine("   PC Control Hub — Servidor macOS (v2.0.0-mac)");
        Console.WriteLine("==========================================================");
        Console.WriteLine($" Host           : {Environment.MachineName}");
        Console.WriteLine($" IP Local (LAN) : {ipSummary}");
        Console.WriteLine($" Puerto         : {configProvider.Current.Port} ({(tls ? "HTTPS / WSS TLS" : "HTTP / WS")})");
        Console.WriteLine($" Huella SHA-256 : {(tls ? tlsManager.Sha256Fingerprint : "Desactivado")}");
        Console.WriteLine($" Token Manual   : {pairingService.MasterToken}");
        Console.WriteLine($" Carpeta Uploads: {configProvider.GetResolvedUploadDirectory()}");
        Console.WriteLine($" Accesibilidad  : {(accessibilityGranted ? "CONCEDIDA" : "PENDIENTE (Ajustes -> Privacidad -> Accesibilidad)")}");
        Console.WriteLine("==========================================================");
        Console.WriteLine(" Escanea este código QR desde la app Android (Monitor):");
        Console.WriteLine();
        Console.WriteLine(pairingService.RenderTerminalAsciiQr());
        Console.WriteLine("==========================================================");
        Console.WriteLine(" Esperando conexiones desde tu Galaxy S25+... (Ctrl+C para salir)");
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
