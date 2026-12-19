using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using PcControlServer.Models;

namespace PcControlServer.Services;

public sealed class ScreenStreamService
{
    private const int CURSOR_SHOWING = 0x00000001;
    private const int DI_NORMAL = 0x0003;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DrawIconEx(
        IntPtr hdc,
        int xLeft,
        int yTop,
        IntPtr hIcon,
        int cxWidth,
        int cyHeight,
        uint istepIfAniCur,
        IntPtr hbrFlickerFreeDraw,
        uint diFlags);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    private static readonly ImageCodecInfo JpegCodec = ImageCodecInfo
        .GetImageEncoders()
        .First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public IReadOnlyList<MonitorInfoDto> GetMonitors()
    {
        Screen[] screens = Screen.AllScreens;
        var list = new List<MonitorInfoDto>(screens.Length);

        for (int i = 0; i < screens.Length; i++)
        {
            Screen scr = screens[i];
            string label = scr.Primary
                ? $"Pantalla {i + 1} (Principal)"
                : $"Pantalla {i + 1}";

            list.Add(new MonitorInfoDto
            {
                Index = i,
                Name = label,
                Width = scr.Bounds.Width,
                Height = scr.Bounds.Height,
                IsPrimary = scr.Primary
            });
        }

        return list;
    }

    public async Task StreamScreenAsync(
        WebSocket socket,
        string requestedCodec,
        int monitorIndex,
        int fps,
        int bitrateKbps,
        int quality,
        int maxWidth,
        CancellationToken appStoppingToken)
    {
        bool wantsH264 = !string.Equals(requestedCodec?.Trim(), "jpeg", StringComparison.OrdinalIgnoreCase);

        if (wantsH264)
        {
            bool h264RanOk = await TryStreamDxgiH264Async(
                socket,
                monitorIndex,
                fps,
                bitrateKbps,
                maxWidth,
                appStoppingToken);

            if (h264RanOk || socket.State != WebSocketState.Open || appStoppingToken.IsCancellationRequested)
            {
                return;
            }
        }

        await StreamGdiJpegFallbackAsync(socket, monitorIndex, fps, quality, maxWidth, appStoppingToken);
    }

    private static async Task<bool> TryStreamDxgiH264Async(
        WebSocket socket,
        int monitorIndex,
        int fps,
        int bitrateKbps,
        int maxWidth,
        CancellationToken appStoppingToken)
    {
        int clampedFps = Math.Clamp(fps, 10, 60);
        int clampedBitrate = Math.Clamp(bitrateKbps, 800, 25_000);
        int clampedMaxW = Math.Clamp(maxWidth, 480, 2560);
        double targetFrameMs = 1000.0 / clampedFps;

        DxgiDesktopCapturer? capturer = null;
        MfH264Encoder? encoder = null;

        try
        {
            capturer = new DxgiDesktopCapturer(monitorIndex, clampedMaxW);
            encoder = new MfH264Encoder(
                capturer.Device!,
                capturer.OutputWidth,
                capturer.OutputHeight,
                clampedFps,
                clampedBitrate);
        }
        catch
        {
            encoder?.Dispose();
            capturer?.Dispose();
            return false;
        }

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(appStoppingToken);
        CancellationToken ct = sessionCts.Token;

        Task controlListener = ListenForClientControlAsync(socket, encoder, sessionCts);

        try
        {
            // 1. Enviar cabecera stream_init con dimensiones exactas y códec H.264
            var initMsg = new ScreenStreamInitMessage
            {
                Codec = "h264",
                Width = capturer.OutputWidth,
                Height = capturer.OutputHeight,
                Fps = clampedFps,
                Encoder = encoder.EncoderName
            };
            byte[] initBytes = JsonSerializer.SerializeToUtf8Bytes(initMsg, JsonOptions);
            await socket.SendAsync(new ArraySegment<byte>(initBytes), WebSocketMessageType.Text, endOfMessage: true, ct);

            var frameWatch = new Stopwatch();
            long lastSentTimestamp = 0;
            int initialWarmupFramesRemaining = 4;

            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                frameWatch.Restart();

                long nowMs = Environment.TickCount64;
                bool forceKeepAlive = initialWarmupFramesRemaining > 0 || (nowMs - lastSentTimestamp) >= 240L;
                uint acquireWaitMs = initialWarmupFramesRemaining > 0 ? 35u : (uint)Math.Max(2, (int)targetFrameMs);

                bool hasFrame = capturer.TryCaptureToNv12(acquireWaitMs, forceKeepAlive, out bool accessLost);

                if (accessLost)
                {
                    await Task.Delay(180, ct);
                    if (capturer.TryRecreateDuplication())
                    {
                        encoder.RequestKeyFrame();
                        initialWarmupFramesRemaining = 3;
                    }
                    continue;
                }

                if (!hasFrame)
                {
                    continue;
                }

                List<byte[]> nalPackets = encoder.EncodeFrame(capturer);
                foreach (byte[] packet in nalPackets)
                {
                    if (socket.State != WebSocketState.Open || ct.IsCancellationRequested)
                    {
                        break;
                    }

                    await socket.SendAsync(
                        new ArraySegment<byte>(packet),
                        WebSocketMessageType.Binary,
                        endOfMessage: true,
                        ct);

                    lastSentTimestamp = Environment.TickCount64;
                }

                if (initialWarmupFramesRemaining > 0)
                {
                    initialWarmupFramesRemaining--;
                }

                double elapsedMs = frameWatch.Elapsed.TotalMilliseconds;
                int sleepMs = (int)Math.Floor(targetFrameMs - elapsedMs);
                if (sleepMs > 1)
                {
                    await Task.Delay(sleepMs, ct);
                }
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (WebSocketException)
        {
            return true;
        }
        finally
        {
            sessionCts.Cancel();
            encoder.Dispose();
            capturer.Dispose();

            try
            {
                await controlListener;
            }
            catch
            {
                // Ignore concurrent close
            }

            await TryCloseSocketGracefullyAsync(socket);
        }
    }

    private static async Task StreamGdiJpegFallbackAsync(
        WebSocket socket,
        int monitorIndex,
        int fps,
        int quality,
        int maxWidth,
        CancellationToken appStoppingToken)
    {
        int clampedFps = Math.Clamp(fps, 1, 30);
        int clampedQuality = Math.Clamp(quality, 20, 90);
        int clampedMaxWidth = Math.Clamp(maxWidth, 480, 2560);
        double targetFrameMs = 1000.0 / clampedFps;

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(appStoppingToken);
        CancellationToken ct = sessionCts.Token;

        Task closeListenerTask = ListenForClientControlAsync(socket, encoder: null, sessionCts);

        Bitmap? captureBitmap = null;
        Graphics? captureGraphics = null;
        Bitmap? scaledBitmap = null;
        Graphics? scaledGraphics = null;
        using var jpegStream = new MemoryStream(256 * 1024);
        using var encoderParams = new EncoderParameters(1);
        encoderParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)clampedQuality);

