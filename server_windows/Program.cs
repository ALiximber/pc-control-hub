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
        int port = configProvider.Current.Port;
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
            kestrel.ListenAnyIP(port);
            kestrel.Limits.MaxRequestBodySize = maxUploadBytes;
        });

        builder.Services.AddSingleton(configProvider);
        builder.Services.AddSingleton<WebSocketConnectionManager>();
        builder.Services.AddSingleton<InputService>();
        builder.Services.AddSingleton<AudioService>();
        builder.Services.AddSingleton<PowerService>();
        builder.Services.AddSingleton<MacroService>();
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

        app.MapGet("/api/health", () => Results.Ok(new HealthResponse
        {
            Status = "ok",
            Hostname = Environment.MachineName,
            Version = "1.2.0",
            UptimeSeconds = (long)UptimeWatch.Elapsed.TotalSeconds
        }));

        app.MapGet("/api/macros", (MacroService macroService) =>
            Results.Ok(macroService.GetPublicMacros()));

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

        // Pre-warm installed apps index in background so the first request from Android is instant
        var appsSvc = app.Services.GetRequiredService<InstalledAppsService>();
        _ = Task.Run(() => appsSvc.GetAppsAsync(forceRefresh: false));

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
            configProvider.Dispose();
            return;
        }

        var macroSvc = app.Services.GetRequiredService<MacroService>();
        var wsManager = app.Services.GetRequiredService<WebSocketConnectionManager>();

        using var trayContext = new TrayApplicationContext(app, configProvider, macroSvc, wsManager);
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
