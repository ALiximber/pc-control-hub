using System.Diagnostics;
using System.Net.WebSockets;
using PcControlServer.Endpoints;
using PcControlServer.Middleware;
using PcControlServer.Models;
using PcControlServer.Services;
using PcControlServer.Tray;

namespace PcControlServer;

internal static class Program
{
    private static readonly Stopwatch UptimeWatch = Stopwatch.StartNew();

    [STAThread]
    public static void Main(string[] args)
    {
        using var singleInstanceMutex = new Mutex(
            initiallyOwned: true,
            name: @"Local\PCControlHub_Win10Server_Mutex",
            createdNew: out bool isNewInstance);

        if (!isNewInstance)
        {
            MessageBox.Show(
                "PC Control Hub ya se está ejecutando en la bandeja del sistema (junto al reloj de Windows).",
                "PC Control Hub",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var configProvider = new ConfigProvider();
        var pairingService = new PairingService(configProvider);
        var tlsManager = new TlsCertificateManager(pairingService.PfxPassword);
        pairingService.SetCertificateFingerprint(tlsManager.Sha256Fingerprint);

        int port = configProvider.Current.Port;
        int localMjpegPort = port < 65535 ? port + 1 : 5051;
        bool useTls = configProvider.Current.UseTls;
        long maxUploadBytes = configProvider.Current.MaxUploadBytes;

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Logging.ClearProviders();
        builder.Logging.AddDebug();

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.ListenAnyIP(port, listenOptions =>
            {
                if (useTls)
                {
                    listenOptions.UseHttps(tlsManager.Certificate);
                }
            });
            // Localhost-only HTTP feed for OBS Studio / VLC MJPEG webcam ingestion
            kestrel.ListenLocalhost(localMjpegPort);
            kestrel.Limits.MaxRequestBodySize = maxUploadBytes;
        });

        builder.Services.AddSingleton(configProvider);
        builder.Services.AddSingleton(pairingService);
        builder.Services.AddSingleton(tlsManager);
        builder.Services.AddSingleton<WebSocketConnectionManager>();
        builder.Services.AddSingleton<InputService>();
        builder.Services.AddSingleton<AudioService>();
        builder.Services.AddSingleton<PcAudioStreamService>();
        builder.Services.AddSingleton<VirtualCameraBridge>();
        builder.Services.AddSingleton<PhoneCameraService>();
        builder.Services.AddSingleton<PhoneMicService>();
        builder.Services.AddSingleton<PowerService>();
        builder.Services.AddSingleton<ClipboardService>();
        builder.Services.AddSingleton<InstalledAppsService>();
        builder.Services.AddSingleton<ScreenStreamService>();
        builder.Services.AddSingleton<FileBrowseService>();
        builder.Services.AddSingleton<WebSocketDispatcher>();
        builder.Services.AddHostedService<TelemetryService>();

        WebApplication app = builder.Build();

        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(25)
        });

        app.UseMiddleware<BearerAuthMiddleware>();

        app.MapPost("/api/pair/request", async (
            PairRequestDto payload,
            HttpContext httpContext,
            PairingService pairingSvc,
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
            ScreenStreamService screenService,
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

            string codec = context.Request.Query.TryGetValue("codec", out var codecVal)
                ? codecVal.ToString()
                : "h264";
            int monitor = ParseQueryInt(context.Request.Query, "monitor", 0);
            int fps = ParseQueryInt(context.Request.Query, "fps", 60);
            int bitrateKbps = ParseQueryInt(context.Request.Query, "bitrateKbps", 6000);
            int quality = ParseQueryInt(context.Request.Query, "quality", 62);
            int maxWidth = ParseQueryInt(context.Request.Query, "maxWidth", 1920);

            using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
            await screenService.StreamScreenAsync(ws, codec, monitor, fps, bitrateKbps, quality, maxWidth, lifetime.ApplicationStopping);
        });

        app.Map("/ws/audio", async (
            HttpContext context,
            PcAudioStreamService audioStreamService,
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

            using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
            await audioStreamService.StreamSystemAudioAsync(ws, lifetime.ApplicationStopping);
        });

        app.Map("/ws/camera", async (
            HttpContext context,
            PhoneCameraService cameraService,
            IHostApplicationLifetime lifetime) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
            await cameraService.HandleCameraUploadAsync(ws, localMjpegPort, lifetime.ApplicationStopping);
        });

        app.Map("/ws/mic", async (
            HttpContext context,
            PhoneMicService micService,
            IHostApplicationLifetime lifetime) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
            await micService.HandleMicUploadAsync(ws, lifetime.ApplicationStopping);
        });

        app.MapGet("/camera.mjpg", async (
            HttpContext context,
            PhoneCameraService cameraService,
            CancellationToken ct) =>
        {
            await cameraService.WriteMjpegStreamAsync(context, ct);
        });

        app.MapGet("/api/health", () => Results.Ok(new HealthResponse
        {
            Status = "ok",
            Hostname = Environment.MachineName,
            Version = "2.2.0",
            UptimeSeconds = (long)UptimeWatch.Elapsed.TotalSeconds,
            TlsEnabled = useTls
        }));

        app.MapPost("/api/quick-action", async (
            QuickActionRequest payload,
            AudioService audioService,
            PowerService powerService,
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
                            Message = "Equipo bloqueado."
                        })
                        : Results.BadRequest(new QuickActionResponse
                        {
                            Success = false,
                            Action = act,
                            Message = err
                        });

                case "mute":
                case "play_pause":
                case "next":
                case "prev":
                    bool mediaOk = audioService.HandleMediaAction(act);
                    VolumeStateMessage mVol = audioService.GetVolumeState();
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
                Process.Start(new ProcessStartInfo
                {
                    FileName = uri.AbsoluteUri,
                    UseShellExecute = true
                });

                return Results.Ok(new OpenUrlResponse
                {
                    Success = true,
                    Message = $"Abierto en el navegador del PC: {uri.Host}"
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

        app.MapGet("/api/monitors", (ScreenStreamService screenService) =>
            Results.Ok(screenService.GetMonitors()));

        app.MapGet("/api/apps", async (bool? refresh, InstalledAppsService appsService, CancellationToken ct) =>
        {
            IReadOnlyList<InstalledAppDto> apps = await appsService.GetAppsAsync(refresh == true, ct);
            return Results.Ok(apps);
        });

        app.MapGet("/api/apps/{id}/icon", async (
            string id,
            HttpContext httpContext,
            InstalledAppsService appsService,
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
            InstalledAppsService appsService,
            CancellationToken ct) =>
        {
            var (found, response) = await appsService.LaunchAppAsync(payload?.AppId ?? string.Empty, ct);
            if (!found)
            {
                return Results.NotFound(response);
            }
            return Results.Ok(response);
        });

        app.MapGet("/api/clipboard", async (ClipboardService clipboardService) =>
        {
            string text = await clipboardService.GetTextAsync();
            return Results.Ok(new ClipboardPayload { Text = text });
        });

        app.MapPost("/api/clipboard", async (ClipboardPayload payload, ClipboardService clipboardService) =>
        {
            string safeText = payload?.Text ?? string.Empty;
            bool ok = await clipboardService.SetTextAsync(safeText);
            if (!ok)
            {
                return Results.Json(
                    new HttpErrorResponse
                    {
                        Error = "CLIPBOARD_WRITE_FAILED",
                        Message = "No fue posible escribir en el portapapeles de Windows."
                    },
                    statusCode: StatusCodes.Status500InternalServerError);
            }

            return Results.Ok(new ClipboardSetResponse
            {
                Success = true,
                Text = safeText
            });
        });

        app.MapFileUploadEndpoint();
        app.MapFileBrowseEndpoints();

        // Attach STA hidden listener window on the main WinForms STAThread before starting Kestrel
        var clipboardSvc = app.Services.GetRequiredService<ClipboardService>();
        _ = app.Services.GetRequiredService<AudioService>();
        clipboardSvc.AttachStaThread();

        // Pre-warm installed apps index & ensure native DirectShow Virtual Camera is registered for current user
        var appsSvc = app.Services.GetRequiredService<InstalledAppsService>();
        _ = Task.Run(() => appsSvc.GetAppsAsync(forceRefresh: false));
        _ = Task.Run(() => VirtualCameraInstaller.EnsureInstalled());

        try
        {
            app.StartAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Error al iniciar el servidor Kestrel en el puerto {port}:\n\n{ex.Message}\n\nVerifica que ningún otro proceso ocupe el puerto en config.json.",
                "PC Control Hub — Error de Inicio",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            clipboardSvc.Dispose();
            tlsManager.Dispose();
            configProvider.Dispose();
            return;
        }

        var wsManager = app.Services.GetRequiredService<WebSocketConnectionManager>();
        var cameraSvc = app.Services.GetRequiredService<PhoneCameraService>();
        var micSvc = app.Services.GetRequiredService<PhoneMicService>();

        using var trayContext = new TrayApplicationContext(
            app,
            configProvider,
            pairingService,
            tlsManager,
            cameraSvc,
            micSvc,
            localMjpegPort,
            wsManager);
        System.Windows.Forms.Application.Run(trayContext);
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