        Rectangle initialBounds = ResolveMonitorBounds(monitorIndex);
        int initOutW = Math.Min(Math.Max(1, initialBounds.Width), clampedMaxWidth);
        int initOutH = Math.Max(1, (int)Math.Round((double)initialBounds.Height * initOutW / Math.Max(1, initialBounds.Width)));

        try
        {
            var initMsg = new ScreenStreamInitMessage
            {
                Codec = "jpeg",
                Width = initOutW,
                Height = initOutH,
                Fps = clampedFps,
                Encoder = "GDI JPEG Fallback"
            };
            byte[] initBytes = JsonSerializer.SerializeToUtf8Bytes(initMsg, JsonOptions);
            await socket.SendAsync(new ArraySegment<byte>(initBytes), WebSocketMessageType.Text, endOfMessage: true, ct);

            var frameWatch = new Stopwatch();

            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                frameWatch.Restart();

                Rectangle bounds = ResolveMonitorBounds(monitorIndex);
                if (bounds.Width <= 0 || bounds.Height <= 0)
                {
                    await Task.Delay(200, ct);
                    continue;
                }

                if (captureBitmap is null || captureBitmap.Width != bounds.Width || captureBitmap.Height != bounds.Height)
                {
                    captureGraphics?.Dispose();
                    captureBitmap?.Dispose();
                    captureBitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
                    captureGraphics = Graphics.FromImage(captureBitmap);
                }

                int outWidth = Math.Min(bounds.Width, clampedMaxWidth);
                int outHeight = Math.Max(1, (int)Math.Round((double)bounds.Height * outWidth / bounds.Width));
                bool needsResize = outWidth != bounds.Width || outHeight != bounds.Height;

                if (needsResize)
                {
                    if (scaledBitmap is null || scaledBitmap.Width != outWidth || scaledBitmap.Height != outHeight)
                    {
                        scaledGraphics?.Dispose();
                        scaledBitmap?.Dispose();
                        scaledBitmap = new Bitmap(outWidth, outHeight, PixelFormat.Format24bppRgb);
                        scaledGraphics = Graphics.FromImage(scaledBitmap);
                        scaledGraphics.CompositingMode = CompositingMode.SourceCopy;
                        scaledGraphics.InterpolationMode = InterpolationMode.Bilinear;
                        scaledGraphics.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                    }
                }

                bool capturedOk = false;
                try
                {
                    captureGraphics!.CopyFromScreen(
                        bounds.Left,
                        bounds.Top,
                        0,
                        0,
                        bounds.Size,
                        CopyPixelOperation.SourceCopy);

                    DrawCursorOverlay(captureGraphics, bounds);
                    capturedOk = true;
                }
                catch (Win32Exception)
                {
                    // Secure desktop (UAC / Win+L)
                }
                catch (ExternalException)
                {
                    // Transient display mode switch
                }

                if (!capturedOk)
                {
                    await Task.Delay(250, ct);
                    continue;
                }

                Bitmap bitmapToEncode = captureBitmap;
                if (needsResize && scaledBitmap is not null && scaledGraphics is not null)
                {
                    scaledGraphics.DrawImage(captureBitmap, 0, 0, outWidth, outHeight);
                    bitmapToEncode = scaledBitmap;
                }

                jpegStream.SetLength(0);
                bitmapToEncode.Save(jpegStream, JpegCodec, encoderParams);

                if (socket.State != WebSocketState.Open || ct.IsCancellationRequested)
                {
                    break;
                }

                ArraySegment<byte> payload = new(jpegStream.GetBuffer(), 0, (int)jpegStream.Length);
                await socket.SendAsync(payload, WebSocketMessageType.Binary, endOfMessage: true, ct);

                double elapsedMs = frameWatch.Elapsed.TotalMilliseconds;
                int remainingDelayMs = (int)Math.Floor(targetFrameMs - elapsedMs);
                if (remainingDelayMs > 1)
                {
                    await Task.Delay(remainingDelayMs, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal exit
        }
        catch (WebSocketException)
        {
            // Abrupt close
        }
        finally
        {
            sessionCts.Cancel();
            scaledGraphics?.Dispose();
            scaledBitmap?.Dispose();
            captureGraphics?.Dispose();
            captureBitmap?.Dispose();

            try
            {
                await closeListenerTask;
            }
            catch
            {
                // Ignore
            }

            await TryCloseSocketGracefullyAsync(socket);
        }
    }

    private static async Task ListenForClientControlAsync(
        WebSocket socket,
        MfH264Encoder? encoder,
        CancellationTokenSource sessionCts)
    {
        byte[] buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open && !sessionCts.IsCancellationRequested)
            {
                WebSocketReceiveResult res = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), sessionCts.Token);
                if (res.MessageType == WebSocketMessageType.Close)
                {
                    sessionCts.Cancel();
                    break;
                }

                if (res.MessageType == WebSocketMessageType.Text && res.Count > 0 && encoder is not null)
                {
                    string json = Encoding.UTF8.GetString(buffer, 0, res.Count);
                    if (json.Contains("request_idr", StringComparison.OrdinalIgnoreCase))
                    {
                        encoder.RequestKeyFrame();
                    }
                }
            }
        }
        catch
        {
            sessionCts.Cancel();
        }
    }

    private static async Task TryCloseSocketGracefullyAsync(WebSocket socket)
    {
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Stream ended", CancellationToken.None);
            }
            catch
            {
                // Already closed
            }
        }
    }

    private static Rectangle ResolveMonitorBounds(int monitorIndex)
    {
        Screen[] screens = Screen.AllScreens;
        if (screens.Length == 0)
        {
            return Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
        }

        int safeIdx = monitorIndex >= 0 && monitorIndex < screens.Length ? monitorIndex : 0;
        return screens[safeIdx].Bounds;
    }

    private static void DrawCursorOverlay(Graphics g, Rectangle monitorBounds)
    {
        var pci = new CURSORINFO
        {
            cbSize = Marshal.SizeOf<CURSORINFO>()
        };

        if (!GetCursorInfo(ref pci) || (pci.flags & CURSOR_SHOWING) == 0 || pci.hCursor == IntPtr.Zero)
        {
            return;
        }

        int hotspotX = 0;
        int hotspotY = 0;
        if (GetIconInfo(pci.hCursor, out ICONINFO iconInfo))
        {
            hotspotX = iconInfo.xHotspot;
            hotspotY = iconInfo.yHotspot;
            if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
            if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
        }

        int drawX = pci.ptScreenPos.x - monitorBounds.Left - hotspotX;
        int drawY = pci.ptScreenPos.y - monitorBounds.Top - hotspotY;

        if (drawX < -64 || drawY < -64 || drawX > monitorBounds.Width + 64 || drawY > monitorBounds.Height + 64)
        {
            return;
        }

        IntPtr hdc = g.GetHdc();
        try
        {
            DrawIconEx(hdc, drawX, drawY, pci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }
    }
}
